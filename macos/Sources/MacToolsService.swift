import Foundation
import AppKit
import CryptoKit

/// Phase 3 macOS Productivity Hub service:
/// - Zero-polling when AutoClipboardSync is off; lightweight changeCount integer check when on, with SHA-256 anti-loop guard
/// - True 64 KB streaming file receiver writing directly to ~/Downloads/SoundIsle with incremental CryptoKit SHA-256
/// - Strict http/https-only remote URL opener
/// - Host-whitelisted Quick Actions (zero arbitrary remote shell)
final class MacToolsService {
    static let maxReceiveFileBytes: Int64 = 4 * 1024 * 1024 * 1024 // 4 GiB
    static let maxClipboardChars = 256_000

    private let lock = NSLock()
    private let watchQueue = DispatchQueue(label: "com.local.lanmediacontroller.clipboard-watch", qos: .utility)
    private var timer: DispatchSourceTimer?

    private var _autoClipboardSync = false
    private var lastChangeCount: Int = 0
    private var lastAppliedRemoteHash: String = ""
    private var lastBroadcastHash: String = ""
    private var lastSourceAlias: String = ""
    private var lastClipboardUpdatedAt: Int64 = 0
    private var recentFiles: [ReceivedFileRecord] = []

    var onLocalClipboardChanged: ((String, String) -> Void)?

    let receiveDirectoryURL: URL = {
        let dl = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Downloads")
        return dl.appendingPathComponent("SoundIsle", isDirectory: true)
    }()

    static let builtInActions: [QuickActionItem] = [
        QuickActionItem(id: "open_downloads", name: "打开接收文件夹", subtitle: "在访达中打开 Downloads/SoundIsle 查看收到的文件", category: "文件"),
        QuickActionItem(id: "open_desktop", name: "打开桌面文件夹", subtitle: "在访达中快速定位 Mac 桌面目录", category: "文件"),
        QuickActionItem(id: "empty_clipboard", name: "清空目标剪贴板", subtitle: "立即清除 Mac 剪贴板中的文本或敏感内容", category: "隐私"),
        QuickActionItem(id: "open_sound_settings", name: "打开声音设置", subtitle: "在 Mac 直接打开系统声音输出与输入设置页", category: "系统"),
        QuickActionItem(id: "open_display_settings", name: "打开显示器设置", subtitle: "在 Mac 直接打开分辨率、缩放与多屏排列设置", category: "系统"),
        QuickActionItem(id: "open_network_settings", name: "打开网络设置", subtitle: "在 Mac 直接查看 Wi-Fi 与局域网状态", category: "系统")
    ]

    var autoClipboardSync: Bool {
        lock.lock()
        defer { lock.unlock() }
        return _autoClipboardSync
    }

    deinit {
        setAutoClipboardSync(false)
    }

    static func computeSha256(_ text: String) -> String {
        guard !text.isEmpty else { return "" }
        let digest = SHA256.hash(data: Data(text.utf8))
        return digest.map { String(format: "%02x", $0) }.joined()
    }

    static func sanitizeFileName(_ raw: String) -> String {
        let leaf = (raw.replacingOccurrences(of: "\\", with: "/") as NSString).lastPathComponent
            .trimmingCharacters(in: .whitespacesAndNewlines)
        if leaf.isEmpty || leaf == "." || leaf == ".." { return "received-file.bin" }
        let forbidden = CharacterSet(charactersIn: "/:\\\0\r\n\t")
        let cleaned = leaf.components(separatedBy: forbidden).joined(separator: "_")
            .trimmingCharacters(in: CharacterSet(charactersIn: ". "))
        if cleaned.isEmpty { return "received-file.bin" }
        if cleaned.count > 150 {
            let ext = (cleaned as NSString).pathExtension
            let stem = (cleaned as NSString).deletingPathExtension
            let keep = max(16, 150 - ext.count - 1)
            return ext.isEmpty ? String(cleaned.prefix(150)) : "\(String(stem.prefix(keep))).\(ext)"
        }
        return cleaned
    }

