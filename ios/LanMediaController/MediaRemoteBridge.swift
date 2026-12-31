import Foundation
import AVFoundation
import MediaPlayer
import Network
import UIKit
import CryptoKit
import Darwin

// MARK: - Unified LMC v3.0 LocalSend-Style Models (Byte-for-byte compatible with macOS / Windows / Android)

enum IOSPlatformType: String, Codable {
    case windows, macos, ios, android

    var displayName: String {
        switch self {
        case .windows: return "Windows"
        case .macos: return "macOS"
        case .ios: return "iOS"
        case .android: return "Android"
        }
    }
}

struct IOSPlayerState: Codable, Equatable {
    var sourceId: String? = nil
    var appName: String = ""
    var title: String = ""
    var artist: String = ""
    var isPlaying: Bool = false
    var position: Double = 0
    var duration: Double = 0
    var hasMedia: Bool = false
    var updatedAt: Int64 = iosNowMillis()

    var effectiveSourceId: String {
        let s = (sourceId ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        return s.isEmpty ? appName.lowercased() : s.lowercased()
    }

    func livePosition(nowMs: Int64) -> Double {
        guard hasMedia || duration > 0 else { return 0 }
        let base = max(0, position)
        guard isPlaying else { return duration > 0 ? min(duration, base) : base }
        let cur = base + max(0, Double(nowMs - updatedAt) / 1000.0)
        return duration > 0 ? min(duration, cur) : cur
    }

    var displayTrackLine: String {
        if !hasMedia && title.isEmpty && appName.isEmpty { return "暂无正在播放的媒体" }
        var main = title
        if !artist.isEmpty { main = main.isEmpty ? artist : "\(main) - \(artist)" }
        return main.isEmpty ? (isPlaying ? "正在播放" : "已暂停") : main
    }
}

struct IOSCommandPacket: Codable, Equatable {
    var v: Int = 3
    var cmdId: String
    var targetDeviceId: String
    var sourceId: String? = nil
    var action: String
    var position: Double
    var ts: Int64
}

struct IOSDeviceAnnouncement: Codable {
    var v: Int = 3
    var protocolRev: Int? = nil
    var announce: Bool = false
    var deviceId: String
    var alias: String
    var platform: String
    var lanName: String
    var ip: String
    var subnet: String
    var port: Int
    var streamPort: Int? = nil
    var ts: Int64
    var capabilities: [String]? = nil
    var player: IOSPlayerState
    var sources: [IOSPlayerState]? = nil
    var pendingCommands: [IOSCommandPacket]?
}

struct IOSDeviceRecord: Identifiable, Equatable {
    var id: String
    var alias: String
    var platform: IOSPlatformType
    var lanName: String
    var ip: String
    var subnet: String
    var port: Int
    var streamPort: Int = 53319
    var lastSeen: Int64
    var lastPacketTs: Int64
    var protocolRev: Int = 3
    var capabilities: [String] = []
    var player: IOSPlayerState
    var sources: [IOSPlayerState] = []
}

func iosNowMillis() -> Int64 {
    Int64(Date().timeIntervalSince1970 * 1000)
}

func iosFormatSeconds(_ seconds: Double) -> String {
    let clamped = max(0, Int(seconds.rounded(.down)))
    let h = clamped / 3600
    let m = (clamped % 3600) / 60
    let s = clamped % 60
    return h > 0 ? String(format: "%d:%02d:%02d", h, m, s) : String(format: "%02d:%02d", m, s)
}

// MARK: - Dynamic MediaRemote Protocol (used if device has entitlements; safely no-ops on sandboxed iOS)

@objc private protocol MRDynamicObjC {
    @objc optional func localIsPlaying() -> Bool
    @objc optional func localNowPlayingItem() -> AnyObject?
    @objc optional func localNowPlayingPlayerPath() -> AnyObject?
    @objc optional func metadata() -> AnyObject?
    @objc optional func title() -> NSString?
    @objc optional func trackArtistName() -> NSString?
    @objc optional func duration() -> Double
    @objc optional func elapsedTime() -> Double
    @objc optional func calculatedPlaybackPosition() -> Double
    @objc optional func client() -> AnyObject?
    @objc optional func displayName() -> NSString?
    @objc optional func bundleIdentifier() -> NSString?
}

// MARK: - iOS Local Media Detector & Controller (Apple Music + 喜马拉雅 / 外部音频 + 后台保活)

final class IOSLocalMediaController {
    private typealias MRSendCmdFunc = @convention(c) (UInt32, UnsafeMutableRawPointer?) -> Bool
    private typealias MRSetElapsedFunc = @convention(c) (Double) -> Void

    private var sendCmdPtr: MRSendCmdFunc?
    private var setElapsedPtr: MRSetElapsedFunc?

    private var silentKeepAlivePlayer: AVAudioPlayer?
    private var pulsePlayer: AVAudioPlayer?
    private var holdingExclusiveInterrupt = false
    private var preferSpokenInterrupt = false
    private var everSawExternalAudio = false
    private var externalAudioRunning = false
    private var externalElapsedAnchor: Double = 0
    private var externalUpdatedAt: Int64 = iosNowMillis()
    private var ximalayaInstalled = false
    private var controlHint: String? = nil
    private var controlHintExpiresAt: Int64 = 0

    var onStateChanged: ((IOSPlayerState) -> Void)?

    init() {
        loadOptionalMediaRemote()
        configurePassiveKeepAliveSession()
        if let url = URL(string: "iting://") {
            ximalayaInstalled = UIApplication.shared.canOpenURL(url)
        }
        NotificationCenter.default.addObserver(
            self,
            selector: #selector(handleSecondaryAudioHint(_:)),
            name: AVAudioSession.silenceSecondaryAudioHintNotification,
            object: nil
        )
        NotificationCenter.default.addObserver(
            self,
            selector: #selector(handleAudioInterruption(_:)),
            name: AVAudioSession.interruptionNotification,
            object: nil
        )
    }

    deinit {
        pulsePlayer?.stop()
        silentKeepAlivePlayer?.stop()
        NotificationCenter.default.removeObserver(self)
    }

    private func loadOptionalMediaRemote() {
        guard let handle = dlopen("/System/Library/PrivateFrameworks/MediaRemote.framework/MediaRemote", RTLD_NOW) else {
            return
        }
        if let sym = dlsym(handle, "MRMediaRemoteSendCommand") {
            sendCmdPtr = unsafeBitCast(sym, to: MRSendCmdFunc.self)
        }
        if let sym = dlsym(handle, "MRMediaRemoteSetElapsedTime") {
            setElapsedPtr = unsafeBitCast(sym, to: MRSetElapsedFunc.self)
        }
    }

