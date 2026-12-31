using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// On-demand TCP 53319 Windows Remote Desktop host:
/// - Zero capture buffers or worker threads when idle (IsStreaming == false)
/// - Damage-driven adaptive frame rate: drops to ~1 Hz check (0 fps sent, 0 KB/s) on static desktop,
///   instantly wakes to 15-30 fps on pixel changes or incoming input
/// - 3.5-second KeepAlive ACK circuit breaker tears down capture immediately on disconnect/stall
/// - Multi-monitor & HiDPI-accurate SendInput mouse, keyboard, semantic shortcuts, and Unicode text
/// </summary>
public sealed class WindowsScreenStreamHost : IDisposable
{
    private readonly object _lock = new();
    private readonly Func<int, int, int, (int width, int height, byte[] jpegBytes, ulong hash)>? _captureOverride;
    private readonly Action<byte, double, double, short>? _mouseOverride;
    private readonly Action<byte, byte, ushort>? _keyOverride;
    private readonly Action<string>? _textOverride;
    private readonly int _ackTimeoutMs;
    private readonly int _hostKeepAliveMs;

    private TcpListener? _listener;
    private CancellationTokenSource? _hostCts;
    private CancellationTokenSource? _activeSessionCts;
    private TcpClient? _activeClient;
    private volatile bool _allowRemoteScreen = true;
    private volatile bool _isStreaming;
    private long _framesSentTotal;
    private long _framesSkippedStatic;
    private long _keepAlivesSentTotal;
    private bool _disposed;

    public int ActualPort { get; private set; } = ScreenStreamProtocol.DefaultStreamPort;
    public bool AllowRemoteScreen
    {
        get => _allowRemoteScreen;
        set
        {
            _allowRemoteScreen = value;
            if (!value) DisconnectActiveSession();
        }
    }

    public bool IsStreaming => _isStreaming;
    internal long FramesSentTotal => Interlocked.Read(ref _framesSentTotal);
    internal long FramesSkippedStatic => Interlocked.Read(ref _framesSkippedStatic);
    internal long KeepAlivesSentTotal => Interlocked.Read(ref _keepAlivesSentTotal);

    public WindowsScreenStreamHost(
        Func<int, int, int, (int width, int height, byte[] jpegBytes, ulong hash)>? captureOverride = null,
        Action<byte, double, double, short>? mouseOverride = null,
        Action<byte, byte, ushort>? keyOverride = null,
        Action<string>? textOverride = null,
        int ackTimeoutMs = ScreenStreamProtocol.AckTimeoutMs,
        int hostKeepAliveMs = 2000)
    {
        _captureOverride = captureOverride;
        _mouseOverride = mouseOverride;
        _keyOverride = keyOverride;
        _textOverride = textOverride;
        _ackTimeoutMs = Math.Clamp(ackTimeoutMs, 300, 15000);
        _hostKeepAliveMs = Math.Clamp(hostKeepAliveMs, 250, 8000);
    }

    public void Start(int preferredPort = ScreenStreamProtocol.DefaultStreamPort)
    {
        lock (_lock)
        {
            if (_disposed || _listener != null) return;
            _hostCts = new CancellationTokenSource();
            for (int port = preferredPort; port < preferredPort + 6; port++)
            {
                try
                {
                    var listener = new TcpListener(IPAddress.Any, port);
                    // On Windows, SO_REUSEADDR allows silent port hijacking; require exclusive bind instead.
                    listener.ExclusiveAddressUse = true;
                    listener.Start();
                    _listener = listener;
                    ActualPort = port;
                    _ = Task.Run(() => AcceptLoopAsync(listener, _hostCts.Token));
                    return;
                }
                catch { }
            }
        }
    }

