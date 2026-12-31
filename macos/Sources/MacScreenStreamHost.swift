import Foundation
import Network
import ScreenCaptureKit
import CoreGraphics
import CoreImage
import CoreMedia
import CoreVideo
import ImageIO
import ApplicationServices
import AppKit

/// On-demand TCP 53319 macOS Remote Desktop host powered by ScreenCaptureKit + Metal CIContext + CGEvent.
/// - Zero SCStream, zero CIContext, zero timers until a remote desktop viewer connects
/// - Hardware damage-driven delivery via ScreenCaptureKit (.complete frames only) + fast strided tile hash
/// - 3.5-second KeepAlive ACK circuit breaker tears down SCStream immediately on disconnect/stall
/// - Full CGEvent mouse, keyboard, semantic shortcut, and Unicode Chinese/Emoji injection
final class MacScreenStreamHost: NSObject {
    private let lock = NSLock()
    private let netQueue = DispatchQueue(label: "com.local.lanmediacontroller.screen-net", qos: .userInteractive)
    private let captureQueue = DispatchQueue(label: "com.local.lanmediacontroller.screen-cap", qos: .userInitiated)

    private var listener: NWListener?
    private var activeSession: ActiveStreamSession?
    private var _allowRemoteScreen = true
    private var _actualPort: UInt16 = ScreenStreamConst.defaultStreamPort
    private var _isListening = false

    var actualPort: UInt16 {
        lock.lock(); defer { lock.unlock() }; return _actualPort
    }

    var isListening: Bool {
        lock.lock(); defer { lock.unlock() }; return _isListening
    }

    var allowRemoteScreen: Bool {
        get { lock.lock(); defer { lock.unlock() }; return _allowRemoteScreen }
        set {
            lock.lock()
            _allowRemoteScreen = newValue
            let sess = newValue ? nil : activeSession
            if !newValue { activeSession = nil }
            lock.unlock()
            sess?.stop()
        }
    }

    static func hasScreenRecordingPermission() -> Bool { CGPreflightScreenCaptureAccess() }
    static func requestScreenRecordingPermission() { _ = CGRequestScreenCaptureAccess() }
    static func hasAccessibilityPermission() -> Bool { AXIsProcessTrusted() }
    static func requestAccessibilityPermission() {
        let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
        _ = AXIsProcessTrustedWithOptions([key: true] as CFDictionary)
    }

    static func openPrivacySettings(pane: String) {
        let target = pane == "accessibility"
            ? "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility"
            : "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture"
        if let u = URL(string: target) {
            DispatchQueue.main.async { NSWorkspace.shared.open(u) }
        }
    }

    func start(startingPort: UInt16 = ScreenStreamConst.defaultStreamPort) {
        lock.lock()
        if listener != nil { lock.unlock(); return }
        _isListening = false
        lock.unlock()
        let maxPort = startingPort <= UInt16.max - 5 ? startingPort + 5 : UInt16.max
        startListener(port: startingPort, maxPort: maxPort)
    }

    func stop() {
        lock.lock()
        let l = listener
        let s = activeSession
        listener = nil
        activeSession = nil
        _isListening = false
        lock.unlock()
        s?.stop()
        l?.cancel()
    }

    private func startListener(port: UInt16, maxPort: UInt16) {
        guard port <= maxPort, let nwPort = NWEndpoint.Port(rawValue: port) else { return }
        let tcpOpts = NWProtocolTCP.Options()
        tcpOpts.noDelay = true
        let params = NWParameters(tls: nil, tcp: tcpOpts)
        params.allowLocalEndpointReuse = true
        do {
            let l = try NWListener(using: params, on: nwPort)
            l.stateUpdateHandler = { [weak self] state in
                guard let self else { return }
                if case .ready = state {
                    self.lock.lock()
                    self._actualPort = port
                    self._isListening = true
                    self.lock.unlock()
                } else if case .failed = state {
                    l.cancel()
                    self.lock.lock()
                    if self.listener === l {
                        self.listener = nil
                        self._isListening = false
                    }
                    self.lock.unlock()
                    if port < maxPort {
                        self.startListener(port: port + 1, maxPort: maxPort)
                    }
                }
            }
            l.newConnectionHandler = { [weak self] conn in
                self?.handleIncomingConnection(conn)
            }
            lock.lock(); self.listener = l; lock.unlock()
            l.start(queue: netQueue)
        } catch {
            if port < maxPort {
                startListener(port: port + 1, maxPort: maxPort)
            }
        }
    }

