import Foundation
import Network
import CryptoKit
import Darwin

/// LocalSend-style pure LAN discovery & direct HTTP media control engine for macOS.
@MainActor
final class SyncEngine: ObservableObject {
    static let defaultPort: UInt16 = 53318
    static let multicastGroup = "224.0.0.167"

    @Published var deviceName: String
    @Published var displayedLanName: String = "正在检测局域网..."
    @Published var localIP: String = ""
    @Published var localPlayer: PlayerState = PlayerState()
    @Published var localSources: [PlayerState] = []
    @Published var nearbyPeers: [DeviceRecord] = []
    @Published var isScanning: Bool = false
    @Published var autoStartEnabled: Bool = AutoStartManager.isEnabled()
    @Published var allowRemotePower: Bool = true
    @Published var allowRemoteProcess: Bool = true
    @Published var allowRemoteScreen: Bool = true
    @Published var autoClipboardSync: Bool = false
    @Published var uiTick: Int64 = nowMillis()

    let deviceId: String
    static let localCapabilities: [String] = ["media", "audio", "display", "power", "processes", "tools", "screen"]

    private var localSubnet: String = ""
    private var resolvedRealSSID: String = ""
    private var broadcastAddresses: [String] = ["255.255.255.255"]
    private var httpPort: Int = Int(SyncEngine.defaultPort)

    private let mediaController = MacMediaController()
    private let leaseManager = ControlLeaseManager()
    private let audioController = MacAudioController()
    private let displayPowerController = MacDisplayPowerController()
    private let processService = MacProcessTelemetryService()
    nonisolated let toolsService = MacToolsService()
    private let screenHost = MacScreenStreamHost()
    // Keep blocking UDP recvfrom isolated from NWListener HTTP server and utility network sends.
    private let udpRecvQueue = DispatchQueue(label: "com.liangyu.lanmediacontroller.macudprecv", qos: .utility)
    private let httpQueue = DispatchQueue(label: "com.liangyu.lanmediacontroller.machttp", qos: .userInitiated)
    private let netQueue = DispatchQueue(label: "com.liangyu.lanmediacontroller.macnet", qos: .utility)

    private lazy var scanSession: URLSession = {
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 0.75
        cfg.timeoutIntervalForResource = 0.9
        cfg.httpMaximumConnectionsPerHost = 2
        return URLSession(configuration: cfg)
    }()

    private lazy var syncSession: URLSession = {
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 2.0
        cfg.timeoutIntervalForResource = 2.5
        return URLSession(configuration: cfg)
    }()

    private lazy var uploadSession: URLSession = {
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 120
        cfg.timeoutIntervalForResource = 600
        return URLSession(configuration: cfg)
    }()

    private var udpSocket: Int32 = -1
    private var udpRunning = false
    private var started = false
    private var httpListener: NWListener?
    private var heartbeatTimer: Timer?
    private var uiTickerTimer: Timer?
    private var foregroundUIActive = true
    private var tickCounter = 0

    private var peersById: [String: DeviceRecord] = [:]
    private var pendingOutgoingCmds: [String: [CommandPacket]] = [:]
    private var executedCmdIds: Set<String> = []
    private let startupMs: Int64 = nowMillis()

    init() {
        let defaults = UserDefaults.standard
        if let savedId = defaults.string(forKey: "lmc_v2_device_id"), !savedId.isEmpty {
            self.deviceId = savedId
        } else {
            let newId = "mac-" + UUID().uuidString.prefix(8).lowercased()
            defaults.set(newId, forKey: "lmc_v2_device_id")
            self.deviceId = newId
        }

        if let savedName = defaults.string(forKey: "lmc_v2_device_name"), !savedName.isEmpty {
            self.deviceName = savedName
        } else {
            self.deviceName = Host.current().localizedName ?? "Mac"
        }

        let remotePower = defaults.object(forKey: "lmc_v4_allow_remote_power") as? Bool ?? true
        self.allowRemotePower = remotePower
        self.displayPowerController.allowRemotePower = remotePower

        let remoteProcess = defaults.object(forKey: "lmc_v4_allow_remote_process") as? Bool ?? true
        self.allowRemoteProcess = remoteProcess
        self.processService.allowRemoteProcess = remoteProcess

        let remoteScreen = defaults.object(forKey: "lmc_v4_allow_remote_screen") as? Bool ?? true
        self.allowRemoteScreen = remoteScreen
        self.screenHost.allowRemoteScreen = remoteScreen

        let autoClip = defaults.object(forKey: "lmc_v4_auto_clipboard_sync") as? Bool ?? false
        self.autoClipboardSync = autoClip
        self.toolsService.setAutoClipboardSync(autoClip)

        let procSvc = self.processService
        self.leaseManager.onTopicActivationChanged = { topic, active in
            if topic == "processes" {
                procSvc.setLeaseActive(active)
            }
        }

        self.toolsService.onLocalClipboardChanged = { [weak self] text, hash in
            Task { @MainActor [weak self] in
                self?.broadcastAutoClipboard(text: text, hash: hash)
            }
        }
    }

