import Foundation
import AppKit

final class MacMediaController {
    private let queue = DispatchQueue(label: "com.local.lanmediacontroller.macmedia", qos: .userInitiated)
    private var streamProcess: Process?
    private var scriptPollTimer: DispatchSourceTimer?
    private var lineBuffer = Data()
    private var stopped = false

    private var mediaRemoteState = PlayerState()
    private var extraScriptStates: [String: PlayerState] = [:]
    private var blockedScriptBundles: Set<String> = []

    var onStateChanged: ((PlayerState, [PlayerState]) -> Void)?

    private var adapterScriptPath: String? {
        guard let resURL = Bundle.main.resourceURL else { return nil }
        let path = resURL.appendingPathComponent("mediaremote-adapter/mediaremote-adapter.pl").path
        return FileManager.default.fileExists(atPath: path) ? path : nil
    }

    private var adapterFrameworkPath: String? {
        guard let resURL = Bundle.main.resourceURL else { return nil }
        let path = resURL.appendingPathComponent("mediaremote-adapter/MediaRemoteAdapter.framework").path
        return FileManager.default.fileExists(atPath: path) ? path : nil
    }

    func start() {
        queue.async { [weak self] in
            guard let self else { return }
            self.stopped = false
            self.fetchInitialSnapshot()
            self.launchStreamProcess()
            self.startExtraPlayersPolling()
        }
    }

    func stop() {
        queue.async { [weak self] in
            guard let self else { return }
            self.stopped = true
            self.scriptPollTimer?.cancel()
            self.scriptPollTimer = nil
            self.streamProcess?.terminate()
            self.streamProcess = nil
        }
    }

    func execute(action: String, position: Double = 0, sourceId: String? = nil) {
        queue.async { [weak self] in
            guard let self else { return }
            let target = (sourceId ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            var ok = false

            // Direct per-app AppleScript control when targeting a known scriptable desktop player
            if ["com.apple.music", "com.spotify.client", "org.videolan.vlc"].contains(target),
               !self.blockedScriptBundles.contains(target),
               self.isAppRunning(bundleId: target) {
                ok = self.runAppleScriptCommand(bundleId: target, action: action, position: position)
            }

            if !ok {
                ok = self.runAdapterCommand(action: action, position: position)
            }
            if !ok {
                self.sendFallbackMediaKey(action: action)
            }

            self.queue.asyncAfter(deadline: .now() + 0.25) { [weak self] in
                self?.fetchInitialSnapshot()
                self?.pollRunningScriptablePlayers()
            }
        }
    }

    // MARK: - Supplemental Multi-Source Query for Running Scriptable Players (Apple Music / Spotify / VLC)
    // Pure AppleScript (never JXA/WebKit); only touches apps that are already running.

    private func startExtraPlayersPolling() {
        scriptPollTimer?.cancel()
        let timer = DispatchSource.makeTimerSource(queue: queue)
        timer.schedule(deadline: .now() + 1.2, repeating: 3.0)
        timer.setEventHandler { [weak self] in
            self?.pollRunningScriptablePlayers()
        }
        scriptPollTimer = timer
        timer.resume()
    }

    private func isAppRunning(bundleId: String) -> Bool {
        NSRunningApplication.runningApplications(withBundleIdentifier: bundleId).contains { !$0.isTerminated }
    }

    private func pollRunningScriptablePlayers() {
        guard !stopped else { return }
        let mrId = mediaRemoteState.effectiveSourceId
        let candidates: [(bundleId: String, appName: String)] = [
            ("com.apple.Music", "Apple Music"),
            ("com.spotify.client", "Spotify"),
            ("org.videolan.vlc", "VLC")
        ]

        var nextExtras: [String: PlayerState] = [:]
        for item in candidates {
            let key = item.bundleId.lowercased()
            if blockedScriptBundles.contains(key) { continue }
            if !isAppRunning(bundleId: item.bundleId) { continue }
            // Skip duplicate query if MediaRemote is already streaming this exact app
            if mrId == key && mediaRemoteState.hasMedia { continue }
            if let st = queryScriptablePlayer(bundleId: key, displayName: item.appName) {
                nextExtras[key] = st
            }
        }

        if nextExtras != extraScriptStates {
            extraScriptStates = nextExtras
            emitCombinedState()
        }
    }

    private func queryScriptablePlayer(bundleId: String, displayName: String) -> PlayerState? {
        let script: String
        switch bundleId {
        case "com.apple.music":
            script = """
            tell application id "com.apple.Music"
                set st to (player state as string)
                if st is "stopped" then return "STOPPED"
                set tName to name of current track
                set tArtist to artist of current track
                set tDur to duration of current track
                set tPos to player position
                return st & linefeed & tName & linefeed & tArtist & linefeed & tPos & linefeed & tDur
            end tell
            """
        case "com.spotify.client":
            script = """
            tell application id "com.spotify.client"
                set st to (player state as string)
                if st is "stopped" then return "STOPPED"
                set tName to name of current track
                set tArtist to artist of current track
                set tDur to (duration of current track) / 1000.0
                set tPos to player position
                return st & linefeed & tName & linefeed & tArtist & linefeed & tPos & linefeed & tDur
            end tell
            """
        case "org.videolan.vlc":
            script = """
            tell application id "org.videolan.vlc"
                if name of current item is missing value then return "STOPPED"
                set isP to playing
                set st to "paused"
                if isP then set st to "playing"
                set tName to name of current item
                set tDur to duration of current item
                set tPos to current time
                return st & linefeed & tName & linefeed & "" & linefeed & tPos & linefeed & tDur
            end tell
            """
        default:
            return nil
        }

        let (code, stdout, stderr) = runProcess(executable: "/usr/bin/osascript", args: ["-e", script])
        if code != 0 {
            if stderr.contains("-1743") || stderr.lowercased().contains("not authorized") {
                blockedScriptBundles.insert(bundleId)
            }
            return nil
        }

        let trimmed = stdout.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty || trimmed == "STOPPED" { return nil }
        let lines = trimmed.components(separatedBy: .newlines)
        guard lines.count >= 5 else { return nil }

        let isPlaying = lines[0].trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == "playing"
        let title = lines[1].trimmingCharacters(in: .whitespacesAndNewlines)
        let artist = lines[2].trimmingCharacters(in: .whitespacesAndNewlines)
        let pos = max(0, Double(lines[3].trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: ",", with: ".")) ?? 0)
        let dur = max(0, Double(lines[4].trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: ",", with: ".")) ?? 0)

