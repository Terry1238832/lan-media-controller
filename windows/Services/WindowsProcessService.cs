using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// Lease-driven, zero-subprocess Windows Task Manager telemetry and control service.
/// Uses native Win32 APIs (CreateToolhelp32Snapshot, GetSystemTimes, GlobalMemoryStatusEx,
/// K32GetProcessMemoryInfo, GetProcessTimes, GetProcessIoCounters, EnumWindows).
/// Runs zero background sampling when no client holds an active "processes" lease.
/// </summary>
public sealed class WindowsProcessService : IDisposable
{
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "system idle process", "registry", "memory compression",
        "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsm",
        "dwm", "fontdrvhost", "sihost", "wudfhost", "ntoskrnl", "lanmediacontroller"
    };

    private readonly object _lock = new();
    private readonly Func<int, bool, (bool ok, string err)>? _terminatorOverride;
    private readonly Func<string, (bool ok, string err)>? _launcherOverride;

    private System.Threading.Timer? _timer;
    private volatile bool _leaseActive;
    private long _sampleCount;
    private long _rev;
    private ulong _lastContentSig;
    private long _lastSampleMs;
    private bool _disposed;

    // Delta tracking state (cleared immediately on lease release for zero idle footprint)
    private ulong _prevSysIdle;
    private ulong _prevSysKernel;
    private ulong _prevSysUser;
    private long _prevNetRx;
    private long _prevNetTx;
    private Dictionary<int, ulong> _prevProcCpu100ns = new();
    private Dictionary<int, (ulong read, ulong write)> _prevProcIo = new();

    private SystemMetrics _cachedMetrics = new();
    private List<ProcessItem> _cachedAll = new();
    private Dictionary<int, IntPtr> _windowByPid = new();

    // Host-side whitelist of safe launchable applications (id -> executable/target path)
    private List<LaunchableApp> _launchableApps = new();
    private Dictionary<string, string> _launchTargetById = new(StringComparer.OrdinalIgnoreCase);
    private long _appsScannedAtMs;

    public bool AllowRemoteProcess { get; set; } = true;
    internal bool IsSamplingActive => _leaseActive;
    internal long SampleCount => Interlocked.Read(ref _sampleCount);

    public WindowsProcessService(
        Func<int, bool, (bool ok, string err)>? terminatorOverride = null,
        Func<string, (bool ok, string err)>? launcherOverride = null)
    {
        _terminatorOverride = terminatorOverride;
        _launcherOverride = launcherOverride;
    }

    public void SetLeaseActive(bool active)
    {
        lock (_lock)
        {
            if (_disposed || _leaseActive == active) return;
            _leaseActive = active;
            if (active)
            {
                _timer?.Dispose();
                _timer = new System.Threading.Timer(_ =>
                {
                    if (!_leaseActive || _disposed) return;
                    try { SampleOnce(); } catch { }
                }, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(2200));
            }
            else
            {
                _timer?.Dispose();
                _timer = null;
                // Release delta caches immediately so idle memory stays minimal
                _prevSysIdle = _prevSysKernel = _prevSysUser = 0;
                _prevNetRx = _prevNetTx = 0;
                _prevProcCpu100ns.Clear();
                _prevProcIo.Clear();
                _cachedAll.Clear();
                _windowByPid.Clear();
                _lastSampleMs = 0;
            }
        }
    }

    public ProcessSnapshot GetSnapshot(
        long sinceRev = 0,
        string sort = "cpu",
        string query = "",
        bool appsOnly = false,
        int limit = 80)
    {
        EnsureFreshSample();
        EnsureLaunchableApps();

        lock (_lock)
        {
            if (sinceRev > 0 && sinceRev == _rev)
            {
                return new ProcessSnapshot
                {
                    Ok = true,
                    Supported = true,
                    AllowRemoteProcess = AllowRemoteProcess,
                    Rev = _rev,
                    Unchanged = true,
                    Metrics = CloneMetrics(_cachedMetrics),
                    UpdatedAt = _lastSampleMs > 0 ? _lastSampleMs : ProtocolJson.NowMillis()
                };
            }

            IEnumerable<ProcessItem> seq = _cachedAll;
            if (appsOnly)
                seq = seq.Where(p => p.HasWindow);

            var q = (query ?? "").Trim();
            if (q.Length > 0)
            {
                seq = seq.Where(p =>
                    p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || p.Pid.ToString().Contains(q, StringComparison.Ordinal));
            }

            seq = (sort ?? "cpu").Trim().ToLowerInvariant() switch
            {
                "mem" or "memory" => seq.OrderByDescending(p => p.MemMb).ThenByDescending(p => p.CpuPct),
                "name" => seq.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(p => p.CpuPct),
                _ => seq.OrderByDescending(p => p.CpuPct).ThenByDescending(p => p.MemMb)
            };

            int capped = Math.Clamp(limit <= 0 ? 80 : limit, 10, 120);
            var items = seq.Take(capped).ToList();

            return new ProcessSnapshot
            {
                Ok = true,
                Supported = true,
                AllowRemoteProcess = AllowRemoteProcess,
                Rev = _rev,
                Unchanged = false,
                Metrics = CloneMetrics(_cachedMetrics),
                Processes = items,
                Apps = _launchableApps.Select(a => new LaunchableApp { Id = a.Id, Name = a.Name, Subtitle = a.Subtitle }).ToList(),
                Note = "原生 Win32 零子进程按需采集 · 切离任务管理页自动释放",
                UpdatedAt = _lastSampleMs > 0 ? _lastSampleMs : ProtocolJson.NowMillis()
            };
        }
    }

    public ProcessSnapshot ExecuteAction(ProcessActionRequest req, bool isRemote)
    {
        var action = (req.Action ?? "").Trim().ToLowerInvariant();
        if (isRemote && !AllowRemoteProcess)
        {
            var denied = GetSnapshot(limit: 80);
            denied.Ok = false;
            denied.Error = "目标电脑已在设置中关闭「远程进程管理」权限";
            return denied;
        }

        string err = "";
        bool ok = true;

        switch (action)
        {
            case "focus":
                (ok, err) = FocusProcessWindow(req.Pid);
                break;
            case "close":
                (ok, err) = TerminateProcessSafe(req.Pid, force: false);
                break;
            case "kill":
                (ok, err) = TerminateProcessSafe(req.Pid, force: true);
                break;
            case "launch":
                (ok, err) = LaunchWhitelistedApp(req.AppId);
                break;
            default:
                ok = false;
                err = $"未知的进程操作：{req.Action}";
                break;
        }

        // Refresh process list immediately after state-changing action
        if (ok && (action is "close" or "kill" or "launch"))
        {
            Thread.Sleep(120);
            lock (_lock) { _lastContentSig = 0; }
            SampleOnce();
        }

        var snap = GetSnapshot(sinceRev: 0, limit: 80);
        snap.Ok = ok;
        snap.Error = err;
        return snap;
    }

    internal static bool IsProtectedProcess(int pid, string name)
    {
        if (pid <= 4 || pid == Environment.ProcessId) return true;
        var clean = StripExe(name);
        return ProtectedNames.Contains(clean);
    }

    private (bool ok, string err) FocusProcessWindow(int pid)
    {
        if (pid <= 0) return (false, "无效的进程 PID");
        IntPtr hwnd = IntPtr.Zero;
        lock (_lock)
        {
            _windowByPid.TryGetValue(pid, out hwnd);
        }
        if (hwnd == IntPtr.Zero)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                hwnd = p.MainWindowHandle;
            }
            catch { }
        }
        if (hwnd == IntPtr.Zero)
            return (false, "该进程没有可置顶的可见窗口");

        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
            else ShowWindow(hwnd, SW_SHOW);
            SetForegroundWindow(hwnd);
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, $"窗口置顶失败：{ex.Message}");
        }
    }

    private (bool ok, string err) TerminateProcessSafe(int pid, bool force)
    {
        if (pid <= 4) return (false, "系统内核核心进程受保护，禁止结束");
        if (pid == Environment.ProcessId) return (false, "不能通过中控台结束声屿自身进程");

        string procName = "";
        lock (_lock)
        {
            var found = _cachedAll.FirstOrDefault(p => p.Pid == pid);
            if (found != null) procName = found.Name;
        }
        if (string.IsNullOrEmpty(procName))
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                procName = p.ProcessName;
            }
            catch
            {
                if (_terminatorOverride == null)
                    return (false, $"未找到进程 PID {pid}（可能已退出）");
            }
        }

        if (IsProtectedProcess(pid, procName))
            return (false, $"「{procName}」属于系统关键受保护进程，禁止远程结束");

        if (_terminatorOverride != null)
            return _terminatorOverride(pid, force);

        try
        {
            using var proc = Process.GetProcessById(pid);
            if (!force)
            {
                bool sent = proc.CloseMainWindow();
                if (!sent)
                {
                    IntPtr hwnd = IntPtr.Zero;
                    lock (_lock) { _windowByPid.TryGetValue(pid, out hwnd); }
                    if (hwnd != IntPtr.Zero)
                        sent = PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
                if (!sent)
                    return (false, "该进程无可视主窗口，无法温和关闭；如需终止请使用「强杀」");
                return (true, "");
            }

            proc.Kill(entireProcessTree: false);
            return (true, "");
        }
        catch (ArgumentException)
        {
            return (true, ""); // Already exited
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (false, "权限不足：目标进程以管理员或系统权限运行，请在目标电脑本机操作");
        }
        catch (Exception ex)
        {
            return (false, $"结束进程失败：{ex.Message}");
        }
    }

    private (bool ok, string err) LaunchWhitelistedApp(string appId)
    {
        EnsureLaunchableApps();
        var key = (appId ?? "").Trim();
        if (key.Length == 0) return (false, "未指定要启动的应用");

        string? target;
        lock (_lock)
        {
            _launchTargetById.TryGetValue(key, out target);
        }
        if (string.IsNullOrEmpty(target))
            return (false, "仅允许启动目标电脑本机白名单中的应用");

        if (_launcherOverride != null)
            return _launcherOverride(target);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = target,
                UseShellExecute = true
            };
            Process.Start(psi);
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, $"启动应用失败：{ex.Message}");
        }
    }

    private void EnsureFreshSample()
    {
        long now = ProtocolJson.NowMillis();
        bool need;
        lock (_lock) { need = _lastSampleMs == 0 || (now - _lastSampleMs) >= 1600 || _cachedAll.Count == 0; }
        if (need) SampleOnce();
    }

    internal void SampleOnce()
    {
        long now = ProtocolJson.NowMillis();
        long prevMs;
        lock (_lock) { prevMs = _lastSampleMs; }
        double elapsedSec = prevMs > 0 ? Math.Max(0.25, (now - prevMs) / 1000.0) : 0;
        double elapsed100ns = elapsedSec * 10_000_000.0;
        int cpuCores = Math.Max(1, Environment.ProcessorCount);

        // 1. System CPU %
        double sysCpuPct = 0;
        ulong idleNow = 0, kernelNow = 0, userNow = 0;
        if (GetSystemTimes(out var ftIdle, out var ftKernel, out var ftUser))
        {
            idleNow = ToUInt64(ftIdle);
            kernelNow = ToUInt64(ftKernel);
            userNow = ToUInt64(ftUser);
        }

        // 2. System RAM
        long memTotalMb = 0, memUsedMb = 0;
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
        {
            memTotalMb = (long)(mem.ullTotalPhys / (1024UL * 1024UL));
            memUsedMb = (long)((mem.ullTotalPhys - mem.ullAvailPhys) / (1024UL * 1024UL));
        }

        // 3. System Network RX/TX
        long netRxNow = 0, netTxNow = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                netRxNow += stats.BytesReceived;
                netTxNow += stats.BytesSent;
            }
        }
        catch { }

        // 4. Visible GUI Windows map (1 fast EnumWindows pass)
        var windows = new Dictionary<int, IntPtr>();
        try
        {
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                if (GetWindowTextLengthW(hWnd) <= 0) return true;
                GetWindowThreadProcessId(hWnd, out uint wpid);
                if (wpid > 0 && !windows.ContainsKey((int)wpid))
                    windows[(int)wpid] = hWnd;
                return true;
            }, IntPtr.Zero);
        }
        catch { }

        // 5. Toolhelp32 native process snapshot + per-process CPU/RAM/IO
        var nextProcCpu = new Dictionary<int, ulong>();
        var nextProcIo = new Dictionary<int, (ulong read, ulong write)>();
        var list = new List<ProcessItem>(256);
        ulong totalReadDelta = 0, totalWriteDelta = 0;
        int totalProcs = 0;

        Dictionary<int, ulong> oldProcCpu;
        Dictionary<int, (ulong read, ulong write)> oldProcIo;
        lock (_lock)
        {
            oldProcCpu = new Dictionary<int, ulong>(_prevProcCpu100ns);
            oldProcIo = new Dictionary<int, (ulong read, ulong write)>(_prevProcIo);
        }

        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap != IntPtr.Zero && snap != new IntPtr(-1))
        {
            try
            {
                var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
                if (Process32FirstW(snap, ref entry))
                {
                    do
                    {
                        int pid = (int)entry.th32ProcessID;
                        if (pid <= 0) continue;
                        totalProcs++;

                        string rawName = entry.szExeFile ?? "";
                        string cleanName = StripExe(rawName);
                        if (string.IsNullOrEmpty(cleanName)) cleanName = $"PID {pid}";

                        double cpuPct = 0;
                        double memMb = 0;
                        string procPath = "";

                        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                        if (hProc != IntPtr.Zero)
                        {
                            try
                            {
                                if (GetProcessTimes(hProc, out _, out _, out var pKern, out var pUser))
                                {
                                    ulong procTicks = ToUInt64(pKern) + ToUInt64(pUser);
                                    nextProcCpu[pid] = procTicks;
                                    if (elapsed100ns > 0 && oldProcCpu.TryGetValue(pid, out var prevTicks) && procTicks >= prevTicks)
                                    {
                                        cpuPct = Math.Clamp((procTicks - prevTicks) / (elapsed100ns * cpuCores) * 100.0, 0, 100);
                                    }
                                }

                                var pmc = new PROCESS_MEMORY_COUNTERS { cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS>() };
                                if (K32GetProcessMemoryInfo(hProc, out pmc, pmc.cb))
                                {
                                    memMb = pmc.WorkingSetSize.ToUInt64() / 1_048_576.0;
                                }

                                if (GetProcessIoCounters(hProc, out var io))
                                {
                                    nextProcIo[pid] = (io.ReadTransferCount, io.WriteTransferCount);
                                    if (elapsedSec > 0 && oldProcIo.TryGetValue(pid, out var prevIo))
                                    {
                                        if (io.ReadTransferCount >= prevIo.read) totalReadDelta += io.ReadTransferCount - prevIo.read;
                                        if (io.WriteTransferCount >= prevIo.write) totalWriteDelta += io.WriteTransferCount - prevIo.write;
                                    }
                                }

                                if (windows.ContainsKey(pid))
                                {
                                    var sb = new StringBuilder(260);
                                    uint sz = (uint)sb.Capacity;
                                    if (QueryFullProcessImageNameW(hProc, 0, sb, ref sz))
                                        procPath = sb.ToString();
                                }
                            }
                            finally
                            {
                                CloseHandle(hProc);
                            }
                        }

                        bool hasWin = windows.ContainsKey(pid);
                        list.Add(new ProcessItem
                        {
                            Pid = pid,
                            Name = cleanName,
                            CpuPct = Math.Round(cpuPct, 1),
                            MemMb = Math.Round(memMb, 1),
                            Threads = (int)entry.cntThreads,
                            HasWindow = hasWin,
                            IsProtected = IsProtectedProcess(pid, cleanName),
                            CanFocus = hasWin,
                            Path = procPath
                        });
                    }
                    while (Process32NextW(snap, ref entry));
                }
            }
            finally
            {
                CloseHandle(snap);
            }
        }

        lock (_lock)
        {
            if (_prevSysKernel > 0 && elapsedSec > 0)
            {
                ulong dIdle = idleNow >= _prevSysIdle ? idleNow - _prevSysIdle : 0;
                ulong dKern = kernelNow >= _prevSysKernel ? kernelNow - _prevSysKernel : 0;
                ulong dUser = userNow >= _prevSysUser ? userNow - _prevSysUser : 0;
                ulong dTotal = dKern + dUser;
                if (dTotal > 0 && dTotal >= dIdle)
                    sysCpuPct = Math.Clamp((double)(dTotal - dIdle) / dTotal * 100.0, 0, 100);
            }

            double netRxKbps = 0, netTxKbps = 0;
            if (prevMs > 0 && elapsedSec > 0)
            {
                if (netRxNow >= _prevNetRx) netRxKbps = (netRxNow - _prevNetRx) / elapsedSec / 1024.0;
                if (netTxNow >= _prevNetTx) netTxKbps = (netTxNow - _prevNetTx) / elapsedSec / 1024.0;
            }

            double diskReadKbps = elapsedSec > 0 ? totalReadDelta / elapsedSec / 1024.0 : 0;
            double diskWriteKbps = elapsedSec > 0 ? totalWriteDelta / elapsedSec / 1024.0 : 0;

            _prevSysIdle = idleNow;
            _prevSysKernel = kernelNow;
            _prevSysUser = userNow;
            _prevNetRx = netRxNow;
            _prevNetTx = netTxNow;
            _prevProcCpu100ns = nextProcCpu;
            _prevProcIo = nextProcIo;
            _windowByPid = windows;
            _cachedAll = list;
            _cachedMetrics = new SystemMetrics
            {
                CpuPct = Math.Round(sysCpuPct, 1),
                MemUsedMb = memUsedMb,
                MemTotalMb = memTotalMb,
                NetRxKbps = Math.Round(netRxKbps, 1),
                NetTxKbps = Math.Round(netTxKbps, 1),
                DiskReadKbps = Math.Round(diskReadKbps, 1),
                DiskWriteKbps = Math.Round(diskWriteKbps, 1),
                ProcessCount = totalProcs,
                UptimeSec = Environment.TickCount64 / 1000L
            };
            _lastSampleMs = now;
            ulong sig = ComputeListSignature(list);
            if (_rev == 0 || sig != _lastContentSig)
            {
                _lastContentSig = sig;
                _rev++;
            }
            Interlocked.Increment(ref _sampleCount);
        }
    }

    private static ulong ComputeListSignature(List<ProcessItem> list)
    {
        // Only bump Rev when processes appear/disappear, window state changes, or CPU/RAM shifts meaningfully
        // so sinceRev incremental polling genuinely short-circuits steady states and avoids UI thrashing.
        ulong h = 14695981039346656037UL ^ (ulong)list.Count;
        foreach (var p in list)
        {
            ulong item = ((ulong)(uint)p.Pid << 32)
                | ((ulong)(p.HasWindow ? 1u : 0u) << 31)
                | ((ulong)((uint)Math.Round(p.CpuPct) & 0xFF) << 20)
                | ((ulong)((uint)(p.MemMb / 8.0) & 0xFFFFF));
            h ^= item;
            h *= 1099511628211UL;
        }
        return h;
    }

    private void EnsureLaunchableApps()
    {
        long now = ProtocolJson.NowMillis();
        lock (_lock)
        {
            if (_launchableApps.Count > 0 && now - _appsScannedAtMs < 60_000) return;
        }

        var apps = new List<LaunchableApp>();
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void AddBuiltIn(string id, string name, string subtitle, string target)
        {
            if (targets.ContainsKey(id)) return;
            apps.Add(new LaunchableApp { Id = id, Name = name, Subtitle = subtitle });
            targets[id] = target;
        }

        AddBuiltIn("explorer", "文件资源管理器", "打开本机磁盘与文件夹", "explorer.exe");
        AddBuiltIn("notepad", "记事本", "快速新建或记录文本", "notepad.exe");
        AddBuiltIn("calc", "计算器", "打开系统计算器", "calc.exe");
        AddBuiltIn("settings", "系统设置", "打开 Windows 设置面板", "ms-settings:");
        AddBuiltIn("taskmgr", "系统任务管理器", "在目标电脑桌面打开原生任务管理器", "taskmgr.exe");
        AddBuiltIn("mspaint", "画图", "打开系统画图工具", "mspaint.exe");

        // Discover well-known installed desktop apps safely via Start Menu shortcuts (top-level only, no shell args)
        var seenNames = new HashSet<string>(apps.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        var startDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };
        foreach (var dir in startDirs)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.TopDirectoryOnly))
                {
                    if (apps.Count >= 22) break;
                    var display = Path.GetFileNameWithoutExtension(lnk).Trim();
                    if (string.IsNullOrEmpty(display) || seenNames.Contains(display)) continue;
                    if (display.Contains("uninstall", StringComparison.OrdinalIgnoreCase)
                        || display.Contains("卸载", StringComparison.OrdinalIgnoreCase)) continue;
                    var slug = "app_" + Math.Abs(lnk.ToLowerInvariant().GetHashCode()).ToString("x");
                    seenNames.Add(display);
                    apps.Add(new LaunchableApp { Id = slug, Name = display, Subtitle = "启动已安装的桌面应用" });
                    targets[slug] = lnk;
                }
            }
            catch { }
        }

        lock (_lock)
        {
            _launchableApps = apps;
            _launchTargetById = targets;
            _appsScannedAtMs = now;
        }
    }

    private static string StripExe(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? raw[..^4] : raw;
    }

    private static SystemMetrics CloneMetrics(SystemMetrics m) => new()
    {
        CpuPct = m.CpuPct,
        MemUsedMb = m.MemUsedMb,
        MemTotalMb = m.MemTotalMb,
        NetRxKbps = m.NetRxKbps,
        NetTxKbps = m.NetTxKbps,
        DiskReadKbps = m.DiskReadKbps,
        DiskWriteKbps = m.DiskWriteKbps,
        ProcessCount = m.ProcessCount,
        UptimeSec = m.UptimeSec
    };

    private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _leaseActive = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    // ==================== Native Win32 Interop (Zero Subprocesses) ====================

    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint WM_CLOSE = 0x0010;
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(IntPtr hProcess, out FILETIME creation, out FILETIME exit, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool K32GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS ppsmemCounters, uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
