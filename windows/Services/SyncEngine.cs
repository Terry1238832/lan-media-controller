using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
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
    private readonly HttpClient _scanClient;
    private readonly HttpClient _syncClient;
    private readonly object _stateLock = new();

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
            var json = JsonSerializer.Serialize(new AppConfig { DeviceId = DeviceId, DeviceName = DeviceName }, ProtocolJson.Options);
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
        if (_tickCount % 12 == 0) RefreshNetworkInfo();
        PruneStalePeers();

        // Direct HTTP live state exchange with every discovered nearby device (every 1.5s)
        _ = SyncAllKnownPeersAsync();

        // Gentle multicast keep-alive every 4.5s
        if (_tickCount % 3 == 0)
            SendUdpAnnouncement(announce: false);

        // Background /24 refresh every ~24s to discover newly opened devices automatically
        if (_tickCount % 16 == 0)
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
            Announce = announce,
            DeviceId = DeviceId,
            Alias = alias,
            Platform = "windows",
            LanName = "",
            Ip = _localIp,
            Subnet = _localSubnet,
            Port = _httpPort,
            Ts = ProtocolJson.NowMillis(),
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

    private async Task HandleTcpClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 2000;
                client.SendTimeout = 2000;
                using var stream = client.GetStream();
                var buffer = new byte[32768];
                int totalRead = 0;
                int contentLength = 0;
                int headerEnd = -1;
                string requestLine = "";

                while (totalRead < buffer.Length)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
                    if (n <= 0) break;
                    totalRead += n;

                    if (headerEnd < 0)
                    {
                        var textSoFar = Encoding.UTF8.GetString(buffer, 0, totalRead);
                        int idx = textSoFar.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (idx >= 0)
                        {
                            var headerStr = textSoFar[..idx];
                            headerEnd = Encoding.UTF8.GetByteCount(headerStr) + 4;
                            var lines = headerStr.Split("\r\n");
                            if (lines.Length > 0) requestLine = lines[0];
                            foreach (var line in lines)
                            {
                                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                    int.TryParse(line["Content-Length:".Length..].Trim(), out contentLength);
                            }
                        }
                    }

                    if (headerEnd >= 0 && totalRead >= headerEnd + contentLength)
                        break;
                }

                var remoteIp = ((IPEndPoint?)client.Client.RemoteEndPoint)?.Address.ToString() ?? "";
                var body = (headerEnd >= 0 && totalRead > headerEnd)
                    ? Encoding.UTF8.GetString(buffer, headerEnd, totalRead - headerEnd)
                    : "";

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
                var respJson = JsonSerializer.Serialize(responseObj, ProtocolJson.Options);
                var respBytes = Encoding.UTF8.GetBytes(respJson);
                var header = Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {respBytes.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, ct);
                await stream.WriteAsync(respBytes, ct);
            }
            catch { }
        }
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
                    existing.Subnet = pkt.Subnet;
                    existing.LastSeen = now;
                    existing.LastPacketTs = pkt.Ts;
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
                        LastSeen = now,
                        LastPacketTs = pkt.Ts,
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
        _media.Dispose();
        try { _udpClient?.Close(); } catch { }
        try { _tcpListener?.Stop(); } catch { }
        _scanClient.Dispose();
        _syncClient.Dispose();
    }
}
