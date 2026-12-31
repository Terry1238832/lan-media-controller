using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Interop;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// Phase 3 Windows Productivity Hub service:
/// - Event-driven clipboard sync (AddClipboardFormatListener, zero polling when off) with SHA-256 anti-loop guard
/// - 64 KB chunked streaming file receiver direct-to-disk (Downloads/SoundIsle) with SHA-256 verification
/// - Strict http/https-only remote URL opener
/// - Host-whitelisted Quick Actions (no arbitrary shell execution)
/// </summary>
public sealed class WindowsToolsService : IDisposable
{
    public const long MaxReceiveFileBytes = 4L * 1024 * 1024 * 1024; // 4 GiB safety cap
    public const int MaxClipboardChars = 256_000;

    private readonly object _lock = new();
    private readonly Func<string>? _clipboardReaderOverride;
    private readonly Action<string>? _clipboardWriterOverride;
    private readonly Action<string>? _urlOpenerOverride;
    private readonly Func<string, (bool ok, string msg)>? _actionRunnerOverride;
    private readonly string _receiveDir;

    private bool _autoClipboardSync;
    private string _lastAppliedRemoteHash = "";
    private string _lastBroadcastHash = "";
    private string _lastSourceAlias = "";
    private long _lastClipboardUpdatedAt;
    private readonly List<ReceivedFileRecord> _recentFiles = new();

    private HwndSource? _clipboardHwnd;
    private bool _disposed;

    public event Action<string, string>? LocalClipboardChanged;

    public string ReceiveDirectory => _receiveDir;
    public bool AutoClipboardSync
    {
        get { lock (_lock) return _autoClipboardSync; }
    }

    private static readonly List<QuickActionItem> BuiltInActions = new()
    {
        new() { Id = "open_downloads", Name = "打开接收文件夹", Subtitle = "在资源管理器中打开 Downloads\\SoundIsle 查看收到的文件", Category = "文件" },
        new() { Id = "show_desktop", Name = "显示桌面", Subtitle = "一键最小化或恢复所有桌面窗口（等同 Win + D）", Category = "窗口" },
        new() { Id = "empty_clipboard", Name = "清空目标剪贴板", Subtitle = "立即清除目标电脑剪贴板中的文本或敏感内容", Category = "隐私" },
        new() { Id = "open_sound_settings", Name = "打开系统声音设置", Subtitle = "在目标电脑直接跳转 Windows 声音输出与输入设置", Category = "系统" },
        new() { Id = "open_display_settings", Name = "打开系统显示设置", Subtitle = "在目标电脑直接跳转缩放比例、多屏排列与 HDR 设置", Category = "系统" },
        new() { Id = "open_network_settings", Name = "打开网络与 Wi-Fi 设置", Subtitle = "在目标电脑查看局域网连接与 IP 状态", Category = "系统" }
    };

    public WindowsToolsService(
        string? receiveDirOverride = null,
        Func<string>? clipboardReaderOverride = null,
        Action<string>? clipboardWriterOverride = null,
        Action<string>? urlOpenerOverride = null,
        Func<string, (bool ok, string msg)>? actionRunnerOverride = null)
    {
        _receiveDir = string.IsNullOrWhiteSpace(receiveDirOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "SoundIsle")
            : receiveDirOverride;
        _clipboardReaderOverride = clipboardReaderOverride;
        _clipboardWriterOverride = clipboardWriterOverride;
        _urlOpenerOverride = urlOpenerOverride;
        _actionRunnerOverride = actionRunnerOverride;
    }

    public static string ComputeSha256(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string SanitizeFileName(string rawName)
    {
        var candidate = (rawName ?? "").Replace('\\', '/');
        var leaf = Path.GetFileName(candidate).Trim();
        if (string.IsNullOrWhiteSpace(leaf) || leaf == "." || leaf == "..")
            return "received-file.bin";

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(leaf.Length);
        foreach (char c in leaf)
        {
            if (c < 32 || Array.IndexOf(invalid, c) >= 0) sb.Append('_');
            else sb.Append(c);
        }
        var cleaned = sb.ToString().Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(cleaned)) return "received-file.bin";
        if (cleaned.Length > 150)
        {
            var ext = Path.GetExtension(cleaned);
            var stem = Path.GetFileNameWithoutExtension(cleaned);
            int maxStem = Math.Max(16, 150 - ext.Length);
            cleaned = stem[..Math.Min(stem.Length, maxStem)] + ext;
        }
        return cleaned;
    }