    func setAutoClipboardSync(_ enabled: Bool) {
        if enabled {
            // Read NSPasteboard on main thread BEFORE acquiring lock to prevent main-thread lock inversion deadlocks.
            let (cnt, text) = readClipboardState()
            let initialHash = Self.computeSha256(text)
            lock.lock()
            if _autoClipboardSync {
                lock.unlock()
                return
            }
            _autoClipboardSync = true
            lastChangeCount = cnt
            lastBroadcastHash = initialHash
            timer?.cancel()
            let t = DispatchSource.makeTimerSource(queue: watchQueue)
            t.schedule(deadline: .now() + .milliseconds(1500), repeating: .milliseconds(1500), leeway: .milliseconds(250))
            t.setEventHandler { [weak self] in
                self?.checkClipboardChangeIfEnabled()
            }
            timer = t
            lock.unlock()
            t.resume()
        } else {
            lock.lock()
            if !_autoClipboardSync {
                lock.unlock()
                return
            }
            _autoClipboardSync = false
            timer?.cancel()
            timer = nil
            lock.unlock()
        }
    }

    private func checkClipboardChangeIfEnabled() {
        guard autoClipboardSync else { return }
        let currentCount = readChangeCount()
        lock.lock()
        let changed = currentCount != lastChangeCount
        if changed { lastChangeCount = currentCount }
        lock.unlock()
        guard changed else { return }

        var text = readClipboardText()
        guard !text.isEmpty else { return }
        if text.count > Self.maxClipboardChars { text = String(text.prefix(Self.maxClipboardChars)) }
        let hash = Self.computeSha256(text)

        lock.lock()
        if hash == lastAppliedRemoteHash || hash == lastBroadcastHash {
            lock.unlock()
            return
        }
        lastBroadcastHash = hash
        lastClipboardUpdatedAt = Self.nowMs()
        lock.unlock()

        onLocalClipboardChanged?(text, hash)
    }

    func getClipboardSnapshot() -> ClipboardSnapshot {
        var text = readClipboardText()
        if text.count > Self.maxClipboardChars { text = String(text.prefix(Self.maxClipboardChars)) }
        let hash = Self.computeSha256(text)
        lock.lock()
        defer { lock.unlock() }
        return ClipboardSnapshot(
            ok: true,
            error: "",
            supported: true,
            text: text,
            hash: hash,
            autoSyncEnabled: _autoClipboardSync,
            sourceAlias: lastSourceAlias,
            updatedAt: lastClipboardUpdatedAt > 0 ? lastClipboardUpdatedAt : Self.nowMs()
        )
    }

    func applyRemoteClipboard(_ req: ClipboardPushRequest) -> ClipboardSnapshot {
        if req.auto && !autoClipboardSync {
            return getClipboardSnapshot()
        }
        var text = req.text
        if text.count > Self.maxClipboardChars { text = String(text.prefix(Self.maxClipboardChars)) }
        let hash = req.hash.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            ? Self.computeSha256(text)
            : req.hash.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()

        lock.lock()
        let skip = !hash.isEmpty && hash == lastAppliedRemoteHash
        if !skip {
            lastAppliedRemoteHash = hash
            lastBroadcastHash = hash
            lastSourceAlias = req.sourceAlias
            lastClipboardUpdatedAt = Self.nowMs()
        }
        let syncOn = _autoClipboardSync
        lock.unlock()

        if !skip {
            let newCount = writeClipboardText(text)
            lock.lock()
            lastChangeCount = newCount
            lock.unlock()
        }

        return ClipboardSnapshot(
            ok: true,
            error: "",
            supported: true,
            text: text,
            hash: hash,
            autoSyncEnabled: syncOn,
            sourceAlias: req.sourceAlias,
            updatedAt: Self.nowMs()
        )
    }

    func getToolsSnapshot() -> ToolsSnapshot {
        let clip = readClipboardText()
        let hash = Self.computeSha256(clip)
        let preview = clip.count > 240 ? String(clip.prefix(240)) + "…" : clip
        lock.lock()
        let syncOn = _autoClipboardSync
        let files = recentFiles
        lock.unlock()
        return ToolsSnapshot(
            ok: true,
            error: "",
            supported: true,
            autoClipboardSync: syncOn,
            clipboardPreview: preview,
            clipboardHash: hash,
            receiveDir: receiveDirectoryURL.path,
            actions: Self.builtInActions,
            recentFiles: files,
            note: "剪贴板开启后仅检测 changeCount 整数并按 SHA-256 防回环；文件采用 64KB 流式直写磁盘",
            updatedAt: Self.nowMs()
        )
    }

    func openUrl(_ rawUrl: String) -> ToolActionResult {
        var trimmed = rawUrl.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            return ToolActionResult(ok: false, error: "请输入要打开的网址")
        }
        if !trimmed.contains("://") { trimmed = "https://" + trimmed }
        guard let comps = URLComponents(string: trimmed),
              let scheme = comps.scheme?.lowercased(),
              (scheme == "http" || scheme == "https"),
              let url = comps.url else {
            return ToolActionResult(ok: false, error: "安全限制：仅允许打开 http:// 或 https:// 网页链接")
        }