    private func configurePassiveKeepAliveSession() {
        let session = AVAudioSession.sharedInstance()
        do {
            try session.setCategory(.playback, mode: .default, options: [.mixWithOthers])
            try session.setActive(true)
            startSilentKeepAliveIfNeeded()
        } catch {
            try? session.setCategory(.ambient, mode: .default, options: [.mixWithOthers])
            try? session.setActive(true)
        }
    }

    private func startSilentKeepAliveIfNeeded() {
        if let p = silentKeepAlivePlayer, p.isPlaying { return }
        let wavData = Self.makeSilentWavData(durationSeconds: 1)
        if let player = try? AVAudioPlayer(data: wavData) {
            player.numberOfLoops = -1
            // PCM payload is strictly all-zero samples (inaudible); keep gain at 1.0 so CoreAudio never skips routing assertion.
            player.volume = 1.0
            player.prepareToPlay()
            player.play()
            silentKeepAlivePlayer = player
        }
    }

    private func triggerSilentAudioPulse() {
        let wavData = Self.makeSilentWavData(durationSeconds: 1)
        if let player = try? AVAudioPlayer(data: wavData) {
            player.numberOfLoops = 0
            player.volume = 1.0
            player.prepareToPlay()
            player.play()
            pulsePlayer = player
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { [weak self, weak player] in
                player?.stop()
                if self?.pulsePlayer === player {
                    self?.pulsePlayer = nil
                }
            }
        }
    }

    func ensureKeepAliveOnForeground() {
        controlHint = nil
        if !holdingExclusiveInterrupt {
            configurePassiveKeepAliveSession()
        } else {
            startSilentKeepAliveIfNeeded()
        }
    }

    private func isOtherAudioCurrentlyPlaying() -> Bool {
        let session = AVAudioSession.sharedInstance()
        return session.isOtherAudioPlaying || session.secondaryAudioShouldBeSilencedHint
    }

    private static func makeSilentWavData(durationSeconds: UInt32 = 1) -> Data {
        let sampleRate: UInt32 = 8000
        let numSamples: UInt32 = sampleRate * max(1, durationSeconds)
        let dataSize: UInt32 = numSamples * 2
        let fileSize: UInt32 = 36 + dataSize
        var d = Data()
        d.append(contentsOf: "RIFF".utf8)
        d.append(contentsOf: withUnsafeBytes(of: fileSize.littleEndian) { Array($0) })
        d.append(contentsOf: "WAVE".utf8)
        d.append(contentsOf: "fmt ".utf8)
        d.append(contentsOf: withUnsafeBytes(of: UInt32(16).littleEndian) { Array($0) })
        d.append(contentsOf: withUnsafeBytes(of: UInt16(1).littleEndian) { Array($0) })
        d.append(contentsOf: withUnsafeBytes(of: UInt16(1).littleEndian) { Array($0) })
        d.append(contentsOf: withUnsafeBytes(of: sampleRate.littleEndian) { Array($0) })
        d.append(contentsOf: withUnsafeBytes(of: (sampleRate * 2).littleEndian) { Array($0) })
        d.append(contentsOf: withUnsafeBytes(of: UInt16(2).littleEndian) { Array($0) })
        d.append(contentsOf: withUnsafeBytes(of: UInt16(16).littleEndian) { Array($0) })
        d.append(contentsOf: "data".utf8)
        d.append(contentsOf: withUnsafeBytes(of: dataSize.littleEndian) { Array($0) })
        d.append(Data(count: Int(dataSize)))
        return d
    }

    @objc private func handleSecondaryAudioHint(_ note: Notification) {
        DispatchQueue.main.async { [weak self] in
            self?.pollAndEmit()
        }
    }

    @objc private func handleAudioInterruption(_ note: Notification) {
        guard let rawType = note.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
              let type = AVAudioSession.InterruptionType(rawValue: rawType) else { return }
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            switch type {
            case .began:
                // Another app reclaimed playback (e.g. user pressed Play inside Ximalaya).
                self.holdingExclusiveInterrupt = false
                self.pollAndEmit()
            case .ended:
                if !self.holdingExclusiveInterrupt {
                    self.configurePassiveKeepAliveSession()
                }
                self.pollAndEmit()
            @unknown default:
                break
            }
        }
    }

    func pollAndEmit() {
        onStateChanged?(readCurrentState())
    }

    func readCurrentState() -> IOSPlayerState {
        let now = iosNowMillis()
        let session = AVAudioSession.sharedInstance()
        let otherPlaying = session.isOtherAudioPlaying || session.secondaryAudioShouldBeSilencedHint

        let mp = MPMusicPlayerController.systemMusicPlayer
        if let item = mp.nowPlayingItem, (mp.playbackState == .playing || !otherPlaying) {
            let isPlaying = mp.playbackState == .playing
            if isPlaying || (!everSawExternalAudio && !otherPlaying) {
                return IOSPlayerState(
                    appName: "Apple Music",
                    title: (item.title ?? "").trimmingCharacters(in: .whitespacesAndNewlines),
                    artist: (item.artist ?? "").trimmingCharacters(in: .whitespacesAndNewlines),
                    isPlaying: isPlaying,
                    position: max(0, mp.currentPlaybackTime),
                    duration: max(0, item.playbackDuration),
                    hasMedia: true,
                    updatedAt: now
                )
            }
        }

        if let mrState = probeEntitledMediaRemote(nowMs: now) {
            return mrState
        }

        if otherPlaying {
            holdingExclusiveInterrupt = false
            everSawExternalAudio = true
            if !externalAudioRunning {
                externalAudioRunning = true
                externalUpdatedAt = now
            }
            let appLabel = ximalayaInstalled ? "喜马拉雅 / 外部音频" : "外部音频"
            let artistLine = (controlHint != nil && now < controlHintExpiresAt)
                ? (controlHint ?? "iOS 沙盒仅允许检测播放状态与暂停恢复")
                : "iOS 沙盒仅允许检测播放状态与暂停恢复"
            return IOSPlayerState(
                appName: appLabel,
                title: "正在播放音频",
                artist: artistLine,
                isPlaying: true,
                position: externalElapsedAnchor,
                duration: 0,
                hasMedia: true,
                updatedAt: externalUpdatedAt
            )
        } else if everSawExternalAudio || holdingExclusiveInterrupt {
            controlHint = nil
            if externalAudioRunning {
                let delta = max(0, Double(now - externalUpdatedAt) / 1000.0)
                externalElapsedAnchor += delta
                externalAudioRunning = false
                externalUpdatedAt = now
            }
            let appLabel = ximalayaInstalled ? "喜马拉雅 / 外部音频" : "外部音频"
            return IOSPlayerState(
                appName: appLabel,
                title: "音频已暂停",
                artist: holdingExclusiveInterrupt ? "点击播放可尝试恢复" : "",
                isPlaying: false,
                position: externalElapsedAnchor,
                duration: 0,
                hasMedia: true,
                updatedAt: now
            )
        }

        return IOSPlayerState(hasMedia: false, updatedAt: now)
    }

