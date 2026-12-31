using System.Net.Sockets;
using System.Text;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// Cross-device TCP 53319 remote desktop client for Windows:
/// - Connects on demand, sends HELLO_CONFIG, maintains 1s KEEPALIVE_ACK, and tears down cleanly on Disconnect.
/// - Serializes outbound mouse/keyboard/text/reconfig frames on a dedicated lock with TCP_NODELAY.
/// </summary>
public sealed class ScreenStreamClient : IDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private uint _lastReceivedSeq;
    private uint _outSeq = 1;
    private volatile bool _connected;
    private volatile bool _connecting;
    private long _hostKeepAlivesReceived;
    private bool _disposed;

    public bool IsConnected => _connected;
    public bool IsConnecting => _connecting;
    internal long HostKeepAlivesReceived => Interlocked.Read(ref _hostKeepAlivesReceived);
    public ScreenHostStatus? LastStatus { get; private set; }

    public event Action<byte[], int, int, double, double>? FrameReceived; // (jpeg, w, h, liveFps, kbps)
    public event Action<ScreenHostStatus>? StatusReceived;
    public event Action<string>? Disconnected;

    public async Task<bool> ConnectAsync(string hostIp, int streamPort, ScreenHelloConfig config, CancellationToken externalCt = default)
    {
        Disconnect(silent: true);
        if (string.IsNullOrWhiteSpace(hostIp))
        {
            Disconnected?.Invoke("目标设备地址无效");
            return false;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var tcp = new TcpClient { NoDelay = true, SendTimeout = 2500 };
        _connecting = true;
        Interlocked.Exchange(ref _hostKeepAlivesReceived, 0);

        try
        {
            using var connCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            connCts.CancelAfter(3500);
            await tcp.ConnectAsync(hostIp, streamPort > 0 ? streamPort : ScreenStreamProtocol.DefaultStreamPort, connCts.Token);

            var stream = tcp.GetStream();
            _client = tcp;
            _stream = stream;
            _cts = cts;
            _connecting = false;
            _connected = true;
            _lastReceivedSeq = 0;

            config.Client = LeaseManager.ClientHeaderValue;
            await SendRawAsync(ScreenStreamProtocol.TypeHelloConfig, 0, ScreenStreamProtocol.EncodeJson(config), cts.Token);

            _ = Task.Run(() => KeepAliveLoopAsync(cts.Token), cts.Token);
            _ = Task.Run(() => ReadLoopAsync(stream, cts.Token), cts.Token);
            return true;
        }
        catch (Exception ex)
        {
            tcp.Dispose();
            cts.Dispose();
            _connecting = false;
            _connected = false;
            Disconnected?.Invoke($"无法连接远程桌面（{hostIp}:{streamPort}）：{ex.Message}");
            return false;
        }
    }

    public void Disconnect(bool silent = false)
    {
        bool wasConnected = _connected;
        _connecting = false;
        _connected = false;
        var cts = Interlocked.Exchange(ref _cts, null);
        var tcp = Interlocked.Exchange(ref _client, null);
        _stream = null;
        try { cts?.Cancel(); } catch { }
        try { tcp?.Close(); } catch { }
        cts?.Dispose();
        if (wasConnected && !silent) Disconnected?.Invoke("");
    }

    public Task SendMouseAsync(byte eventType, double normX, double normY, short wheelDelta = 0, short wheelHDelta = 0, byte displayIndex = 0)
    {
        if (!_connected) return Task.CompletedTask;
        var payload = ScreenStreamProtocol.EncodeMousePayload(eventType, normX, normY, wheelDelta, wheelHDelta, displayIndex);
        return SendRawAsync(ScreenStreamProtocol.TypeInputMouse, 0, payload, CancellationToken.None);
    }

    public Task SendKeyAsync(byte eventType, byte modifiers, ushort canonicalKey)
    {
        if (!_connected) return Task.CompletedTask;
        var payload = ScreenStreamProtocol.EncodeKeyPayload(eventType, modifiers, canonicalKey);
        return SendRawAsync(ScreenStreamProtocol.TypeInputKey, 0, payload, CancellationToken.None);
    }

    public Task SendTextAsync(string text)
    {
        if (!_connected || string.IsNullOrEmpty(text)) return Task.CompletedTask;
        return SendRawAsync(ScreenStreamProtocol.TypeInputText, 0, Encoding.UTF8.GetBytes(text), CancellationToken.None);
    }

    public Task SendReconfigAsync(ScreenHelloConfig config)
    {
        if (!_connected) return Task.CompletedTask;
        config.Client = LeaseManager.ClientHeaderValue;
        return SendRawAsync(ScreenStreamProtocol.TypeReconfig, 0, ScreenStreamProtocol.EncodeJson(config), CancellationToken.None);
    }

    private async Task KeepAliveLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _connected)
            {
                await Task.Delay(1000, ct);
                if (!_connected) break;
                uint seq = Volatile.Read(ref _lastReceivedSeq);
                await SendRawAsync(ScreenStreamProtocol.TypeKeepAliveAck, 0, ScreenStreamProtocol.EncodeKeepAlive(seq), ct);
            }
        }
        catch { }
    }

    private async Task ReadLoopAsync(NetworkStream stream, CancellationToken ct)
    {
        string reason = "";
        int framesInSec = 0;
        long bytesInSec = 0;
        long windowStart = ProtocolJson.NowMillis();
        double lastFps = 0;
        double lastKbps = 0;

        try
        {
            while (!ct.IsCancellationRequested && _connected)
            {
                var frame = await ScreenStreamProtocol.ReadFrameAsync(stream, ct);
                if (frame == null) break;

                var f = frame.Value;
                if (f.Type == ScreenStreamProtocol.TypeHostStatus)
                {
                    var st = ScreenStreamProtocol.DecodeJson<ScreenHostStatus>(f.Payload);
                    if (st != null)
                    {
                        LastStatus = st;
                        StatusReceived?.Invoke(st);
                        if (!st.Ok)
                        {
                            reason = string.IsNullOrEmpty(st.Error) ? "目标设备拒绝了远程桌面连接" : st.Error;
                            break;
                        }
                    }
                }
                else if (f.Type == ScreenStreamProtocol.TypeKeepAliveAck)
                {
                    Interlocked.Increment(ref _hostKeepAlivesReceived);
                }
                else if (f.Type == ScreenStreamProtocol.TypeVideoFrame)
                {
                    Volatile.Write(ref _lastReceivedSeq, f.Seq);
                    if (ScreenStreamProtocol.TryDecodeVideoMeta(f.Payload, out var w, out var h, out _, out _, out _))
                    {
                        int imgLen = f.Payload.Length - ScreenStreamProtocol.VideoMetaSize;
                        if (imgLen > 0)
                        {
                            var imgBytes = new byte[imgLen];
                            Buffer.BlockCopy(f.Payload, ScreenStreamProtocol.VideoMetaSize, imgBytes, 0, imgLen);

                            framesInSec++;
                            bytesInSec += imgLen;
                            long now = ProtocolJson.NowMillis();
                            if (now - windowStart >= 1000)
                            {
                                double sec = Math.Max(0.5, (now - windowStart) / 1000.0);
                                lastFps = framesInSec / sec;
                                lastKbps = bytesInSec / sec / 1024.0;
                                framesInSec = 0;
                                bytesInSec = 0;
                                windowStart = now;
                            }

                            FrameReceived?.Invoke(imgBytes, w, h, lastFps, lastKbps);
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            reason = ex.Message;
        }
        finally
        {
            bool was = _connected;
            _connected = false;
            if (was) Disconnected?.Invoke(reason);
        }
    }

    private async Task SendRawAsync(byte type, byte flags, byte[] payload, CancellationToken ct)
    {
        var s = _stream;
        if (s == null || !_connected) return;
        try
        {
            await _writeLock.WaitAsync(ct);
            try
            {
                if (_stream == null || !_connected) return;
                uint seq = _outSeq++;
                await ScreenStreamProtocol.WriteFrameAsync(_stream, type, flags, seq, payload, ct);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch
        {
            Disconnect();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Disconnect(silent: true);
        _writeLock.Dispose();
    }
}