    private func handleIncomingConnection(_ conn: NWConnection) {
        conn.start(queue: netQueue)
        let remoteIP = extractIP(conn)
        if !LanGuard.isPrivateLanAddress(remoteIP) {
            sendStatusAndClose(conn, status: ScreenHostStatus(ok: false, error: "仅允许局域网私网连接远程桌面"))
            return
        }

        // Enforce 3.5-second handshake timeout so stalled raw sockets never leak.
        var handshakeCompleted = false
        let handshakeTimer = DispatchSource.makeTimerSource(queue: netQueue)
        handshakeTimer.schedule(deadline: .now() + .milliseconds(3500))
        handshakeTimer.setEventHandler {
            if !handshakeCompleted {
                conn.cancel()
            }
            handshakeTimer.cancel()
        }
        handshakeTimer.resume()

        // Read 12-byte handshake header
        readExact(conn: conn, count: ScreenStreamConst.headerSize) { [weak self] header in
            guard let self, let header, header.count == ScreenStreamConst.headerSize,
                  header[0] == ScreenStreamConst.magic0, header[1] == ScreenStreamConst.magic1,
                  header[2] == ScreenStreamConst.typeHelloConfig else {
                handshakeCompleted = true
                handshakeTimer.cancel()
                self?.sendStatusAndClose(conn, status: ScreenHostStatus(ok: false, error: "无效的远程桌面握手帧"))
                return
            }
            let len = Int(Self.readUInt32BE(header, offset: 8))
            guard len > 0 && len <= 65536 else {
                handshakeCompleted = true
                handshakeTimer.cancel()
                conn.cancel()
                return
            }
            self.readExact(conn: conn, count: len) { [weak self] payload in
                handshakeCompleted = true
                handshakeTimer.cancel()
                guard let self, let payload,
                      let cfg = try? JSONDecoder().decode(ScreenHelloConfig.self, from: payload) else {
                    self?.sendStatusAndClose(conn, status: ScreenHostStatus(ok: false, error: "握手配置解析失败"))
                    return
                }
                guard cfg.client.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == ControlProtocol.clientHeaderValue else {
                    self.sendStatusAndClose(conn, status: ScreenHostStatus(ok: false, error: "客户端校验头不匹配"))
                    return
                }
                guard self.allowRemoteScreen else {
                    self.sendStatusAndClose(conn, status: ScreenHostStatus(ok: false, error: "目标 Mac 已在设置中关闭「远程桌面控屏」权限"))
                    return
                }
                guard CGPreflightScreenCaptureAccess() else {
                    self.sendStatusAndClose(conn, status: ScreenHostStatus(
                        ok: false,
                        error: "目标 Mac 尚未授予「屏幕录制」权限：请在 Mac 系统设置 → 隐私与安全性 → 屏幕录制 中勾选声屿并重启声屿。"
                    ))
                    return
                }

                let session = ActiveStreamSession(host: self, conn: conn, config: cfg, netQueue: self.netQueue, captureQueue: self.captureQueue)
                self.lock.lock()
                let previous = self.activeSession
                self.activeSession = session
                self.lock.unlock()
                previous?.stop()
                session.start()
            }
        }
    }

    fileprivate func clearSessionIfCurrent(_ session: ActiveStreamSession) {
        lock.lock()
        if activeSession === session { activeSession = nil }
        lock.unlock()
    }

    private func sendStatusAndClose(_ conn: NWConnection, status: ScreenHostStatus) {
        let payload = (try? JSONEncoder().encode(status)) ?? Data("{\"ok\":false}".utf8)
        let frame = ScreenStreamConst.encodeFrame(type: ScreenStreamConst.typeHostStatus, payload: payload)
        conn.send(content: frame, completion: .contentProcessed { _ in conn.cancel() })
    }