    public void SetAutoClipboardSync(bool enabled)
    {
        lock (_lock)
        {
            if (_disposed || _autoClipboardSync == enabled) return;
            _autoClipboardSync = enabled;
        }

        if (enabled)
        {
            // Seed current clipboard hash so enabling sync does not immediately echo stale content
            var cur = ReadClipboardText();
            var h = ComputeSha256(cur);
            lock (_lock) { _lastBroadcastHash = h; }
            AttachClipboardListener();
        }
        else
        {
            DetachClipboardListener();
        }
    }

    private void AttachClipboardListener()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            if (_disposed || !AutoClipboardSync || _clipboardHwnd != null) return;
            try
            {
                var p = new HwndSourceParameters("SoundIsleClipboardSink")
                {
                    Width = 0,
                    Height = 0,
                    WindowStyle = 0,
                    ParentWindow = new IntPtr(-3) // HWND_MESSAGE
                };
                var src = new HwndSource(p);
                src.AddHook(ClipboardWndProc);
                if (AddClipboardFormatListener(src.Handle))
                {
                    _clipboardHwnd = src;
                }
                else
                {
                    src.RemoveHook(ClipboardWndProc);
                    src.Dispose();
                }
            }
            catch { }
        });
    }

    private void DetachClipboardListener()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            if (_clipboardHwnd == null) return;
            try
            {
                RemoveClipboardFormatListener(_clipboardHwnd.Handle);
                _clipboardHwnd.RemoveHook(ClipboardWndProc);
                _clipboardHwnd.Dispose();
            }
            catch { }
            _clipboardHwnd = null;
        });
    }

    private IntPtr ClipboardWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && AutoClipboardSync)
        {
            // Defer slightly off the WndProc so the source app finishes releasing the clipboard
            _ = Task.Run(async () =>
            {
                await Task.Delay(60);
                NotifyIfLocalClipboardChanged();
            });
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Checks local clipboard text against anti-loop hashes and emits LocalClipboardChanged only on genuinely new local copies.
    /// </summary>
    internal bool NotifyIfLocalClipboardChanged()
    {
        if (!AutoClipboardSync) return false;
        var text = ReadClipboardText();
        if (string.IsNullOrEmpty(text)) return false;
        if (text.Length > MaxClipboardChars) text = text[..MaxClipboardChars];
        var hash = ComputeSha256(text);

        lock (_lock)
        {
            if (hash == _lastAppliedRemoteHash || hash == _lastBroadcastHash)
                return false;
            _lastBroadcastHash = hash;
            _lastClipboardUpdatedAt = ProtocolJson.NowMillis();
        }
        LocalClipboardChanged?.Invoke(text, hash);
        return true;
    }

    public ClipboardSnapshot GetClipboardSnapshot()
    {
        var text = ReadClipboardText();
        if (text.Length > MaxClipboardChars) text = text[..MaxClipboardChars];
        var hash = ComputeSha256(text);
        lock (_lock)
        {
            return new ClipboardSnapshot
            {
                Ok = true,
                Supported = true,
                Text = text,
                Hash = hash,
                AutoSyncEnabled = _autoClipboardSync,
                SourceAlias = _lastSourceAlias,
                UpdatedAt = _lastClipboardUpdatedAt > 0 ? _lastClipboardUpdatedAt : ProtocolJson.NowMillis()
            };
        }
    }

    public ClipboardSnapshot ApplyRemoteClipboard(ClipboardPushRequest req)
    {
        if (req.Auto && !AutoClipboardSync)
        {
            var cur = GetClipboardSnapshot();
            cur.Ok = true;
            return cur;
        }

        var text = req.Text ?? "";
        if (text.Length > MaxClipboardChars) text = text[..MaxClipboardChars];
        var hash = string.IsNullOrWhiteSpace(req.Hash) ? ComputeSha256(text) : req.Hash.Trim().ToLowerInvariant();

        bool skipWrite = false;
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(hash) && hash == _lastAppliedRemoteHash)
            {
                skipWrite = true;
            }
            else
            {
                // Record remote hash BEFORE writing to OS clipboard so WM_CLIPBOARDUPDATE never loops back!
                _lastAppliedRemoteHash = hash;
                _lastBroadcastHash = hash;
                _lastSourceAlias = req.SourceAlias ?? "";
                _lastClipboardUpdatedAt = ProtocolJson.NowMillis();
            }
        }

        if (!skipWrite)
        {
            if (!WriteClipboardText(text))
            {
                return new ClipboardSnapshot
                {
                    Ok = false,
                    Supported = true,
                    Error = "写入目标电脑剪贴板失败（剪贴板正被其他程序占用）",
                    AutoSyncEnabled = AutoClipboardSync
                };
            }
        }

        return new ClipboardSnapshot
        {
            Ok = true,
            Supported = true,
            Text = text,
            Hash = hash,
            AutoSyncEnabled = AutoClipboardSync,
            SourceAlias = req.SourceAlias ?? "",
            UpdatedAt = ProtocolJson.NowMillis()
        };
    }

    public ToolsSnapshot GetToolsSnapshot()
    {
        var clip = ReadClipboardText();
        var hash = ComputeSha256(clip);
        var preview = clip.Length > 240 ? clip[..240] + "…" : clip;
        lock (_lock)
        {
            return new ToolsSnapshot
            {
                Ok = true,
                Supported = true,
                AutoClipboardSync = _autoClipboardSync,
                ClipboardPreview = preview,
                ClipboardHash = hash,
                ReceiveDir = _receiveDir,
                Actions = BuiltInActions.Select(a => new QuickActionItem
                {
                    Id = a.Id,
                    Name = a.Name,
                    Subtitle = a.Subtitle,
                    Category = a.Category
                }).ToList(),
                RecentFiles = _recentFiles.ToList(),
                Note = "剪贴板采用事件监听与 SHA-256 防回环；文件采用 64KB 流式直写磁盘",
                UpdatedAt = ProtocolJson.NowMillis()
            };
        }
    }

    public ToolActionResult OpenUrl(string rawUrl)
    {
        var trimmed = (rawUrl ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed))
            return new ToolActionResult { Ok = false, Error = "请输入要打开的网址" };
        if (!trimmed.Contains("://", StringComparison.Ordinal) && !trimmed.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            trimmed = "https://" + trimmed;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new ToolActionResult { Ok = false, Error = "安全限制：仅允许打开 http:// 或 https:// 网页链接" };
        }

        if (_urlOpenerOverride != null)
        {
            _urlOpenerOverride(uri.AbsoluteUri);
            return new ToolActionResult { Ok = true, Message = $"已在浏览器打开：{uri.Host}" };
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
            return new ToolActionResult { Ok = true, Message = $"已在目标电脑浏览器打开：{uri.Host}" };
        }
        catch (Exception ex)
        {
            return new ToolActionResult { Ok = false, Error = $"打开链接失败：{ex.Message}" };
        }
    }

    public ToolActionResult RunQuickAction(string actionId)
    {
        var id = (actionId ?? "").Trim().ToLowerInvariant();
        var def = BuiltInActions.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (def == null)
            return new ToolActionResult { Ok = false, Error = "未登记的快捷指令：仅允许执行目标电脑本机白名单预设项" };

        if (_actionRunnerOverride != null)
        {
            var (ok, msg) = _actionRunnerOverride(def.Id);
            return new ToolActionResult { Ok = ok, Message = ok ? msg : "", Error = ok ? "" : msg };
        }

        try
        {
            switch (def.Id)
            {
                case "open_downloads":
                    Directory.CreateDirectory(_receiveDir);
                    Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{_receiveDir}\"", UseShellExecute = true });
                    return new ToolActionResult { Ok = true, Message = "已打开接收文件夹 Downloads\\SoundIsle" };

                case "show_desktop":
                    SendWinD();
                    return new ToolActionResult { Ok = true, Message = "已切换显示桌面" };

                case "empty_clipboard":
                    ClearClipboard();
                    lock (_lock) { _lastAppliedRemoteHash = ""; _lastBroadcastHash = ""; }
                    return new ToolActionResult { Ok = true, Message = "已清空目标电脑剪贴板" };

                case "open_sound_settings":
                    Process.Start(new ProcessStartInfo { FileName = "ms-settings:sound", UseShellExecute = true });
                    return new ToolActionResult { Ok = true, Message = "已打开系统声音设置" };

                case "open_display_settings":
                    Process.Start(new ProcessStartInfo { FileName = "ms-settings:display", UseShellExecute = true });
                    return new ToolActionResult { Ok = true, Message = "已打开系统显示设置" };

                case "open_network_settings":
                    Process.Start(new ProcessStartInfo { FileName = "ms-settings:network", UseShellExecute = true });
                    return new ToolActionResult { Ok = true, Message = "已打开网络与 Wi-Fi 设置" };

                default:
                    return new ToolActionResult { Ok = false, Error = "未登记的快捷指令" };
            }
        }
        catch (Exception ex)
        {
            return new ToolActionResult { Ok = false, Error = $"执行快捷指令失败：{ex.Message}" };
        }
    }

    /// <summary>
    /// Streams an uploaded file directly into Downloads/SoundIsle using a fixed 64 KB buffer and incremental SHA-256 verification.
    /// Peak memory footprint stays constant regardless of file size.
    /// </summary>
    public async Task<ToolActionResult> ReceiveFileStreamAsync(
        Stream source,
        byte[] initialPrefix,
        int prefixOffset,
        int prefixCount,
        string rawFileName,
        long contentLength,
        string expectedSha256,
        string senderAlias,
        CancellationToken ct)
    {
        if (contentLength < 0 || contentLength > MaxReceiveFileBytes)
            return new ToolActionResult { Ok = false, Error = "文件大小非法或超过单文件 4GB 上限" };

        var safeName = SanitizeFileName(rawFileName);
        Directory.CreateDirectory(_receiveDir);
        var partPath = Path.Combine(_receiveDir, $".soundisle-{Guid.NewGuid():N}.part");

        long written = 0;
        string actualSha = "";

        try
        {
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (var fs = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                if (prefixCount > 0)
                {
                    int toWrite = (int)Math.Min(prefixCount, contentLength - written);
                    if (toWrite > 0)
                    {
                        await fs.WriteAsync(initialPrefix.AsMemory(prefixOffset, toWrite), ct);
                        hasher.AppendData(initialPrefix, prefixOffset, toWrite);
                        written += toWrite;
                    }
                }

                var chunk = new byte[65536];
                while (written < contentLength)
                {
                    int want = (int)Math.Min(chunk.Length, contentLength - written);
                    int n = await source.ReadAsync(chunk.AsMemory(0, want), ct);
                    if (n <= 0) break;
                    await fs.WriteAsync(chunk.AsMemory(0, n), ct);
                    hasher.AppendData(chunk, 0, n);
                    written += n;
                }

                await fs.FlushAsync(ct);
                actualSha = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            }

            if (written != contentLength)
            {
                TryDelete(partPath);
                return new ToolActionResult { Ok = false, Error = $"文件传输中断（已收 {written}/{contentLength} 字节）" };
            }

            var expected = (expectedSha256 ?? "").Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(expected) && expected != actualSha)
            {
                TryDelete(partPath);
                return new ToolActionResult { Ok = false, Error = "文件 SHA-256 完整性校验失败，已自动清理损坏临时文件" };
            }

            var finalPath = PickUniqueDestinationPath(_receiveDir, safeName);
            File.Move(partPath, finalPath);
            var finalName = Path.GetFileName(finalPath);

            lock (_lock)
            {
                _recentFiles.Insert(0, new ReceivedFileRecord
                {
                    FileName = finalName,
                    SizeBytes = written,
                    SavedPath = finalPath,
                    SenderAlias = senderAlias ?? "",
                    ReceivedAt = ProtocolJson.NowMillis()
                });
                if (_recentFiles.Count > 10) _recentFiles.RemoveRange(10, _recentFiles.Count - 10);
            }

            return new ToolActionResult
            {
                Ok = true,
                Message = $"已接收文件：{finalName}",
                SavedPath = finalPath,
                SizeBytes = written
            };
        }
        catch (Exception ex)
        {
            TryDelete(partPath);
            return new ToolActionResult { Ok = false, Error = $"接收文件失败：{ex.Message}" };
        }
    }

    private static string PickUniqueDestinationPath(string dir, string fileName)
    {
        var candidate = Path.Combine(dir, fileName);
        if (!File.Exists(candidate)) return candidate;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 1; i < 1000; i++)
        {
            var next = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(next)) return next;
        }
        return Path.Combine(dir, $"{stem}-{Guid.NewGuid().ToString("N")[..6]}{ext}");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    // ==================== Thread-Safe Native Win32 Clipboard & Input ====================

    public string ReadClipboardText()
    {
        if (_clipboardReaderOverride != null) return _clipboardReaderOverride() ?? "";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return "";
                    IntPtr hData = GetClipboardData(CF_UNICODETEXT);
                    if (hData == IntPtr.Zero) return "";
                    IntPtr ptr = GlobalLock(hData);
                    if (ptr == IntPtr.Zero) return "";
                    try { return Marshal.PtrToStringUni(ptr) ?? ""; }
                    finally { GlobalUnlock(hData); }
                }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(15);
        }
        return "";
    }

    private bool WriteClipboardWithOwnerHwnd(Func<bool> applyUnderLock)
    {
        // Win32 contract: EmptyClipboard() requires a non-NULL owner HWND on OpenClipboard(),
        // otherwise SetClipboardData() can fail or break clipboard listeners.
        IntPtr ownerHwnd = _clipboardHwnd?.Handle ?? IntPtr.Zero;
        IntPtr tempHwnd = IntPtr.Zero;
        if (ownerHwnd == IntPtr.Zero)
        {
            tempHwnd = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            ownerHwnd = tempHwnd;
        }
        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (OpenClipboard(ownerHwnd))
                {
                    try { return applyUnderLock(); }
                    finally { CloseClipboard(); }
                }
                Thread.Sleep(20);
            }
            return false;
        }
        finally
        {
            if (tempHwnd != IntPtr.Zero) DestroyWindow(tempHwnd);
        }
    }

    public bool WriteClipboardText(string text)
    {
        if (_clipboardWriterOverride != null)
        {
            _clipboardWriterOverride(text ?? "");
            return true;
        }
        var payload = text ?? "";

        // Prefer WPF STA Dispatcher when UI app is running for 100% reliable clipboard ownership & history integration.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted)
        {
            try
            {
                bool staOk = false;
                dispatcher.Invoke(() =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        try { System.Windows.Clipboard.SetText(payload); staOk = true; break; }
                        catch { Thread.Sleep(20); }
                    }
                });
                if (staOk) return true;
            }
            catch { }
        }

        return WriteClipboardWithOwnerHwnd(() =>
        {
            EmptyClipboard();
            var bytes = Encoding.Unicode.GetBytes(payload + "\0");
            IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
            if (hGlobal == IntPtr.Zero) return false;
            IntPtr dst = GlobalLock(hGlobal);
            if (dst == IntPtr.Zero)
            {
                GlobalFree(hGlobal);
                return false;
            }
            try { Marshal.Copy(bytes, 0, dst, bytes.Length); }
            finally { GlobalUnlock(hGlobal); }

            if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
            {
                GlobalFree(hGlobal);
                return false;
            }
            return true;
        });
    }

    private void ClearClipboard()
    {
        if (_clipboardWriterOverride != null)
        {
            _clipboardWriterOverride("");
            return;
        }
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted)
        {
            try { dispatcher.Invoke(() => System.Windows.Clipboard.Clear()); return; }
            catch { }
        }
        WriteClipboardWithOwnerHwnd(() =>
        {
            EmptyClipboard();
            return true;
        });
    }

    private static void SendWinD()
    {
        var inputs = new INPUT[4];
        inputs[0] = MakeKeyInput(VK_LWIN, 0);
        inputs[1] = MakeKeyInput(VK_D, 0);
        inputs[2] = MakeKeyInput(VK_D, KEYEVENTF_KEYUP);
        inputs[3] = MakeKeyInput(VK_LWIN, KEYEVENTF_KEYUP);
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT MakeKeyInput(ushort vk, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } }
    };

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _autoClipboardSync = false;
        }
        DetachClipboardListener();
    }

    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_D = 0x44;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);
}