    private func sendPrivateMediaRemoteCommandAsync(_ cmd: UInt32) {
        guard let fn = sendCmdPtr else { return }
        DispatchQueue.global(qos: .userInitiated).async {
            _ = fn(cmd, nil)
        }
    }

    private func sendPrivateElapsedTimeAsync(_ seconds: Double) {
        guard let fn = setElapsedPtr else { return }
        DispatchQueue.global(qos: .userInitiated).async {
            fn(seconds)
        }
    }

    func executeCommand(action: String, position: Double = 0) {
        let mp = MPMusicPlayerController.systemMusicPlayer
        let otherPlaying = isOtherAudioCurrentlyPlaying()

        // Note: while Apple Music itself is playing, AVAudioSession.isOtherAudioPlaying is also true.
        if mp.nowPlayingItem != nil && (mp.playbackState == .playing || (!otherPlaying && !holdingExclusiveInterrupt)) {
            switch action {
            case "play": mp.play()
            case "pause": mp.pause()
            case "toggle": mp.playbackState == .playing ? mp.pause() : mp.play()
            case "prev": mp.skipToPreviousItem()
            case "next": mp.skipToNextItem()
            case "seek":
                mp.currentPlaybackTime = max(0, position)
                mp.play()
            default: break
            }
            pollAndEmit()
            return
        }

        switch action {
        case "pause":
            interruptExternalAudioToPause()
            sendPrivateMediaRemoteCommandAsync(1)
        case "play":
            releaseInterruptToResumeExternalAudio()
            sendPrivateMediaRemoteCommandAsync(0)
        case "toggle":
            if otherPlaying {
                interruptExternalAudioToPause()
                sendPrivateMediaRemoteCommandAsync(1)
            } else {
                releaseInterruptToResumeExternalAudio()
                sendPrivateMediaRemoteCommandAsync(0)
            }
        case "prev":
            sendPrivateMediaRemoteCommandAsync(5)
        case "next":
            sendPrivateMediaRemoteCommandAsync(4)
        case "seek":
            sendPrivateElapsedTimeAsync(max(0, position))
            sendPrivateMediaRemoteCommandAsync(0)
            if holdingExclusiveInterrupt {
                releaseInterruptToResumeExternalAudio()
            }
        default:
            break
        }

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25) { [weak self] in
            self?.pollAndEmit()
        }
    }

    private func activateExclusivePlayback(spokenOnly: Bool) -> Bool {
        let session = AVAudioSession.sharedInstance()
        do {
            if spokenOnly {
                try session.setCategory(.playback, mode: .spokenAudio, options: [.interruptSpokenAudioAndMixWithOthers])
            } else {
                try session.setCategory(.playback, mode: .default, options: [])
            }
            try session.setActive(true)
            // Keep continuous silent playback alive across the escalation and spawn a brief overlapping player
            // so CoreAudio asserts the new route immediately and does not suspend us while paused.
            startSilentKeepAliveIfNeeded()
            triggerSilentAudioPulse()
            holdingExclusiveInterrupt = true
            everSawExternalAudio = true
            return true
        } catch {
            return false
        }
    }

    private func reportBackgroundInterruptBlocked() {
        holdingExclusiveInterrupt = false
        controlHint = "iOS 后台限制无法暂停第三方音频，请将本 App 切到前台"
        controlHintExpiresAt = iosNowMillis() + 6000
        configurePassiveKeepAliveSession()
        pollAndEmit()
    }

    private func interruptExternalAudioToPause() {
        controlHint = nil
        let firstSpoken = preferSpokenInterrupt
        let secondSpoken = !firstSpoken

        if !activateExclusivePlayback(spokenOnly: firstSpoken) {
            guard activateExclusivePlayback(spokenOnly: secondSpoken) else {
                reportBackgroundInterruptBlocked()
                return
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.18) { [weak self] in
                guard let self, self.holdingExclusiveInterrupt else { return }
                if self.isOtherAudioCurrentlyPlaying() {
                    self.reportBackgroundInterruptBlocked()
                } else {
                    self.preferSpokenInterrupt = secondSpoken
                    self.pollAndEmit()
                }
            }
            return
        }

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { [weak self] in
            guard let self, self.holdingExclusiveInterrupt else { return }
            if !self.isOtherAudioCurrentlyPlaying() {
                self.preferSpokenInterrupt = firstSpoken
                self.pollAndEmit()
                return
            }
            guard self.activateExclusivePlayback(spokenOnly: secondSpoken) else {
                self.reportBackgroundInterruptBlocked()
                return
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.18) { [weak self] in
                guard let self, self.holdingExclusiveInterrupt else { return }
                if self.isOtherAudioCurrentlyPlaying() {
                    self.reportBackgroundInterruptBlocked()
                } else {
                    self.preferSpokenInterrupt = secondSpoken
                    self.pollAndEmit()
                }
            }
        }
    }

    private func releaseInterruptToResumeExternalAudio() {
        controlHint = nil
        pulsePlayer?.stop()
        pulsePlayer = nil
        silentKeepAlivePlayer?.stop()
        let session = AVAudioSession.sharedInstance()
        do {
            try session.setActive(false, options: .notifyOthersOnDeactivation)
        } catch {}
        holdingExclusiveInterrupt = false
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.45) { [weak self] in
            self?.configurePassiveKeepAliveSession()
            self?.pollAndEmit()
        }
    }

    private func probeEntitledMediaRemote(nowMs: Int64) -> IOSPlayerState? {
        guard let reqCls = NSClassFromString("MRNowPlayingRequest") as AnyObject? else { return nil }
        var title = ""
        var artist = ""
        var appName = ""
        var duration: Double = 0
        var position: Double = 0
        var isPlaying = false

        if let playing = reqCls.localIsPlaying?() { isPlaying = playing }
        if let ppath = reqCls.localNowPlayingPlayerPath?(), let client = ppath.client?() {
            if let bid = client.bundleIdentifier?() as String?, !bid.isEmpty { appName = friendlyIOSAppName(bid) }
            else if let dn = client.displayName?() as String?, !dn.isEmpty { appName = dn }
        }
        if let item = reqCls.localNowPlayingItem?(), let meta = item.metadata?() {
            if let t = meta.title?() as String? { title = t.trimmingCharacters(in: .whitespacesAndNewlines) }
            if let a = meta.trackArtistName?() as String? { artist = a.trimmingCharacters(in: .whitespacesAndNewlines) }
            if let d = meta.duration?(), d > 0 { duration = d }
            if let cp = meta.calculatedPlaybackPosition?(), cp >= 0 { position = cp }
            else if let ep = meta.elapsedTime?(), ep >= 0 { position = ep }
        }
        guard !title.isEmpty || !appName.isEmpty else { return nil }
        return IOSPlayerState(
            appName: appName, title: title, artist: artist, isPlaying: isPlaying,
            position: position, duration: duration, hasMedia: true, updatedAt: nowMs
        )
    }

    private func friendlyIOSAppName(_ bundleId: String) -> String {
        let lower = bundleId.lowercased()
        if lower.contains("gemd.iting") || lower.contains("ximalaya") { return "喜马拉雅" }
        if lower.contains("qqmusic") { return "QQ音乐" }
        if lower.contains("163music") || lower.contains("netease") { return "网易云音乐" }
        if lower.contains("spotify") { return "Spotify" }
        if lower.contains("cosmos") || lower.contains("xiaoyuzhou") { return "小宇宙" }
        if lower.contains("bili") { return "哔哩哔哩" }
        if lower == "com.apple.music" { return "Apple Music" }
        return bundleId
    }
}