    private func extractIP(_ conn: NWConnection) -> String {
        if case .hostPort(let host, _) = conn.endpoint {
            var s = "\(host)"
            if let pct = s.firstIndex(of: "%") { s = String(s[..<pct]) }
            if s.hasPrefix("::ffff:") { s = String(s.dropFirst("::ffff:".count)) }
            return s
        }
        return ""
    }

    fileprivate func readExact(conn: NWConnection, count: Int, accumulated: Data = Data(), completion: @escaping (Data?) -> Void) {
        let remaining = count - accumulated.count
        if remaining <= 0 { completion(accumulated); return }
        conn.receive(minimumIncompleteLength: 1, maximumLength: remaining) { [weak self] data, _, isComplete, error in
            var buf = accumulated
            if let data { buf.append(data) }
            if buf.count >= count {
                completion(buf)
                return
            }
            if isComplete || error != nil {
                completion(nil)
                return
            }
            self?.readExact(conn: conn, count: count, accumulated: buf, completion: completion)
        }
    }

    fileprivate static func readUInt16BE(_ data: Data, offset: Int) -> UInt16 {
        (UInt16(data[offset]) << 8) | UInt16(data[offset + 1])
    }

    fileprivate static func readInt16BE(_ data: Data, offset: Int) -> Int16 {
        Int16(bitPattern: readUInt16BE(data, offset: offset))
    }

    fileprivate static func readUInt32BE(_ data: Data, offset: Int) -> UInt32 {
        (UInt32(data[offset]) << 24) | (UInt32(data[offset + 1]) << 16) | (UInt32(data[offset + 2]) << 8) | UInt32(data[offset + 3])
    }
}

// MARK: - Active Streaming Session (Created on Connect, Destroyed on Disconnect / 3.5s ACK Timeout)

private final class ActiveStreamSession: NSObject, SCStreamOutput, SCStreamDelegate {
    private weak var host: MacScreenStreamHost?
    private let conn: NWConnection
    private let netQueue: DispatchQueue
    private let captureQueue: DispatchQueue
    private let stateLock = NSLock()
    private let ciContext = CIContext(options: [.useSoftwareRenderer: false])
    private let rgbSpace = CGColorSpaceCreateDeviceRGB()

    private var config: ScreenHelloConfig
    private var scStream: SCStream?
    private var displays: [SCDisplay] = []
    private var activeDisplayIndex = 0
    private var watchdogTimer: DispatchSourceTimer?
    private var lastAckMs: Int64 = nowMillis()
    private var lastOutboundMs: Int64 = nowMillis()
    private var seq: UInt32 = 1
    private var prevHash: UInt64 = 0
    private var forceKeyframe = true
    private var sendInFlight = false
    private var leftButtonDown = false
    private var rightButtonDown = false
    private var middleButtonDown = false
    private var stopped = false

    init(host: MacScreenStreamHost, conn: NWConnection, config: ScreenHelloConfig, netQueue: DispatchQueue, captureQueue: DispatchQueue) {
        self.host = host
        self.conn = conn
        self.config = config
        self.netQueue = netQueue
        self.captureQueue = captureQueue
    }

    func start() {
        startWatchdog()
        readNextClientFrame()
        Task { [weak self] in
            await self?.configureAndStartCapture()
        }
    }

    func stop() {
        stateLock.lock()
        if stopped { stateLock.unlock(); return }
        stopped = true
        let s = scStream
        let w = watchdogTimer
        scStream = nil
        watchdogTimer = nil
        stateLock.unlock()

        w?.cancel()
        if let s {
            Task { try? await s.stopCapture() }
        }
        conn.cancel()
        host?.clearSessionIfCurrent(self)
    }