        var opened = false
        let work = { opened = NSWorkspace.shared.open(url) }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        if opened {
            return ToolActionResult(ok: true, message: "已在 Mac 浏览器打开：\(url.host ?? url.absoluteString)")
        }
        return ToolActionResult(ok: false, error: "无法调用默认浏览器打开该链接")
    }

    func runQuickAction(_ actionId: String) -> ToolActionResult {
        let id = actionId.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard Self.builtInActions.contains(where: { $0.id == id }) else {
            return ToolActionResult(ok: false, error: "未登记的快捷指令：仅允许执行目标 Mac 本机白名单预设项")
        }

        switch id {
        case "open_downloads":
            try? FileManager.default.createDirectory(at: receiveDirectoryURL, withIntermediateDirectories: true)
            let url = receiveDirectoryURL
            DispatchQueue.main.async { NSWorkspace.shared.open(url) }
            return ToolActionResult(ok: true, message: "已在访达打开 Downloads/SoundIsle")

        case "open_desktop":
            let desk = URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Desktop")
            DispatchQueue.main.async { NSWorkspace.shared.open(desk) }
            return ToolActionResult(ok: true, message: "已在访达打开桌面文件夹")

        case "empty_clipboard":
            let cnt = clearClipboard()
            lock.lock()
            lastChangeCount = cnt
            lastAppliedRemoteHash = ""
            lastBroadcastHash = ""
            lock.unlock()
            return ToolActionResult(ok: true, message: "已清空目标 Mac 剪贴板")

        case "open_sound_settings":
            if let u = URL(string: "x-apple.systempreferences:com.apple.Sound-Settings.extension") {
                DispatchQueue.main.async { NSWorkspace.shared.open(u) }
            }
            return ToolActionResult(ok: true, message: "已打开系统声音设置")

        case "open_display_settings":
            if let u = URL(string: "x-apple.systempreferences:com.apple.Displays-Settings.extension") {
                DispatchQueue.main.async { NSWorkspace.shared.open(u) }
            }
            return ToolActionResult(ok: true, message: "已打开系统显示器设置")

        case "open_network_settings":
            if let u = URL(string: "x-apple.systempreferences:com.apple.Network-Settings.extension") {
                DispatchQueue.main.async { NSWorkspace.shared.open(u) }
            }
            return ToolActionResult(ok: true, message: "已打开网络设置")

        default:
            return ToolActionResult(ok: false, error: "未登记的快捷指令")
        }
    }

    // MARK: - Chunked Streaming File Receiver (Zero RAM Spike)

    final class StreamingFileSession {
        let safeName: String
        let expectedLength: Int64
        let expectedSha256: String
        let senderAlias: String
        let partURL: URL
        private let handle: FileHandle
        private var hasher = SHA256()
        private(set) var writtenBytes: Int64 = 0
        private var closed = false

        init(receiveDir: URL, rawFileName: String, expectedLength: Int64, expectedSha256: String, senderAlias: String) throws {
            try FileManager.default.createDirectory(at: receiveDir, withIntermediateDirectories: true)
            self.safeName = MacToolsService.sanitizeFileName(rawFileName)
            self.expectedLength = expectedLength
            self.expectedSha256 = expectedSha256.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            self.senderAlias = senderAlias
            self.partURL = receiveDir.appendingPathComponent(".soundisle-\(UUID().uuidString.lowercased()).part")
            FileManager.default.createFile(atPath: partURL.path, contents: nil)
            self.handle = try FileHandle(forWritingTo: partURL)
        }

        func append(_ data: Data) throws {
            guard !closed, !data.isEmpty else { return }
            let remaining = expectedLength - writtenBytes
            guard remaining > 0 else { return }
            let slice = Int64(data.count) <= remaining ? data : data.prefix(Int(remaining))
            try handle.write(contentsOf: slice)
            hasher.update(data: slice)
            writtenBytes += Int64(slice.count)
        }

        func finish(receiveDir: URL) -> ToolActionResult {
            guard !closed else { return ToolActionResult(ok: false, error: "传输会话已关闭") }
            closed = true
            try? handle.synchronize()
            try? handle.close()

            if writtenBytes != expectedLength {
                try? FileManager.default.removeItem(at: partURL)
                return ToolActionResult(ok: false, error: "文件传输中断（已收 \(writtenBytes)/\(expectedLength) 字节）")
            }

            let actualSha = hasher.finalize().map { String(format: "%02x", $0) }.joined()
            if !expectedSha256.isEmpty && expectedSha256 != actualSha {
                try? FileManager.default.removeItem(at: partURL)
                return ToolActionResult(ok: false, error: "文件 SHA-256 完整性校验失败，已清理损坏临时文件")
            }

            let dest = MacToolsService.pickUniqueDestination(in: receiveDir, fileName: safeName)
            do {
                try FileManager.default.moveItem(at: partURL, to: dest)
                return ToolActionResult(
                    ok: true,
                    message: "已接收文件：\(dest.lastPathComponent)",
                    savedPath: dest.path,
                    sizeBytes: writtenBytes
                )
            } catch {
                try? FileManager.default.removeItem(at: partURL)
                return ToolActionResult(ok: false, error: "保存接收文件失败：\(error.localizedDescription)")
            }
        }

        func abort() {
            guard !closed else { return }
            closed = true
            try? handle.close()
            try? FileManager.default.removeItem(at: partURL)
        }
    }

    func beginStreamingFile(rawFileName: String, contentLength: Int64, expectedSha256: String, senderAlias: String) -> (StreamingFileSession?, ToolActionResult?) {
        if contentLength < 0 || contentLength > Self.maxReceiveFileBytes {
            return (nil, ToolActionResult(ok: false, error: "文件大小非法或超过单文件 4GB 上限"))
        }
        do {
            let sess = try StreamingFileSession(
                receiveDir: receiveDirectoryURL,
                rawFileName: rawFileName,
                expectedLength: contentLength,
                expectedSha256: expectedSha256,
                senderAlias: senderAlias
            )
            return (sess, nil)
        } catch {
            return (nil, ToolActionResult(ok: false, error: "无法创建接收文件：\(error.localizedDescription)"))
        }
    }

    func finalizeStreamingFile(_ session: StreamingFileSession) -> ToolActionResult {
        let res = session.finish(receiveDir: receiveDirectoryURL)
        if res.ok {
            let name = URL(fileURLWithPath: res.savedPath).lastPathComponent
            lock.lock()
            recentFiles.insert(ReceivedFileRecord(
                fileName: name,
                sizeBytes: res.sizeBytes,
                savedPath: res.savedPath,
                senderAlias: session.senderAlias,
                receivedAt: Self.nowMs()
            ), at: 0)
            if recentFiles.count > 10 { recentFiles.removeLast(recentFiles.count - 10) }
            lock.unlock()
        }
        return res
    }

    private static func pickUniqueDestination(in dir: URL, fileName: String) -> URL {
        let first = dir.appendingPathComponent(fileName)
        if !FileManager.default.fileExists(atPath: first.path) { return first }
        let stem = (fileName as NSString).deletingPathExtension
        let ext = (fileName as NSString).pathExtension
        for i in 1..<1000 {
            let name = ext.isEmpty ? "\(stem) (\(i))" : "\(stem) (\(i)).\(ext)"
            let next = dir.appendingPathComponent(name)
            if !FileManager.default.fileExists(atPath: next.path) { return next }
        }
        let suffix = UUID().uuidString.prefix(6)
        let fallback = ext.isEmpty ? "\(stem)-\(suffix)" : "\(stem)-\(suffix).\(ext)"
        return dir.appendingPathComponent(fallback)
    }

    // MARK: - Pasteboard Helpers

    private func readChangeCount() -> Int {
        var count = 0
        let work = { count = NSPasteboard.general.changeCount }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        return count
    }

    func readClipboardText() -> String {
        var text = ""
        let work = { text = NSPasteboard.general.string(forType: .string) ?? "" }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        return text
    }

    private func readClipboardState() -> (Int, String) {
        var count = 0
        var text = ""
        let work = {
            count = NSPasteboard.general.changeCount
            text = NSPasteboard.general.string(forType: .string) ?? ""
        }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        return (count, text)
    }

    private func writeClipboardText(_ text: String) -> Int {
        var count = 0
        let work = {
            let pb = NSPasteboard.general
            pb.clearContents()
            pb.setString(text, forType: .string)
            count = pb.changeCount
        }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        return count
    }

    private func clearClipboard() -> Int {
        var count = 0
        let work = {
            let pb = NSPasteboard.general
            pb.clearContents()
            count = pb.changeCount
        }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        return count
    }

    private static func nowMs() -> Int64 { Int64(Date().timeIntervalSince1970 * 1000) }
}