// MARK: - iOS Network Helper

private struct IOSNetworkSnapshot {
    let ip: String
    let subnet: String
    let broadcastAddresses: [String]
}

private enum IOSNetworkInfo {
    static func isValidSSID(_ candidate: String) -> Bool {
        let s = candidate.trimmingCharacters(in: .whitespacesAndNewlines)
        if s.isEmpty || s == "<redacted>" || s == "redacted" { return false }
        if s.hasPrefix("Wi-Fi · ") || s.hasPrefix("局域网 · ") { return false }
        return true
    }

    static func readSnapshot() -> IOSNetworkSnapshot {
        var primaryIP = ""
        var primarySubnet = ""
        var broadcasts = Set<String>(["255.255.255.255"])

        var ifaddrPtr: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&ifaddrPtr) == 0, let firstAddr = ifaddrPtr else {
            return IOSNetworkSnapshot(ip: "", subnet: "", broadcastAddresses: Array(broadcasts))
        }
        defer { freeifaddrs(ifaddrPtr) }

        var ptr: UnsafeMutablePointer<ifaddrs>? = firstAddr
        while let current = ptr {
            let iface = current.pointee
            let flags = Int32(iface.ifa_flags)
            if (flags & IFF_UP) != 0 && (flags & IFF_LOOPBACK) == 0,
               let addr = iface.ifa_addr, addr.pointee.sa_family == UInt8(AF_INET) {
                let name = String(cString: iface.ifa_name)
                var ipBuf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
                var sin = addr.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee }
                inet_ntop(AF_INET, &sin.sin_addr, &ipBuf, socklen_t(INET_ADDRSTRLEN))
                let ipStr = String(cString: ipBuf)
                if !ipStr.hasPrefix("169.254.") && !ipStr.hasPrefix("127.") {
                    if primaryIP.isEmpty || name == "en0" {
                        primaryIP = ipStr
                        let parts = ipStr.split(separator: ".")
                        if parts.count == 4 { primarySubnet = "\(parts[0]).\(parts[1]).\(parts[2])" }
                    }
                    if let maskAddr = iface.ifa_netmask, maskAddr.pointee.sa_family == UInt8(AF_INET) {
                        let maskSin = maskAddr.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee }
                        var bcastAddr = in_addr(s_addr: sin.sin_addr.s_addr | ~maskSin.sin_addr.s_addr)
                        var bcastBuf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
                        inet_ntop(AF_INET, &bcastAddr, &bcastBuf, socklen_t(INET_ADDRSTRLEN))
                        let bcastStr = String(cString: bcastBuf)
                        if !bcastStr.isEmpty { broadcasts.insert(bcastStr) }
                    }
                }
            }
            ptr = iface.ifa_next
        }
        return IOSNetworkSnapshot(ip: primaryIP, subnet: primarySubnet, broadcastAddresses: Array(broadcasts))
    }
}

// MARK: - Unified LocalSend-Style iOS Sync Engine (Pure LAN 53318 + 224.0.0.167 + /24 HTTP Scan)

@MainActor
final class MediaRemoteBridge: ObservableObject {
    static let shared = MediaRemoteBridge()
    static let defaultPort: UInt16 = 53318
    static let multicastGroup = "224.0.0.167"

    @Published var deviceName: String
    @Published var displayedLanName: String = "正在检测局域网..."
    @Published var localPlayer = IOSPlayerState()
    @Published var nearbyPeers: [IOSDeviceRecord] = []
    @Published var isScanning: Bool = false
    @Published var uiTick: Int64 = iosNowMillis()

    let deviceId: String

    private let mediaController = IOSLocalMediaController()
    // Keep blocking UDP recvfrom isolated from NWListener HTTP server and utility network sends.
    private let udpRecvQueue = DispatchQueue(label: "com.liangyu.lanmediacontroller.iosudprecv", qos: .utility)
    private let httpQueue = DispatchQueue(label: "com.liangyu.lanmediacontroller.ioshttp", qos: .userInitiated)
    private let netQueue = DispatchQueue(label: "com.liangyu.lanmediacontroller.iosnet", qos: .utility)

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

    private var localIP = ""
    private var localSubnet = ""
    private var resolvedRealSSID = ""
    private var broadcastAddresses = ["255.255.255.255"]
    private var httpPort = Int(MediaRemoteBridge.defaultPort)

    private var udpSocket: Int32 = -1
    private var udpRunning = false
    private var started = false
    private var httpListener: NWListener?
    private var heartbeatTimer: Timer?
    private var uiTimer: Timer?
    private var foregroundUIActive = true
    private var tickCounter = 0

    private var peersById: [String: IOSDeviceRecord] = [:]
    private var pendingOutgoingCmds: [String: [IOSCommandPacket]] = [:]
    private var executedCmdIds: Set<String> = []
    private let startupMs = iosNowMillis()

    private init() {
        let d = UserDefaults.standard
        if let saved = d.string(forKey: "lmc_v2_ios_id"), !saved.isEmpty {
            deviceId = saved
        } else {
            let id = "ios-" + UUID().uuidString.prefix(8).lowercased()
            d.set(id, forKey: "lmc_v2_ios_id")
            deviceId = id
        }
        let savedName = d.string(forKey: "lmc_v2_ios_name")?.trimmingCharacters(in: .whitespacesAndNewlines)
        deviceName = (savedName?.isEmpty == false) ? savedName! : UIDevice.current.name
    }