    private func startWatchdog() {
        let t = DispatchSource.makeTimerSource(queue: netQueue)
        t.schedule(deadline: .now() + .seconds(1), repeating: .seconds(1))
        t.setEventHandler { [weak self] in
            guard let self else { return }
            self.stateLock.lock()
            let last = self.lastAckMs
            let lastOut = self.lastOutboundMs
            let inFlight = self.sendInFlight
            let dead = self.stopped
            self.stateLock.unlock()
            if dead { return }
            let now = nowMillis()
            if now - last > ScreenStreamConst.ackTimeoutMs || !(self.host?.allowRemoteScreen ?? false) {
                self.stop()
                return
            }
            // Send 12-byte keepalive ping during static screens so mobile clients never hit read timeouts.
            if !inFlight && now - lastOut >= 2000 {
                self.stateLock.lock()
                self.lastOutboundMs = now
                self.stateLock.unlock()
                let ping = ScreenStreamConst.encodeFrame(type: ScreenStreamConst.typeKeepAliveAck, flags: 0, seq: 0, payload: Data())
                self.conn.send(content: ping, completion: .idempotent)
            }
        }
        stateLock.lock(); watchdogTimer = t; stateLock.unlock()
        t.resume()
    }

    private func configureAndStartCapture() async {
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
            let list = content.displays
            guard !list.isEmpty else {
                sendHostStatus(ScreenHostStatus(ok: false, error: "未检测到可用显示器"))
                stop()
                return
            }

            stateLock.lock()
            if stopped { stateLock.unlock(); return }
            self.displays = list
            let idx = min(max(0, config.displayIndex), list.count - 1)
            self.activeDisplayIndex = idx
            let maxW = min(2560, max(480, config.maxWidth <= 0 ? 1280 : config.maxWidth))
            let maxFps = min(60, max(5, config.maxFps <= 0 ? 24 : config.maxFps))
            self.forceKeyframe = true
            let oldStream = self.scStream
            self.scStream = nil
            stateLock.unlock()

            if let oldStream { try? await oldStream.stopCapture() }

            let disp = list[idx]
            let srcW = max(1, disp.width)
            let srcH = max(1, disp.height)
            let scale = srcW > maxW ? Double(maxW) / Double(srcW) : 1.0
            let dstW = max(64, Int((Double(srcW) * scale).rounded()) & ~1)
            let dstH = max(64, Int((Double(srcH) * scale).rounded()) & ~1)

            let filter = SCContentFilter(display: disp, excludingApplications: [], exceptingWindows: [])
            let scCfg = SCStreamConfiguration()
            scCfg.width = dstW
            scCfg.height = dstH
            scCfg.scalesToFit = true
            scCfg.minimumFrameInterval = CMTime(value: 1, timescale: CMTimeScale(maxFps))
            scCfg.showsCursor = true
            scCfg.pixelFormat = kCVPixelFormatType_32BGRA
            scCfg.queueDepth = 2

            let stream = SCStream(filter: filter, configuration: scCfg, delegate: self)
            try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: captureQueue)
            try await stream.startCapture()

            stateLock.lock()
            if stopped {
                stateLock.unlock()
                try? await stream.stopCapture()
                return
            }
            self.scStream = stream
            stateLock.unlock()