        guard !title.isEmpty || isPlaying || dur > 0 else { return nil }
        return PlayerState(
            sourceId: bundleId,
            appName: displayName,
            title: title,
            artist: artist,
            isPlaying: isPlaying,
            position: pos,
            duration: dur,
            hasMedia: true,
            updatedAt: nowMillis()
        )
    }

    private func runAppleScriptCommand(bundleId: String, action: String, position: Double) -> Bool {
        let posStr = String(format: "%.2f", max(0, position))
        let body: String
        if bundleId == "org.videolan.vlc" {
            switch action {
            case "play": body = "if not playing then play"
            case "pause": body = "if playing then play"
            case "toggle": body = "play"
            case "next": body = "next"
            case "prev": body = "previous"
            case "seek": body = "set current time to \(Int(max(0, position)))\nif not playing then play"
            default: return false
            }
        } else {
            switch action {
            case "play": body = "play"
            case "pause": body = "pause"
            case "toggle": body = "playpause"
            case "next": body = "next track"
            case "prev": body = "previous track"
            case "seek": body = "set player position to \(posStr)\nplay"
            default: return false
            }
        }

        let script = "tell application id \"\(bundleId)\"\n\(body)\nend tell"
        let (code, _, stderr) = runProcess(executable: "/usr/bin/osascript", args: ["-e", script])
        if code != 0 && (stderr.contains("-1743") || stderr.lowercased().contains("not authorized")) {
            blockedScriptBundles.insert(bundleId)
        }
        return code == 0
    }

    private func emitCombinedState() {
        var byId: [String: PlayerState] = [:]
        for (k, v) in extraScriptStates {
            byId[k] = v
        }
        if mediaRemoteState.hasMedia {
            let key = mediaRemoteState.effectiveSourceId.isEmpty ? "mac-nowplaying" : mediaRemoteState.effectiveSourceId
            var mr = mediaRemoteState
            mr.sourceId = key
            byId[key] = mr
        }

        let sorted = byId.values.sorted { a, b in
            let cmp = a.appName.localizedCaseInsensitiveCompare(b.appName)
            if cmp != .orderedSame { return cmp == .orderedAscending }
            return a.effectiveSourceId < b.effectiveSourceId
        }

        let primary = sorted.first(where: { $0.isPlaying })
            ?? (mediaRemoteState.hasMedia ? mediaRemoteState : nil)
            ?? sorted.first
            ?? PlayerState(hasMedia: false, updatedAt: nowMillis())

        DispatchQueue.main.async { [weak self] in
            self?.onStateChanged?(primary, sorted)
        }
    }

    // MARK: - Primary MediaRemote Stream

    private func fetchInitialSnapshot() {
        guard let script = adapterScriptPath, let fw = adapterFrameworkPath else { return }
        let (_, output, _) = runProcess(executable: "/usr/bin/perl", args: [script, fw, "get", "--now"])
        let trimmed = output.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty, let data = trimmed.data(using: .utf8) {
            parseAdapterJSON(data: data, isStreamEnvelope: false)
        }
    }

    private func launchStreamProcess() {
        guard !stopped else { return }
        guard let script = adapterScriptPath, let fw = adapterFrameworkPath else { return }

        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
        proc.arguments = [script, fw, "stream", "--no-diff"]

        let outPipe = Pipe()
        proc.standardOutput = outPipe
        proc.standardError = Pipe()

        outPipe.fileHandleForReading.readabilityHandler = { [weak self] handle in
            let chunk = handle.availableData
            guard !chunk.isEmpty else {
                handle.readabilityHandler = nil
                return
            }
            self?.queue.async {
                self?.consumeStreamData(chunk)
            }
        }

        proc.terminationHandler = { [weak self] _ in
            outPipe.fileHandleForReading.readabilityHandler = nil
            guard let self else { return }
            self.queue.asyncAfter(deadline: .now() + 2.0) {
                if !self.stopped {
                    self.launchStreamProcess()
                }
            }
        }

        do {
            try proc.run()
            self.streamProcess = proc
        } catch {
            self.queue.asyncAfter(deadline: .now() + 3.0) { [weak self] in
                if let self, !self.stopped {
                    self.launchStreamProcess()
                }
            }
        }
    }

    private func consumeStreamData(_ chunk: Data) {
        lineBuffer.append(chunk)
        let newline = UInt8(ascii: "\n")
        while let idx = lineBuffer.firstIndex(of: newline) {
            let lineData = lineBuffer.subdata(in: 0..<idx)
            lineBuffer.removeSubrange(0...idx)
            if !lineData.isEmpty {
                parseAdapterJSON(data: lineData, isStreamEnvelope: true)
            }
        }
    }

    private func parseAdapterJSON(data: Data, isStreamEnvelope: Bool) {
        guard let rawObj = try? JSONSerialization.jsonObject(with: data),
              let dict = rawObj as? [String: Any] else { return }

        let payload: [String: Any]
        if isStreamEnvelope {
            if let p = dict["payload"] as? [String: Any] {
                payload = p
            } else {
                mediaRemoteState = PlayerState(hasMedia: false, updatedAt: nowMillis())
                emitCombinedState()
                return
            }
        } else {
            payload = dict
        }

        if payload.isEmpty {
            mediaRemoteState = PlayerState(hasMedia: false, updatedAt: nowMillis())
            emitCombinedState()
            return
        }

        let bundleId = (payload["bundleIdentifier"] as? String) ?? (payload["parentApplicationBundleIdentifier"] as? String) ?? ""
        let title = ((payload["title"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let artist = ((payload["artist"] as? String) ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let appName = friendlyAppName(for: bundleId)
        let sourceKey = bundleId.isEmpty ? (appName.isEmpty ? "mac-nowplaying" : appName.lowercased()) : bundleId.lowercased()

        var isPlaying = false
        if let b = payload["playing"] as? Bool {
            isPlaying = b
        } else if let n = payload["playing"] as? NSNumber {
            isPlaying = n.boolValue
        } else if let rate = (payload["playbackRate"] as? NSNumber)?.doubleValue {
            isPlaying = rate > 0.01
        }

        let duration = max(0, (payload["duration"] as? NSNumber)?.doubleValue ?? 0)
        var elapsed = max(0, (payload["elapsedTimeNow"] as? NSNumber)?.doubleValue ?? (payload["elapsedTime"] as? NSNumber)?.doubleValue ?? 0)
        let updatedMs = nowMillis()

        if payload["elapsedTimeNow"] == nil,
           let tsStr = payload["timestamp"] as? String,
           let tsDate = parseISO8601(tsStr) {
            let tsMs = Int64(tsDate.timeIntervalSince1970 * 1000)
            if isPlaying {
                let delta = max(0, Double(updatedMs - tsMs) / 1000.0)
                elapsed = duration > 0 ? min(duration, elapsed + delta) : (elapsed + delta)
            }
        }

        let hasMedia = !title.isEmpty || !appName.isEmpty || duration > 0 || isPlaying
        mediaRemoteState = PlayerState(
            sourceId: sourceKey,
            appName: appName,
            title: title,
            artist: artist,
            isPlaying: isPlaying,
            position: elapsed,
            duration: duration,
            hasMedia: hasMedia,
            updatedAt: updatedMs
        )
        emitCombinedState()
    }

    private func runAdapterCommand(action: String, position: Double) -> Bool {
        guard let script = adapterScriptPath, let fw = adapterFrameworkPath else { return false }
        switch action {
        case "play":
            return runProcess(executable: "/usr/bin/perl", args: [script, fw, "send", "0"]).0 == 0
        case "pause":
            return runProcess(executable: "/usr/bin/perl", args: [script, fw, "send", "1"]).0 == 0
        case "toggle":
            return runProcess(executable: "/usr/bin/perl", args: [script, fw, "send", "2"]).0 == 0
        case "next":
            return runProcess(executable: "/usr/bin/perl", args: [script, fw, "send", "4"]).0 == 0
        case "prev":
            return runProcess(executable: "/usr/bin/perl", args: [script, fw, "send", "5"]).0 == 0
        case "seek":
            let micros = Int64(max(0, position) * 1_000_000.0)
            let seekOk = runProcess(executable: "/usr/bin/perl", args: [script, fw, "seek", String(micros)]).0 == 0
            _ = runProcess(executable: "/usr/bin/perl", args: [script, fw, "send", "0"])
            return seekOk
        default:
            return false
        }
    }

    private func runProcess(executable: String, args: [String]) -> (Int32, String, String) {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: executable)
        proc.arguments = args
        let outPipe = Pipe()
        let errPipe = Pipe()
        proc.standardOutput = outPipe
        proc.standardError = errPipe
        do {
            try proc.run()
            proc.waitUntilExit()
            let outStr = String(data: outPipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
            let errStr = String(data: errPipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
            return (proc.terminationStatus, outStr, errStr)
        } catch {
            return (-1, "", "")
        }
    }

    private func sendFallbackMediaKey(action: String) {
        let keyCode: Int
        switch action {
        case "play", "pause", "toggle": keyCode = 16
        case "next": keyCode = 17
        case "prev": keyCode = 18
        default: return
        }
        DispatchQueue.main.async {
            if let down = NSEvent.otherEvent(
                with: .systemDefined,
                location: .zero,
                modifierFlags: NSEvent.ModifierFlags(rawValue: 0xa00),
                timestamp: 0,
                windowNumber: 0,
                context: nil,
                subtype: 8,
                data1: (keyCode << 16) | (0xa << 8),
                data2: -1
            )?.cgEvent {
                down.post(tap: .cghidEventTap)
            }
            if let up = NSEvent.otherEvent(
                with: .systemDefined,
                location: .zero,
                modifierFlags: NSEvent.ModifierFlags(rawValue: 0xb00),
                timestamp: 0,
                windowNumber: 0,
                context: nil,
                subtype: 8,
                data1: (keyCode << 16) | (0xb << 8),
                data2: -1
            )?.cgEvent {
                up.post(tap: .cghidEventTap)
            }
        }
    }

    private func friendlyAppName(for bundleId: String) -> String {
        let lower = bundleId.lowercased()
        if lower.contains("qqmusic") { return "QQ音乐" }
        if lower.contains("163music") || lower.contains("netease") { return "网易云音乐" }
        if lower.contains("spotify") { return "Spotify" }
        if lower == "com.apple.music" { return "Apple Music" }
        if lower.contains("kugou") { return "酷狗音乐" }
        if lower.contains("kuwo") { return "酷我音乐" }
        if lower.contains("soda") || lower.contains("luna") { return "汽水音乐" }
        if lower.contains("bilibili") || lower.contains("bili") { return "哔哩哔哩" }
        if lower.contains("chrome") { return "Chrome" }
        if lower.contains("safari") { return "Safari" }
        if lower.contains("edgemac") { return "Edge" }
        if lower.contains("firefox") { return "Firefox" }
        if lower.contains("iina") { return "IINA" }
        if lower.contains("vlc") { return "VLC" }

        if !bundleId.isEmpty,
           let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundleId).first,
           let name = app.localizedName, !name.isEmpty {
            return name
        }
        return bundleId
    }

    private func parseISO8601(_ str: String) -> Date? {
        let f1 = ISO8601DateFormatter()
        f1.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = f1.date(from: str) { return d }
        let f2 = ISO8601DateFormatter()
        f2.formatOptions = [.withInternetDateTime]
        return f2.date(from: str)
    }
}
