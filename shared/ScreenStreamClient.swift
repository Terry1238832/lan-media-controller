import Foundation
import Network
import SwiftUI
#if os(macOS)
import AppKit
typealias HubPlatformImage = NSImage
#else
import UIKit
typealias HubPlatformImage = UIImage
#endif

/// Cross-platform Apple (macOS & iOS) TCP 53319 Remote Desktop stream client.
/// Uses NWConnection with TCP_NODELAY, 1s KEEPALIVE_ACK, and zero background threads when disconnected.
@MainActor
final class ScreenStreamClient: ObservableObject {
    @Published var connected = false
    @Published var connecting = false
    @Published var latestImage: HubPlatformImage? = nil
    @Published var frameWidth: Int = 0
    @Published var frameHeight: Int = 0
    @Published var hostStatus: ScreenHostStatus? = nil
    @Published var statsText: String = ""
    @Published var errorMessage: String = ""

    private let ioQueue = DispatchQueue(label: "com.local.lanmediacontroller.screen-client", qos: .userInteractive)
    private var conn: NWConnection?
    private var keepAliveTimer: DispatchSourceTimer?
    private var connectTimeoutTimer: DispatchSourceTimer?
    private var lastReceivedSeq: UInt32 = 0
    private var outSeq: UInt32 = 1
    private var activeToken = UUID()

    private var framesInWindow = 0
    private var bytesInWindow = 0
    private var windowStartMs: Int64 = 0

    func connect(hostIP: String, streamPort: Int, config: ScreenHelloConfig) {
        disconnect(clearError: true)
        let ip = hostIP.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !ip.isEmpty, let port = NWEndpoint.Port(rawValue: UInt16(streamPort > 0 ? streamPort : Int(ScreenStreamConst.defaultStreamPort))) else {
            errorMessage = "目标设备地址无效"
            return
        }

        connecting = true
        errorMessage = ""
        hostStatus = nil
        statsText = "正在连接 \(ip):\(port.rawValue)…"
        let token = UUID()
        activeToken = token
        lastReceivedSeq = 0
        framesInWindow = 0
        bytesInWindow = 0
        windowStartMs = Int64(Date().timeIntervalSince1970 * 1000)

        let tcpOpts = NWProtocolTCP.Options()
        tcpOpts.noDelay = true
        let params = NWParameters(tls: nil, tcp: tcpOpts)
        let c = NWConnection(host: NWEndpoint.Host(ip), port: port, using: params)
        self.conn = c

        // Guard against hung TCP SYN when peer IP is unreachable or firewalled.
        let timeout = DispatchSource.makeTimerSource(queue: ioQueue)
        timeout.schedule(deadline: .now() + .seconds(4))
        timeout.setEventHandler { [weak self] in
            Task { @MainActor [weak self] in
                guard let self, self.activeToken == token, self.connecting else { return }
                self.handleDrop(token: token, reason: "连接远程桌面超时（请检查目标电脑防火墙是否放行 TCP \(port.rawValue) 端口）")
            }
        }
        connectTimeoutTimer = timeout
        timeout.resume()

        c.stateUpdateHandler = { [weak self] state in
            Task { @MainActor [weak self] in
                guard let self, self.activeToken == token else { return }
                switch state {
                case .ready:
                    self.connectTimeoutTimer?.cancel()
                    self.connectTimeoutTimer = nil
                    self.connecting = false
                    self.connected = true
                    var hello = config
                    hello.client = ControlProtocol.clientHeaderValue
                    if let payload = try? JSONEncoder().encode(hello) {
                        self.sendRaw(type: ScreenStreamConst.typeHelloConfig, payload: payload)
                    }
                    self.startKeepAlive(token: token)
                    self.readNextFrame(conn: c, token: token)
                case .waiting(let err):
                    if case .posix(let code) = err, code == .ECONNREFUSED {
                        self.handleDrop(token: token, reason: "目标电脑拒绝连接 TCP \(port.rawValue)（请确认目标电脑已更新至声屿 5.0）")
                    }
                case .failed(let err):
                    self.handleDrop(token: token, reason: "连接失败：\(err.localizedDescription)")
                case .cancelled:
                    self.handleDrop(token: token, reason: "")
                default:
                    break
                }
            }
        }
        c.start(queue: ioQueue)
    }