            let mainId = CGMainDisplayID()
            let descs = list.enumerated().map { (i, d) in
                ScreenDisplayDescriptor(
                    index: i,
                    name: d.displayID == mainId ? "显示器 \(i + 1)（主屏）" : "显示器 \(i + 1)",
                    width: d.width,
                    height: d.height,
                    isPrimary: d.displayID == mainId
                )
            }
            let inputOk = AXIsProcessTrusted()
            let note = inputOk
                ? "ScreenCaptureKit + Metal 硬件按需流 · 静止零帧发送"
                : "当前为只读观看模式：请在 Mac 系统设置 → 隐私与安全性 → 辅助功能中勾选声屿以开启键鼠控制"
            sendHostStatus(ScreenHostStatus(
                ok: true,
                hostPlatform: "macos",
                codec: "jpeg",
                inputAllowed: inputOk,
                activeDisplayIndex: idx,
                displays: descs,
                note: note
            ))
        } catch {
            sendHostStatus(ScreenHostStatus(ok: false, error: "启动 Mac 屏幕采集失败：\(error.localizedDescription)"))
            stop()
        }
    }

    private func sendHostStatus(_ status: ScreenHostStatus) {
        let payload = (try? JSONEncoder().encode(status)) ?? Data("{\"ok\":false}".utf8)
        let frame = ScreenStreamConst.encodeFrame(type: ScreenStreamConst.typeHostStatus, payload: payload)
        conn.send(content: frame, completion: .idempotent)
    }

    // MARK: - SCStreamOutput (Damage-Driven Hardware Capture Callback)

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen else { return }
        if let attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]],
           let statusRaw = attachments.first?[.status] as? Int,
           let status = SCFrameStatus(rawValue: statusRaw),
           status != .complete {
            return
        }

        guard let pb = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }

        stateLock.lock()
        if stopped || sendInFlight { stateLock.unlock(); return }
        let wantKey = forceKeyframe
        let oldHash = prevHash
        let qualityVal = min(0.92, max(0.40, Double(config.quality <= 0 ? 72 : config.quality) / 100.0))
        let dispIdx = UInt8(activeDisplayIndex)
        let dispCount = UInt8(max(1, displays.count))
        let fpsNow = UInt8(min(60, max(5, config.maxFps <= 0 ? 24 : config.maxFps)))
        stateLock.unlock()

        let hash = computeFastHash(pb)
        if !wantKey && hash == oldHash { return }

        let ciImg = CIImage(cvPixelBuffer: pb)
        let opts: [CIImageRepresentationOption: Any] = [
            CIImageRepresentationOption(rawValue: kCGImageDestinationLossyCompressionQuality as String): qualityVal
        ]
        guard let jpeg = ciContext.jpegRepresentation(of: ciImg, colorSpace: rgbSpace, options: opts), !jpeg.isEmpty else {
            return
        }

        let w = UInt16(min(65535, CVPixelBufferGetWidth(pb)))
        let h = UInt16(min(65535, CVPixelBufferGetHeight(pb)))
        var payload = Data(capacity: ScreenStreamConst.videoMetaSize + jpeg.count)
        var wBE = w.bigEndian
        var hBE = h.bigEndian
        withUnsafeBytes(of: &wBE) { payload.append(contentsOf: $0) }
        withUnsafeBytes(of: &hBE) { payload.append(contentsOf: $0) }
        payload.append(dispIdx)
        payload.append(dispCount)
        payload.append(fpsNow)
        payload.append(0)
        payload.append(jpeg)

        stateLock.lock()
        if stopped { stateLock.unlock(); return }
        prevHash = hash
        forceKeyframe = false
        sendInFlight = true
        lastOutboundMs = nowMillis()
        let curSeq = seq
        seq &+= 1
        stateLock.unlock()

        let flags = ScreenStreamConst.flagCodecJpeg | (wantKey ? ScreenStreamConst.flagKeyframe : 0)
        let packet = ScreenStreamConst.encodeFrame(type: ScreenStreamConst.typeVideoFrame, flags: flags, seq: curSeq, payload: payload)
        conn.send(content: packet, completion: .contentProcessed { [weak self] err in
            guard let self else { return }
            self.stateLock.lock()
            self.sendInFlight = false
            self.stateLock.unlock()
            if err != nil { self.stop() }
        })
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        stop()
    }

    private func computeFastHash(_ pb: CVPixelBuffer) -> UInt64 {
        CVPixelBufferLockBaseAddress(pb, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(pb, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddress(pb) else { return 0 }
        let width = CVPixelBufferGetWidth(pb)
        let height = CVPixelBufferGetHeight(pb)
        let bpr = CVPixelBufferGetBytesPerRow(pb)
        let rowStep = max(1, height / 36)
        let colStep = max(1, width / 48)
        let ptr = base.assumingMemoryBound(to: UInt8.self)
        var hash: UInt64 = 14695981039346656037
        var y = 0
        while y < height {
            let rowOff = y * bpr
            var x = 0
            while x < width {
                let off = rowOff + x * 4
                if off + 2 < rowOff + bpr {
                    let px = UInt64(ptr[off]) | (UInt64(ptr[off + 1]) << 8) | (UInt64(ptr[off + 2]) << 16)
                    hash ^= px
                    hash = hash &* 1099511628211
                }
                x += colStep
            }
            y += rowStep
        }
        return hash
    }

    // MARK: - Client Control & Input Reader Loop

    private func readNextClientFrame() {
        host?.readExact(conn: conn, count: ScreenStreamConst.headerSize) { [weak self] header in
            guard let self, let header, header.count == ScreenStreamConst.headerSize,
                  header[0] == ScreenStreamConst.magic0, header[1] == ScreenStreamConst.magic1 else {
                self?.stop()
                return
            }
            let type = header[2]
            let len = Int(MacScreenStreamHost.readUInt32BE(header, offset: 8))
            guard len >= 0 && len <= ScreenStreamConst.maxPayloadBytes else {
                self.stop()
                return
            }
            let processPayload: (Data) -> Void = { [weak self] payload in
                guard let self else { return }
                self.stateLock.lock()
                self.lastAckMs = nowMillis()
                self.stateLock.unlock()
                self.handleClientFrame(type: type, payload: payload)
                self.readNextClientFrame()
            }
            if len == 0 {
                processPayload(Data())
            } else {
                self.host?.readExact(conn: self.conn, count: len) { [weak self] payload in
                    guard let payload else { self?.stop(); return }
                    processPayload(payload)
                }
            }
        }
    }

    private func handleClientFrame(type: UInt8, payload: Data) {
        switch type {
        case ScreenStreamConst.typeKeepAliveAck:
            break

        case ScreenStreamConst.typeReconfig:
            if let re = try? JSONDecoder().decode(ScreenHelloConfig.self, from: payload) {
                stateLock.lock()
                self.config.displayIndex = re.displayIndex
                if re.maxWidth > 0 { self.config.maxWidth = re.maxWidth }
                if re.maxFps > 0 { self.config.maxFps = re.maxFps }
                if re.quality > 0 { self.config.quality = re.quality }
                self.forceKeyframe = true
                stateLock.unlock()
                Task { [weak self] in await self?.configureAndStartCapture() }
            }

        case ScreenStreamConst.typeInputMouse:
            guard payload.count >= 12, AXIsProcessTrusted() else { return }
            let mType = payload[0]
            let nx = Double(MacScreenStreamHost.readUInt16BE(payload, offset: 2)) / 65535.0
            let ny = Double(MacScreenStreamHost.readUInt16BE(payload, offset: 4)) / 65535.0
            let wd = MacScreenStreamHost.readInt16BE(payload, offset: 6)
            let whd = MacScreenStreamHost.readInt16BE(payload, offset: 8)
            let dIdx = Int(payload[10])
            injectMouse(mType: mType, normX: nx, normY: ny, wheelDelta: wd, wheelHDelta: whd, displayIdx: dIdx)

        case ScreenStreamConst.typeInputKey:
            guard payload.count >= 4, AXIsProcessTrusted() else { return }
            let kType = payload[0]
            let mods = payload[1]
            let key = MacScreenStreamHost.readUInt16BE(payload, offset: 2)
            injectKey(kType: kType, mods: mods, canonicalKey: key)

        case ScreenStreamConst.typeInputText:
            guard !payload.isEmpty, AXIsProcessTrusted(), let txt = String(data: payload, encoding: .utf8) else { return }
            injectUnicodeText(txt)

        default:
            break
        }
    }

    // MARK: - Native CGEvent Input Injection

    private func injectMouse(mType: UInt8, normX: Double, normY: Double, wheelDelta: Int16, wheelHDelta: Int16, displayIdx: Int) {
        stateLock.lock()
        let list = displays
        let useIdx = displayIdx < list.count ? displayIdx : activeDisplayIndex
        let dispId = useIdx < list.count ? list[useIdx].displayID : CGMainDisplayID()
        stateLock.unlock()

        let bounds = CGDisplayBounds(dispId)
        let pt = CGPoint(
            x: bounds.origin.x + max(0, min(1, normX)) * max(1, bounds.width - 1),
            y: bounds.origin.y + max(0, min(1, normY)) * max(1, bounds.height - 1)
        )

        let post = { (evType: CGEventType, btn: CGMouseButton, clicks: Int64) in
            if let ev = CGEvent(mouseEventSource: nil, mouseType: evType, mouseCursorPosition: pt, mouseButton: btn) {
                if clicks > 1 { ev.setIntegerValueField(.mouseEventClickState, value: clicks) }
                ev.post(tap: .cghidEventTap)
            }
        }

        switch mType {
        case ScreenStreamConst.mouseMove:
            stateLock.lock()
            let lDown = leftButtonDown
            let rDown = rightButtonDown
            let mDown = middleButtonDown
            stateLock.unlock()
            if lDown {
                post(.leftMouseDragged, .left, 1)
            } else if rDown {
                post(.rightMouseDragged, .right, 1)
            } else if mDown {
                post(.otherMouseDragged, .center, 1)
            } else {
                post(.mouseMoved, .left, 1)
            }
        case ScreenStreamConst.mouseLeftDown:
            stateLock.lock(); leftButtonDown = true; stateLock.unlock()
            post(.leftMouseDown, .left, 1)
        case ScreenStreamConst.mouseLeftUp:
            stateLock.lock(); leftButtonDown = false; stateLock.unlock()
            post(.leftMouseUp, .left, 1)
        case ScreenStreamConst.mouseRightDown:
            stateLock.lock(); rightButtonDown = true; stateLock.unlock()
            post(.rightMouseDown, .right, 1)
        case ScreenStreamConst.mouseRightUp:
            stateLock.lock(); rightButtonDown = false; stateLock.unlock()
            post(.rightMouseUp, .right, 1)
        case ScreenStreamConst.mouseMiddleDown:
            stateLock.lock(); middleButtonDown = true; stateLock.unlock()
            post(.otherMouseDown, .center, 1)
        case ScreenStreamConst.mouseMiddleUp:
            stateLock.lock(); middleButtonDown = false; stateLock.unlock()
            post(.otherMouseUp, .center, 1)
        case ScreenStreamConst.mouseDoubleClick:
            post(.leftMouseDown, .left, 1)
            post(.leftMouseUp, .left, 1)
            post(.leftMouseDown, .left, 2)
            post(.leftMouseUp, .left, 2)
        case ScreenStreamConst.mouseWheel:
            post(.mouseMoved, .left, 1)
            if let ev = CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 2, wheel1: Int32(wheelDelta * 3), wheel2: Int32(wheelHDelta * 3), wheel3: 0) {
                ev.location = pt
                ev.post(tap: .cghidEventTap)
            }
        default:
            break
        }
    }

    private func injectKey(kType: UInt8, mods: UInt8, canonicalKey: UInt16) {
        switch canonicalKey {
        case ScreenStreamConst.keyCopy: postMacChord(flags: .maskCommand, code: 8); return       // Cmd+C
        case ScreenStreamConst.keyPaste: postMacChord(flags: .maskCommand, code: 9); return      // Cmd+V
        case ScreenStreamConst.keyUndo: postMacChord(flags: .maskCommand, code: 6); return       // Cmd+Z
        case ScreenStreamConst.keySelectAll: postMacChord(flags: .maskCommand, code: 0); return  // Cmd+A
        case ScreenStreamConst.keyTaskSwitch: postMacChord(flags: .maskCommand, code: 48); return // Cmd+Tab
        case ScreenStreamConst.keyShowDesktop: postMacChord(flags: [], code: 103); return        // F11
        case ScreenStreamConst.keySearch: postMacChord(flags: .maskCommand, code: 49); return    // Cmd+Space
        case ScreenStreamConst.keyCloseWindow: postMacChord(flags: .maskCommand, code: 13); return // Cmd+W
        default: break
        }

        guard let kc = mapCanonicalToMacKeyCode(canonicalKey) else { return }
        var flags = CGEventFlags()
        if (mods & ScreenStreamConst.modCtrl) != 0 { flags.insert(.maskControl) }
        if (mods & ScreenStreamConst.modShift) != 0 { flags.insert(.maskShift) }
        if (mods & ScreenStreamConst.modAlt) != 0 { flags.insert(.maskAlternate) }
        if (mods & ScreenStreamConst.modMeta) != 0 { flags.insert(.maskCommand) }

        if kType == ScreenStreamConst.keyDown || kType == ScreenStreamConst.keyTap {
            if let ev = CGEvent(keyboardEventSource: nil, virtualKey: kc, keyDown: true) {
                ev.flags = flags; ev.post(tap: .cghidEventTap)
            }
        }
        if kType == ScreenStreamConst.keyUp || kType == ScreenStreamConst.keyTap {
            if let ev = CGEvent(keyboardEventSource: nil, virtualKey: kc, keyDown: false) {
                ev.flags = flags; ev.post(tap: .cghidEventTap)
            }
        }
    }

    private func postMacChord(flags: CGEventFlags, code: CGKeyCode) {
        if let down = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: true) {
            down.flags = flags; down.post(tap: .cghidEventTap)
        }
        if let up = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: false) {
            up.flags = flags; up.post(tap: .cghidEventTap)
        }
    }

    private func injectUnicodeText(_ text: String) {
        let utf16 = Array(text.utf16)
        guard !utf16.isEmpty else { return }
        // macOS CGEvent.keyboardSetUnicodeString truncates beyond 20 UTF-16 code units;
        // chunk safely in slices of <= 16 without splitting UTF-16 surrogate pairs (Emoji).
        var idx = 0
        while idx < utf16.count {
            var end = min(utf16.count, idx + 16)
            if end < utf16.count {
                let lastUnit = utf16[end - 1]
                if lastUnit >= 0xD800 && lastUnit <= 0xDBFF {
                    end -= 1
                }
            }
            if end <= idx { end = min(utf16.count, idx + 2) }
            let slice = Array(utf16[idx..<end])
            if let down = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: true) {
                down.keyboardSetUnicodeString(stringLength: slice.count, unicodeString: slice)
                down.post(tap: .cghidEventTap)
            }
            if let up = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: false) {
                up.keyboardSetUnicodeString(stringLength: slice.count, unicodeString: slice)
                up.post(tap: .cghidEventTap)
            }
            idx = end
        }
    }

    private func mapCanonicalToMacKeyCode(_ code: UInt16) -> CGKeyCode? {
        switch code {
        case ScreenStreamConst.keyEscape: return 53
        case ScreenStreamConst.keyReturn: return 36
        case ScreenStreamConst.keyTab: return 48
        case ScreenStreamConst.keyBackspace: return 51
        case ScreenStreamConst.keyDelete: return 117
        case ScreenStreamConst.keyInsert: return 114
        case ScreenStreamConst.keySpace: return 49
        case ScreenStreamConst.keyLeft: return 123
        case ScreenStreamConst.keyRight: return 124
        case ScreenStreamConst.keyUpKey: return 126
        case ScreenStreamConst.keyDownKey: return 125
        case ScreenStreamConst.keyHome: return 115
        case ScreenStreamConst.keyEnd: return 119
        case ScreenStreamConst.keyPageUp: return 116
        case ScreenStreamConst.keyPageDown: return 121
        case ScreenStreamConst.keyMinus: return 27
        case ScreenStreamConst.keyEqual: return 24
        case ScreenStreamConst.keyLeftBracket: return 33
        case ScreenStreamConst.keyRightBracket: return 30
        case ScreenStreamConst.keyBackslash: return 42
        case ScreenStreamConst.keySemicolon: return 41
        case ScreenStreamConst.keyQuote: return 39
        case ScreenStreamConst.keyGrave: return 50
        case ScreenStreamConst.keyComma: return 43
        case ScreenStreamConst.keyPeriod: return 47
        case ScreenStreamConst.keySlash: return 44
        case 30: return 122; case 31: return 120; case 32: return 99; case 33: return 118
        case 34: return 96; case 35: return 97; case 36: return 98; case 37: return 100
        case 38: return 101; case 39: return 109; case 40: return 103; case 41: return 111
        case 48: return 29; case 49: return 18; case 50: return 19; case 51: return 20; case 52: return 21
        case 53: return 23; case 54: return 22; case 55: return 26; case 56: return 28; case 57: return 25
        case 65: return 0; case 66: return 11; case 67: return 8; case 68: return 2; case 69: return 14
        case 70: return 3; case 71: return 5; case 72: return 4; case 73: return 34; case 74: return 38
        case 75: return 40; case 76: return 37; case 77: return 46; case 78: return 45; case 79: return 31
        case 80: return 35; case 81: return 12; case 82: return 15; case 83: return 1; case 84: return 17
        case 85: return 32; case 86: return 9; case 87: return 13; case 88: return 7; case 89: return 16; case 90: return 6
        default: return nil
        }
    }
}
