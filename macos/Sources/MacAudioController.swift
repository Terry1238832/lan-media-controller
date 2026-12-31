import Foundation
import CoreAudio
import AppKit

/// Zero-polling on-demand macOS CoreAudio controller:
/// - System default output volume & mute (CoreAudio)
/// - Output device enumeration & switching (CoreAudio)
/// - Independent player volume for running scriptable players (Apple Music / Spotify / VLC)
/// Note: macOS has no public driverless per-process audio mixer API for arbitrary third-party apps.
final class MacAudioController {
    private let lock = NSLock()
    private let virtualMainVolumeSelector: AudioObjectPropertySelector = 0x766D7663 // 'vmvc'
    private var blockedScriptBundles: Set<String> = []
    private var cachedPlayerSessions: [AudioSessionInfo] = []
    private var playerSessionsCachedAtMs: Int64 = 0

    func getSnapshot() -> AudioSnapshot {
        lock.lock()
        defer { lock.unlock() }
        return readSnapshotLocked()
    }

    func executeAction(_ req: AudioActionRequest) -> AudioSnapshot {
        lock.lock()
        defer { lock.unlock() }

        var err = ""
        let action = req.action.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch action {
        case "setmastervolume":
            if !setDefaultOutputVolume(Float(max(0, min(1, req.value)))) {
                err = "当前音频输出设备不支持软件主音量调节（如部分 HDMI/外置解码器）"
            }
        case "setmastermute":
            if !setDefaultOutputMute(req.muted) {
                err = "当前音频输出设备不支持软件静音"
            }
        case "setdefaultdevice":
            if let devId = AudioDeviceID(req.deviceId) {
                if !setDefaultOutputDevice(devId) {
                    err = "切换音频输出设备失败"
                }
            } else {
                err = "无效的音频设备 ID"
            }
        case "setsessionvolume":
            let norm = max(0, min(1, req.value))
            if setPlayerAppVolume(bundleId: req.sessionId, volume: norm) {
                updateCachedSession(bundleId: req.sessionId, volume: norm, muted: norm < 0.005)
            } else {
                err = "无法调节该播放器音量（请在系统设置中允许自动化权限）"
            }
        case "setsessionmute":
            let norm = req.muted ? 0.0 : 0.8
            if setPlayerAppVolume(bundleId: req.sessionId, volume: norm) {
                updateCachedSession(bundleId: req.sessionId, volume: norm, muted: req.muted)
            } else {
                err = "无法静音该播放器"
            }
        default:
            err = "未知音频指令"
        }

        var snap = readSnapshotLocked()
        if !err.isEmpty {
            snap.ok = false
            snap.error = err
        }
        return snap
    }

    private func readSnapshotLocked() -> AudioSnapshot {
        let defaultId = getDefaultOutputDeviceID()
        let (vol, muted) = readOutputVolumeAndMute(deviceId: defaultId)
        let devices = listOutputDevices(defaultId: defaultId)
        let sessions = listScriptablePlayerVolumes()

        return AudioSnapshot(
            ok: true,
            error: "",
            supported: true,
            supportsAppMixer: !sessions.isEmpty,
            note: "macOS 原生支持主音量与音频设备切换；系统不提供无驱动通用分应用混音，已自动接入运行中的 Apple Music / Spotify / VLC 独立音量",
            masterVolume: Double(vol),
            masterMuted: muted,
            devices: devices,
            sessions: sessions,
            updatedAt: nowMillis()
        )
    }

    // MARK: - CoreAudio System Output