    func disconnect(clearError: Bool = false) {
        activeToken = UUID()
        connectTimeoutTimer?.cancel()
        connectTimeoutTimer = nil
        keepAliveTimer?.cancel()
        keepAliveTimer = nil
        conn?.cancel()
        conn = nil
        connected = false
        connecting = false
        latestImage = nil
        statsText = ""
        if clearError { errorMessage = "" }
    }

    func sendMouse(eventType: UInt8, normX: Double, normY: Double, wheelDelta: Int16 = 0, wheelHDelta: Int16 = 0, displayIndex: UInt8 = 0) {
        guard connected else { return }
        let payload = ScreenStreamConst.encodeMouse(
            eventType: eventType, normX: normX, normY: normY,
            wheelDelta: wheelDelta, wheelHDelta: wheelHDelta, displayIndex: displayIndex
        )
        sendRaw(type: ScreenStreamConst.typeInputMouse, payload: payload)
    }

    func sendKey(eventType: UInt8, modifiers: UInt8, canonicalKey: UInt16) {
        guard connected else { return }
        let payload = ScreenStreamConst.encodeKey(eventType: eventType, modifiers: modifiers, canonicalKey: canonicalKey)
        sendRaw(type: ScreenStreamConst.typeInputKey, payload: payload)
    }

    func sendText(_ text: String) {
        guard connected, !text.isEmpty else { return }
        sendRaw(type: ScreenStreamConst.typeInputText, payload: Data(text.utf8))
    }

    func reconfig(_ config: ScreenHelloConfig) {
        guard connected else { return }
        var cfg = config
        cfg.client = ControlProtocol.clientHeaderValue
        if let payload = try? JSONEncoder().encode(cfg) {
            sendRaw(type: ScreenStreamConst.typeReconfig, payload: payload)
        }
    }

    private func sendRaw(type: UInt8, payload: Data) {
        guard let c = conn else { return }
        let frame = ScreenStreamConst.encodeFrame(type: type, flags: 0, seq: outSeq, payload: payload)
        outSeq &+= 1
        c.send(content: frame, completion: .idempotent)
    }

    private func startKeepAlive(token: UUID) {
        keepAliveTimer?.cancel()
        let t = DispatchSource.makeTimerSource(queue: ioQueue)
        t.schedule(deadline: .now() + .seconds(1), repeating: .seconds(1))
        t.setEventHandler { [weak self] in
            Task { @MainActor [weak self] in
                guard let self, self.activeToken == token, self.connected else { return }
                let ack = ScreenStreamConst.encodeKeepAlive(lastSeq: self.lastReceivedSeq)
                self.sendRaw(type: ScreenStreamConst.typeKeepAliveAck, payload: ack)
            }
        }
        keepAliveTimer = t
        t.resume()
    }

    private nonisolated func readExact(conn: NWConnection, count: Int, acc: Data = Data(), completion: @escaping (Data?) -> Void) {
        let rem = count - acc.count
        if rem <= 0 { completion(acc); return }
        conn.receive(minimumIncompleteLength: 1, maximumLength: rem) { [weak self] data, _, isComplete, error in
            var buf = acc
            if let data { buf.append(data) }
            if buf.count >= count { completion(buf); return }
            if isComplete || error != nil { completion(nil); return }
            self?.readExact(conn: conn, count: count, acc: buf, completion: completion)
        }
    }

