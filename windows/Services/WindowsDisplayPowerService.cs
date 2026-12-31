using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// On-demand Windows display brightness & power controller:
/// - Internal laptop panel brightness via WMI (root\wmi, zero child processes)
/// - External monitor brightness via DDC/CI (dxva2.dll)
/// - Monitor off / wake, keep-awake assertion, lock screen, sleep
/// - 5-second cancellable restart / shutdown countdown with local AllowRemotePower guard
/// </summary>
public sealed class WindowsDisplayPowerService : IDisposable
{
    private const uint MonitorInfoPrimary = 1;
    private const uint WmSysCommand = 0x0112;
    private const int ScMonitorPower = 0xF170;
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);

    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;
    private const uint MouseEventfMove = 0x0001;

    private readonly object _lock = new();
    private readonly Action<string> _powerExecutor;
    private System.Threading.Timer? _powerTimer;
    private IntPtr _powerRequestHandle = IntPtr.Zero;
    private string _pendingPowerAction = "";
    private long _pendingPowerUntilMs;
    private bool _keepAwake;
    private bool _allowRemotePower = true;
    private bool _disposed;

    public bool AllowRemotePower
    {
        get { lock (_lock) return _allowRemotePower; }
        set { lock (_lock) _allowRemotePower = value; }
    }

    public bool KeepAwake
    {
        get { lock (_lock) return _keepAwake; }
    }

    public WindowsDisplayPowerService(Action<string>? powerExecutor = null)
    {
        _powerExecutor = powerExecutor ?? ExecuteSystemPowerCommand;
    }

    public DisplayPowerSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            return BuildSnapshotLocked();
        }
    }

    public DisplayPowerSnapshot ExecuteAction(DisplayPowerActionRequest req, bool isRemote = true)
    {
        lock (_lock)
        {
            string error = "";
            var action = (req.Action ?? "").Trim().ToLowerInvariant();
            try
            {
                switch (action)
                {
                    case "setbrightness":
                        if (!TrySetBrightness(req.DisplayId ?? "", Math.Clamp(req.Value, 0.0, 1.0)))
                            error = "该显示器不支持软件亮度调节（外接显示器需开启 DDC/CI）";
                        break;

                    case "displayoff":
                        PostMessage(HwndBroadcast, WmSysCommand, new IntPtr(ScMonitorPower), new IntPtr(2));
                        break;

                    case "displaywake":
                        SetThreadExecutionState((_keepAwake ? EsContinuous : 0u) | EsSystemRequired | EsDisplayRequired);
                        PostMessage(HwndBroadcast, WmSysCommand, new IntPtr(ScMonitorPower), new IntPtr(-1));
                        mouse_event(MouseEventfMove, 0, 0, 0, UIntPtr.Zero);
                        break;

                    case "setkeepawake":
                        SetKeepAwakeLocked(req.Enabled);
                        break;

                    case "lock":
                        LockWorkStation();
                        break;

                    case "sleep":
                        if (isRemote && !_allowRemotePower)
                        {
                            error = "目标电脑已关闭远程电源权限";
                        }
                        else
                        {
                            CancelPendingPowerLocked();
                            _ = Task.Run(() =>
                            {
                                Thread.Sleep(150);
                                try { SetSuspendState(false, false, false); } catch { }
                            });
                        }
                        break;

                    case "restart":
                    case "shutdown":
                        if (isRemote && !_allowRemotePower)
                        {
                            error = "目标电脑已关闭远程电源权限";
                        }
                        else
                        {
                            int delay = Math.Clamp(req.DelaySec <= 0 ? 5 : req.DelaySec, 3, 60);
                            SchedulePowerLocked(action, delay);
                        }
                        break;

                    case "cancelpower":
                        CancelPendingPowerLocked();
                        break;

                    default:
                        error = "未知屏幕或电源指令";
                        break;
                }
            }
            catch (Exception ex)
            {
                error = $"操作失败：{ex.Message}";
            }

            var snap = BuildSnapshotLocked();
            if (!string.IsNullOrEmpty(error))
            {
                snap.Ok = false;
                snap.Error = error;
            }
            return snap;
        }
    }

    private void SetKeepAwakeLocked(bool enabled)
    {
        if (_keepAwake == enabled) return;
        _keepAwake = enabled;
        try
        {
            if (enabled)
            {
                // Process-scoped Win32 PowerRequest avoids per-thread affinity leaks across ThreadPool calls
                if (_powerRequestHandle == IntPtr.Zero)
                {
                    var ctx = new REASON_CONTEXT
                    {
                        Version = POWER_REQUEST_CONTEXT_VERSION,
                        Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING,
                        SimpleReasonString = "Sound Isle Keep Awake"
                    };
                    _powerRequestHandle = PowerCreateRequest(ref ctx);
                }
                if (_powerRequestHandle != IntPtr.Zero && _powerRequestHandle != new IntPtr(-1))
                {
                    PowerSetRequest(_powerRequestHandle, PowerRequestType.DisplayRequired);
                    PowerSetRequest(_powerRequestHandle, PowerRequestType.SystemRequired);
                }
            }
            else
            {
                ReleasePowerRequestLocked();
            }
        }
        catch { }
    }

    private void ReleasePowerRequestLocked()
    {
        if (_powerRequestHandle != IntPtr.Zero && _powerRequestHandle != new IntPtr(-1))
        {
            try
            {
                PowerClearRequest(_powerRequestHandle, PowerRequestType.DisplayRequired);
                PowerClearRequest(_powerRequestHandle, PowerRequestType.SystemRequired);
                CloseHandle(_powerRequestHandle);
            }
            catch { }
        }
        _powerRequestHandle = IntPtr.Zero;
    }

    private void SchedulePowerLocked(string action, int delaySec)
    {
        CancelPendingPowerLocked();
        _pendingPowerAction = action;
        _pendingPowerUntilMs = ProtocolJson.NowMillis() + delaySec * 1000L;
        _powerTimer = new System.Threading.Timer(_ => OnPowerTimerFired(action), null, delaySec * 1000, Timeout.Infinite);
    }

    private void CancelPendingPowerLocked()
    {
        _powerTimer?.Dispose();
        _powerTimer = null;
        _pendingPowerAction = "";
        _pendingPowerUntilMs = 0;
    }

    private void OnPowerTimerFired(string expectedAction)
    {
        string toRun = "";
        lock (_lock)
        {
            if (_disposed || !string.Equals(_pendingPowerAction, expectedAction, StringComparison.OrdinalIgnoreCase))
                return;
            toRun = _pendingPowerAction;
            CancelPendingPowerLocked();
        }
        if (!string.IsNullOrEmpty(toRun))
        {
            try { _powerExecutor(toRun); } catch { }
        }
    }

    private static void ExecuteSystemPowerCommand(string action)
    {
        var args = action == "restart" ? "/r /t 0" : "/s /t 0";
        Process.Start(new ProcessStartInfo("shutdown", args)
        {
            CreateNoWindow = true,
            UseShellExecute = false
        });
    }

    private DisplayPowerSnapshot BuildSnapshotLocked()
    {
        int remainingSec = 0;
        if (!string.IsNullOrEmpty(_pendingPowerAction))
        {
            var leftMs = _pendingPowerUntilMs - ProtocolJson.NowMillis();
            if (leftMs <= 0)
            {
                CancelPendingPowerLocked();
            }
            else
            {
                remainingSec = (int)Math.Ceiling(leftMs / 1000.0);
            }
        }

        var displays = EnumerateDisplays();
        bool hasAnyBrightness = displays.Any(d => d.SupportsBrightness);
        return new DisplayPowerSnapshot
        {
            Ok = true,
            Supported = true,
            AllowRemotePower = _allowRemotePower,
            KeepAwake = _keepAwake,
            PendingPowerAction = _pendingPowerAction,
            PendingPowerRemainingSec = remainingSec,
            Note = hasAnyBrightness
                ? "内置屏通过 WMI 调节，外接屏通过 DDC/CI 调节"
                : "当前显示器未暴露软件亮度接口（外接屏请在显示器 OSD 中开启 DDC/CI）",
            Displays = displays,
            UpdatedAt = ProtocolJson.NowMillis()
        };
    }

    private static List<DisplayInfo> EnumerateDisplays()
    {
        var list = new List<DisplayInfo>();
        double? wmiBrightness = TryReadWmiInternalBrightness();
        if (wmiBrightness.HasValue)
        {
            list.Add(new DisplayInfo
            {
                Id = "wmi-internal",
                Name = "内置显示器",
                Brightness = Math.Round(wmiBrightness.Value, 3),
                SupportsBrightness = true,
                IsPrimary = true
            });
        }

        int ddcIndex = 0;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, _, _, _) =>
            {
                var info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
                bool isPrimary = GetMonitorInfo(hMonitor, ref info) && (info.dwFlags & MonitorInfoPrimary) != 0;

                if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) && count > 0)
                {
                    var physicals = new PhysicalMonitor[count];
                    if (GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicals))
                    {
                        try
                        {
                            for (int i = 0; i < count; i++)
                            {
                                ddcIndex++;
                                bool supports = GetMonitorBrightness(physicals[i].hPhysicalMonitor, out uint minB, out uint curB, out uint maxB)
                                                && maxB > minB;
                                double norm = supports ? Math.Clamp((curB - minB) / (double)(maxB - minB), 0.0, 1.0) : 1.0;
                                string desc = (physicals[i].szPhysicalMonitorDescription ?? "").Trim();
                                if (string.IsNullOrWhiteSpace(desc))
                                    desc = isPrimary ? $"主显示器 {ddcIndex}" : $"外接显示器 {ddcIndex}";

                                // Skip duplicating the internal WMI laptop panel when it doesn't expose DDC/CI
                                if (!supports && wmiBrightness.HasValue && isPrimary)
                                    continue;

                                list.Add(new DisplayInfo
                                {
                                    Id = $"ddc-{ddcIndex}",
                                    Name = desc,
                                    Brightness = Math.Round(norm, 3),
                                    SupportsBrightness = supports,
                                    IsPrimary = isPrimary && !wmiBrightness.HasValue
                                });
                            }
                        }
                        finally
                        {
                            DestroyPhysicalMonitors(count, physicals);
                        }
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }

        if (list.Count == 0)
        {
            list.Add(new DisplayInfo
            {
                Id = "primary",
                Name = "主显示器",
                Brightness = 1.0,
                SupportsBrightness = false,
                IsPrimary = true
            });
        }

        return list;
    }

    private static bool TrySetBrightness(string displayId, double level)
    {
        if (string.IsNullOrWhiteSpace(displayId) || displayId == "wmi-internal")
        {
            if (TryWriteWmiInternalBrightness(level))
                return true;
            if (displayId == "wmi-internal")
                return false;
        }

        int targetIndex = 0;
        if (displayId.StartsWith("ddc-", StringComparison.OrdinalIgnoreCase))
            int.TryParse(displayId[4..], out targetIndex);

        int current = 0;
        bool updated = false;
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMonitor, _, _, _) =>
            {
                if (GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) && count > 0)
                {
                    var physicals = new PhysicalMonitor[count];
                    if (GetPhysicalMonitorsFromHMONITOR(hMonitor, count, physicals))
                    {
                        try
                        {
                            for (int i = 0; i < count; i++)
                            {
                                current++;
                                if (targetIndex > 0 && current != targetIndex) continue;
                                if (GetMonitorBrightness(physicals[i].hPhysicalMonitor, out uint minB, out _, out uint maxB) && maxB > minB)
                                {
                                    uint val = (uint)Math.Round(minB + level * (maxB - minB));
                                    if (SetMonitorBrightness(physicals[i].hPhysicalMonitor, val))
                                        updated = true;
                                }
                            }
                        }
                        finally
                        {
                            DestroyPhysicalMonitors(count, physicals);
                        }
                    }
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return updated;
    }

    private static double? TryReadWmiInternalBrightness()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    if (obj["CurrentBrightness"] != null)
                    {
                        double pct = Convert.ToDouble(obj["CurrentBrightness"]);
                        return Math.Clamp(pct / 100.0, 0.0, 1.0);
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private static bool TryWriteWmiInternalBrightness(double level)
    {
        try
        {
            byte target = (byte)Math.Clamp((int)Math.Round(level * 100.0), 0, 100);
            using var searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            using var results = searcher.Get();
            bool any = false;
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    obj.InvokeMethod("WmiSetBrightness", new object[] { 1u, target });
                    any = true;
                }
            }
            return any;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            CancelPendingPowerLocked();
            if (_keepAwake)
                SetKeepAwakeLocked(false);
            else
                ReleasePowerRequestLocked();
        }
    }

    private const uint POWER_REQUEST_CONTEXT_VERSION = 0;
    private const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x1;

    private enum PowerRequestType
    {
        DisplayRequired = 0,
        SystemRequired = 1,
        AwayModeRequired = 2,
        ExecutionRequired = 3
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct REASON_CONTEXT
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string SimpleReasonString;
        private IntPtr _unionPad1;
        private IntPtr _unionPad2;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT context);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PowerSetRequest(IntPtr powerRequest, PowerRequestType requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PowerClearRequest(IntPtr powerRequest, PowerRequestType requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PhysicalMonitor[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetMonitorBrightness(IntPtr hMonitor, uint dwNewBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PhysicalMonitor[] pPhysicalMonitorArray);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
}