    private func getDefaultOutputDeviceID() -> AudioDeviceID {
        var devId = AudioDeviceID(0)
        var size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: 0
        )
        let status = AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &devId)
        return status == noErr ? devId : 0
    }

    private func setDefaultOutputDevice(_ devId: AudioDeviceID) -> Bool {
        var id = devId
        let size = UInt32(MemoryLayout<AudioDeviceID>.size)
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: 0
        )
        let ok1 = AudioObjectSetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, size, &id) == noErr
        var sysAddr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDefaultSystemOutputDevice,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: 0
        )
        _ = AudioObjectSetPropertyData(AudioObjectID(kAudioObjectSystemObject), &sysAddr, 0, nil, size, &id)
        return ok1
    }

    private func listOutputDevices(defaultId: AudioDeviceID) -> [AudioDeviceInfo] {
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioHardwarePropertyDevices,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: 0
        )
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size) == noErr,
              size > 0 else { return [] }
        let count = Int(size) / MemoryLayout<AudioDeviceID>.size
        var ids = [AudioDeviceID](repeating: 0, count: count)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &addr, 0, nil, &size, &ids) == noErr else {
            return []
        }

        var result: [AudioDeviceInfo] = []
        for id in ids {
            guard hasOutputStreams(id) else { continue }
            let name = readDeviceName(id) ?? "音频设备 \(id)"
            result.append(AudioDeviceInfo(id: "\(id)", name: name, kind: "output", isDefault: id == defaultId))
        }
        return result
    }

    private func hasOutputStreams(_ devId: AudioDeviceID) -> Bool {
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioDevicePropertyStreamConfiguration,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: 0
        )
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(devId, &addr, 0, nil, &size) == noErr, size > 0 else { return false }
        let raw = UnsafeMutableRawPointer.allocate(byteCount: Int(size), alignment: MemoryLayout<AudioBufferList>.alignment)
        defer { raw.deallocate() }
        guard AudioObjectGetPropertyData(devId, &addr, 0, nil, &size, raw) == noErr else { return false }
        let abl = UnsafeMutableAudioBufferListPointer(raw.assumingMemoryBound(to: AudioBufferList.self))
        return abl.contains { $0.mNumberChannels > 0 }
    }

    private func readDeviceName(_ devId: AudioDeviceID) -> String? {
        var addr = AudioObjectPropertyAddress(
            mSelector: kAudioObjectPropertyName,
            mScope: kAudioObjectPropertyScopeGlobal,
            mElement: 0
        )
        var nameRef: Unmanaged<CFString>?
        var size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        guard AudioObjectGetPropertyData(devId, &addr, 0, nil, &size, &nameRef) == noErr,
              let cf = nameRef?.takeRetainedValue() else { return nil }
        return cf as String
    }

    private func readOutputVolumeAndMute(deviceId: AudioDeviceID) -> (Float, Bool) {
        guard deviceId != 0 else { return (0, false) }
        var vol: Float = 0.5
        var gotVol = false

        var vAddr = AudioObjectPropertyAddress(
            mSelector: virtualMainVolumeSelector,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: 0
        )
        var size = UInt32(MemoryLayout<Float32>.size)
        if AudioObjectHasProperty(deviceId, &vAddr),
           AudioObjectGetPropertyData(deviceId, &vAddr, 0, nil, &size, &vol) == noErr {
            gotVol = true
        }

        if !gotVol {
            for elem: UInt32 in [0, 1, 2] {
                var sAddr = AudioObjectPropertyAddress(
                    mSelector: kAudioDevicePropertyVolumeScalar,
                    mScope: kAudioDevicePropertyScopeOutput,
                    mElement: elem
                )
                var sSize = UInt32(MemoryLayout<Float32>.size)
                if AudioObjectHasProperty(deviceId, &sAddr),
                   AudioObjectGetPropertyData(deviceId, &sAddr, 0, nil, &sSize, &vol) == noErr {
                    gotVol = true
                    break
                }
            }
        }

        var mutedInt: UInt32 = 0
        var mSize = UInt32(MemoryLayout<UInt32>.size)
        for elem: UInt32 in [0, 1] {
            var mAddr = AudioObjectPropertyAddress(
                mSelector: kAudioDevicePropertyMute,
                mScope: kAudioDevicePropertyScopeOutput,
                mElement: elem
            )
            if AudioObjectHasProperty(deviceId, &mAddr),
               AudioObjectGetPropertyData(deviceId, &mAddr, 0, nil, &mSize, &mutedInt) == noErr {
                break
            }
        }

        return (max(0, min(1, vol)), mutedInt != 0)
    }

    private func setDefaultOutputVolume(_ level: Float) -> Bool {
        let devId = getDefaultOutputDeviceID()
        guard devId != 0 else { return false }
        var val = max(0, min(1, level))
        let size = UInt32(MemoryLayout<Float32>.size)

        var vAddr = AudioObjectPropertyAddress(
            mSelector: virtualMainVolumeSelector,
            mScope: kAudioDevicePropertyScopeOutput,
            mElement: 0
        )
        if AudioObjectHasProperty(devId, &vAddr) {
            var settable: DarwinBoolean = false
            if AudioObjectIsPropertySettable(devId, &vAddr, &settable) == noErr && settable.boolValue {
                if AudioObjectSetPropertyData(devId, &vAddr, 0, nil, size, &val) == noErr {
                    if val > 0.005 { _ = setDefaultOutputMute(false) }
                    return true
                }
            }
        }

        var anySet = false
        for elem: UInt32 in [0, 1, 2] {
            var sAddr = AudioObjectPropertyAddress(
                mSelector: kAudioDevicePropertyVolumeScalar,
                mScope: kAudioDevicePropertyScopeOutput,
                mElement: elem
            )
            if AudioObjectHasProperty(devId, &sAddr) {
                var settable: DarwinBoolean = false
                if AudioObjectIsPropertySettable(devId, &sAddr, &settable) == noErr && settable.boolValue {
                    if AudioObjectSetPropertyData(devId, &sAddr, 0, nil, size, &val) == noErr {
                        anySet = true
                    }
                }
            }
        }
        if anySet && val > 0.005 { _ = setDefaultOutputMute(false) }
        return anySet
    }

    private func setDefaultOutputMute(_ muted: Bool) -> Bool {
        let devId = getDefaultOutputDeviceID()
        guard devId != 0 else { return false }
        var val: UInt32 = muted ? 1 : 0
        let size = UInt32(MemoryLayout<UInt32>.size)
        var anySet = false
        for elem: UInt32 in [0, 1, 2] {
            var mAddr = AudioObjectPropertyAddress(
                mSelector: kAudioDevicePropertyMute,
                mScope: kAudioDevicePropertyScopeOutput,
                mElement: elem
            )
            if AudioObjectHasProperty(devId, &mAddr) {
                var settable: DarwinBoolean = false
                if AudioObjectIsPropertySettable(devId, &mAddr, &settable) == noErr && settable.boolValue {
                    if AudioObjectSetPropertyData(devId, &mAddr, 0, nil, size, &val) == noErr {
                        anySet = true
                    }
                }
            }
        }
        return anySet
    }

    // MARK: - Optional Running Scriptable Player Volumes (Apple Music / Spotify / VLC)

    private func listScriptablePlayerVolumes() -> [AudioSessionInfo] {
        let now = nowMillis()
        if playerSessionsCachedAtMs > 0 && now - playerSessionsCachedAtMs < 6_000 {
            return cachedPlayerSessions
        }
        let apps: [(bundleId: String, name: String, script: String, scale: Double)] = [
            ("com.apple.Music", "Apple Music", "tell application id \"com.apple.Music\" to return sound volume", 100.0),
            ("com.spotify.client", "Spotify", "tell application id \"com.spotify.client\" to return sound volume", 100.0),
            ("org.videolan.vlc", "VLC", "tell application id \"org.videolan.vlc\" to return audio volume", 256.0)
        ]

        var out: [AudioSessionInfo] = []
        for app in apps {
            let key = app.bundleId.lowercased()
            if blockedScriptBundles.contains(key) { continue }
            guard !NSRunningApplication.runningApplications(withBundleIdentifier: app.bundleId).isEmpty else { continue }
            let (code, stdout, stderr) = runAppleScript(app.script)
            if code != 0 {
                if stderr.contains("-1743") || stderr.lowercased().contains("not authorized") {
                    blockedScriptBundles.insert(key)
                }
                continue
            }
            if let raw = Double(stdout.trimmingCharacters(in: .whitespacesAndNewlines)) {
                let norm = max(0, min(1, raw / app.scale))
                out.append(AudioSessionInfo(
                    id: key,
                    pid: 0,
                    name: app.name,
                    volume: (norm * 1000).rounded() / 1000,
                    muted: norm < 0.005,
                    active: true
                ))
            }
        }
        cachedPlayerSessions = out
        playerSessionsCachedAtMs = now
        return out
    }

    private func updateCachedSession(bundleId: String, volume: Double, muted: Bool) {
        let key = bundleId.lowercased()
        if let idx = cachedPlayerSessions.firstIndex(where: { $0.id == key }) {
            cachedPlayerSessions[idx].volume = (volume * 1000).rounded() / 1000
            cachedPlayerSessions[idx].muted = muted
            playerSessionsCachedAtMs = nowMillis()
        }
    }

    private func setPlayerAppVolume(bundleId: String, volume: Double) -> Bool {
        let key = bundleId.lowercased()
        let script: String
        switch key {
        case "com.apple.music":
            let v = Int((volume * 100.0).rounded())
            script = "tell application id \"com.apple.Music\" to set sound volume to \(v)"
        case "com.spotify.client":
            let v = Int((volume * 100.0).rounded())
            script = "tell application id \"com.spotify.client\" to set sound volume to \(v)"
        case "org.videolan.vlc":
            let v = Int((volume * 256.0).rounded())
            script = "tell application id \"org.videolan.vlc\" to set audio volume to \(v)"
        default:
            return false
        }
        let (code, _, stderr) = runAppleScript(script)
        if code != 0 && (stderr.contains("-1743") || stderr.lowercased().contains("not authorized")) {
            blockedScriptBundles.insert(key)
        }
        return code == 0
    }

    private func runAppleScript(_ script: String) -> (Int32, String, String) {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        proc.arguments = ["-e", script]
        let outPipe = Pipe()
        let errPipe = Pipe()
        proc.standardOutput = outPipe
        proc.standardError = errPipe
        do {
            try proc.run()
            let outData = outPipe.fileHandleForReading.readDataToEndOfFile()
            let errData = errPipe.fileHandleForReading.readDataToEndOfFile()
            proc.waitUntilExit()
            let out = String(data: outData, encoding: .utf8) ?? ""
            let err = String(data: errData, encoding: .utf8) ?? ""
            return (proc.terminationStatus, out, err)
        } catch {
            return (-1, "", error.localizedDescription)
        }
    }
}