    private nonisolated func readNextFrame(conn: NWConnection, token: UUID) {
        readExact(conn: conn, count: ScreenStreamConst.headerSize) { [weak self] header in
            guard let self, let header, header.count == ScreenStreamConst.headerSize,
                  header[0] == ScreenStreamConst.magic0, header[1] == ScreenStreamConst.magic1 else {
                Task { @MainActor [weak self] in self?.handleDrop(token: token, reason: "") }
                return
            }
            let type = header[2]
            let seq = (UInt32(header[4]) << 24) | (UInt32(header[5]) << 16) | (UInt32(header[6]) << 8) | UInt32(header[7])
            let len = Int((UInt32(header[8]) << 24) | (UInt32(header[9]) << 16) | (UInt32(header[10]) << 8) | UInt32(header[11]))
            guard len >= 0 && len <= ScreenStreamConst.maxPayloadBytes else {
                Task { @MainActor [weak self] in self?.handleDrop(token: token, reason: "收到非法帧长度") }
                return
            }
            let handleBody: (Data) -> Void = { [weak self] payload in
                guard let self else { return }
                var decodedImg: HubPlatformImage? = nil
                var w = 0
                var h = 0
                var imgSize = 0
                if type == ScreenStreamConst.typeVideoFrame && payload.count > ScreenStreamConst.videoMetaSize {
                    w = Int((UInt16(payload[0]) << 8) | UInt16(payload[1]))
                    h = Int((UInt16(payload[2]) << 8) | UInt16(payload[3]))
                    let imgData = payload.subdata(in: ScreenStreamConst.videoMetaSize..<payload.count)
                    imgSize = imgData.count
                    decodedImg = HubPlatformImage(data: imgData)
                }
                Task { @MainActor [weak self] in
                    guard let self, self.activeToken == token else { return }
                    self.processDecodedFrame(type: type, seq: seq, payload: payload, image: decodedImg, width: w, height: h, imgSize: imgSize, token: token)
                }
                self.readNextFrame(conn: conn, token: token)
            }
            if len == 0 {
                handleBody(Data())
            } else {
                self.readExact(conn: conn, count: len) { [weak self] payload in
                    guard let payload else {
                        Task { @MainActor [weak self] in self?.handleDrop(token: token, reason: "") }
                        return
                    }
                    handleBody(payload)
                }
            }
        }
    }

    private func processDecodedFrame(type: UInt8, seq: UInt32, payload: Data, image: HubPlatformImage?, width: Int, height: Int, imgSize: Int, token: UUID) {
        if type == ScreenStreamConst.typeHostStatus {
            if let st = try? JSONDecoder().decode(ScreenHostStatus.self, from: payload) {
                hostStatus = st
                if !st.ok {
                    handleDrop(token: token, reason: st.error.isEmpty ? "目标电脑拒绝了远程桌面连接" : st.error)
                }
            }
        } else if type == ScreenStreamConst.typeKeepAliveAck {
            if frameWidth > 0 && frameHeight > 0 {
                statsText = "0 fps（画面静止节能中）· \(frameWidth)×\(frameHeight)"
            }
        } else if type == ScreenStreamConst.typeVideoFrame, let img = image {
            lastReceivedSeq = seq
            latestImage = img
            frameWidth = width
            frameHeight = height
            framesInWindow += 1
            bytesInWindow += imgSize
            let now = Int64(Date().timeIntervalSince1970 * 1000)
            if now - windowStartMs >= 1000 {
                let sec = max(0.5, Double(now - windowStartMs) / 1000.0)
                let fps = Double(framesInWindow) / sec
                let kbps = Double(bytesInWindow) / sec / 1024.0
                statsText = String(format: "%.0f fps · %.0f KB/s · %d×%d", fps, kbps, width, height)
                framesInWindow = 0
                bytesInWindow = 0
                windowStartMs = now
            } else if statsText.contains("正在连接") {
                statsText = "\(width)×\(height) · 已连接"
            }
        }
    }

    private func handleDrop(token: UUID, reason: String) {
        guard activeToken == token else { return }
        disconnect(clearError: false)
        if !reason.isEmpty { errorMessage = reason }
    }
}
