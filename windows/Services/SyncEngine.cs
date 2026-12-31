using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// LocalSend-style pure LAN discovery & direct HTTP media control engine:
/// 1. UDP Multicast (224.0.0.167:53318) + Subnet Broadcast announcements
/// 2. Fast parallel HTTP /24 subnet scan (POST /api/lmc/v1/register)
/// 3. Direct bidirectional HTTP sync with pending-command piggybacking (even across one-way firewalls)
/// </summary>
public sealed class SyncEngine : IDisposable
{
    public const int DefaultPort = 53318;
    public const string MulticastGroup = "224.0.0.167";

    private readonly WindowsMediaController _media = new();
    private readonly LeaseManager _leases = new();
    private readonly WindowsAudioService _audio = new();
    private readonly WindowsDisplayPowerService _displayPower = new();
    private readonly WindowsProcessService _processes = new();
    private readonly WindowsToolsService _tools = new();
    private readonly WindowsScreenStreamHost _screenHost = new();
    private readonly HttpClient _scanClient;
    private readonly HttpClient _syncClient;
    private readonly HttpClient _uploadClient;
    private readonly object _stateLock = new();

    private static readonly string[] LocalCapabilities = { "media", "audio", "display", "power", "processes", "tools", "screen" };

    public LeaseManager Leases => _leases;
    public WindowsAudioService Audio => _audio;
    public WindowsDisplayPowerService DisplayPower => _displayPower;
    public WindowsProcessService Processes => _processes;
    public WindowsToolsService Tools => _tools;
    public WindowsScreenStreamHost ScreenHost => _screenHost;
    public bool AllowRemotePower => _displayPower.AllowRemotePower;
    public bool AllowRemoteProcess => _processes.AllowRemoteProcess;
    public bool AllowRemoteScreen => _screenHost.AllowRemoteScreen;
    public bool AutoClipboardSync => _tools.AutoClipboardSync;

    private readonly Dictionary<string, DeviceRecord> _nearbyPeers = new();
    private readonly Dictionary<string, List<CommandPacket>> _pendingOutgoingCmds = new();
    private readonly ConcurrentDictionary<string, byte> _executedCmdIds = new();

    private UdpClient? _udpClient;
    private TcpListener? _tcpListener;
    private readonly CancellationTokenSource _cts = new();
    private System.Threading.Timer? _heartbeatTimer;
    private int _tickCount;
    private int _scanningFlag;

    private string _localIp = "";
    private string _localSubnet = "";
    private List<string> _broadcastAddresses = new() { "255.255.255.255" };
    private int _httpPort = DefaultPort;

    public string DeviceId { get; private set; } = "";
    public string DeviceName { get; private set; } = "";
    public string NetworkLabel { get; private set; } = "正在连接";
    public string LocalIp => _localIp;
    public bool IsScanning => Volatile.Read(ref _scanningFlag) == 1;
    public PlayerState LocalPlayer { get; private set; } = new();
    public List<PlayerState> LocalSources { get; private set; } = new();

    public event Action? StateUpdated;

    private static string ConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LanMediaController", "config.json");

    public SyncEngine()
    {
        var scanHandler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(450),
            PooledConnectionLifetime = TimeSpan.FromSeconds(15),
            MaxConnectionsPerServer = 4
        };
        _scanClient = new HttpClient(scanHandler) { Timeout = TimeSpan.FromMilliseconds(850) };