    public void DisconnectActiveSession()
    {
        CancellationTokenSource? oldCts;
        TcpClient? oldClient;
        lock (_lock)
        {
            oldCts = _activeSessionCts;
            oldClient = _activeClient;
            _activeSessionCts = null;
            _activeClient = null;
        }
        try { oldCts?.Cancel(); } catch { }
        try { oldClient?.Close(); } catch { }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(120, ct); }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken hostCt)
    {
        using (client)
        {
            client.NoDelay = true;
            client.SendTimeout = 2500;
            client.ReceiveTimeout = _ackTimeoutMs + 1000;

            var remoteIp = ((IPEndPoint?)client.Client.RemoteEndPoint)?.Address.ToString() ?? "";
            using var stream = client.GetStream();

            // 1. Private LAN guardrail
            if (!LeaseManager.IsPrivateLanAddress(remoteIp))
            {
                await SendStatusSafeAsync(stream, new ScreenHostStatus { Ok = false, Error = "仅允许局域网私网连接远程桌面" }, hostCt);
                return;
            }

            // 2. Read HELLO_CONFIG handshake frame within 3 seconds
            ScreenFrame? helloFrame;
            using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(hostCt))
            {
                handshakeCts.CancelAfter(3000);
                try { helloFrame = await ScreenStreamProtocol.ReadFrameAsync(stream, handshakeCts.Token); }
                catch { return; }
            }

            if (helloFrame == null || helloFrame.Value.Type != ScreenStreamProtocol.TypeHelloConfig)
            {
                await SendStatusSafeAsync(stream, new ScreenHostStatus { Ok = false, Error = "无效的远程桌面握手帧" }, hostCt);
                return;
            }

            var cfg = ScreenStreamProtocol.DecodeJson<ScreenHelloConfig>(helloFrame.Value.Payload) ?? new ScreenHelloConfig();
            if (!string.Equals(cfg.Client?.Trim(), LeaseManager.ClientHeaderValue, StringComparison.OrdinalIgnoreCase))
            {
                await SendStatusSafeAsync(stream, new ScreenHostStatus { Ok = false, Error = "客户端校验头不匹配，拒绝连接" }, hostCt);
                return;
            }

            if (!_allowRemoteScreen)
            {
                await SendStatusSafeAsync(stream, new ScreenHostStatus
                {
                    Ok = false,
                    Error = "目标电脑已在设置中关闭「远程桌面控屏」权限，请在目标电脑声屿设置中开启。"
                }, hostCt);
                return;
            }

            // Replace any previous viewer so only 1 capture loop ever exists
            DisconnectActiveSession();
            var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(hostCt);
            lock (_lock)
            {
                _activeSessionCts = sessionCts;
                _activeClient = client;
            }

            _isStreaming = true;
            var writeLock = new SemaphoreSlim(1, 1);
            var wakeSignal = new SemaphoreSlim(0, 1);
            void SignalWake()
            {
                Interlocked.Exchange(ref wakeFlag, 1);
                try { if (wakeSignal.CurrentCount == 0) wakeSignal.Release(); } catch { }
            }
            int displayIndex = Math.Max(0, cfg.DisplayIndex);
            int maxWidth = Math.Clamp(cfg.MaxWidth <= 0 ? 1280 : cfg.MaxWidth, 480, 2560);
            int maxFps = Math.Clamp(cfg.MaxFps <= 0 ? 24 : cfg.MaxFps, 5, 60);
            int quality = Math.Clamp(cfg.Quality <= 0 ? 72 : cfg.Quality, 40, 92);
            int forceKeyframe = 1;
            int wakeFlag = 1;
            long lastAckMs = ProtocolJson.NowMillis();
            long lastOutboundMs = ProtocolJson.NowMillis();

            try
            {
                var monitors = EnumerateMonitors();
                if (displayIndex >= monitors.Count) displayIndex = 0;

                await SendFrameLockedAsync(stream, writeLock, ScreenStreamProtocol.TypeHostStatus, 0, 0,
                    ScreenStreamProtocol.EncodeJson(BuildHostStatus(monitors, displayIndex)), sessionCts.Token);

                // Reader loop: handles input frames, reconfig, and 1s KeepAlive ACKs
                var readTask = Task.Run(async () =>
                {
                    while (!sessionCts.IsCancellationRequested)
                    {
                        var frame = await ScreenStreamProtocol.ReadFrameAsync(stream, sessionCts.Token);
                        if (frame == null) break;

                        Interlocked.Exchange(ref lastAckMs, ProtocolJson.NowMillis());
                        var f = frame.Value;

                        switch (f.Type)
                        {
                            case ScreenStreamProtocol.TypeKeepAliveAck:
                                break;

                            case ScreenStreamProtocol.TypeReconfig:
                                var re = ScreenStreamProtocol.DecodeJson<ScreenHelloConfig>(f.Payload);
                                if (re != null)
                                {
                                    monitors = EnumerateMonitors();
                                    displayIndex = Math.Clamp(re.DisplayIndex, 0, Math.Max(0, monitors.Count - 1));
                                    maxWidth = Math.Clamp(re.MaxWidth <= 0 ? maxWidth : re.MaxWidth, 480, 2560);
                                    maxFps = Math.Clamp(re.MaxFps <= 0 ? maxFps : re.MaxFps, 5, 60);
                                    quality = Math.Clamp(re.Quality <= 0 ? quality : re.Quality, 40, 92);
                                    Interlocked.Exchange(ref forceKeyframe, 1);
                                    SignalWake();
                                    await SendFrameLockedAsync(stream, writeLock, ScreenStreamProtocol.TypeHostStatus, 0, 0,
                                        ScreenStreamProtocol.EncodeJson(BuildHostStatus(monitors, displayIndex)), sessionCts.Token);
                                }
                                break;

                            case ScreenStreamProtocol.TypeInputMouse:
                                if (ScreenStreamProtocol.TryDecodeMousePayload(f.Payload, out var mType, out var nx, out var ny, out var wd, out var whd, out var dIdx))
                                {
                                    var monList = monitors;
                                    int useIdx = dIdx < monList.Count ? dIdx : displayIndex;
                                    InjectMouse(mType, nx, ny, wd, whd, monList.Count > 0 ? monList[useIdx] : PrimaryFallbackBounds());
                                    SignalWake();
                                }
                                break;

                            case ScreenStreamProtocol.TypeInputKey:
                                if (ScreenStreamProtocol.TryDecodeKeyPayload(f.Payload, out var kType, out var mods, out var key))
                                {
                                    InjectKey(kType, mods, key);
                                    SignalWake();
                                }
                                break;

                            case ScreenStreamProtocol.TypeInputText:
                                if (f.Payload.Length > 0)
                                {
                                    var txt = Encoding.UTF8.GetString(f.Payload);
                                    InjectUnicodeText(txt);
                                    SignalWake();
                                }
                                break;
                        }
                    }
                    sessionCts.Cancel();
                }, sessionCts.Token);

                // Capture & adaptive damage-driven send loop
                uint seq = 1;
                ulong prevHash = 0;
                int staticStreak = 0;
                var jpegCodec = GetJpegCodec();
                using var reusableMem = new MemoryStream(128 * 1024);
                Bitmap? scaledBmp = null;
                byte[]? reusableRowBuf = null;
                int lastScaledW = 0, lastScaledH = 0;

                try
                {
                    while (!sessionCts.IsCancellationRequested && _allowRemoteScreen)
                    {
                        // 3.5-second ACK circuit breaker: tear down immediately if client vanished or stalled
                        if (ProtocolJson.NowMillis() - Interlocked.Read(ref lastAckMs) > _ackTimeoutMs)
                            break;

                        long frameStart = ProtocolJson.NowMillis();
                        bool wantKey = Interlocked.Exchange(ref forceKeyframe, 0) == 1;
                        if (Interlocked.Exchange(ref wakeFlag, 0) == 1) staticStreak = 0;

                        int capW, capH;
                        byte[] encoded;
                        ulong hash;

                        if (_captureOverride != null)
                        {
                            (capW, capH, encoded, hash) = _captureOverride(displayIndex, maxWidth, quality);
                        }
                        else
                        {
                            var monList = EnumerateMonitors();
                            if (monList.Count == 0) monList.Add(PrimaryFallbackBounds());
                            int idx = Math.Clamp(displayIndex, 0, monList.Count - 1);
                            var mon = monList[idx];
                            (capW, capH, hash, encoded) = CaptureAndEncodeMonitor(
                                mon, maxWidth, quality, jpegCodec, reusableMem, ref scaledBmp, ref reusableRowBuf, ref lastScaledW, ref lastScaledH, prevHash, wantKey);
                        }

                        bool changed = wantKey || hash != prevHash || seq == 1;
                        if (changed && encoded.Length > 0)
                        {
                            prevHash = hash;
                            staticStreak = 0;
                            byte flags = (byte)(ScreenStreamProtocol.FlagCodecJpeg | (wantKey ? ScreenStreamProtocol.FlagKeyframe : 0));
                            int monCount = Math.Max(1, monitors.Count);
                            byte effectiveFps = (byte)Math.Clamp(maxFps, 1, 60);
                            var payload = ScreenStreamProtocol.EncodeVideoPayload(
                                (ushort)capW, (ushort)capH, (byte)displayIndex, (byte)monCount, effectiveFps, encoded);
                            await SendFrameLockedAsync(stream, writeLock, ScreenStreamProtocol.TypeVideoFrame, flags, seq++, payload, sessionCts.Token);
                            Interlocked.Increment(ref _framesSentTotal);
                            lastOutboundMs = ProtocolJson.NowMillis();
                        }
                        else
                        {
                            staticStreak++;
                            Interlocked.Increment(ref _framesSkippedStatic);
                            // Send a tiny 12-byte zero-payload liveness heartbeat during static screens
                            // so mobile/desktop clients never hit read timeouts while still keeping 0 fps video traffic.
                            long nowMs = ProtocolJson.NowMillis();
                            if (nowMs - lastOutboundMs >= _hostKeepAliveMs)
                            {
                                await SendFrameLockedAsync(stream, writeLock, ScreenStreamProtocol.TypeKeepAliveAck, 0, 0, Array.Empty<byte>(), sessionCts.Token);
                                Interlocked.Increment(ref _keepAlivesSentTotal);
                                lastOutboundMs = nowMs;
                            }
                        }

                        // Adaptive damage-driven sleep: immediately interruptible by wakeSignal (< 1ms wake on input!)
                        int targetMs = staticStreak switch
                        {
                            0 => Math.Max(16, 1000 / maxFps),
                            <= 3 => 100,
                            <= 8 => 260,
                            <= 16 => 520,
                            _ => 800
                        };
                        int elapsed = (int)(ProtocolJson.NowMillis() - frameStart);
                        int waitMs = Math.Max(10, targetMs - elapsed);
                        await wakeSignal.WaitAsync(waitMs, sessionCts.Token);
                    }
                }
                finally
                {
                    scaledBmp?.Dispose();
                }

                sessionCts.Cancel();
                try { await readTask; } catch { }
            }
            catch { }
            finally
            {
                wakeSignal.Dispose();
                writeLock.Dispose();
                sessionCts.Dispose();
                lock (_lock)
                {
                    if (_activeClient == client)
                    {
                        _activeClient = null;
                        _activeSessionCts = null;
                        _isStreaming = false;
                    }
                }
            }
        }
    }

    private static (int w, int h, ulong hash, byte[] jpeg) CaptureAndEncodeMonitor(
        MonitorBounds mon,
        int maxWidth,
        int quality,
        ImageCodecInfo? jpegCodec,
        MemoryStream reusableMem,
        ref Bitmap? scaledBmp,
        ref byte[]? reusableRowBuf,
        ref int lastScaledW,
        ref int lastScaledH,
        ulong prevHash,
        bool forceEncode)
    {
        int srcW = Math.Max(1, mon.Width);
        int srcH = Math.Max(1, mon.Height);
        double scale = srcW > maxWidth ? (double)maxWidth / srcW : 1.0;
        int dstW = Math.Max(64, ((int)Math.Round(srcW * scale)) & ~1);
        int dstH = Math.Max(64, ((int)Math.Round(srcH * scale)) & ~1);

        if (scaledBmp == null || lastScaledW != dstW || lastScaledH != dstH)
        {
            scaledBmp?.Dispose();
            scaledBmp = new Bitmap(dstW, dstH, PixelFormat.Format32bppRgb);
            lastScaledW = dstW;
            lastScaledH = dstH;
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return (dstW, dstH, prevHash, Array.Empty<byte>());
        try
        {
            using var g = Graphics.FromImage(scaledBmp);
            IntPtr dstDc = g.GetHdc();
            try
            {
                SetStretchBltMode(dstDc, HALFTONE);
                StretchBlt(dstDc, 0, 0, dstW, dstH, screenDc, mon.Left, mon.Top, srcW, srcH, SRCCOPY | CAPTUREBLT);
                DrawCursorOverlay(dstDc, mon, dstW, dstH);
            }
            finally
            {
                g.ReleaseHdc(dstDc);
            }
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
        }

        ulong hash = ComputeFastFrameHash(scaledBmp, ref reusableRowBuf);
        if (!forceEncode && hash == prevHash)
            return (dstW, dstH, hash, Array.Empty<byte>());

        reusableMem.SetLength(0);
        if (jpegCodec != null)
        {
            using var ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
            scaledBmp.Save(reusableMem, jpegCodec, ep);
        }
        else
        {
            scaledBmp.Save(reusableMem, ImageFormat.Jpeg);
        }

        return (dstW, dstH, hash, reusableMem.ToArray());
    }

    private static void DrawCursorOverlay(IntPtr dstDc, MonitorBounds mon, int dstW, int dstH)
    {
        try
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            if (!GetCursorInfo(out ci) || (ci.flags & CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
                return;

            int hotX = 0, hotY = 0;
            if (GetIconInfo(ci.hCursor, out var ii))
            {
                hotX = ii.xHotspot;
                hotY = ii.yHotspot;
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            }

            int relX = (ci.ptScreenPos.X - hotX) - mon.Left;
            int relY = (ci.ptScreenPos.Y - hotY) - mon.Top;
            if (relX < -48 || relY < -48 || relX > mon.Width + 48 || relY > mon.Height + 48)
                return;
            int dx = (int)Math.Round(relX * (double)dstW / Math.Max(1, mon.Width));
            int dy = (int)Math.Round(relY * (double)dstH / Math.Max(1, mon.Height));
            DrawIconEx(dstDc, dx, dy, ci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
        }
        catch { }
    }

    private static ulong ComputeFastFrameHash(Bitmap bmp, ref byte[]? reusableRowBuf)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            ulong hash = 14695981039346656037UL;
            int stride = Math.Abs(data.Stride);
            int rowStep = Math.Max(1, bmp.Height / 36);
            int colStep = Math.Max(1, bmp.Width / 48);
            if (reusableRowBuf == null || reusableRowBuf.Length < stride)
                reusableRowBuf = new byte[stride];

            for (int y = 0; y < bmp.Height; y += rowStep)
            {
                IntPtr rowPtr = IntPtr.Add(data.Scan0, y * data.Stride);
                Marshal.Copy(rowPtr, reusableRowBuf, 0, stride);
                for (int x = 0; x < bmp.Width; x += colStep)
                {
                    int off = x * 4;
                    if (off + 2 >= stride) break;
                    uint px = (uint)(reusableRowBuf[off] | (reusableRowBuf[off + 1] << 8) | (reusableRowBuf[off + 2] << 16));
                    hash ^= px;
                    hash *= 1099511628211UL;
                }
            }
            return hash;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static ImageCodecInfo? GetJpegCodec() =>
        ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.MimeType == "image/jpeg");

    private static ScreenHostStatus BuildHostStatus(List<MonitorBounds> monitors, int activeIdx) => new()
    {
        Ok = true,
        HostPlatform = "windows",
        Codec = "jpeg",
        InputAllowed = true,
        ActiveDisplayIndex = activeIdx,
        Displays = monitors.Select((m, i) => new ScreenDisplayDescriptor
        {
            Index = i,
            Name = m.IsPrimary ? $"显示器 {i + 1}（主屏）" : $"显示器 {i + 1}",
            Width = m.Width,
            Height = m.Height,
            IsPrimary = m.IsPrimary
        }).ToList(),
        Note = "脏区自适应节能流 · 画面静止自动降为 0 fps 零带宽"
    };

    private static async Task SendStatusSafeAsync(Stream stream, ScreenHostStatus status, CancellationToken ct)
    {
        try
        {
            await ScreenStreamProtocol.WriteFrameAsync(stream, ScreenStreamProtocol.TypeHostStatus, 0, 0,
                ScreenStreamProtocol.EncodeJson(status), ct);
        }
        catch { }
    }

    private static async Task SendFrameLockedAsync(Stream stream, SemaphoreSlim gate, byte type, byte flags, uint seq, byte[] payload, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            await ScreenStreamProtocol.WriteFrameAsync(stream, type, flags, seq, payload, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    // ==================== Native Win32 Multi-Monitor & SendInput Injection ====================

    private readonly record struct MonitorBounds(int Left, int Top, int Width, int Height, bool IsPrimary);

    private static MonitorBounds PrimaryFallbackBounds() => new(
        0, 0, Math.Max(640, GetSystemMetrics(SM_CXSCREEN)), Math.Max(480, GetSystemMetrics(SM_CYSCREEN)), true);

    private static List<MonitorBounds> EnumerateMonitors()
    {
        var list = new List<MonitorBounds>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfoW(hMon, ref mi))
                {
                    int w = mi.rcMonitor.Right - mi.rcMonitor.Left;
                    int h = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                    if (w > 0 && h > 0)
                        list.Add(new MonitorBounds(mi.rcMonitor.Left, mi.rcMonitor.Top, w, h, (mi.dwFlags & 1) != 0));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        if (list.Count == 0) list.Add(PrimaryFallbackBounds());
        return list.OrderByDescending(m => m.IsPrimary).ToList();
    }

    private void InjectMouse(byte eventType, double normX, double normY, short wheelDelta, short wheelHDelta, MonitorBounds mon)
    {
        if (_mouseOverride != null)
        {
            _mouseOverride(eventType, normX, normY, wheelDelta);
            return;
        }

        int vx = mon.Left + (int)Math.Round(Math.Clamp(normX, 0, 1) * Math.Max(1, mon.Width - 1));
        int vy = mon.Top + (int)Math.Round(Math.Clamp(normY, 0, 1) * Math.Max(1, mon.Height - 1));
        int vLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vWidth = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int vHeight = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        int absX = (int)Math.Round((vx - vLeft) * 65535.0 / Math.Max(1, vWidth - 1));
        int absY = (int)Math.Round((vy - vTop) * 65535.0 / Math.Max(1, vHeight - 1));

        uint moveFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;

        switch (eventType)
        {
            case ScreenStreamProtocol.MouseMove:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags));
                break;
            case ScreenStreamProtocol.MouseLeftDown:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_LEFTDOWN));
                break;
            case ScreenStreamProtocol.MouseLeftUp:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_LEFTUP));
                break;
            case ScreenStreamProtocol.MouseRightDown:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_RIGHTDOWN));
                break;
            case ScreenStreamProtocol.MouseRightUp:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_RIGHTUP));
                break;
            case ScreenStreamProtocol.MouseMiddleDown:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_MIDDLEDOWN));
                break;
            case ScreenStreamProtocol.MouseMiddleUp:
                SendMouseInputs(MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_MIDDLEUP));
                break;
            case ScreenStreamProtocol.MouseDoubleClick:
                SendMouseInputs(
                    MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_LEFTDOWN),
                    MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_LEFTUP),
                    MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_LEFTDOWN),
                    MakeMouse(absX, absY, 0, moveFlags | MOUSEEVENTF_LEFTUP));
                break;
            case ScreenStreamProtocol.MouseWheel:
                if (wheelDelta != 0)
                    SendMouseInputs(MakeMouse(absX, absY, (uint)(wheelDelta * 120), moveFlags | MOUSEEVENTF_WHEEL));
                if (wheelHDelta != 0)
                    SendMouseInputs(MakeMouse(absX, absY, (uint)(wheelHDelta * 120), moveFlags | MOUSEEVENTF_HWHEEL));
                break;
        }
    }

    private void InjectKey(byte eventType, byte modifiers, ushort canonicalKey)
    {
        if (_keyOverride != null)
        {
            _keyOverride(eventType, modifiers, canonicalKey);
            return;
        }

        // Semantic cross-platform shortcuts translated to native Windows key combos
        switch (canonicalKey)
        {
            case ScreenStreamProtocol.KeyCopy: SendChord(VK_CONTROL, (ushort)'C'); return;
            case ScreenStreamProtocol.KeyPaste: SendChord(VK_CONTROL, (ushort)'V'); return;
            case ScreenStreamProtocol.KeyUndo: SendChord(VK_CONTROL, (ushort)'Z'); return;
            case ScreenStreamProtocol.KeySelectAll: SendChord(VK_CONTROL, (ushort)'A'); return;
            case ScreenStreamProtocol.KeyTaskSwitch: SendChord(VK_MENU, VK_TAB); return;
            case ScreenStreamProtocol.KeyShowDesktop: SendChord(VK_LWIN, (ushort)'D'); return;
            case ScreenStreamProtocol.KeySearch: SendChord(VK_LWIN, (ushort)'S'); return;
            case ScreenStreamProtocol.KeyCloseWindow: SendChord(VK_MENU, VK_F4); return;
        }

        var (vk, extended) = MapCanonicalToVk(canonicalKey);
        if (vk == 0) return;

        uint extFlag = extended ? KEYEVENTF_EXTENDEDKEY : 0u;
        var list = new List<INPUT>(10);
        if (eventType is ScreenStreamProtocol.KeyDown or ScreenStreamProtocol.KeyTap)
        {
            if ((modifiers & ScreenStreamProtocol.ModCtrl) != 0) list.Add(MakeKey(VK_CONTROL, 0));
            if ((modifiers & ScreenStreamProtocol.ModShift) != 0) list.Add(MakeKey(VK_SHIFT, 0));
            if ((modifiers & ScreenStreamProtocol.ModAlt) != 0) list.Add(MakeKey(VK_MENU, 0));
            if ((modifiers & ScreenStreamProtocol.ModMeta) != 0) list.Add(MakeKey(VK_LWIN, KEYEVENTF_EXTENDEDKEY));
            list.Add(MakeKey(vk, extFlag));
        }
        if (eventType is ScreenStreamProtocol.KeyUp or ScreenStreamProtocol.KeyTap)
        {
            list.Add(MakeKey(vk, extFlag | KEYEVENTF_KEYUP));
            if ((modifiers & ScreenStreamProtocol.ModMeta) != 0) list.Add(MakeKey(VK_LWIN, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP));
            if ((modifiers & ScreenStreamProtocol.ModAlt) != 0) list.Add(MakeKey(VK_MENU, KEYEVENTF_KEYUP));
            if ((modifiers & ScreenStreamProtocol.ModShift) != 0) list.Add(MakeKey(VK_SHIFT, KEYEVENTF_KEYUP));
            if ((modifiers & ScreenStreamProtocol.ModCtrl) != 0) list.Add(MakeKey(VK_CONTROL, KEYEVENTF_KEYUP));
        }
        if (list.Count > 0)
            SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private void InjectUnicodeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (_textOverride != null)
        {
            _textOverride(text);
            return;
        }
        var inputs = new List<INPUT>(text.Length * 2);
        foreach (char ch in text)
        {
            if (ch == '\r') continue;
            if (ch == '\n')
            {
                inputs.Add(MakeKey(VK_RETURN, 0));
                inputs.Add(MakeKey(VK_RETURN, KEYEVENTF_KEYUP));
                continue;
            }
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } });
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } });
        }
        if (inputs.Count > 0)
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static void SendChord(ushort modVk, ushort keyVk)
    {
        var arr = new[]
        {
            MakeKey(modVk, 0),
            MakeKey(keyVk, 0),
            MakeKey(keyVk, KEYEVENTF_KEYUP),
            MakeKey(modVk, KEYEVENTF_KEYUP)
        };
        SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
    }

    private static (ushort vk, bool extended) MapCanonicalToVk(ushort code) => code switch
    {
        ScreenStreamProtocol.KeyEscape => (0x1B, false),
        ScreenStreamProtocol.KeyReturn => (VK_RETURN, false),
        ScreenStreamProtocol.KeyTab => (VK_TAB, false),
        ScreenStreamProtocol.KeyBackspace => (0x08, false),
        ScreenStreamProtocol.KeyDelete => (0x2E, true),
        ScreenStreamProtocol.KeyInsert => (0x2D, true),
        ScreenStreamProtocol.KeySpace => (0x20, false),
        ScreenStreamProtocol.KeyLeft => (0x25, true),
        ScreenStreamProtocol.KeyUpKey => (0x26, true),
        ScreenStreamProtocol.KeyRight => (0x27, true),
        ScreenStreamProtocol.KeyDownKey => (0x28, true),
        ScreenStreamProtocol.KeyHome => (0x24, true),
        ScreenStreamProtocol.KeyEnd => (0x23, true),
        ScreenStreamProtocol.KeyPageUp => (0x21, true),
        ScreenStreamProtocol.KeyPageDown => (0x22, true),
        ScreenStreamProtocol.KeyMinus => (0xBD, false),
        ScreenStreamProtocol.KeyEqual => (0xBB, false),
        ScreenStreamProtocol.KeyLeftBracket => (0xDB, false),
        ScreenStreamProtocol.KeyRightBracket => (0xDD, false),
        ScreenStreamProtocol.KeyBackslash => (0xDC, false),
        ScreenStreamProtocol.KeySemicolon => (0xBA, false),
        ScreenStreamProtocol.KeyQuote => (0xDE, false),
        ScreenStreamProtocol.KeyGrave => (0xC0, false),
        ScreenStreamProtocol.KeyComma => (0xBC, false),
        ScreenStreamProtocol.KeyPeriod => (0xBE, false),
        ScreenStreamProtocol.KeySlash => (0xBF, false),
        >= 30 and <= 41 => ((ushort)(0x70 + (code - 30)), false), // F1..F12
        >= 48 and <= 57 => (code, false),                         // 0..9
        >= 65 and <= 90 => (code, false),                         // A..Z
        _ => (0, false)
    };

    private static void SendMouseInputs(params INPUT[] inputs) =>
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    private static INPUT MakeMouse(int dx, int dy, uint mouseData, uint flags) => new()
    {
        type = INPUT_MOUSE,
        u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = mouseData, dwFlags = flags } }
    };

    private static INPUT MakeKey(ushort vk, uint flags) => new()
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
            _allowRemoteScreen = false;
        }
        DisconnectActiveSession();
        try { _hostCts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _hostCts?.Dispose();
    }

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int HALFTONE = 4;
    private const uint SRCCOPY = 0x00CC0020;
    private const uint CAPTUREBLT = 0x40000000;
    private const uint CURSOR_SHOWING = 0x00000001;
    private const uint DI_NORMAL = 0x0003;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x1000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    private const ushort VK_TAB = 0x09;
    private const ushort VK_RETURN = 0x0D;
    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_F4 = 0x73;

    private delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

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
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest, IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(out CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}