    func start() {
        guard !started else { return }
        started = true
        AutoStartManager.refreshPathIfEnabled()
        autoStartEnabled = AutoStartManager.isEnabled()

        refreshNetworkInfo()
        startUDP()
        startHTTPServer(startingPort: Int(Self.defaultPort))
        screenHost.start(startingPort: ScreenStreamConst.defaultStreamPort)

        mediaController.onStateChanged = { [weak self] primary, sources in
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.localPlayer = primary
                self.localSources = sources
                self.syncAllKnownPeers()
            }
        }
        mediaController.start()

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
            self?.sendUdpAnnouncement(announce: true)
            self?.scanNearbyDevices()
        }

        heartbeatTimer?.invalidate()
        heartbeatTimer = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.onHeartbeatTick()
            }
        }

        setForegroundUIActive(foregroundUIActive)
    }

    func setForegroundUIActive(_ active: Bool) {
        foregroundUIActive = active
        uiTickerTimer?.invalidate()
        uiTickerTimer = nil
        guard started, active else { return }
        uiTick = nowMillis()
        let timer = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.uiTick = nowMillis()
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        uiTickerTimer = timer
    }

    func stop() {
        heartbeatTimer?.invalidate()
        uiTickerTimer?.invalidate()
        screenHost.stop()
        toolsService.setAutoClipboardSync(false)
        processService.setLeaseActive(false)
        displayPowerController.stop()
        mediaController.stop()
        httpListener?.cancel()
        udpRunning = false
        if udpSocket >= 0 {
            Darwin.close(udpSocket)
            udpSocket = -1
        }
    }

    func setAllowRemotePower(_ allowed: Bool) {
        allowRemotePower = allowed
        displayPowerController.allowRemotePower = allowed
        UserDefaults.standard.set(allowed, forKey: "lmc_v4_allow_remote_power")
    }

    func setAllowRemoteProcess(_ allowed: Bool) {
        allowRemoteProcess = allowed
        processService.allowRemoteProcess = allowed
        UserDefaults.standard.set(allowed, forKey: "lmc_v4_allow_remote_process")
    }

    func setAllowRemoteScreen(_ allowed: Bool) {
        allowRemoteScreen = allowed
        screenHost.allowRemoteScreen = allowed
        UserDefaults.standard.set(allowed, forKey: "lmc_v4_allow_remote_screen")
    }

    func resolveStreamEndpoint(targetDeviceId: String) -> (ip: String, port: Int)? {
        if targetDeviceId == deviceId {
            return ("127.0.0.1", Int(screenHost.actualPort))
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else { return nil }
        return (peer.ip, peer.streamPort > 0 ? peer.streamPort : Int(ScreenStreamConst.defaultStreamPort))
    }

    func setAutoClipboardSync(_ enabled: Bool) {
        autoClipboardSync = enabled
        toolsService.setAutoClipboardSync(enabled)
        UserDefaults.standard.set(enabled, forKey: "lmc_v4_auto_clipboard_sync")
    }

    func setAutoStart(_ enabled: Bool) {
        AutoStartManager.setEnabled(enabled)
        autoStartEnabled = AutoStartManager.isEnabled()
    }

    func saveDeviceName(_ name: String) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        deviceName = trimmed
        UserDefaults.standard.set(trimmed, forKey: "lmc_v2_device_name")
        sendUdpAnnouncement(announce: false)
        syncAllKnownPeers()
    }

    /// LocalSend-style discovery: UDP Multicast + Broadcast + parallel HTTP /24 subnet sweep.
    func scanNearbyDevices() {
        guard !isScanning else { return }
        isScanning = true
        refreshNetworkInfo()
        sendUdpAnnouncement(announce: true)

        Task { [weak self] in
            guard let self else { return }
            defer { Task { @MainActor in self.isScanning = false } }

            // Wait briefly if initial subnet snapshot is still resolving
            if self.localSubnet.isEmpty {
                try? await Task.sleep(nanoseconds: 250_000_000)
            }
            let subnet = self.localSubnet
            let selfIp = self.localIP
            guard !subnet.isEmpty else { return }

            let payloadData = (try? JSONEncoder().encode(self.buildSelfAnnouncement(announce: false, forPeerId: nil))) ?? Data()
            let ips = (1...254).map { "\(subnet).\($0)" }.filter { $0 != selfIp }

            // Sweep in batches of 42 concurrent probes (~1.2s total for full /24)
            let batchSize = 42
            for startIdx in stride(from: 0, to: ips.count, by: batchSize) {
                let endIdx = min(ips.count, startIdx + batchSize)
                let slice = ips[startIdx..<endIdx]
                await withTaskGroup(of: Void.self) { group in
                    for ip in slice {
                        group.addTask { [weak self] in
                            guard let self else { return }
                            _ = await self.registerWithPeer(ip: ip, port: Int(Self.defaultPort), body: payloadData, fast: true)
                        }
                    }
                }
            }
        }
    }

    func connectManualIP(_ rawIP: String) async -> Bool {
        let ip = rawIP.trimmingCharacters(in: .whitespacesAndNewlines)
        guard ip.split(separator: ".").count == 4 else { return false }
        guard let body = try? JSONEncoder().encode(buildSelfAnnouncement(announce: false, forPeerId: nil)) else { return false }
        for port in Int(Self.defaultPort)...(Int(Self.defaultPort) + 4) {
            if await registerWithPeer(ip: ip, port: port, body: body, fast: false) {
                return true
            }
        }
        return false
    }

    func sendCommand(to targetDeviceId: String, action: String, position: Double = 0, sourceId: String? = nil) {
        let sid = sourceId ?? ""
        if targetDeviceId == deviceId {
            applyOptimisticToDevice(primary: &localPlayer, sources: &localSources, sourceId: sid, action: action, position: position)
            mediaController.execute(action: action, position: position, sourceId: sid)
            syncAllKnownPeers()
            return
        }

        let cmd = CommandPacket(
            cmdId: "cmd-\(UUID().uuidString.prefix(8).lowercased())",
            targetDeviceId: targetDeviceId,
            sourceId: sid.isEmpty ? nil : sid,
            action: action,
            position: position,
            ts: nowMillis()
        )
        executedCmdIds.insert(cmd.cmdId)

        var peerIP = ""
        var peerPort = Int(Self.defaultPort)
        if var peer = peersById[targetDeviceId] {
            applyOptimisticToDevice(primary: &peer.player, sources: &peer.sources, sourceId: sid, action: action, position: position)
            peersById[targetDeviceId] = peer
            publishSortedPeers()
            peerIP = peer.ip
            peerPort = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        }

        guard !peerIP.isEmpty else { return }
        pendingOutgoingCmds[targetDeviceId, default: []].append(cmd)
        Task { [weak self] in
            guard let self else { return }
            let ok = await self.postCommandDirect(cmd: cmd, ip: peerIP, port: peerPort)
            if ok {
                self.pendingOutgoingCmds[targetDeviceId]?.removeAll { $0.cmdId == cmd.cmdId }
            }
        }
    }

    // MARK: - Heartbeat & Network Info

    private func onHeartbeatTick() {
        tickCounter += 1
        leaseManager.pruneExpired()
        if tickCounter % 12 == 0 { refreshNetworkInfo() }
        pruneStalePeers()

        let hasPeers = !peersById.isEmpty
        let hasPlaying = localPlayer.isPlaying || peersById.values.contains { $0.player.isPlaying || $0.sources.contains(where: \.isPlaying) }
        let hasLeases = leaseManager.hasAnyLease()

        if hasPeers && (hasPlaying || hasLeases || tickCounter % 2 == 0) {
            syncAllKnownPeers()
        }
        let announceStride = (hasPeers || hasLeases) ? 4 : 10 // 6s active, 15s idle
        if tickCounter % announceStride == 0 { sendUdpAnnouncement(announce: false) }
        // Rely on UDP multicast + direct HTTP; only fallback-sweep /24 every ~3 min if zero peers exist.
        if !hasPeers && tickCounter % 120 == 0 { scanNearbyDevices() }
    }

    private func syncAllKnownPeers() {
        let targets = peersById.values.filter { !$0.ip.isEmpty }.map { ($0.id, $0.ip, $0.port > 0 ? $0.port : Int(Self.defaultPort)) }
        guard !targets.isEmpty else { return }
        for (peerId, ip, port) in targets {
            guard let body = try? JSONEncoder().encode(buildSelfAnnouncement(announce: false, forPeerId: peerId)) else { continue }
            Task { [weak self] in
                _ = await self?.registerWithPeer(ip: ip, port: port, body: body, fast: false)
            }
        }
    }

    private func buildSelfAnnouncement(announce: Bool, forPeerId: String?) -> DeviceAnnouncement {
        var pending: [CommandPacket]? = nil
        if let pid = forPeerId, let list = pendingOutgoingCmds[pid], !list.isEmpty {
            pending = list
            pendingOutgoingCmds[pid] = []
        }
        return DeviceAnnouncement(
            v: 3,
            protocolRev: 4,
            announce: announce,
            deviceId: deviceId,
            alias: deviceName,
            platform: PlatformType.macos.rawValue,
            lanName: resolvedRealSSID,
            ip: localIP,
            subnet: localSubnet,
            port: httpPort,
            streamPort: Int(screenHost.actualPort),
            ts: nowMillis(),
            capabilities: Self.localCapabilities,
            player: localPlayer,
            sources: localSources.isEmpty ? nil : localSources,
            pendingCommands: pending
        )
    }

    private func refreshNetworkInfo() {
        netQueue.async { [weak self] in
            let snap = MacNetworkInfo.readSnapshot()
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.localIP = snap.ip
                self.localSubnet = snap.subnet
                self.broadcastAddresses = snap.broadcastAddresses
                if MacNetworkInfo.isValidSSID(snap.ssid) {
                    self.resolvedRealSSID = snap.ssid
                }
                self.updateDisplayedLanName()
            }
        }
    }

    private func updateDisplayedLanName() {
        if MacNetworkInfo.isValidSSID(resolvedRealSSID) {
            displayedLanName = resolvedRealSSID
        } else if !localIP.isEmpty {
            displayedLanName = "Wi-Fi · \(localIP)"
        } else {
            displayedLanName = "本地局域网"
        }
    }

    private func applyOptimisticToDevice(primary: inout PlayerState, sources: inout [PlayerState], sourceId: String, action: String, position: Double) {
        let key = sourceId.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if !key.isEmpty, let idx = sources.firstIndex(where: { $0.effectiveSourceId == key }) {
            applyOptimistic(player: &sources[idx], action: action, position: position)
            if primary.effectiveSourceId == key {
                applyOptimistic(player: &primary, action: action, position: position)
            }
            return
        }
        applyOptimistic(player: &primary, action: action, position: position)
    }

    private func applyOptimistic(player: inout PlayerState, action: String, position: Double) {
        let now = nowMillis()
        switch action {
        case "play":
            player.position = player.livePosition(nowMs: now)
            player.isPlaying = true
            player.updatedAt = now
        case "pause":
            player.position = player.livePosition(nowMs: now)
            player.isPlaying = false
            player.updatedAt = now
        case "toggle":
            player.position = player.livePosition(nowMs: now)
            player.isPlaying.toggle()
            player.updatedAt = now
        case "seek":
            player.position = max(0, position)
            player.isPlaying = true
            player.updatedAt = now
        case "next", "prev":
            player.position = 0
            player.isPlaying = true
            player.updatedAt = now
        default:
            break
        }
    }

    // MARK: - HTTP Client Helpers

    private func registerWithPeer(ip: String, port: Int, body: Data, fast: Bool) async -> Bool {
        guard let url = URL(string: "http://\(ip):\(port)/api/lmc/v1/register") else { return false }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.httpBody = body
        let session = fast ? scanSession : syncSession
        do {
            let (data, resp) = try await session.data(for: req)
            guard let httpResp = resp as? HTTPURLResponse, httpResp.statusCode == 200 else { return false }
            if !data.isEmpty {
                _ = ingestAnnouncement(data: data, senderIP: ip, replyIfAnnounce: false)
            }
            return true
        } catch {
            return false
        }
    }

    private func postCommandDirect(cmd: CommandPacket, ip: String, port: Int) async -> Bool {
        guard let url = URL(string: "http://\(ip):\(port)/api/lmc/v1/command"),
              let body = try? JSONEncoder().encode(cmd) else { return false }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.httpBody = body
        do {
            let (data, resp) = try await syncSession.data(for: req)
            guard let httpResp = resp as? HTTPURLResponse, httpResp.statusCode == 200 else { return false }
            if !data.isEmpty {
                _ = ingestAnnouncement(data: data, senderIP: ip, replyIfAnnounce: false)
            }
            return true
        } catch {
            return false
        }
    }

    // MARK: - UDP Multicast (224.0.0.167:53318) & Broadcast

    private func startUDP() {
        udpRecvQueue.async { [weak self] in
            guard let self else { return }
            let fd = Darwin.socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
            guard fd >= 0 else { return }

            var yes: Int32 = 1
            setsockopt(fd, SOL_SOCKET, SO_REUSEADDR, &yes, socklen_t(MemoryLayout<Int32>.size))
            setsockopt(fd, SOL_SOCKET, SO_REUSEPORT, &yes, socklen_t(MemoryLayout<Int32>.size))
            setsockopt(fd, SOL_SOCKET, SO_BROADCAST, &yes, socklen_t(MemoryLayout<Int32>.size))

            var bindAddr = sockaddr_in()
            bindAddr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
            bindAddr.sin_family = sa_family_t(AF_INET)
            bindAddr.sin_port = Self.defaultPort.bigEndian
            bindAddr.sin_addr = in_addr(s_addr: INADDR_ANY)

            let bindRes = withUnsafePointer(to: &bindAddr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    Darwin.bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
                }
            }
            if bindRes != 0 {
                Darwin.close(fd)
                return
            }

            var mreq = ip_mreq()
            inet_pton(AF_INET, Self.multicastGroup, &mreq.imr_multiaddr)
            mreq.imr_interface = in_addr(s_addr: INADDR_ANY)
            setsockopt(fd, IPPROTO_IP, IP_ADD_MEMBERSHIP, &mreq, socklen_t(MemoryLayout<ip_mreq>.size))

            self.udpSocket = fd
            self.udpRunning = true

            var buf = [UInt8](repeating: 0, count: 8192)
            while self.udpRunning {
                var srcAddr = sockaddr_in()
                var srcLen = socklen_t(MemoryLayout<sockaddr_in>.size)
                let n = withUnsafeMutablePointer(to: &srcAddr) {
                    $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                        Darwin.recvfrom(fd, &buf, buf.count, 0, $0, &srcLen)
                    }
                }
                if n > 0 {
                    let data = Data(buf[0..<n])
                    var ipBuf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
                    var addrCopy = srcAddr.sin_addr
                    inet_ntop(AF_INET, &addrCopy, &ipBuf, socklen_t(INET_ADDRSTRLEN))
                    let senderIP = String(cString: ipBuf)
                    Task { @MainActor [weak self] in
                        _ = self?.ingestAnnouncement(data: data, senderIP: senderIP, replyIfAnnounce: true)
                    }
                } else if !self.udpRunning {
                    break
                }
            }
        }
    }

    private func sendUdpAnnouncement(announce: Bool) {
        guard udpSocket >= 0,
              let data = try? JSONEncoder().encode(buildSelfAnnouncement(announce: announce, forPeerId: nil)) else { return }
        var targets = Set(broadcastAddresses)
        targets.insert(Self.multicastGroup)
        targets.insert("255.255.255.255")
        let fd = udpSocket
        netQueue.async {
            for host in targets {
                Self.sendUDPData(fd: fd, data: data, host: host, port: Self.defaultPort)
            }
        }
    }

    private nonisolated static func sendUDPData(fd: Int32, data: Data, host: String, port: UInt16) {
        var addr = sockaddr_in()
        addr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_port = port.bigEndian
        guard inet_pton(AF_INET, host, &addr.sin_addr) == 1 else { return }
        data.withUnsafeBytes { rawBuf in
            guard let ptr = rawBuf.baseAddress else { return }
            withUnsafePointer(to: &addr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { saPtr in
                    _ = Darwin.sendto(fd, ptr, data.count, 0, saPtr, socklen_t(MemoryLayout<sockaddr_in>.size))
                }
            }
        }
    }

    // MARK: - Direct LAN HTTP Server (NWListener on 53318..53322)

    private func startHTTPServer(startingPort: Int) {
        guard startingPort <= Int(Self.defaultPort) + 4,
              let nwPort = NWEndpoint.Port(rawValue: UInt16(startingPort)) else { return }
        do {
            let listener = try NWListener(using: .tcp, on: nwPort)
            listener.stateUpdateHandler = { [weak self, weak listener] state in
                if case .failed = state {
                    listener?.cancel()
                    Task { @MainActor [weak self] in
                        guard let self else { return }
                        self.httpListener = nil
                        let nextPort = startingPort < Int(Self.defaultPort) + 4 ? startingPort + 1 : Int(Self.defaultPort)
                        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { [weak self] in
                            guard let self, self.started, self.httpListener == nil else { return }
                            self.startHTTPServer(startingPort: nextPort)
                        }
                    }
                } else if case .ready = state {
                    Task { @MainActor [weak self] in
                        self?.httpPort = startingPort
                    }
                }
            }
            listener.newConnectionHandler = { [weak self] conn in
                self?.handleHTTPConnection(conn)
            }
            listener.start(queue: httpQueue)
            self.httpListener = listener
        } catch {
            startHTTPServer(startingPort: startingPort + 1)
        }
    }

    private nonisolated func handleHTTPConnection(_ conn: NWConnection) {
        conn.start(queue: httpQueue)
        receiveHTTPData(conn: conn, accumulated: Data())
    }

    private nonisolated func sendHTTPJsonResponse(conn: NWConnection, statusCode: Int, body: Data) {
        let statusText = statusCode == 200 ? "OK" : (statusCode == 400 ? "Bad Request" : (statusCode == 403 ? "Forbidden" : (statusCode == 404 ? "Not Found" : "Error")))
        let respHeader = "HTTP/1.1 \(statusCode) \(statusText)\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: \(body.count)\r\nConnection: close\r\n\r\n"
        var full = Data(respHeader.utf8)
        full.append(body)
        conn.send(content: full, completion: .contentProcessed { _ in conn.cancel() })
    }

    private nonisolated func extractRemoteIP(_ conn: NWConnection) -> String {
        var remoteIP = ""
        if case .hostPort(let host, _) = conn.endpoint {
            let rawHost = "\(host)"
            if let pct = rawHost.firstIndex(of: "%") {
                remoteIP = String(rawHost[..<pct])
            } else {
                remoteIP = rawHost
            }
            if remoteIP.hasPrefix("::ffff:") {
                remoteIP = String(remoteIP.dropFirst("::ffff:".count))
            }
        }
        return remoteIP
    }

    private nonisolated func receiveFileStreamChunks(conn: NWConnection, session: MacToolsService.StreamingFileSession) {
        if session.writtenBytes >= session.expectedLength {
            let res = toolsService.finalizeStreamingFile(session)
            let data = (try? JSONEncoder().encode(res)) ?? Data("{\"ok\":false}".utf8)
            sendHTTPJsonResponse(conn: conn, statusCode: res.ok ? 200 : 400, body: data)
            return
        }
        conn.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            guard let self else { session.abort(); conn.cancel(); return }
            if let data, !data.isEmpty {
                do {
                    try session.append(data)
                } catch {
                    session.abort()
                    let errObj = ToolActionResult(ok: false, error: "写入磁盘失败：\(error.localizedDescription)")
                    let body = (try? JSONEncoder().encode(errObj)) ?? Data("{\"ok\":false}".utf8)
                    self.sendHTTPJsonResponse(conn: conn, statusCode: 400, body: body)
                    return
                }
            }
            if session.writtenBytes >= session.expectedLength || isComplete || error != nil {
                let res = self.toolsService.finalizeStreamingFile(session)
                let body = (try? JSONEncoder().encode(res)) ?? Data("{\"ok\":false}".utf8)
                self.sendHTTPJsonResponse(conn: conn, statusCode: res.ok ? 200 : 400, body: body)
                return
            }
            self.receiveFileStreamChunks(conn: conn, session: session)
        }
    }

    private nonisolated func receiveHTTPData(conn: NWConnection, accumulated: Data) {
        conn.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, isComplete, error in
            guard let self else { conn.cancel(); return }
            var buffer = accumulated
            if let data { buffer.append(data) }

            let sepBytes = Data("\r\n\r\n".utf8)
            if let sep = buffer.range(of: sepBytes) {
                let headerData = buffer[..<sep.lowerBound]
                let initialBody = Data(buffer[sep.upperBound...])
                let headerPart = String(data: headerData, encoding: .utf8) ?? ""
                let headerLines = headerPart.split(separator: "\r\n")
                let requestLine = headerLines.first.map(String.init) ?? ""
                var expectedLen: Int64 = 0
                var headers: [String: String] = [:]
                for line in headerLines.dropFirst() {
                    if let colon = line.firstIndex(of: ":") {
                        let k = line[..<colon].trimmingCharacters(in: .whitespaces).lowercased()
                        let v = line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
                        headers[k] = v
                        if k == "content-length" { expectedLen = Int64(v) ?? 0 }
                    }
                }

                let remoteIP = self.extractRemoteIP(conn)
                let parts = requestLine.split(separator: " ")
                let method = parts.first.map { String($0).uppercased() } ?? "GET"
                let path = parts.count > 1 ? String(parts[1]) : "/"
                let route = path.split(separator: "?").first.map(String.init)?.lowercased() ?? ""

                // Dedicated 64 KB zero-RAM-spike streaming receiver for file uploads
                if method == "POST" && route == "/api/lmc/v2/tools/file" {
                    if !LanGuard.isPrivateLanAddress(remoteIP) {
                        self.sendHTTPJsonResponse(conn: conn, statusCode: 403, body: Data("{\"ok\":false,\"error\":\"仅允许局域网私网访问\"}".utf8))
                        return
                    }
                    if !LanGuard.hasValidClientHeader(headers) {
                        self.sendHTTPJsonResponse(conn: conn, statusCode: 403, body: Data("{\"ok\":false,\"error\":\"缺少合法客户端校验头\"}".utf8))
                        return
                    }
                    let rawName = (headers["x-lmc-filename"] ?? "received-file.bin").removingPercentEncoding ?? "received-file.bin"
                    let expectedSha = headers["x-lmc-sha256"] ?? ""
                    let senderAlias = (headers["x-lmc-sender"] ?? "").removingPercentEncoding ?? ""
                    let (session, initErr) = self.toolsService.beginStreamingFile(
                        rawFileName: rawName,
                        contentLength: expectedLen,
                        expectedSha256: expectedSha,
                        senderAlias: senderAlias
                    )
                    guard let sess = session else {
                        let errBody = (try? JSONEncoder().encode(initErr ?? ToolActionResult(ok: false, error: "初始化文件接收失败"))) ?? Data("{\"ok\":false}".utf8)
                        self.sendHTTPJsonResponse(conn: conn, statusCode: 400, body: errBody)
                        return
                    }
                    do {
                        if !initialBody.isEmpty { try sess.append(initialBody) }
                    } catch {
                        sess.abort()
                        let errBody = (try? JSONEncoder().encode(ToolActionResult(ok: false, error: "写入磁盘失败"))) ?? Data("{\"ok\":false}".utf8)
                        self.sendHTTPJsonResponse(conn: conn, statusCode: 400, body: errBody)
                        return
                    }
                    if sess.writtenBytes >= sess.expectedLength || isComplete || error != nil {
                        let res = self.toolsService.finalizeStreamingFile(sess)
                        let body = (try? JSONEncoder().encode(res)) ?? Data("{\"ok\":false}".utf8)
                        self.sendHTTPJsonResponse(conn: conn, statusCode: res.ok ? 200 : 400, body: body)
                    } else {
                        self.receiveFileStreamChunks(conn: conn, session: sess)
                    }
                    return
                }

                // Normal JSON body (up to 2 MB so large clipboard payloads never truncate)
                let cappedLen = min(Int(expectedLen), 2_097_152)
                if cappedLen > 0 && initialBody.count < cappedLen && !isComplete && error == nil && buffer.count < 2_200_000 {
                    self.receiveHTTPData(conn: conn, accumulated: buffer)
                    return
                }

                let bodyData = cappedLen > 0 && initialBody.count > cappedLen ? initialBody.prefix(cappedLen) : initialBody
                Task { @MainActor [weak self] in
                    guard let self else { conn.cancel(); return }
                    let statusCode: Int
                    let respBody: Data
                    if path.lowercased().hasPrefix("/api/lmc/v2/") {
                        (statusCode, respBody) = await self.handleV2HTTP(method: method, path: path, headers: headers, bodyData: bodyData, remoteIP: remoteIP)
                    } else {
                        var callerId: String? = nil
                        if requestLine.contains("/api/lmc/v1/command") {
                            if let cmd = try? JSONDecoder().decode(CommandPacket.self, from: bodyData) {
                                self.executeIncomingCommand(cmd)
                            }
                        } else if requestLine.contains("/api/lmc/v1/register") {
                            callerId = self.ingestAnnouncement(data: bodyData, senderIP: remoteIP, replyIfAnnounce: false)
                        }
                        let respObj = self.buildSelfAnnouncement(announce: false, forPeerId: callerId)
                        statusCode = 200
                        respBody = (try? JSONEncoder().encode(respObj)) ?? Data("{}".utf8)
                    }
                    self.sendHTTPJsonResponse(conn: conn, statusCode: statusCode, body: respBody)
                }
                return
            } else if !isComplete && error == nil && buffer.count < 32768 {
                self.receiveHTTPData(conn: conn, accumulated: buffer)
                return
            }
            conn.cancel()
        }
    }

    // MARK: - Protocol v4 Control Routes & Client RPCs

    private func handleV2HTTP(method: String, path: String, headers: [String: String], bodyData: Data, remoteIP: String) async -> (Int, Data) {
        if !LanGuard.isPrivateLanAddress(remoteIP) {
            return (403, Data("{\"ok\":false,\"error\":\"仅允许局域网私网访问\"}".utf8))
        }
        if !LanGuard.hasValidClientHeader(headers) {
            return (403, Data("{\"ok\":false,\"error\":\"缺少合法客户端校验头\"}".utf8))
        }
        let route = path.split(separator: "?").first.map(String.init)?.lowercased() ?? ""
        switch (method, route) {
        case ("POST", "/api/lmc/v2/lease"):
            let req = (try? JSONDecoder().decode(LeaseRequest.self, from: bodyData)) ?? LeaseRequest()
            let resp = leaseManager.renew(clientId: req.clientId, topics: req.topics, ttlMs: req.ttlMs)
            return (200, (try? JSONEncoder().encode(resp)) ?? Data("{\"ok\":true}".utf8))
        case ("DELETE", "/api/lmc/v2/lease"):
            let comps = URLComponents(string: "http://localhost" + path)
            var cid = comps?.queryItems?.first(where: { $0.name.lowercased() == "clientid" })?.value ?? ""
            if cid.isEmpty, let req = try? JSONDecoder().decode(LeaseRequest.self, from: bodyData) {
                cid = req.clientId
            }
            let resp = leaseManager.release(clientId: cid)
            return (200, (try? JSONEncoder().encode(resp)) ?? Data("{\"ok\":true}".utf8))
        case ("GET", "/api/lmc/v2/audio"):
            let audioCtrl = self.audioController
            let snap = await Task.detached(priority: .userInitiated) { audioCtrl.getSnapshot() }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("POST", "/api/lmc/v2/audio/action"):
            let req = (try? JSONDecoder().decode(AudioActionRequest.self, from: bodyData)) ?? AudioActionRequest(action: "")
            let audioCtrl = self.audioController
            let snap = await Task.detached(priority: .userInitiated) { audioCtrl.executeAction(req) }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("GET", "/api/lmc/v2/display"):
            let dispCtrl = self.displayPowerController
            let snap = await Task.detached(priority: .userInitiated) { dispCtrl.getSnapshot() }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("POST", "/api/lmc/v2/display/action"):
            let req = (try? JSONDecoder().decode(DisplayPowerActionRequest.self, from: bodyData)) ?? DisplayPowerActionRequest(action: "")
            let dispCtrl = self.displayPowerController
            let snap = await Task.detached(priority: .userInitiated) { dispCtrl.executeAction(req, isRemote: true) }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("GET", "/api/lmc/v2/processes"):
            let comps = URLComponents(string: "http://localhost" + path)
            var qp: [String: String] = [:]
            for item in comps?.queryItems ?? [] { qp[item.name.lowercased()] = item.value ?? "" }
            let sinceRev = Int64(qp["sincerev"] ?? "0") ?? 0
            let sort = qp["sort"] ?? "cpu"
            let q = qp["q"] ?? ""
            let appsOnly = (qp["appsonly"] ?? "0") == "1" || (qp["appsonly"] ?? "").lowercased() == "true"
            let limit = Int(qp["limit"] ?? "80") ?? 80
            let procSvc = self.processService
            let snap = await Task.detached(priority: .userInitiated) {
                procSvc.getSnapshot(sinceRev: sinceRev, sort: sort, query: q, appsOnly: appsOnly, limit: limit)
            }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("POST", "/api/lmc/v2/processes/action"):
            let req = (try? JSONDecoder().decode(ProcessActionRequest.self, from: bodyData)) ?? ProcessActionRequest(action: "")
            let procSvc = self.processService
            let snap = await Task.detached(priority: .userInitiated) { procSvc.executeAction(req, isRemote: true) }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("GET", "/api/lmc/v2/tools"):
            let svc = self.toolsService
            let snap = await Task.detached(priority: .userInitiated) { svc.getToolsSnapshot() }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("GET", "/api/lmc/v2/tools/clipboard"):
            let svc = self.toolsService
            let snap = await Task.detached(priority: .userInitiated) { svc.getClipboardSnapshot() }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("POST", "/api/lmc/v2/tools/clipboard"):
            let req = (try? JSONDecoder().decode(ClipboardPushRequest.self, from: bodyData)) ?? ClipboardPushRequest(text: "")
            let svc = self.toolsService
            let snap = await Task.detached(priority: .userInitiated) { svc.applyRemoteClipboard(req) }.value
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{}".utf8))
        case ("POST", "/api/lmc/v2/tools/open-url"):
            let req = (try? JSONDecoder().decode(OpenUrlRequest.self, from: bodyData)) ?? OpenUrlRequest(url: "")
            let svc = self.toolsService
            let res = await Task.detached(priority: .userInitiated) { svc.openUrl(req.url) }.value
            return (200, (try? JSONEncoder().encode(res)) ?? Data("{}".utf8))
        case ("POST", "/api/lmc/v2/tools/actions/run"):
            let req = (try? JSONDecoder().decode(ToolRunRequest.self, from: bodyData)) ?? ToolRunRequest(actionId: "")
            let svc = self.toolsService
            let res = await Task.detached(priority: .userInitiated) { svc.runQuickAction(req.actionId) }.value
            return (200, (try? JSONEncoder().encode(res)) ?? Data("{}".utf8))
        default:
            return (404, Data("{\"ok\":false,\"error\":\"未知控制接口\"}".utf8))
        }
    }

    private func sendV2Request<Req: Encodable, Res: Decodable>(method: String, ip: String, port: Int, path: String, payload: Req? = nil) async -> Res? {
        guard let url = URL(string: "http://\(ip):\(port)\(path)") else { return nil }
        var req = URLRequest(url: url)
        req.httpMethod = method
        req.setValue(ControlProtocol.clientHeaderValue, forHTTPHeaderField: ControlProtocol.clientHeaderName)
        if let payload {
            req.setValue("application/json", forHTTPHeaderField: "Content-Type")
            req.httpBody = try? JSONEncoder().encode(payload)
        }
        do {
            let (data, _) = try await syncSession.data(for: req)
            return try? JSONDecoder().decode(Res.self, from: data)
        } catch {
            return nil
        }
    }

    func renewLease(targetDeviceId: String, topics: [String]) async {
        if targetDeviceId == deviceId {
            _ = leaseManager.renew(clientId: deviceId, topics: topics)
            return
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else { return }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let _: LeaseResponse? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/lease", payload: LeaseRequest(clientId: deviceId, topics: topics))
    }

    func releaseLease(targetDeviceId: String) async {
        if targetDeviceId == deviceId {
            _ = leaseManager.release(clientId: deviceId)
            return
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else { return }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let enc = deviceId.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? deviceId
        let _: LeaseResponse? = await sendV2Request(method: "DELETE", ip: peer.ip, port: port, path: "/api/lmc/v2/lease?clientId=\(enc)", payload: Optional<LeaseRequest>.none)
    }

    func fetchAudioSnapshot(targetDeviceId: String) async -> AudioSnapshot {
        if targetDeviceId == deviceId {
            let ctrl = self.audioController
            return await Task.detached(priority: .userInitiated) { ctrl.getSnapshot() }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return AudioSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: AudioSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/audio", payload: Optional<LeaseRequest>.none)
        return res ?? AudioSnapshot(ok: false, error: "该设备暂不支持音频中控（请更新至 5.0）", supported: false)
    }

    func sendAudioAction(targetDeviceId: String, action: AudioActionRequest) async -> AudioSnapshot {
        if targetDeviceId == deviceId {
            let ctrl = self.audioController
            return await Task.detached(priority: .userInitiated) { ctrl.executeAction(action) }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return AudioSnapshot(ok: false, error: "设备离线", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: AudioSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/audio/action", payload: action)
        return res ?? AudioSnapshot(ok: false, error: "音频指令发送失败", supported: false)
    }

    func fetchDisplaySnapshot(targetDeviceId: String) async -> DisplayPowerSnapshot {
        if targetDeviceId == deviceId {
            let ctrl = self.displayPowerController
            return await Task.detached(priority: .userInitiated) { ctrl.getSnapshot() }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return DisplayPowerSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: DisplayPowerSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/display", payload: Optional<LeaseRequest>.none)
        return res ?? DisplayPowerSnapshot(ok: false, error: "该设备暂不支持屏幕与电源控制（请更新至 5.0）", supported: false)
    }

    func sendDisplayAction(targetDeviceId: String, action: DisplayPowerActionRequest) async -> DisplayPowerSnapshot {
        if targetDeviceId == deviceId {
            let ctrl = self.displayPowerController
            return await Task.detached(priority: .userInitiated) { ctrl.executeAction(action, isRemote: false) }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return DisplayPowerSnapshot(ok: false, error: "设备离线", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: DisplayPowerSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/display/action", payload: action)
        return res ?? DisplayPowerSnapshot(ok: false, error: "屏幕或电源指令发送失败", supported: false)
    }

    func fetchProcessSnapshot(
        targetDeviceId: String,
        sinceRev: Int64 = 0,
        sort: String = "cpu",
        query: String = "",
        appsOnly: Bool = false,
        limit: Int = 80
    ) async -> ProcessSnapshot {
        if targetDeviceId == deviceId {
            let svc = self.processService
            return await Task.detached(priority: .userInitiated) {
                svc.getSnapshot(sinceRev: sinceRev, sort: sort, query: query, appsOnly: appsOnly, limit: limit)
            }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ProcessSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        var comps = URLComponents()
        comps.path = "/api/lmc/v2/processes"
        comps.queryItems = [
            URLQueryItem(name: "sinceRev", value: String(sinceRev)),
            URLQueryItem(name: "sort", value: sort),
            URLQueryItem(name: "q", value: query),
            URLQueryItem(name: "appsOnly", value: appsOnly ? "1" : "0"),
            URLQueryItem(name: "limit", value: String(limit))
        ]
        let path = comps.string ?? "/api/lmc/v2/processes"
        let res: ProcessSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: path, payload: Optional<LeaseRequest>.none)
        return res ?? ProcessSnapshot(ok: false, error: "该设备暂不支持任务管理器（请更新至 5.0-alpha.2）", supported: false)
    }

    func sendProcessAction(targetDeviceId: String, action: ProcessActionRequest) async -> ProcessSnapshot {
        if targetDeviceId == deviceId {
            let svc = self.processService
            return await Task.detached(priority: .userInitiated) { svc.executeAction(action, isRemote: false) }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ProcessSnapshot(ok: false, error: "设备离线", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ProcessSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/processes/action", payload: action)
        return res ?? ProcessSnapshot(ok: false, error: "进程操作发送失败", supported: false)
    }

    func fetchToolsSnapshot(targetDeviceId: String) async -> ToolsSnapshot {
        if targetDeviceId == deviceId {
            let svc = self.toolsService
            return await Task.detached(priority: .userInitiated) { svc.getToolsSnapshot() }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolsSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ToolsSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/tools", payload: Optional<LeaseRequest>.none)
        return res ?? ToolsSnapshot(ok: false, error: "该设备暂不支持效率工具（请更新至 5.0-alpha.3）", supported: false)
    }

    func fetchRemoteClipboard(targetDeviceId: String) async -> ClipboardSnapshot {
        if targetDeviceId == deviceId {
            let svc = self.toolsService
            return await Task.detached(priority: .userInitiated) { svc.getClipboardSnapshot() }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ClipboardSnapshot(ok: false, error: "设备离线", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ClipboardSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/clipboard", payload: Optional<LeaseRequest>.none)
        return res ?? ClipboardSnapshot(ok: false, error: "读取对方剪贴板失败", supported: false)
    }

    func pushClipboard(targetDeviceId: String, text: String, auto: Bool = false) async -> ClipboardSnapshot {
        let req = ClipboardPushRequest(
            text: text,
            hash: MacToolsService.computeSha256(text),
            sourceDeviceId: deviceId,
            sourceAlias: deviceName,
            auto: auto
        )
        if targetDeviceId == deviceId {
            let svc = self.toolsService
            return await Task.detached(priority: .userInitiated) { svc.applyRemoteClipboard(req) }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ClipboardSnapshot(ok: false, error: "设备离线", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ClipboardSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/clipboard", payload: req)
        return res ?? ClipboardSnapshot(ok: false, error: "推送剪贴板失败", supported: false)
    }

    private func broadcastAutoClipboard(text: String, hash: String) {
        let req = ClipboardPushRequest(text: text, hash: hash, sourceDeviceId: deviceId, sourceAlias: deviceName, auto: true)
        for peer in peersById.values where !peer.ip.isEmpty && peer.protocolRev >= 4 {
            let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
            let ip = peer.ip
            Task { [weak self] in
                let _: ClipboardSnapshot? = await self?.sendV2Request(method: "POST", ip: ip, port: port, path: "/api/lmc/v2/tools/clipboard", payload: req)
            }
        }
    }

    func sendOpenUrl(targetDeviceId: String, url: String) async -> ToolActionResult {
        if targetDeviceId == deviceId {
            let svc = self.toolsService
            return await Task.detached(priority: .userInitiated) { svc.openUrl(url) }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolActionResult(ok: false, error: "设备离线")
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ToolActionResult? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/open-url", payload: OpenUrlRequest(url: url))
        return res ?? ToolActionResult(ok: false, error: "发送网址失败")
    }

    func runQuickAction(targetDeviceId: String, actionId: String) async -> ToolActionResult {
        if targetDeviceId == deviceId {
            let svc = self.toolsService
            return await Task.detached(priority: .userInitiated) { svc.runQuickAction(actionId) }.value
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolActionResult(ok: false, error: "设备离线")
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ToolActionResult? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/actions/run", payload: ToolRunRequest(actionId: actionId))
        return res ?? ToolActionResult(ok: false, error: "触发快捷指令失败")
    }

    func sendFile(targetDeviceId: String, fileURL: URL) async -> ToolActionResult {
        guard let attrs = try? FileManager.default.attributesOfItem(atPath: fileURL.path),
              let fileSize = (attrs[.size] as? NSNumber)?.int64Value else {
            return ToolActionResult(ok: false, error: "无法读取所选文件")
        }
        if fileSize > MacToolsService.maxReceiveFileBytes {
            return ToolActionResult(ok: false, error: "文件超过 4GB 单文件上限")
        }

        // Compute SHA-256 in 64 KB chunks without loading the file into RAM
        let shaHex = await Task.detached(priority: .utility) { () -> String in
            guard let fh = try? FileHandle(forReadingFrom: fileURL) else { return "" }
            defer { try? fh.close() }
            var hasher = SHA256()
            while true {
                let chunk = (try? fh.read(upToCount: 65536)) ?? Data()
                if chunk.isEmpty { break }
                hasher.update(data: chunk)
            }
            return hasher.finalize().map { String(format: "%02x", $0) }.joined()
        }.value

        if targetDeviceId == deviceId {
            let svc = self.toolsService
            let sender = self.deviceName
            return await Task.detached(priority: .userInitiated) {
                let (sess, err) = svc.beginStreamingFile(rawFileName: fileURL.lastPathComponent, contentLength: fileSize, expectedSha256: shaHex, senderAlias: sender)
                guard let sess else { return err ?? ToolActionResult(ok: false, error: "本地保存失败") }
                guard let fh = try? FileHandle(forReadingFrom: fileURL) else {
                    sess.abort()
                    return ToolActionResult(ok: false, error: "无法读取源文件")
                }
                defer { try? fh.close() }
                while true {
                    let chunk = (try? fh.read(upToCount: 65536)) ?? Data()
                    if chunk.isEmpty { break }
                    do { try sess.append(chunk) } catch { sess.abort(); return ToolActionResult(ok: false, error: "写入失败") }
                }
                return svc.finalizeStreamingFile(sess)
            }.value
        }

        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolActionResult(ok: false, error: "设备离线")
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        guard let url = URL(string: "http://\(peer.ip):\(port)/api/lmc/v2/tools/file") else {
            return ToolActionResult(ok: false, error: "无效的目标地址")
        }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.setValue(ControlProtocol.clientHeaderValue, forHTTPHeaderField: ControlProtocol.clientHeaderName)
        req.setValue("application/octet-stream", forHTTPHeaderField: "Content-Type")
        req.setValue(String(fileSize), forHTTPHeaderField: "Content-Length")
        req.setValue(fileURL.lastPathComponent.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? "file.bin", forHTTPHeaderField: "X-LMC-Filename")
        req.setValue(shaHex, forHTTPHeaderField: "X-LMC-Sha256")
        req.setValue(deviceName.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? "Mac", forHTTPHeaderField: "X-LMC-Sender")

        do {
            let (data, _) = try await uploadSession.upload(for: req, fromFile: fileURL)
            if let parsed = try? JSONDecoder().decode(ToolActionResult.self, from: data) {
                return parsed
            }
            return ToolActionResult(ok: true, message: "已发送文件：\(fileURL.lastPathComponent)", sizeBytes: fileSize)
        } catch {
            return ToolActionResult(ok: false, error: "发送文件失败：\(error.localizedDescription)")
        }
    }

    // MARK: - Unified Ingestion

    private func findPreviousSource(_ incoming: PlayerState, in existing: DeviceRecord?) -> PlayerState? {
        guard let existing else { return nil }
        let key = incoming.effectiveSourceId
        if let matched = existing.sources.first(where: { $0.effectiveSourceId == key }) {
            return matched
        }
        return existing.player.effectiveSourceId == key ? existing.player : nil
    }

    private func reanchorPlayer(_ incoming: PlayerState, previous: PlayerState?, senderTs: Int64, receivedAt: Int64) -> PlayerState {
        var out = incoming
        let senderRef = senderTs > 0 ? senderTs : incoming.updatedAt
        let posAtSend = incoming.livePosition(nowMs: senderRef)
        out.position = posAtSend
        out.updatedAt = receivedAt

        if let prev = previous,
           out.isPlaying, prev.isPlaying,
           out.effectiveSourceId == prev.effectiveSourceId,
           out.title == prev.title,
           out.artist == prev.artist,
           abs(out.duration - prev.duration) < 0.5 {
            let expected = prev.livePosition(nowMs: receivedAt)
            if abs(posAtSend - expected) < 1.0 {
                out.position = prev.position
                out.updatedAt = prev.updatedAt
            }
        }
        return out
    }

    private func ingestAnnouncement(data: Data, senderIP: String, replyIfAnnounce: Bool) -> String? {
        guard let pkt = try? JSONDecoder().decode(DeviceAnnouncement.self, from: data) else { return nil }
        guard !pkt.deviceId.isEmpty && pkt.deviceId != deviceId else { return nil }

        if !MacNetworkInfo.isValidSSID(resolvedRealSSID)
            && !localSubnet.isEmpty && pkt.subnet == localSubnet
            && MacNetworkInfo.isValidSSID(pkt.lanName) {
            resolvedRealSSID = pkt.lanName
            updateDisplayedLanName()
        }

        if let pending = pkt.pendingCommands {
            for cmd in pending { executeIncomingCommand(cmd) }
        }

        let now = nowMillis()
        let effIP = (!senderIP.isEmpty && senderIP != "0.0.0.0" && senderIP != "127.0.0.1") ? senderIP : pkt.ip
        let effPort = pkt.port > 0 ? pkt.port : Int(Self.defaultPort)

        let isNew = peersById[pkt.deviceId] == nil
        if let existing = peersById[pkt.deviceId] {
            if pkt.ts > 0 && pkt.ts < existing.lastPacketTs { return pkt.deviceId }
            let anchoredPlayer = reanchorPlayer(pkt.player, previous: findPreviousSource(pkt.player, in: existing) ?? existing.player, senderTs: pkt.ts, receivedAt: now)
            let anchoredSources = (pkt.sources ?? []).map { src in
                reanchorPlayer(src, previous: findPreviousSource(src, in: existing), senderTs: pkt.ts, receivedAt: now)
            }
            peersById[pkt.deviceId] = DeviceRecord(
                id: pkt.deviceId,
                alias: pkt.alias.isEmpty ? existing.alias : pkt.alias,
                platform: PlatformType(rawValue: pkt.platform) ?? existing.platform,
                lanName: pkt.lanName,
                ip: effIP.isEmpty ? existing.ip : effIP,
                subnet: pkt.subnet,
                port: effPort,
                streamPort: pkt.streamPort ?? existing.streamPort,
                lastSeen: now,
                lastPacketTs: pkt.ts,
                protocolRev: pkt.protocolRev ?? 3,
                capabilities: pkt.capabilities ?? [],
                player: anchoredPlayer,
                sources: anchoredSources
            )
        } else {
            let anchoredPlayer = reanchorPlayer(pkt.player, previous: nil, senderTs: pkt.ts, receivedAt: now)
            let anchoredSources = (pkt.sources ?? []).map { src in
                reanchorPlayer(src, previous: nil, senderTs: pkt.ts, receivedAt: now)
            }
            peersById[pkt.deviceId] = DeviceRecord(
                id: pkt.deviceId,
                alias: pkt.alias.isEmpty ? "设备" : pkt.alias,
                platform: PlatformType(rawValue: pkt.platform) ?? .windows,
                lanName: pkt.lanName,
                ip: effIP,
                subnet: pkt.subnet,
                port: effPort,
                streamPort: pkt.streamPort ?? Int(ScreenStreamConst.defaultStreamPort),
                lastSeen: now,
                lastPacketTs: pkt.ts,
                protocolRev: pkt.protocolRev ?? 3,
                capabilities: pkt.capabilities ?? [],
                player: anchoredPlayer,
                sources: anchoredSources
            )
        }
        publishSortedPeers()

        if ((replyIfAnnounce && pkt.announce) || isNew) && !effIP.isEmpty {
            if let body = try? JSONEncoder().encode(buildSelfAnnouncement(announce: false, forPeerId: pkt.deviceId)) {
                Task { [weak self] in
                    _ = await self?.registerWithPeer(ip: effIP, port: effPort, body: body, fast: false)
                }
            }
        }
        return pkt.deviceId
    }

    private func executeIncomingCommand(_ cmd: CommandPacket) {
        guard !cmd.cmdId.isEmpty else { return }
        guard cmd.targetDeviceId.isEmpty || cmd.targetDeviceId == deviceId else { return }
        guard !executedCmdIds.contains(cmd.cmdId) else { return }
        executedCmdIds.insert(cmd.cmdId)

        let sid = cmd.sourceId ?? ""
        applyOptimisticToDevice(primary: &localPlayer, sources: &localSources, sourceId: sid, action: cmd.action, position: cmd.position)
        mediaController.execute(action: cmd.action, position: cmd.position, sourceId: sid)
        syncAllKnownPeers()
    }

    private func pruneStalePeers() {
        let now = nowMillis()
        let before = peersById.count
        peersById = peersById.filter { now - $0.value.lastSeen < 20_000 }
        if peersById.count != before { publishSortedPeers() }
    }

    private func publishSortedPeers() {
        nearbyPeers = peersById.values.sorted { $0.alias.localizedCompare($1.alias) == .orderedAscending }
    }
}