    func start() {
        guard !started else { return }
        started = true

        refreshNetworkInfo()
        startUDP()
        startHTTPServer(startingPort: Int(Self.defaultPort))

        mediaController.onStateChanged = { [weak self] state in
            Task { @MainActor [weak self] in
                guard let self else { return }
                let changed = (state.isPlaying != self.localPlayer.isPlaying
                               || state.title != self.localPlayer.title
                               || state.artist != self.localPlayer.artist
                               || state.appName != self.localPlayer.appName)
                self.localPlayer = state
                if changed {
                    self.syncAllKnownPeers()
                }
            }
        }
        mediaController.pollAndEmit()

        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
            self?.sendUdpAnnouncement(announce: true)
            self?.scanNearbyDevices()
        }

        heartbeatTimer?.invalidate()
        let hb = Timer(timeInterval: 1.5, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in self?.onHeartbeat() }
        }
        hb.tolerance = 0.1
        RunLoop.main.add(hb, forMode: .common)
        heartbeatTimer = hb

        setForegroundUIActive(foregroundUIActive)
    }

    func setForegroundUIActive(_ active: Bool) {
        foregroundUIActive = active
        uiTimer?.invalidate()
        uiTimer = nil
        guard started, active else { return }
        mediaController.ensureKeepAliveOnForeground()
        if httpListener == nil {
            startHTTPServer(startingPort: Int(Self.defaultPort))
        }
        uiTick = iosNowMillis()
        mediaController.pollAndEmit()
        let timer = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.uiTick = iosNowMillis()
                self.mediaController.pollAndEmit()
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        uiTimer = timer
    }

    func saveDeviceName(_ name: String) {
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        deviceName = trimmed
        UserDefaults.standard.set(trimmed, forKey: "lmc_v2_ios_name")
        sendUdpAnnouncement(announce: false)
        syncAllKnownPeers()
    }

    func scanNearbyDevices() {
        guard !isScanning else { return }
        isScanning = true
        refreshNetworkInfo()
        sendUdpAnnouncement(announce: true)

        Task { [weak self] in
            guard let self else { return }
            defer { Task { @MainActor in self.isScanning = false } }

            if self.localSubnet.isEmpty {
                try? await Task.sleep(nanoseconds: 250_000_000)
            }
            let subnet = self.localSubnet
            let selfIp = self.localIP
            guard !subnet.isEmpty else { return }

            let payload = (try? JSONEncoder().encode(self.buildSelfAnnouncement(announce: false, forPeerId: nil))) ?? Data()
            let ips = (1...254).map { "\(subnet).\($0)" }.filter { $0 != selfIp }

            let batchSize = 36
            for startIdx in stride(from: 0, to: ips.count, by: batchSize) {
                let endIdx = min(ips.count, startIdx + batchSize)
                let slice = ips[startIdx..<endIdx]
                await withTaskGroup(of: Void.self) { group in
                    for ip in slice {
                        group.addTask { [weak self] in
                            guard let self else { return }
                            _ = await self.registerWithPeer(ip: ip, port: Int(Self.defaultPort), body: payload, fast: true)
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
            if await registerWithPeer(ip: ip, port: port, body: body, fast: false) { return true }
        }
        return false
    }

    func sendCommand(to targetDeviceId: String, action: String, position: Double = 0, sourceId: String? = nil) {
        let sid = (sourceId ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        if targetDeviceId == deviceId {
            applyOptimistic(player: &localPlayer, action: action, position: position)
            mediaController.executeCommand(action: action, position: position)
            syncAllKnownPeers()
            return
        }

        let cmd = IOSCommandPacket(
            cmdId: "cmd-\(UUID().uuidString.prefix(8).lowercased())",
            targetDeviceId: targetDeviceId,
            sourceId: sid.isEmpty ? nil : sid,
            action: action,
            position: position,
            ts: iosNowMillis()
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
        // Queue immediately for heartbeat piggybacking in parallel with direct HTTP; executedCmdIds deduplicates.
        pendingOutgoingCmds[targetDeviceId, default: []].append(cmd)
        Task { [weak self] in
            guard let self else { return }
            let ok = await self.postCommandDirect(cmd: cmd, ip: peerIP, port: peerPort)
            if ok {
                self.pendingOutgoingCmds[targetDeviceId]?.removeAll { $0.cmdId == cmd.cmdId }
            }
        }
    }

    // MARK: - Heartbeat & Network

    private func onHeartbeat() {
        tickCounter += 1
        if !foregroundUIActive { mediaController.pollAndEmit() }
        if tickCounter % 12 == 0 { refreshNetworkInfo() }
        pruneStalePeers()

        let hasPeers = !peersById.isEmpty
        let activeMedia = localPlayer.isPlaying || peersById.values.contains { $0.player.isPlaying || $0.sources.contains(where: \.isPlaying) }

        // Adaptive backoff for iOS battery: 1.5s when playing, 4.5s when idle with peers.
        if hasPeers && (activeMedia || tickCounter % 3 == 0) {
            syncAllKnownPeers()
        }
        let announceStride = (foregroundUIActive || activeMedia) ? 4 : 10 // 6s active, 15s background/idle
        if tickCounter % announceStride == 0 { sendUdpAnnouncement(announce: false) }
        // Never run 254-IP HTTP sweeps while backgrounded or when peers are already connected.
        if foregroundUIActive && !hasPeers && tickCounter % 120 == 0 { scanNearbyDevices() }
    }

    private func syncAllKnownPeers() {
        let targets = peersById.values.filter { !$0.ip.isEmpty }.map { ($0.id, $0.ip, $0.port > 0 ? $0.port : Int(Self.defaultPort)) }
        for (peerId, ip, port) in targets {
            guard let body = try? JSONEncoder().encode(buildSelfAnnouncement(announce: false, forPeerId: peerId)) else { continue }
            Task { [weak self] in
                _ = await self?.registerWithPeer(ip: ip, port: port, body: body, fast: false)
            }
        }
    }

    private func buildSelfAnnouncement(announce: Bool, forPeerId: String?) -> IOSDeviceAnnouncement {
        var pending: [IOSCommandPacket]? = nil
        if let pid = forPeerId, let list = pendingOutgoingCmds[pid], !list.isEmpty {
            pending = list
            pendingOutgoingCmds[pid] = []
        }
        return IOSDeviceAnnouncement(
            v: 3,
            protocolRev: 4,
            announce: announce,
            deviceId: deviceId,
            alias: deviceName,
            platform: IOSPlatformType.ios.rawValue,
            lanName: resolvedRealSSID,
            ip: localIP,
            subnet: localSubnet,
            port: httpPort,
            ts: iosNowMillis(),
            capabilities: ["media"],
            player: localPlayer,
            pendingCommands: pending
        )
    }

    private func refreshNetworkInfo() {
        netQueue.async { [weak self] in
            let snap = IOSNetworkInfo.readSnapshot()
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.localIP = snap.ip
                self.localSubnet = snap.subnet
                self.broadcastAddresses = snap.broadcastAddresses
                self.updateDisplayedLanName()
            }
        }
    }

    private func updateDisplayedLanName() {
        if IOSNetworkInfo.isValidSSID(resolvedRealSSID) {
            displayedLanName = resolvedRealSSID
        } else if !localIP.isEmpty {
            displayedLanName = "Wi-Fi · \(localIP)"
        } else {
            displayedLanName = "本地局域网"
        }
    }

    private func applyOptimisticToDevice(primary: inout IOSPlayerState, sources: inout [IOSPlayerState], sourceId: String, action: String, position: Double) {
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

    private func applyOptimistic(player: inout IOSPlayerState, action: String, position: Double) {
        let now = iosNowMillis()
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

    // MARK: - HTTP Client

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
            if !data.isEmpty { _ = ingestAnnouncement(data: data, senderIP: ip, replyIfAnnounce: false) }
            return true
        } catch {
            return false
        }
    }

    private func postCommandDirect(cmd: IOSCommandPacket, ip: String, port: Int) async -> Bool {
        guard let url = URL(string: "http://\(ip):\(port)/api/lmc/v1/command"),
              let body = try? JSONEncoder().encode(cmd) else { return false }
        var req = URLRequest(url: url)
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.httpBody = body
        do {
            let (data, resp) = try await syncSession.data(for: req)
            guard let httpResp = resp as? HTTPURLResponse, httpResp.statusCode == 200 else { return false }
            if !data.isEmpty { _ = ingestAnnouncement(data: data, senderIP: ip, replyIfAnnounce: false) }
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
                    Task { @MainActor [weak self] in self?.httpPort = startingPort }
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

    private nonisolated func receiveHTTPData(conn: NWConnection, accumulated: Data) {
        conn.receive(minimumIncompleteLength: 1, maximumLength: 32768) { [weak self] data, _, isComplete, error in
            var buffer = accumulated
            if let data { buffer.append(data) }

            let sepBytes = Data("\r\n\r\n".utf8)
            if let sep = buffer.range(of: sepBytes) {
                let headerData = buffer[..<sep.lowerBound]
                let initialBody = Data(buffer[sep.upperBound...])
                let headerPart = String(data: headerData, encoding: .utf8) ?? ""
                let headerLines = headerPart.split(separator: "\r\n")
                let requestLine = headerLines.first.map(String.init) ?? ""
                var expectedLen = 0
                var headers: [String: String] = [:]
                for line in headerLines.dropFirst() {
                    if let colon = line.firstIndex(of: ":") {
                        let k = line[..<colon].trimmingCharacters(in: .whitespaces).lowercased()
                        let v = line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
                        headers[k] = v
                        if k == "content-length" { expectedLen = Int(v) ?? 0 }
                    }
                }
                if expectedLen > 0 && initialBody.count < expectedLen && !isComplete && error == nil && buffer.count < 262_144 {
                    self?.receiveHTTPData(conn: conn, accumulated: buffer)
                    return
                }

                var remoteIP = ""
                if case .hostPort(let host, _) = conn.endpoint {
                    let rawHost = "\(host)"
                    remoteIP = rawHost.firstIndex(of: "%").map { String(rawHost[..<$0]) } ?? rawHost
                    if remoteIP.hasPrefix("::ffff:") {
                        remoteIP = String(remoteIP.dropFirst("::ffff:".count))
                    }
                }

                let parts = requestLine.split(separator: " ")
                let method = parts.first.map { String($0).uppercased() } ?? "GET"
                let path = parts.count > 1 ? String(parts[1]) : "/"
                let bodyData = expectedLen > 0 && initialBody.count > expectedLen ? initialBody.prefix(expectedLen) : initialBody

                Task { @MainActor [weak self] in
                    guard let self else { conn.cancel(); return }
                    let statusCode: Int
                    let respBody: Data

                    if path.lowercased().hasPrefix("/api/lmc/v2/") {
                        (statusCode, respBody) = self.handleV2HTTP(method: method, path: path, headers: headers, remoteIP: remoteIP)
                    } else {
                        var callerId: String? = nil
                        if requestLine.contains("/api/lmc/v1/command") {
                            if let cmd = try? JSONDecoder().decode(IOSCommandPacket.self, from: bodyData) {
                                self.executeIncomingCommand(cmd)
                            }
                        } else if requestLine.contains("/api/lmc/v1/register") {
                            callerId = self.ingestAnnouncement(data: bodyData, senderIP: remoteIP, replyIfAnnounce: false)
                        }
                        let respObj = self.buildSelfAnnouncement(announce: false, forPeerId: callerId)
                        statusCode = 200
                        respBody = (try? JSONEncoder().encode(respObj)) ?? Data("{}".utf8)
                    }

                    let statusText = statusCode == 200 ? "OK" : (statusCode == 403 ? "Forbidden" : (statusCode == 404 ? "Not Found" : "Error"))
                    let respHeader = "HTTP/1.1 \(statusCode) \(statusText)\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: \(respBody.count)\r\nConnection: close\r\n\r\n"
                    var full = Data(respHeader.utf8)
                    full.append(respBody)
                    conn.send(content: full, completion: .contentProcessed { _ in conn.cancel() })
                }
                return
            } else if !isComplete && error == nil && buffer.count < 32768 {
                self?.receiveHTTPData(conn: conn, accumulated: buffer)
                return
            }
            conn.cancel()
        }
    }

    private func handleV2HTTP(method: String, path: String, headers: [String: String], remoteIP: String) -> (Int, Data) {
        if !LanGuard.isPrivateLanAddress(remoteIP) {
            return (403, Data("{\"ok\":false,\"error\":\"仅允许局域网私网访问\"}".utf8))
        }
        if !LanGuard.hasValidClientHeader(headers) {
            return (403, Data("{\"ok\":false,\"error\":\"缺少合法客户端校验头\"}".utf8))
        }
        let route = path.split(separator: "?").first.map(String.init)?.lowercased() ?? ""
        switch route {
        case "/api/lmc/v2/lease":
            let resp = LeaseResponse(ok: true, activeTopics: [], ttlMs: ControlProtocol.defaultLeaseTtlMs)
            return (200, (try? JSONEncoder().encode(resp)) ?? Data("{\"ok\":true}".utf8))
        case "/api/lmc/v2/audio", "/api/lmc/v2/audio/action":
            let snap = AudioSnapshot(
                ok: true, error: "", supported: false, supportsAppMixer: false,
                note: "iPhone 受 iOS 系统沙盒限制不支持远程音频混音；可在主界面直接远程播放/暂停 iPhone 媒体，或切换到 Windows / Mac 电脑控制音量与混音。",
                updatedAt: iosNowMillis()
            )
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{\"ok\":true,\"supported\":false}".utf8))
        case "/api/lmc/v2/display", "/api/lmc/v2/display/action":
            let snap = DisplayPowerSnapshot(
                ok: true, error: "", supported: false, allowRemotePower: false,
                note: "iPhone 受 iOS 系统限制不支持远程息屏、锁屏或关机；请切换到局域网 Windows 或 Mac 电脑进行屏幕与电源控制。",
                updatedAt: iosNowMillis()
            )
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{\"ok\":true,\"supported\":false}".utf8))
        case "/api/lmc/v2/processes", "/api/lmc/v2/processes/action":
            let snap = ProcessSnapshot(
                ok: true, error: "", supported: false, allowRemoteProcess: false,
                note: "iPhone 受 iOS 沙盒限制无法列出或结束其他 App 进程；请切换到局域网 Windows 或 Mac 电脑使用任务管理器。",
                updatedAt: iosNowMillis()
            )
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{\"ok\":true,\"supported\":false}".utf8))
        case "/api/lmc/v2/tools", "/api/lmc/v2/tools/clipboard":
            let snap = ToolsSnapshot(
                ok: true, error: "", supported: false,
                note: "iPhone 作为中控端可向电脑推送剪贴板、文件与网址；受 iOS 后台剪贴板限制暂不作为被控端，请切换到 Windows / Mac 电脑使用。",
                updatedAt: iosNowMillis()
            )
            return (200, (try? JSONEncoder().encode(snap)) ?? Data("{\"ok\":true,\"supported\":false}".utf8))
        default:
            return (404, Data("{\"ok\":false,\"error\":\"iOS 设备不支持此控制接口\"}".utf8))
        }
    }

    // MARK: - Protocol v4 Control Hub Client RPCs (iOS controls remote Win/Mac hosts)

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
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else { return }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let _: LeaseResponse? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/lease", payload: LeaseRequest(clientId: deviceId, topics: topics))
    }

    func releaseLease(targetDeviceId: String) async {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else { return }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let enc = deviceId.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? deviceId
        let _: LeaseResponse? = await sendV2Request(method: "DELETE", ip: peer.ip, port: port, path: "/api/lmc/v2/lease?clientId=\(enc)", payload: Optional<LeaseRequest>.none)
    }

    func fetchAudioSnapshot(targetDeviceId: String) async -> AudioSnapshot {
        if targetDeviceId == deviceId {
            return AudioSnapshot(
                ok: true,
                error: "",
                supported: false,
                supportsAppMixer: false,
                note: "iPhone 本机音量请使用侧边物理按键调节；切换到局域网 Windows 或 Mac 设备即可远程控制音量、音频设备与分应用混音。",
                updatedAt: iosNowMillis()
            )
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return AudioSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: AudioSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/audio", payload: Optional<LeaseRequest>.none)
        return res ?? AudioSnapshot(ok: false, error: "该设备暂不支持音频中控（请更新至 5.0）", supported: false)
    }

    func sendAudioAction(targetDeviceId: String, action: AudioActionRequest) async -> AudioSnapshot {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return await fetchAudioSnapshot(targetDeviceId: targetDeviceId)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: AudioSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/audio/action", payload: action)
        return res ?? AudioSnapshot(ok: false, error: "音频指令发送失败", supported: false)
    }

    func fetchDisplaySnapshot(targetDeviceId: String) async -> DisplayPowerSnapshot {
        if targetDeviceId == deviceId {
            return DisplayPowerSnapshot(
                ok: true,
                error: "",
                supported: false,
                allowRemotePower: false,
                note: "iOS 系统不允许第三方 App 远程锁屏或关机；切换到局域网 Windows 或 Mac 设备即可控制亮度、息屏、防休眠、锁屏与电源。",
                updatedAt: iosNowMillis()
            )
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return DisplayPowerSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: DisplayPowerSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/display", payload: Optional<LeaseRequest>.none)
        return res ?? DisplayPowerSnapshot(ok: false, error: "该设备暂不支持屏幕与电源控制（请更新至 5.0）", supported: false)
    }

    func sendDisplayAction(targetDeviceId: String, action: DisplayPowerActionRequest) async -> DisplayPowerSnapshot {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return await fetchDisplaySnapshot(targetDeviceId: targetDeviceId)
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
            return ProcessSnapshot(
                ok: true,
                error: "",
                supported: false,
                allowRemoteProcess: false,
                note: "iOS 沙盒限制不支持查看系统进程列表；请切换到局域网 Windows 或 Mac 设备即可远程查看 CPU/内存/网络/磁盘，并管理进程或启动电脑应用。",
                updatedAt: iosNowMillis()
            )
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
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return await fetchProcessSnapshot(targetDeviceId: targetDeviceId)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ProcessSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/processes/action", payload: action)
        return res ?? ProcessSnapshot(ok: false, error: "进程操作发送失败", supported: false)
    }

    func resolveStreamEndpoint(targetDeviceId: String) -> (ip: String, port: Int)? {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else { return nil }
        return (peer.ip, peer.streamPort > 0 ? peer.streamPort : Int(ScreenStreamConst.defaultStreamPort))
    }

    func fetchToolsSnapshot(targetDeviceId: String) async -> ToolsSnapshot {
        if targetDeviceId == deviceId {
            return ToolsSnapshot(
                ok: true,
                error: "",
                supported: false,
                note: "请切换到局域网 Windows 或 Mac 设备，即可互传剪贴板、流式发送文件、推网页链接到电脑浏览器并触发本机快捷指令。",
                updatedAt: iosNowMillis()
            )
        }
        guard let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolsSnapshot(ok: false, error: "设备离线或未找到地址", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ToolsSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/tools", payload: Optional<LeaseRequest>.none)
        return res ?? ToolsSnapshot(ok: false, error: "该设备暂不支持效率工具（请更新至 5.0-alpha.3）", supported: false)
    }

    func fetchRemoteClipboard(targetDeviceId: String) async -> ClipboardSnapshot {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ClipboardSnapshot(ok: false, error: "请先选择局域网电脑设备", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ClipboardSnapshot? = await sendV2Request(method: "GET", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/clipboard", payload: Optional<LeaseRequest>.none)
        return res ?? ClipboardSnapshot(ok: false, error: "读取对方剪贴板失败", supported: false)
    }

    func pushClipboard(targetDeviceId: String, text: String, auto: Bool = false) async -> ClipboardSnapshot {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ClipboardSnapshot(ok: false, error: "请先选择局域网电脑设备", supported: false)
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let hash = SHA256.hash(data: Data(text.utf8)).map { String(format: "%02x", $0) }.joined()
        let req = ClipboardPushRequest(text: text, hash: hash, sourceDeviceId: deviceId, sourceAlias: deviceName, auto: auto)
        let res: ClipboardSnapshot? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/clipboard", payload: req)
        return res ?? ClipboardSnapshot(ok: false, error: "推送剪贴板失败", supported: false)
    }

    func sendOpenUrl(targetDeviceId: String, url: String) async -> ToolActionResult {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolActionResult(ok: false, error: "请先选择局域网电脑设备")
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ToolActionResult? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/open-url", payload: OpenUrlRequest(url: url))
        return res ?? ToolActionResult(ok: false, error: "发送网页链接失败")
    }

    func runQuickAction(targetDeviceId: String, actionId: String) async -> ToolActionResult {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolActionResult(ok: false, error: "请先选择局域网电脑设备")
        }
        let port = peer.port > 0 ? peer.port : Int(Self.defaultPort)
        let res: ToolActionResult? = await sendV2Request(method: "POST", ip: peer.ip, port: port, path: "/api/lmc/v2/tools/actions/run", payload: ToolRunRequest(actionId: actionId))
        return res ?? ToolActionResult(ok: false, error: "触发快捷指令失败")
    }

    func sendFile(targetDeviceId: String, fileURL: URL) async -> ToolActionResult {
        guard targetDeviceId != deviceId, let peer = peersById[targetDeviceId], !peer.ip.isEmpty else {
            return ToolActionResult(ok: false, error: "请先选择局域网电脑设备")
        }
        let scoped = fileURL.startAccessingSecurityScopedResource()
        defer { if scoped { fileURL.stopAccessingSecurityScopedResource() } }

        guard let attrs = try? FileManager.default.attributesOfItem(atPath: fileURL.path),
              let fileSize = (attrs[.size] as? NSNumber)?.int64Value else {
            return ToolActionResult(ok: false, error: "无法读取所选文件")
        }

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
        req.setValue(deviceName.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed) ?? "iPhone", forHTTPHeaderField: "X-LMC-Sender")

        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = 120
        cfg.timeoutIntervalForResource = 600
        let uploader = URLSession(configuration: cfg)
        defer { uploader.invalidateAndCancel() }

        do {
            let (data, _) = try await uploader.upload(for: req, fromFile: fileURL)
            if let parsed = try? JSONDecoder().decode(ToolActionResult.self, from: data) {
                return parsed
            }
            return ToolActionResult(ok: true, message: "已发送文件：\(fileURL.lastPathComponent)", sizeBytes: fileSize)
        } catch {
            return ToolActionResult(ok: false, error: "发送文件失败：\(error.localizedDescription)")
        }
    }

    // MARK: - Unified Ingestion

    private func findPreviousSource(_ incoming: IOSPlayerState, in existing: IOSDeviceRecord?) -> IOSPlayerState? {
        guard let existing else { return nil }
        let key = incoming.effectiveSourceId
        if let matched = existing.sources.first(where: { $0.effectiveSourceId == key }) {
            return matched
        }
        return existing.player.effectiveSourceId == key ? existing.player : nil
    }

    /// Re-anchor remote timestamps from the sender's wall clock into the local wall clock
    /// so cross-device clock skew never freezes interpolation or makes seconds skip by 2.
    private func reanchorPlayer(_ incoming: IOSPlayerState, previous: IOSPlayerState?, senderTs: Int64, receivedAt: Int64) -> IOSPlayerState {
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
        guard let pkt = try? JSONDecoder().decode(IOSDeviceAnnouncement.self, from: data) else { return nil }
        guard !pkt.deviceId.isEmpty && pkt.deviceId != deviceId else { return nil }

        if !IOSNetworkInfo.isValidSSID(resolvedRealSSID)
            && !localSubnet.isEmpty && pkt.subnet == localSubnet
            && IOSNetworkInfo.isValidSSID(pkt.lanName) {
            resolvedRealSSID = pkt.lanName
            updateDisplayedLanName()
        }

        if let pending = pkt.pendingCommands {
            for cmd in pending { executeIncomingCommand(cmd) }
        }

        let now = iosNowMillis()
        let effIP = (!senderIP.isEmpty && senderIP != "0.0.0.0" && senderIP != "127.0.0.1") ? senderIP : pkt.ip
        let effPort = pkt.port > 0 ? pkt.port : Int(Self.defaultPort)

        let isNew = peersById[pkt.deviceId] == nil
        if let existing = peersById[pkt.deviceId] {
            if pkt.ts > 0 && pkt.ts < existing.lastPacketTs { return pkt.deviceId }
            let anchoredPlayer = reanchorPlayer(pkt.player, previous: findPreviousSource(pkt.player, in: existing) ?? existing.player, senderTs: pkt.ts, receivedAt: now)
            let anchoredSources = (pkt.sources ?? []).map { src in
                reanchorPlayer(src, previous: findPreviousSource(src, in: existing), senderTs: pkt.ts, receivedAt: now)
            }
            peersById[pkt.deviceId] = IOSDeviceRecord(
                id: pkt.deviceId,
                alias: pkt.alias.isEmpty ? existing.alias : pkt.alias,
                platform: IOSPlatformType(rawValue: pkt.platform) ?? existing.platform,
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
            peersById[pkt.deviceId] = IOSDeviceRecord(
                id: pkt.deviceId,
                alias: pkt.alias.isEmpty ? "设备" : pkt.alias,
                platform: IOSPlatformType(rawValue: pkt.platform) ?? .windows,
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

    private func executeIncomingCommand(_ cmd: IOSCommandPacket) {
        guard !cmd.cmdId.isEmpty else { return }
        guard cmd.targetDeviceId.isEmpty || cmd.targetDeviceId == deviceId else { return }
        guard !executedCmdIds.contains(cmd.cmdId) else { return }
        executedCmdIds.insert(cmd.cmdId)

        applyOptimistic(player: &localPlayer, action: cmd.action, position: cmd.position)
        mediaController.executeCommand(action: cmd.action, position: cmd.position)
        syncAllKnownPeers()
    }

    private func pruneStalePeers() {
        let now = iosNowMillis()
        let before = peersById.count
        peersById = peersById.filter { now - $0.value.lastSeen < 20_000 }
        if peersById.count != before { publishSortedPeers() }
    }

    private func publishSortedPeers() {
        nearbyPeers = peersById.values.sorted { $0.alias.localizedCompare($1.alias) == .orderedAscending }
    }
}