        var syncHandler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(1200),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };
        _syncClient = new HttpClient(syncHandler) { Timeout = TimeSpan.FromSeconds(2.5) };

        var uploadHandler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(4),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        };
        _uploadClient = new HttpClient(uploadHandler) { Timeout = TimeSpan.FromMinutes(10) };

        _leases.TopicActivationChanged += (topic, active) =>
        {
            if (topic == "processes") _processes.SetLeaseActive(active);
        };
    }

    private void LoadOrCreateConfig()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), ProtocolJson.Options);
                if (cfg != null)
                {
                    if (!string.IsNullOrWhiteSpace(cfg.DeviceId)) DeviceId = cfg.DeviceId.Trim();
                    if (!string.IsNullOrWhiteSpace(cfg.DeviceName)) DeviceName = cfg.DeviceName.Trim();
                    _displayPower.AllowRemotePower = cfg.AllowRemotePower;
                    _processes.AllowRemoteProcess = cfg.AllowRemoteProcess;
                    _screenHost.AllowRemoteScreen = cfg.AllowRemoteScreen;
                    _tools.SetAutoClipboardSync(cfg.AutoClipboardSync);
                }
            }
        }
        catch { }

        if (string.IsNullOrWhiteSpace(DeviceId))
            DeviceId = "win-" + Guid.NewGuid().ToString("N")[..8];
        if (string.IsNullOrWhiteSpace(DeviceName))
            DeviceName = Environment.MachineName;

        SaveConfig();
    }

    private bool SaveConfig()
    {
        try
        {
            var dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(new AppConfig
            {
                DeviceId = DeviceId,
                DeviceName = DeviceName,
                AllowRemotePower = _displayPower.AllowRemotePower,
                AllowRemoteProcess = _processes.AllowRemoteProcess,
                AllowRemoteScreen = _screenHost.AllowRemoteScreen,
                AutoClipboardSync = _tools.AutoClipboardSync
            }, ProtocolJson.Options);
            File.WriteAllText(ConfigPath, json, Encoding.UTF8);
            return true;
        }
        catch { return false; }
    }

    public async Task StartAsync()
    {
        LoadOrCreateConfig();
        RefreshNetworkInfo();
        StartUdp();
        StartTcpHttpServer();
        _screenHost.Start(ScreenStreamProtocol.DefaultStreamPort);

        _tools.LocalClipboardChanged += (text, hash) => _ = BroadcastAutoClipboardAsync(text, hash);

        _media.StateChanged += (primary, sources) =>
        {
            lock (_stateLock)
            {
                LocalPlayer = primary;
                LocalSources = sources;
            }
            NotifyUpdated();
            _ = SyncAllKnownPeersAsync();
        };
        await _media.StartAsync();
        if (_cts.IsCancellationRequested) return;

        // Immediate LocalSend-style discovery on startup
        SendUdpAnnouncement(announce: true);
        _ = ScanNearbyDevicesAsync();

        _heartbeatTimer = new System.Threading.Timer(_ => OnHeartbeat(), null, TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(1500));
    }

    public bool SaveDeviceName(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        lock (_stateLock)
        {
            var previous = DeviceName;
            DeviceName = trimmed;
            if (!SaveConfig()) { DeviceName = previous; return false; }
        }
        NotifyUpdated();
        SendUdpAnnouncement(announce: false);
        _ = SyncAllKnownPeersAsync();
        return true;
    }

    public bool SaveAllowRemotePower(bool allowed)
    {
        lock (_stateLock)
        {
            var prev = _displayPower.AllowRemotePower;
            _displayPower.AllowRemotePower = allowed;
            if (!SaveConfig())
            {
                _displayPower.AllowRemotePower = prev;
                return false;
            }
        }
        return true;
    }

    public bool SaveAllowRemoteProcess(bool allowed)
    {
        lock (_stateLock)
        {
            var prev = _processes.AllowRemoteProcess;
            _processes.AllowRemoteProcess = allowed;
            if (!SaveConfig())
            {
                _processes.AllowRemoteProcess = prev;
                return false;
            }
        }
        return true;
    }

    public bool SaveAutoClipboardSync(bool enabled)
    {
        bool prev = _tools.AutoClipboardSync;
        _tools.SetAutoClipboardSync(enabled);
        lock (_stateLock)
        {
            if (!SaveConfig())
            {
                _tools.SetAutoClipboardSync(prev);
                return false;
            }
        }
        return true;
    }

    public bool SaveAllowRemoteScreen(bool allowed)
    {
        bool prev = _screenHost.AllowRemoteScreen;
        _screenHost.AllowRemoteScreen = allowed;
        lock (_stateLock)
        {
            if (!SaveConfig())
            {
                _screenHost.AllowRemoteScreen = prev;
                return false;
            }
        }
        return true;
    }

    public bool TryResolveStreamEndpoint(string targetDeviceId, out string ip, out int streamPort)
    {
        if (targetDeviceId == DeviceId)
        {
            ip = "127.0.0.1";
            streamPort = _screenHost.ActualPort;
            return true;
        }
        lock (_stateLock)
        {
            if (_nearbyPeers.TryGetValue(targetDeviceId, out var peer) && !string.IsNullOrEmpty(peer.Ip))
            {
                ip = peer.Ip;
                streamPort = peer.StreamPort > 0 ? peer.StreamPort : ScreenStreamProtocol.DefaultStreamPort;
                return true;
            }
        }
        ip = "";
        streamPort = ScreenStreamProtocol.DefaultStreamPort;
        return false;
    }

    public List<DeviceRecord> GetNearbyPeersSnapshot()
    {
        lock (_stateLock)
        {
            return _nearbyPeers.Values
                .OrderBy(p => p.Alias, StringComparer.CurrentCultureIgnoreCase)
                .Select(p => p.Snapshot())
                .ToList();
        }
    }

    public DeviceRecord GetLocalDeviceSnapshot()
    {
        lock (_stateLock)
        {
            return new DeviceRecord
            {
                DeviceId = DeviceId, Alias = DeviceName, Platform = "windows",
                ProtocolRev = 4,
                Capabilities = new List<string>(LocalCapabilities),
                Player = LocalPlayer.Clone(), Sources = LocalSources.Select(s => s.Clone()).ToList()
            };
        }
    }

    /// <summary>
    /// LocalSend-style discovery sweep: UDP multicast + broadcast + fast parallel HTTP /24 subnet scan.
    /// </summary>
    public async Task ScanNearbyDevicesAsync()
    {
        if (Interlocked.Exchange(ref _scanningFlag, 1) == 1) return;
        NotifyUpdated();
        try
        {
            RefreshNetworkInfo();
            SendUdpAnnouncement(announce: true);

            if (!string.IsNullOrEmpty(_localSubnet))
            {
                var selfIp = _localIp;
                var subnet = _localSubnet;
                var payloadJson = JsonSerializer.Serialize(BuildSelfAnnouncement(announce: false, forPeerId: null), ProtocolJson.Options);

                using var sem = new SemaphoreSlim(48, 48);
                var tasks = new List<Task>(254);
                for (int i = 1; i <= 254; i++)
                {
                    var targetIp = $"{subnet}.{i}";
                    if (targetIp == selfIp) continue;
                    tasks.Add(ProbeHostAsync(targetIp, DefaultPort, payloadJson, sem, _cts.Token));
                }
                await Task.WhenAll(tasks);
            }
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _scanningFlag, 0);
            NotifyUpdated();
        }
    }

    public static bool IsPeerAddress(string input)
    {
        // IPAddress.TryParse alone also accepts integers and abbreviated IPv4.
        return IPAddress.TryParse(input, out var address)
            && address.AddressFamily == AddressFamily.InterNetwork
            && address.ToString() == input
            && address.GetAddressBytes()[0] is > 0 and < 224
            && !IPAddress.IsLoopback(address);
    }

    public async Task<bool> ConnectManualIpAsync(string rawIp)
    {
        var ip = rawIp.Trim();
        if (!IsPeerAddress(ip) || ip == _localIp) return false;
        var payloadJson = JsonSerializer.Serialize(BuildSelfAnnouncement(announce: false, forPeerId: null), ProtocolJson.Options);
        for (int port = DefaultPort; port <= DefaultPort + 4; port++)
        {
            if (await RegisterWithPeerAsync(ip, port, payloadJson, useFastClient: false, _cts.Token))
                return true;
        }
        return false;
    }

    public void SendCommand(string targetDeviceId, string action, double position = 0, string? sourceId = null)
    {
        var sid = sourceId ?? "";
        if (targetDeviceId == DeviceId)
        {
            lock (_stateLock)
            {
                ApplyOptimisticToDevice(LocalPlayer, LocalSources, sid, action, position);
            }
            NotifyUpdated();
            _ = _media.ExecuteCommandAsync(action, position, sid);
            _ = SyncAllKnownPeersAsync();
            return;
        }

        var cmd = new CommandPacket
        {
            CmdId = "cmd-" + Guid.NewGuid().ToString("N")[..8],
            TargetDeviceId = targetDeviceId,
            SourceId = sid,
            Action = action,
            Position = position,
            Ts = ProtocolJson.NowMillis()
        };
        _executedCmdIds.TryAdd(cmd.CmdId, 1);

        string peerIp = "";
        int peerPort = DefaultPort;
        lock (_stateLock)
        {
            if (_nearbyPeers.TryGetValue(targetDeviceId, out var peer))
            {
                ApplyOptimisticToDevice(peer.Player, peer.Sources, sid, action, position);
                peerIp = peer.Ip;
                peerPort = peer.Port > 0 ? peer.Port : DefaultPort;
            }
        }
        NotifyUpdated();

        if (!string.IsNullOrEmpty(peerIp))
        {
            lock (_stateLock)
            {
                if (!_pendingOutgoingCmds.TryGetValue(cmd.TargetDeviceId, out var list))
                {
                    list = new List<CommandPacket>();
                    _pendingOutgoingCmds[cmd.TargetDeviceId] = list;
                }
                list.Add(cmd);
            }
            _ = SendCommandDirectOrQueueAsync(cmd, peerIp, peerPort);
        }
    }

    private async Task SendCommandDirectOrQueueAsync(CommandPacket cmd, string ip, int port)
    {
        try
        {
            var json = JsonSerializer.Serialize(cmd, ProtocolJson.Options);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            timeoutCts.CancelAfter(1000);
            using var resp = await _syncClient.PostAsync($"http://{ip}:{port}/api/lmc/v1/command", content, timeoutCts.Token);
            if (resp.IsSuccessStatusCode)
            {
                lock (_stateLock)
                {
                    if (_pendingOutgoingCmds.TryGetValue(cmd.TargetDeviceId, out var list))
                        list.RemoveAll(c => c.CmdId == cmd.CmdId);
                }
                var respBody = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
                if (!string.IsNullOrWhiteSpace(respBody))
                    IngestAnnouncementJson(respBody, ip, replyIfAnnounce: false);
            }
        }
        catch { }
    }

    private void OnHeartbeat()
    {
        _tickCount++;
        _leases.PruneExpired();
        if (_tickCount % 12 == 0) RefreshNetworkInfo();
        PruneStalePeers();

        bool hasPeers;
        bool hasMediaPlaying;
        lock (_stateLock)
        {
            hasPeers = _nearbyPeers.Count > 0;
            hasMediaPlaying = LocalPlayer.IsPlaying || _nearbyPeers.Values.Any(p => p.Player.IsPlaying || p.Sources.Any(s => s.IsPlaying));
        }
        bool hasLeases = _leases.HasAnyLease();

        // Adaptive backoff: 1.5s when playing/leased; 3s when idle peers exist; silent when alone.
        if (hasPeers && (hasMediaPlaying || hasLeases || _tickCount % 2 == 0))
            _ = SyncAllKnownPeersAsync();

        int announceStride = (hasPeers || hasLeases) ? 4 : 10; // 6s active, 15s deep idle
        if (_tickCount % announceStride == 0)
            SendUdpAnnouncement(announce: false);

        // Never spam 254-IP /24 HTTP scans continuously when peers are already connected via UDP/HTTP;
        // only fall back to a subnet sweep once every ~3 minutes if zero peers are found.
        if (!hasPeers && _tickCount % 120 == 0)
            _ = ScanNearbyDevicesAsync();
    }

    private async Task SyncAllKnownPeersAsync()
    {
        List<(string id, string ip, int port)> peers;
        lock (_stateLock)
        {
            peers = _nearbyPeers.Values
                .Where(p => !string.IsNullOrEmpty(p.Ip))
                .Select(p => (p.DeviceId, p.Ip, p.Port > 0 ? p.Port : DefaultPort))
                .ToList();
        }
        if (peers.Count == 0) return;

        var tasks = peers.Select(p =>
        {
            var pkt = BuildSelfAnnouncement(announce: false, forPeerId: p.id);
            var json = JsonSerializer.Serialize(pkt, ProtocolJson.Options);
            return RegisterWithPeerAsync(p.ip, p.port, json, useFastClient: false, _cts.Token);
        });
        await Task.WhenAll(tasks);
    }

    private async Task ProbeHostAsync(string ip, int port, string payloadJson, SemaphoreSlim sem, CancellationToken ct)
    {
        await sem.WaitAsync(ct);
        try
        {
            await RegisterWithPeerAsync(ip, port, payloadJson, useFastClient: true, ct);
        }
        catch { }
        finally
        {
            sem.Release();
        }
    }

    private async Task<bool> RegisterWithPeerAsync(string ip, int port, string payloadJson, bool useFastClient, CancellationToken ct)
    {
        try
        {
            var client = useFastClient ? _scanClient : _syncClient;
            using var content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync($"http://{ip}:{port}/api/lmc/v1/register", content, ct);
            if (!resp.IsSuccessStatusCode) return false;
            var respBody = await resp.Content.ReadAsStringAsync(ct);
            return !string.IsNullOrWhiteSpace(respBody)
                && IngestAnnouncementJson(respBody, ip, replyIfAnnounce: false) != null;
        }
        catch
        {
            return false;
        }
    }

    private DeviceAnnouncement BuildSelfAnnouncement(bool announce, string? forPeerId)
    {
        PlayerState playerSnap;
        List<PlayerState> sourcesSnap;
        string alias;
        List<CommandPacket>? pending = null;
        lock (_stateLock)
        {
            playerSnap = LocalPlayer.Clone();
            sourcesSnap = LocalSources.Select(s => s.Clone()).ToList();
            alias = DeviceName;
            if (!string.IsNullOrEmpty(forPeerId) && _pendingOutgoingCmds.TryGetValue(forPeerId, out var queued) && queued.Count > 0)
            {
                pending = new List<CommandPacket>(queued);
                queued.Clear();
            }
        }

        return new DeviceAnnouncement
        {
            V = 3,
            ProtocolRev = 4,
            Announce = announce,
            DeviceId = DeviceId,
            Alias = alias,
            Platform = "windows",
            LanName = "",
            Ip = _localIp,
            Subnet = _localSubnet,
            Port = _httpPort,
            StreamPort = _screenHost.ActualPort,
            Ts = ProtocolJson.NowMillis(),
            Capabilities = new List<string>(LocalCapabilities),
            Player = playerSnap,
            Sources = sourcesSnap.Count > 0 ? sourcesSnap : null,
            PendingCommands = pending
        };
    }

    private void RefreshNetworkInfo()
    {
        var snap = WindowsNetworkInfo.ReadSnapshot();
        var label = string.IsNullOrEmpty(snap.Ip) ? "未连接局域网" : snap.InterfaceLabel;
        var changed = _localIp != snap.Ip || NetworkLabel != label;
        _localIp = snap.Ip;
        _localSubnet = snap.Subnet;
        NetworkLabel = label;
        _broadcastAddresses = snap.BroadcastAddresses;
        if (changed) NotifyUpdated();
    }

    private static void ApplyOptimisticToDevice(PlayerState primary, List<PlayerState> sources, string sourceId, string action, double position)
    {
        if (!string.IsNullOrEmpty(sourceId) && sources.Count > 0)
        {
            var matched = sources.FirstOrDefault(s => string.Equals(s.SourceId, sourceId, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
            {
                ApplyOptimistic(matched, action, position);
                if (string.Equals(primary.SourceId, sourceId, StringComparison.OrdinalIgnoreCase))
                    ApplyOptimistic(primary, action, position);
                return;
            }
        }
        ApplyOptimistic(primary, action, position);
    }

    private static void ApplyOptimistic(PlayerState player, string action, double position)
    {
        var now = ProtocolJson.NowMillis();
        switch (action)
        {
            case "play":
                player.Position = player.LivePosition(now);
                player.IsPlaying = true;
                player.UpdatedAt = now;
                break;
            case "pause":
                player.Position = player.LivePosition(now);
                player.IsPlaying = false;
                player.UpdatedAt = now;
                break;
            case "toggle":
                player.Position = player.LivePosition(now);
                player.IsPlaying = !player.IsPlaying;
                player.UpdatedAt = now;
                break;
            case "seek":
                player.Position = Math.Max(0, position);
                player.IsPlaying = true;
                player.UpdatedAt = now;
                break;
            case "next":
            case "prev":
                player.Position = 0;
                player.IsPlaying = true;
                player.UpdatedAt = now;
                break;
        }
    }

    // ==================== UDP Multicast (224.0.0.167:53318) & Broadcast ====================

    private void StartUdp()
    {
        try
        {
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, DefaultPort));
            udp.EnableBroadcast = true;
            try { udp.JoinMulticastGroup(IPAddress.Parse(MulticastGroup)); } catch { }

            _udpClient = udp;
            _ = Task.Run(() => UdpReceiveLoopAsync(udp, _cts.Token));
        }
        catch
        {
            try { _udpClient = new UdpClient(0) { EnableBroadcast = true }; } catch { }
        }
    }

    private async Task UdpReceiveLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var res = await udp.ReceiveAsync(ct);
                var json = Encoding.UTF8.GetString(res.Buffer);
                IngestAnnouncementJson(json, res.RemoteEndPoint.Address.ToString(), replyIfAnnounce: true);
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(100, ct); }
        }
    }

    private void SendUdpAnnouncement(bool announce)
    {
        if (_udpClient == null) return;
        var pkt = BuildSelfAnnouncement(announce: announce, forPeerId: null);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(pkt, ProtocolJson.Options));
        var targets = new HashSet<string>(_broadcastAddresses) { MulticastGroup, "255.255.255.255" };
        foreach (var host in targets)
        {
            try { _udpClient.Send(bytes, bytes.Length, host, DefaultPort); } catch { }
        }
    }

    // ==================== Raw TCP HTTP Server (53318..53322, Zero Admin UAC!) ====================

    private void StartTcpHttpServer()
    {
        for (int port = DefaultPort; port <= DefaultPort + 4; port++)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
                _tcpListener = listener;
                _httpPort = port;
                _ = Task.Run(() => TcpAcceptLoopAsync(listener, _cts.Token));
                break;
            }
            catch { }
        }
    }

    private async Task TcpAcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleTcpClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(100, ct); }
        }
    }

    private static int FindHeaderEnd(byte[] buf, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                return i + 4;
        }
        return -1;
    }

    private async Task HandleTcpClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 5000;
                using var stream = client.GetStream();
                var buffer = new byte[32768];
                int totalRead = 0;
                long contentLength = 0;
                int headerEnd = -1;
                string requestLine = "";
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                while (totalRead < buffer.Length)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
                    if (n <= 0) break;
                    totalRead += n;

                    if (headerEnd < 0)
                    {
                        headerEnd = FindHeaderEnd(buffer, totalRead);
                        if (headerEnd >= 0)
                        {
                            var headerStr = Encoding.UTF8.GetString(buffer, 0, headerEnd - 4);
                            var lines = headerStr.Split("\r\n");
                            if (lines.Length > 0) requestLine = lines[0];
                            for (int i = 1; i < lines.Length; i++)
                            {
                                var colon = lines[i].IndexOf(':');
                                if (colon <= 0) continue;
                                var key = lines[i][..colon].Trim();
                                var val = lines[i][(colon + 1)..].Trim();
                                headers[key] = val;
                                if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                                    long.TryParse(val, out contentLength);
                            }
                            break;
                        }
                    }
                }

                if (headerEnd < 0) return;

                var remoteIp = ((IPEndPoint?)client.Client.RemoteEndPoint)?.Address.ToString() ?? "";
                var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var method = parts.Length > 0 ? parts[0].ToUpperInvariant() : "GET";
                var path = parts.Length > 1 ? parts[1] : "/";
                var route = path.Split('?')[0].TrimEnd('/').ToLowerInvariant();

                int statusCode = 200;
                string respJson;

                // Dedicated 64 KB zero-RAM-spike streaming receiver for file uploads
                if (method == "POST" && route == "/api/lmc/v2/tools/file")
                {
                    if (!LeaseManager.IsPrivateLanAddress(remoteIp))
                    {
                        statusCode = 403;
                        respJson = "{\"ok\":false,\"error\":\"仅允许局域网私网访问\"}";
                    }
                    else if (!LeaseManager.HasValidClientHeader(headers))
                    {
                        statusCode = 403;
                        respJson = "{\"ok\":false,\"error\":\"缺少合法客户端校验头\"}";
                    }
                    else
                    {
                        client.ReceiveTimeout = 60_000;
                        var rawName = Uri.UnescapeDataString(headers.GetValueOrDefault("X-LMC-Filename", "received-file.bin"));
                        var sha = headers.GetValueOrDefault("X-LMC-Sha256", "");
                        var sender = Uri.UnescapeDataString(headers.GetValueOrDefault("X-LMC-Sender", ""));
                        var res = await _tools.ReceiveFileStreamAsync(
                            stream, buffer, headerEnd, totalRead - headerEnd, rawName, contentLength, sha, sender, ct);
                        statusCode = res.Ok ? 200 : 400;
                        respJson = JsonSerializer.Serialize(res, ProtocolJson.Options);
                    }
                }
                else
                {
                    // Normal JSON body (dynamically sized up to 2 MB so large clipboard payloads never truncate)
                    int maxJson = 2 * 1024 * 1024;
                    int wantBody = (int)Math.Clamp(contentLength, 0, maxJson);
                    string body;
                    if (wantBody == 0)
                    {
                        body = totalRead > headerEnd ? Encoding.UTF8.GetString(buffer, headerEnd, totalRead - headerEnd) : "";
                    }
                    else
                    {
                        var bodyBytes = new byte[wantBody];
                        int already = Math.Min(wantBody, Math.Max(0, totalRead - headerEnd));
                        if (already > 0) Buffer.BlockCopy(buffer, headerEnd, bodyBytes, 0, already);
                        int got = already;
                        while (got < wantBody)
                        {
                            int n = await stream.ReadAsync(bodyBytes.AsMemory(got, wantBody - got), ct);
                            if (n <= 0) break;
                            got += n;
                        }
                        body = Encoding.UTF8.GetString(bodyBytes, 0, got);
                    }

                    if (path.StartsWith("/api/lmc/v2/", StringComparison.OrdinalIgnoreCase))
                    {
                        (statusCode, respJson) = HandleV2Request(method, path, headers, body, remoteIp);
                    }
                    else
                    {
                        string? callerId = null;
                        if (requestLine.Contains("/api/lmc/v1/command", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrWhiteSpace(body))
                                HandleIncomingCommandJson(body);
                        }
                        else if (requestLine.Contains("/api/lmc/v1/register", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrWhiteSpace(body))
                                callerId = IngestAnnouncementJson(body, remoteIp, replyIfAnnounce: false);
                        }

                        var responseObj = BuildSelfAnnouncement(announce: false, forPeerId: callerId);
                        respJson = JsonSerializer.Serialize(responseObj, ProtocolJson.Options);
                    }
                }

                var statusText = statusCode switch
                {
                    200 => "OK",
                    400 => "Bad Request",
                    403 => "Forbidden",
                    404 => "Not Found",
                    _ => "Error"
                };
                var respBytes = Encoding.UTF8.GetBytes(respJson);
                var header = Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 {statusCode} {statusText}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {respBytes.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, ct);
                await stream.WriteAsync(respBytes, ct);
            }
            catch { }
        }
    }

    internal (int statusCode, string jsonBody) HandleV2Request(
        string method,
        string path,
        Dictionary<string, string> headers,
        string body,
        string remoteIp)
    {
        if (!LeaseManager.IsPrivateLanAddress(remoteIp))
            return (403, "{\"ok\":false,\"error\":\"仅允许局域网私网访问\"}");
        if (!LeaseManager.HasValidClientHeader(headers))
            return (403, "{\"ok\":false,\"error\":\"缺少合法客户端校验头\"}");

        var route = path.Split('?')[0].TrimEnd('/').ToLowerInvariant();
        try
        {
            if (route == "/api/lmc/v2/lease")
            {
                if (method == "DELETE")
                {
                    var qp = ParseQueryString(path);
                    var cid = qp.GetValueOrDefault("clientId", "");
                    if (string.IsNullOrWhiteSpace(cid) && !string.IsNullOrWhiteSpace(body))
                    {
                        var req = JsonSerializer.Deserialize<LeaseRequest>(body, ProtocolJson.Options);
                        cid = req?.ClientId ?? "";
                    }
                    return (200, JsonSerializer.Serialize(_leases.Release(cid), ProtocolJson.Options));
                }
                else
                {
                    var req = string.IsNullOrWhiteSpace(body)
                        ? new LeaseRequest()
                        : (JsonSerializer.Deserialize<LeaseRequest>(body, ProtocolJson.Options) ?? new LeaseRequest());
                    var resp = _leases.Renew(req.ClientId, req.Topics ?? new List<string>(), req.TtlMs);
                    return (200, JsonSerializer.Serialize(resp, ProtocolJson.Options));
                }
            }
            if (route == "/api/lmc/v2/audio" && method == "GET")
            {
                return (200, JsonSerializer.Serialize(_audio.GetSnapshot(), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/audio/action" && method == "POST")
            {
                var req = JsonSerializer.Deserialize<AudioActionRequest>(body, ProtocolJson.Options) ?? new AudioActionRequest();
                return (200, JsonSerializer.Serialize(_audio.ExecuteAction(req), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/display" && method == "GET")
            {
                return (200, JsonSerializer.Serialize(_displayPower.GetSnapshot(), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/display/action" && method == "POST")
            {
                var req = JsonSerializer.Deserialize<DisplayPowerActionRequest>(body, ProtocolJson.Options) ?? new DisplayPowerActionRequest();
                return (200, JsonSerializer.Serialize(_displayPower.ExecuteAction(req, isRemote: true), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/processes" && method == "GET")
            {
                var qp = ParseQueryString(path);
                long.TryParse(qp.GetValueOrDefault("sinceRev", "0"), out var sinceRev);
                var sort = qp.GetValueOrDefault("sort", "cpu");
                var q = qp.GetValueOrDefault("q", "");
                bool appsOnly = qp.GetValueOrDefault("appsOnly", "0") is "1" or "true" or "True";
                int.TryParse(qp.GetValueOrDefault("limit", "80"), out var limit);
                return (200, JsonSerializer.Serialize(_processes.GetSnapshot(sinceRev, sort, q, appsOnly, limit > 0 ? limit : 80), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/processes/action" && method == "POST")
            {
                var req = JsonSerializer.Deserialize<ProcessActionRequest>(body, ProtocolJson.Options) ?? new ProcessActionRequest();
                return (200, JsonSerializer.Serialize(_processes.ExecuteAction(req, isRemote: true), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/tools" && method == "GET")
            {
                return (200, JsonSerializer.Serialize(_tools.GetToolsSnapshot(), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/tools/clipboard" && method == "GET")
            {
                return (200, JsonSerializer.Serialize(_tools.GetClipboardSnapshot(), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/tools/clipboard" && method == "POST")
            {
                var req = JsonSerializer.Deserialize<ClipboardPushRequest>(body, ProtocolJson.Options) ?? new ClipboardPushRequest();
                return (200, JsonSerializer.Serialize(_tools.ApplyRemoteClipboard(req), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/tools/open-url" && method == "POST")
            {
                var req = JsonSerializer.Deserialize<OpenUrlRequest>(body, ProtocolJson.Options) ?? new OpenUrlRequest();
                return (200, JsonSerializer.Serialize(_tools.OpenUrl(req.Url), ProtocolJson.Options));
            }
            if (route == "/api/lmc/v2/tools/actions/run" && method == "POST")
            {
                var req = JsonSerializer.Deserialize<ToolRunRequest>(body, ProtocolJson.Options) ?? new ToolRunRequest();
                return (200, JsonSerializer.Serialize(_tools.RunQuickAction(req.ActionId), ProtocolJson.Options));
            }
            return (404, "{\"ok\":false,\"error\":\"未知控制接口\"}");
        }
        catch (Exception ex)
        {
            var err = JsonSerializer.Serialize(new { ok = false, error = ex.Message }, ProtocolJson.Options);
            return (400, err);
        }
    }

    // ==================== Control Hub Client RPCs (Local + Remote LAN Peers) ====================

    private bool TryResolvePeerEndpoint(string targetDeviceId, out string ip, out int port)
    {
        lock (_stateLock)
        {
            if (_nearbyPeers.TryGetValue(targetDeviceId, out var peer) && !string.IsNullOrEmpty(peer.Ip))
            {
                ip = peer.Ip;
                port = peer.Port > 0 ? peer.Port : DefaultPort;
                return true;
            }
        }
        ip = "";
        port = DefaultPort;
        return false;
    }

    private async Task<T?> SendV2JsonAsync<T>(HttpMethod method, string ip, int port, string path, object? payload = null)
    {
        try
        {
            using var req = new HttpRequestMessage(method, $"http://{ip}:{port}{path}");
            req.Headers.TryAddWithoutValidation(LeaseManager.ClientHeaderName, LeaseManager.ClientHeaderValue);
            if (payload != null)
            {
                var json = JsonSerializer.Serialize(payload, ProtocolJson.Options);
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            timeoutCts.CancelAfter(2500);
            using var resp = await _syncClient.SendAsync(req, timeoutCts.Token);
            var text = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            if (string.IsNullOrWhiteSpace(text)) return default;
            return JsonSerializer.Deserialize<T>(text, ProtocolJson.Options);
        }
        catch
        {
            return default;
        }
    }

    public async Task RenewLeaseAsync(string targetDeviceId, IEnumerable<string> topics, int ttlMs = LeaseManager.DefaultTtlMs)
    {
        var list = topics.ToList();
        if (targetDeviceId == DeviceId)
        {
            _leases.Renew(DeviceId, list, ttlMs);
            return;
        }
        if (TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            await SendV2JsonAsync<LeaseResponse>(HttpMethod.Post, ip, port, "/api/lmc/v2/lease", new LeaseRequest { ClientId = DeviceId, Topics = list, TtlMs = ttlMs });
    }

    public async Task ReleaseLeaseAsync(string targetDeviceId)
    {
        if (targetDeviceId == DeviceId)
        {
            _leases.Release(DeviceId);
            return;
        }
        if (TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            await SendV2JsonAsync<LeaseResponse>(HttpMethod.Delete, ip, port, $"/api/lmc/v2/lease?clientId={Uri.EscapeDataString(DeviceId)}");
    }

    public async Task<AudioSnapshot> GetAudioSnapshotAsync(string targetDeviceId)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _audio.GetSnapshot());
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new AudioSnapshot { Ok = false, Supported = false, Error = "设备离线或未找到地址" };
        var res = await SendV2JsonAsync<AudioSnapshot>(HttpMethod.Get, ip, port, "/api/lmc/v2/audio");
        return res ?? new AudioSnapshot { Ok = false, Supported = false, Error = "该设备暂不支持音频中控（请更新至 5.0）" };
    }

    public async Task<AudioSnapshot> SendAudioActionAsync(string targetDeviceId, AudioActionRequest action)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _audio.ExecuteAction(action));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new AudioSnapshot { Ok = false, Supported = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<AudioSnapshot>(HttpMethod.Post, ip, port, "/api/lmc/v2/audio/action", action);
        return res ?? new AudioSnapshot { Ok = false, Supported = false, Error = "音频指令发送失败" };
    }

    public async Task<DisplayPowerSnapshot> GetDisplaySnapshotAsync(string targetDeviceId)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _displayPower.GetSnapshot());
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new DisplayPowerSnapshot { Ok = false, Supported = false, Error = "设备离线或未找到地址" };
        var res = await SendV2JsonAsync<DisplayPowerSnapshot>(HttpMethod.Get, ip, port, "/api/lmc/v2/display");
        return res ?? new DisplayPowerSnapshot { Ok = false, Supported = false, Error = "该设备暂不支持屏幕与电源控制（请更新至 5.0）" };
    }

    public async Task<DisplayPowerSnapshot> SendDisplayActionAsync(string targetDeviceId, DisplayPowerActionRequest action)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _displayPower.ExecuteAction(action, isRemote: false));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new DisplayPowerSnapshot { Ok = false, Supported = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<DisplayPowerSnapshot>(HttpMethod.Post, ip, port, "/api/lmc/v2/display/action", action);
        return res ?? new DisplayPowerSnapshot { Ok = false, Supported = false, Error = "屏幕或电源指令发送失败" };
    }

    public async Task<ProcessSnapshot> GetProcessSnapshotAsync(
        string targetDeviceId,
        long sinceRev = 0,
        string sort = "cpu",
        string query = "",
        bool appsOnly = false,
        int limit = 80)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _processes.GetSnapshot(sinceRev, sort, query, appsOnly, limit));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ProcessSnapshot { Ok = false, Supported = false, Error = "设备离线或未找到地址" };
        var url = $"/api/lmc/v2/processes?sinceRev={sinceRev}&sort={Uri.EscapeDataString(sort)}&q={Uri.EscapeDataString(query)}&appsOnly={(appsOnly ? 1 : 0)}&limit={limit}";
        var res = await SendV2JsonAsync<ProcessSnapshot>(HttpMethod.Get, ip, port, url);
        return res ?? new ProcessSnapshot { Ok = false, Supported = false, Error = "该设备暂不支持任务管理器（请更新至 5.0-alpha.2）" };
    }

    public async Task<ProcessSnapshot> SendProcessActionAsync(string targetDeviceId, ProcessActionRequest action)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _processes.ExecuteAction(action, isRemote: false));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ProcessSnapshot { Ok = false, Supported = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<ProcessSnapshot>(HttpMethod.Post, ip, port, "/api/lmc/v2/processes/action", action);
        return res ?? new ProcessSnapshot { Ok = false, Supported = false, Error = "进程操作发送失败" };
    }

    public async Task<ToolsSnapshot> GetToolsSnapshotAsync(string targetDeviceId)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _tools.GetToolsSnapshot());
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ToolsSnapshot { Ok = false, Supported = false, Error = "设备离线或未找到地址" };
        var res = await SendV2JsonAsync<ToolsSnapshot>(HttpMethod.Get, ip, port, "/api/lmc/v2/tools");
        return res ?? new ToolsSnapshot { Ok = false, Supported = false, Error = "该设备暂不支持效率工具（请更新至 5.0-alpha.3）" };
    }

    public async Task<ClipboardSnapshot> GetRemoteClipboardAsync(string targetDeviceId)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _tools.GetClipboardSnapshot());
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ClipboardSnapshot { Ok = false, Supported = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<ClipboardSnapshot>(HttpMethod.Get, ip, port, "/api/lmc/v2/tools/clipboard");
        return res ?? new ClipboardSnapshot { Ok = false, Supported = false, Error = "读取对方剪贴板失败" };
    }

    public async Task<ClipboardSnapshot> PushClipboardAsync(string targetDeviceId, string text, bool auto = false)
    {
        var req = new ClipboardPushRequest
        {
            Text = text ?? "",
            Hash = WindowsToolsService.ComputeSha256(text ?? ""),
            SourceDeviceId = DeviceId,
            SourceAlias = DeviceName,
            Auto = auto
        };
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _tools.ApplyRemoteClipboard(req));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ClipboardSnapshot { Ok = false, Supported = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<ClipboardSnapshot>(HttpMethod.Post, ip, port, "/api/lmc/v2/tools/clipboard", req);
        return res ?? new ClipboardSnapshot { Ok = false, Supported = false, Error = "推送剪贴板失败" };
    }

    private async Task BroadcastAutoClipboardAsync(string text, string hash)
    {
        List<(string ip, int port)> targets;
        lock (_stateLock)
        {
            targets = _nearbyPeers.Values
                .Where(p => !string.IsNullOrEmpty(p.Ip) && p.ProtocolRev >= 4)
                .Select(p => (p.Ip, p.Port > 0 ? p.Port : DefaultPort))
                .ToList();
        }
        var req = new ClipboardPushRequest
        {
            Text = text,
            Hash = hash,
            SourceDeviceId = DeviceId,
            SourceAlias = DeviceName,
            Auto = true
        };
        foreach (var (ip, port) in targets)
            _ = SendV2JsonAsync<ClipboardSnapshot>(HttpMethod.Post, ip, port, "/api/lmc/v2/tools/clipboard", req);
    }

    public async Task<ToolActionResult> SendOpenUrlAsync(string targetDeviceId, string url)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _tools.OpenUrl(url));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ToolActionResult { Ok = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<ToolActionResult>(HttpMethod.Post, ip, port, "/api/lmc/v2/tools/open-url", new OpenUrlRequest { Url = url });
        return res ?? new ToolActionResult { Ok = false, Error = "发送网页链接失败" };
    }

    public async Task<ToolActionResult> RunQuickActionAsync(string targetDeviceId, string actionId)
    {
        if (targetDeviceId == DeviceId)
            return await Task.Run(() => _tools.RunQuickAction(actionId));
        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ToolActionResult { Ok = false, Error = "设备离线" };
        var res = await SendV2JsonAsync<ToolActionResult>(HttpMethod.Post, ip, port, "/api/lmc/v2/tools/actions/run", new ToolRunRequest { ActionId = actionId });
        return res ?? new ToolActionResult { Ok = false, Error = "触发快捷指令失败" };
    }

    public async Task<ToolActionResult> SendFileStreamAsync(string targetDeviceId, string localFilePath)
    {
        if (!File.Exists(localFilePath))
            return new ToolActionResult { Ok = false, Error = "未找到所选文件" };
        var info = new FileInfo(localFilePath);
        if (info.Length > WindowsToolsService.MaxReceiveFileBytes)
            return new ToolActionResult { Ok = false, Error = "文件超过 4GB 上限" };

        // Compute SHA-256 in 64 KB chunks without loading the file into RAM
        string shaHex;
        using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        using (var hfs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
        {
            var buf = new byte[65536];
            int n;
            while ((n = await hfs.ReadAsync(buf, _cts.Token)) > 0)
                hasher.AppendData(buf, 0, n);
            shaHex = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }

        if (targetDeviceId == DeviceId)
        {
            using var fs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            return await _tools.ReceiveFileStreamAsync(fs, Array.Empty<byte>(), 0, 0, info.Name, info.Length, shaHex, DeviceName, _cts.Token);
        }

        if (!TryResolvePeerEndpoint(targetDeviceId, out var ip, out var port))
            return new ToolActionResult { Ok = false, Error = "设备离线" };

        try
        {
            using var fs = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            using var content = new StreamContent(fs, 65536);
            content.Headers.ContentLength = info.Length;
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://{ip}:{port}/api/lmc/v2/tools/file") { Content = content };
            req.Headers.TryAddWithoutValidation(LeaseManager.ClientHeaderName, LeaseManager.ClientHeaderValue);
            req.Headers.TryAddWithoutValidation("X-LMC-Filename", Uri.EscapeDataString(info.Name));
            req.Headers.TryAddWithoutValidation("X-LMC-Sha256", shaHex);
            req.Headers.TryAddWithoutValidation("X-LMC-Sender", Uri.EscapeDataString(DeviceName));

            using var resp = await _uploadClient.SendAsync(req, HttpCompletionOption.ResponseContentRead, _cts.Token);
            var text = await resp.Content.ReadAsStringAsync(_cts.Token);
            var parsed = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<ToolActionResult>(text, ProtocolJson.Options);
            return parsed ?? new ToolActionResult { Ok = resp.IsSuccessStatusCode, Error = resp.IsSuccessStatusCode ? "" : $"上传失败 (HTTP {(int)resp.StatusCode})" };
        }
        catch (Exception ex)
        {
            return new ToolActionResult { Ok = false, Error = $"发送文件失败：{ex.Message}" };
        }
    }

    private static Dictionary<string, string> ParseQueryString(string path)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int qIdx = path.IndexOf('?');
        if (qIdx < 0 || qIdx + 1 >= path.Length) return map;
        foreach (var pair in path[(qIdx + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var k = Uri.UnescapeDataString(pair[..eq].Replace('+', ' '));
            var v = Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            map[k] = v;
        }
        return map;
    }

    // ==================== Unified Ingestion ====================

    private static string SourceKey(PlayerState p) =>
        string.IsNullOrWhiteSpace(p.SourceId)
            ? (p.AppName ?? "").Trim().ToLowerInvariant()
            : p.SourceId.Trim().ToLowerInvariant();

    private static PlayerState? FindPreviousSource(PlayerState incoming, DeviceRecord? existing)
    {
        if (existing == null) return null;
        var key = SourceKey(incoming);
        var matched = existing.Sources.FirstOrDefault(s => SourceKey(s) == key);
        if (matched != null) return matched;
        return SourceKey(existing.Player) == key ? existing.Player : null;
    }

    private static PlayerState ReanchorPlayer(PlayerState incoming, PlayerState? previous, long senderTs, long receivedAt)
    {
        var copy = incoming.Clone();
        copy.SourceId ??= "";
        copy.AppName ??= "";
        copy.Title ??= "";
        copy.Artist ??= "";
        var senderRef = senderTs > 0 ? senderTs : incoming.UpdatedAt;
        var posAtSend = incoming.LivePosition(senderRef);
        copy.Position = posAtSend;
        copy.UpdatedAt = receivedAt;

        if (previous != null
            && copy.IsPlaying && previous.IsPlaying
            && SourceKey(copy) == SourceKey(previous)
            && copy.Title == previous.Title
            && copy.Artist == previous.Artist
            && Math.Abs(copy.Duration - previous.Duration) < 0.5)
        {
            var expected = previous.LivePosition(receivedAt);
            if (Math.Abs(posAtSend - expected) < 1.0)
            {
                copy.Position = previous.Position;
                copy.UpdatedAt = previous.UpdatedAt;
            }
        }
        return copy;
    }

    private string? IngestAnnouncementJson(string json, string senderIp, bool replyIfAnnounce)
    {
        try
        {
            var pkt = JsonSerializer.Deserialize<DeviceAnnouncement>(json, ProtocolJson.Options);
            if (pkt == null || string.IsNullOrWhiteSpace(pkt.DeviceId) || pkt.DeviceId == DeviceId) return null;

            pkt.Platform ??= "windows";
            pkt.Alias ??= "";
            pkt.Ip ??= "";
            pkt.Subnet ??= "";
            pkt.LanName ??= "";
            pkt.Sources?.RemoveAll(source => source == null);

            if (pkt.PendingCommands != null)
            {
                foreach (var cmd in pkt.PendingCommands)
                    ExecuteIncomingCommand(cmd);
            }

            var now = ProtocolJson.NowMillis();
            var effIp = !string.IsNullOrEmpty(senderIp) && senderIp != "0.0.0.0" && senderIp != "127.0.0.1" ? senderIp : pkt.Ip;
            var effPort = pkt.Port > 0 ? pkt.Port : DefaultPort;

            bool isNew = false;
            lock (_stateLock)
            {
                var rawPlayer = pkt.Player ?? new PlayerState();
                if (_nearbyPeers.TryGetValue(pkt.DeviceId, out var existing))
                {
                    if (pkt.Ts > 0 && pkt.Ts < existing.LastPacketTs) return pkt.DeviceId;
                    var anchoredPlayer = ReanchorPlayer(rawPlayer, FindPreviousSource(rawPlayer, existing) ?? existing.Player, pkt.Ts, now);
                    var anchoredSources = (pkt.Sources != null && pkt.Sources.Count > 0)
                        ? pkt.Sources.Select(s => ReanchorPlayer(s, FindPreviousSource(s, existing), pkt.Ts, now)).ToList()
                        : new List<PlayerState>();
                    existing.Alias = string.IsNullOrWhiteSpace(pkt.Alias) ? existing.Alias : pkt.Alias;
                    existing.Platform = string.IsNullOrWhiteSpace(pkt.Platform) ? existing.Platform : pkt.Platform;
                    existing.LanName = pkt.LanName;
                    if (!string.IsNullOrEmpty(effIp)) existing.Ip = effIp;
                    existing.Port = effPort;
                    if (pkt.StreamPort is > 0) existing.StreamPort = pkt.StreamPort.Value;
                    existing.Subnet = pkt.Subnet;
                    existing.LastSeen = now;
                    existing.LastPacketTs = pkt.Ts;
                    existing.ProtocolRev = pkt.ProtocolRev ?? 3;
                    existing.Capabilities = pkt.Capabilities != null ? new List<string>(pkt.Capabilities) : new List<string>();
                    existing.Player = anchoredPlayer;
                    existing.Sources = anchoredSources;
                }
                else
                {
                    isNew = true;
                    var anchoredPlayer = ReanchorPlayer(rawPlayer, null, pkt.Ts, now);
                    var anchoredSources = (pkt.Sources != null && pkt.Sources.Count > 0)
                        ? pkt.Sources.Select(s => ReanchorPlayer(s, null, pkt.Ts, now)).ToList()
                        : new List<PlayerState>();
                    _nearbyPeers[pkt.DeviceId] = new DeviceRecord
                    {
                        DeviceId = pkt.DeviceId,
                        Alias = string.IsNullOrWhiteSpace(pkt.Alias) ? "设备" : pkt.Alias,
                        Platform = string.IsNullOrWhiteSpace(pkt.Platform) ? "windows" : pkt.Platform,
                        LanName = pkt.LanName,
                        Ip = effIp,
                        Subnet = pkt.Subnet,
                        Port = effPort,
                        StreamPort = pkt.StreamPort is > 0 ? pkt.StreamPort.Value : ScreenStreamProtocol.DefaultStreamPort,
                        LastSeen = now,
                        LastPacketTs = pkt.Ts,
                        ProtocolRev = pkt.ProtocolRev ?? 3,
                        Capabilities = pkt.Capabilities != null ? new List<string>(pkt.Capabilities) : new List<string>(),
                        Player = anchoredPlayer,
                        Sources = anchoredSources
                    };
                }
            }

            NotifyUpdated();

            // LocalSend rule: when receiving UDP announce=true (or a brand new peer), immediately register back over direct HTTP!
            if ((replyIfAnnounce && pkt.Announce || isNew) && !string.IsNullOrEmpty(effIp))
            {
                var replyJson = JsonSerializer.Serialize(BuildSelfAnnouncement(announce: false, forPeerId: pkt.DeviceId), ProtocolJson.Options);
                _ = RegisterWithPeerAsync(effIp, effPort, replyJson, useFastClient: false, _cts.Token);
            }

            return pkt.DeviceId;
        }
        catch
        {
            return null;
        }
    }

    private void HandleIncomingCommandJson(string json)
    {
        try
        {
            var cmd = JsonSerializer.Deserialize<CommandPacket>(json, ProtocolJson.Options);
            if (cmd != null) ExecuteIncomingCommand(cmd);
        }
        catch { }
    }

    private void ExecuteIncomingCommand(CommandPacket cmd)
    {
        if (string.IsNullOrEmpty(cmd.CmdId)) return;
        if (!string.IsNullOrEmpty(cmd.TargetDeviceId) && cmd.TargetDeviceId != DeviceId) return;
        if (!_executedCmdIds.TryAdd(cmd.CmdId, 1)) return;

        lock (_stateLock) { ApplyOptimisticToDevice(LocalPlayer, LocalSources, cmd.SourceId ?? "", cmd.Action, cmd.Position); }
        NotifyUpdated();
        _ = _media.ExecuteCommandAsync(cmd.Action, cmd.Position, cmd.SourceId);
        _ = SyncAllKnownPeersAsync();
    }

    private void PruneStalePeers()
    {
        var now = ProtocolJson.NowMillis();
        bool changed = false;
        lock (_stateLock)
        {
            var stale = _nearbyPeers.Where(kv => now - kv.Value.LastSeen > 20000).Select(kv => kv.Key).ToList();
            foreach (var id in stale)
            {
                _nearbyPeers.Remove(id);
                _pendingOutgoingCmds.Remove(id);
                changed = true;
            }
        }
        if (changed) NotifyUpdated();
    }

    private void NotifyUpdated() => StateUpdated?.Invoke();

    public void Dispose()
    {
        _cts.Cancel();
        _heartbeatTimer?.Dispose();
        _screenHost.Dispose();
        _tools.Dispose();
        _processes.Dispose();
        _displayPower.Dispose();
        _media.Dispose();
        try { _udpClient?.Close(); } catch { }
        try { _tcpListener?.Stop(); } catch { }
        _scanClient.Dispose();
        _syncClient.Dispose();
        _uploadClient.Dispose();
    }
}
