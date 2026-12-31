import Foundation
import CoreGraphics
import IOKit.pwr_mgt
import AppKit
import Darwin

/// On-demand macOS display brightness & power controller:
/// - Multi-display enumeration + built-in panel brightness (DisplayServices dynamic lookup)
/// - Display sleep (`pmset displaysleepnow`), wake (`caffeinate -u -t 1`), keep-awake (`IOPMAssertion`)
/// - Lock screen, sleep, and 5-second cancellable restart/shutdown with `allowRemotePower` guard
final class MacDisplayPowerController {
    private typealias DSGetBrightnessFn = @convention(c) (CGDirectDisplayID, UnsafeMutablePointer<Float>) -> Int32
    private typealias DSSetBrightnessFn = @convention(c) (CGDirectDisplayID, Float) -> Int32
    private typealias CDGetBrightnessFn = @convention(c) (CGDirectDisplayID) -> Double
    private typealias CDSetBrightnessFn = @convention(c) (CGDirectDisplayID, Double) -> Void
    private typealias SACLockFn = @convention(c) () -> Void

    private let lock = NSLock()
    private var dsGetBrightness: DSGetBrightnessFn?
    private var dsSetBrightness: DSSetBrightnessFn?
    private var cdGetBrightness: CDGetBrightnessFn?
    private var cdSetBrightness: CDSetBrightnessFn?
    private var sacLockScreen: SACLockFn?

    private var keepAwakeAssertion: IOPMAssertionID = 0
    private var keepAwakeEnabled = false
    private var allowRemotePowerFlag = true

    private var powerTimer: DispatchSourceTimer?
    private var pendingPowerAction = ""
    private var pendingPowerUntilMs: Int64 = 0
    private var lastPowerError = ""

    var allowRemotePower: Bool {
        get { lock.lock(); defer { lock.unlock() }; return allowRemotePowerFlag }
        set { lock.lock(); allowRemotePowerFlag = newValue; lock.unlock() }
    }

    init() {
        if let handle = dlopen("/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices", RTLD_LAZY) {
            if let sym = dlsym(handle, "DisplayServicesGetBrightness") {
                dsGetBrightness = unsafeBitCast(sym, to: DSGetBrightnessFn.self)
            }
            if let sym = dlsym(handle, "DisplayServicesSetBrightness") {
                dsSetBrightness = unsafeBitCast(sym, to: DSSetBrightnessFn.self)
            }
        }
        if let handle = dlopen("/System/Library/Frameworks/CoreDisplay.framework/CoreDisplay", RTLD_LAZY) {
            if let sym = dlsym(handle, "CoreDisplay_Display_GetUserBrightness") {
                cdGetBrightness = unsafeBitCast(sym, to: CDGetBrightnessFn.self)
            }
            if let sym = dlsym(handle, "CoreDisplay_Display_SetUserBrightness") {
                cdSetBrightness = unsafeBitCast(sym, to: CDSetBrightnessFn.self)
            }
        }
        if let handle = dlopen("/System/Library/PrivateFrameworks/login.framework/Versions/Current/login", RTLD_LAZY) {
            if let sym = dlsym(handle, "SACLockScreenImmediate") {
                sacLockScreen = unsafeBitCast(sym, to: SACLockFn.self)
            }
        }
    }

    deinit {
        stop()
    }

    func stop() {
        lock.lock()
        cancelPendingPowerLocked()
        setKeepAwakeLocked(false)
        lock.unlock()
    }

    func getSnapshot() -> DisplayPowerSnapshot {
        lock.lock()
        defer { lock.unlock() }
        return buildSnapshotLocked()
    }

    func executeAction(_ req: DisplayPowerActionRequest, isRemote: Bool = true) -> DisplayPowerSnapshot {
        lock.lock()
        defer { lock.unlock() }

        var err = ""
        let action = req.action.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch action {
        case "setbrightness":
            if !setBrightnessLocked(displayIdStr: req.displayId, level: Float(max(0, min(1, req.value)))) {
                err = "该显示器不支持软件亮度调节（外接显示器暂不依赖私有 I2C 驱动）"
            }

        case "displayoff":
            runAsyncTool("/usr/bin/pmset", args: ["displaysleepnow"])

        case "displaywake":
            runAsyncTool("/usr/bin/caffeinate", args: ["-u", "-t", "1"])

        case "setkeepawake":
            setKeepAwakeLocked(req.enabled)

        case "lock":
            if let fn = sacLockScreen {
                DispatchQueue.main.async { fn() }
            } else {
                runAsyncTool("/usr/bin/pmset", args: ["displaysleepnow"])
            }

        case "sleep":
            if isRemote && !allowRemotePowerFlag {
                err = "目标 Mac 已关闭远程电源权限"
            } else {
                cancelPendingPowerLocked()
                DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + 0.15) {
                    self.runAsyncTool("/usr/bin/pmset", args: ["sleepnow"])
                }
            }

        case "restart", "shutdown":
            if isRemote && !allowRemotePowerFlag {
                err = "目标 Mac 已关闭远程电源权限"
            } else {
                let delay = min(60, max(3, req.delaySec <= 0 ? 5 : req.delaySec))
                schedulePowerLocked(action: action, delaySec: delay)
            }

        case "cancelpower":
            cancelPendingPowerLocked()

        default:
            err = "未知屏幕或电源指令"
        }

        var snap = buildSnapshotLocked()
        if !err.isEmpty {
            snap.ok = false
            snap.error = err
        }
        return snap
    }

    private func setKeepAwakeLocked(_ enabled: Bool) {
        if enabled == keepAwakeEnabled { return }
        if enabled {
            var aid: IOPMAssertionID = 0
            let status = IOPMAssertionCreateWithName(
                kIOPMAssertionTypePreventUserIdleDisplaySleep as CFString,
                IOPMAssertionLevel(kIOPMAssertionLevelOn),
                "Sound Isle Keep Awake" as CFString,
                &aid
            )
            if status == kIOReturnSuccess {
                keepAwakeAssertion = aid
                keepAwakeEnabled = true
            }
        } else {
            if keepAwakeAssertion != 0 {
                IOPMAssertionRelease(keepAwakeAssertion)
                keepAwakeAssertion = 0
            }
            keepAwakeEnabled = false
        }
    }

    private func schedulePowerLocked(action: String, delaySec: Int) {
        cancelPendingPowerLocked()
        pendingPowerAction = action
        pendingPowerUntilMs = nowMillis() + Int64(delaySec) * 1000

        let timer = DispatchSource.makeTimerSource(queue: DispatchQueue.global(qos: .userInitiated))
        timer.schedule(deadline: .now() + .seconds(delaySec))
        timer.setEventHandler { [weak self] in
            self?.fireScheduledPower(expectedAction: action)
        }
        powerTimer = timer
        timer.resume()
    }

    private func cancelPendingPowerLocked() {
        powerTimer?.cancel()
        powerTimer = nil
        pendingPowerAction = ""
        pendingPowerUntilMs = 0
    }

    private func fireScheduledPower(expectedAction: String) {
        var toRun = ""
        lock.lock()
        if pendingPowerAction == expectedAction {
            toRun = pendingPowerAction
            cancelPendingPowerLocked()
        }
        lock.unlock()

        guard !toRun.isEmpty else { return }
        let script = toRun == "restart"
            ? "tell application \"System Events\" to restart"
            : "tell application \"System Events\" to shut down"
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
            proc.arguments = ["-e", script]
            let errPipe = Pipe()
            proc.standardOutput = FileHandle.nullDevice
            proc.standardError = errPipe
            do {
                try proc.run()
                let errData = errPipe.fileHandleForReading.readDataToEndOfFile()
                proc.waitUntilExit()
                if proc.terminationStatus != 0 {
                    let msg = String(data: errData, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                    let friendly = (msg.contains("-1743") || msg.lowercased().contains("not authorized"))
                        ? "macOS 拒绝了 System Events 自动化权限：请在系统设置 → 隐私与安全性 → 自动化中允许声屿控制 System Events"
                        : "执行电源指令失败（\(msg.isEmpty ? "退出码 \(proc.terminationStatus)" : msg)）"
                    self?.lock.lock()
                    self?.lastPowerError = friendly
                    self?.lock.unlock()
                }
            } catch {
                self?.lock.lock()
                self?.lastPowerError = "无法启动系统电源指令：\(error.localizedDescription)"
                self?.lock.unlock()
            }
        }
    }

    private func buildSnapshotLocked() -> DisplayPowerSnapshot {
        var remaining = 0
        if !pendingPowerAction.isEmpty {
            let leftMs = pendingPowerUntilMs - nowMillis()
            if leftMs <= 0 {
                cancelPendingPowerLocked()
            } else {
                remaining = Int(ceil(Double(leftMs) / 1000.0))
            }
        }

        let displays = enumerateDisplaysLocked()
        let hasBrightness = displays.contains { $0.supportsBrightness }
        let errNow = lastPowerError
        if !errNow.isEmpty { lastPowerError = "" }
        return DisplayPowerSnapshot(
            ok: errNow.isEmpty,
            error: errNow,
            supported: true,
            allowRemotePower: allowRemotePowerFlag,
            keepAwake: keepAwakeEnabled,
            pendingPowerAction: pendingPowerAction,
            pendingPowerRemainingSec: remaining,
            note: hasBrightness
                ? "内置屏幕支持直接调光；外接显示器可使用息屏、防休眠与锁屏"
                : "当前连接显示器不支持系统亮度接口，可使用息屏、防休眠与锁屏",
            displays: displays,
            updatedAt: nowMillis()
        )
    }

    private func enumerateDisplaysLocked() -> [DisplayInfo] {
        var ids = [CGDirectDisplayID](repeating: 0, count: 8)
        var count: UInt32 = 0
        guard CGGetActiveDisplayList(UInt32(ids.count), &ids, &count) == .success, count > 0 else {
            return [DisplayInfo(id: "main", name: "主显示器", brightness: 1.0, supportsBrightness: false, isPrimary: true)]
        }

        let mainId = CGMainDisplayID()
        var out: [DisplayInfo] = []
        for i in 0..<Int(count) {
            let id = ids[i]
            let isBuiltin = CGDisplayIsBuiltin(id) != 0
            var level: Float = 1.0
            var supports = false
            if isBuiltin {
                if let getFn = dsGetBrightness, getFn(id, &level) == 0 {
                    supports = true
                } else if let cdGet = cdGetBrightness {
                    let v = cdGet(id)
                    if v.isFinite && v >= 0 && v <= 1 {
                        level = Float(v)
                        supports = true
                    }
                }
            }
            let name = isBuiltin ? "内置视网膜显示器" : (id == mainId ? "主显示器" : "外接显示器 \(i + 1)")
            out.append(DisplayInfo(
                id: "\(id)",
                name: name,
                brightness: Double((max(0, min(1, level)) * 1000).rounded() / 1000),
                supportsBrightness: supports,
                isPrimary: id == mainId
            ))
        }
        return out
    }

    private func setBrightnessLocked(displayIdStr: String, level: Float) -> Bool {
        var targetId: CGDirectDisplayID = 0
        if let parsed = CGDirectDisplayID(displayIdStr) {
            targetId = parsed
        } else {
            var ids = [CGDirectDisplayID](repeating: 0, count: 8)
            var count: UInt32 = 0
            if CGGetActiveDisplayList(UInt32(ids.count), &ids, &count) == .success {
                for i in 0..<Int(count) where CGDisplayIsBuiltin(ids[i]) != 0 {
                    targetId = ids[i]
                    break
                }
            }
        }
        guard targetId != 0 else { return false }
        if let setFn = dsSetBrightness, setFn(targetId, level) == 0 {
            return true
        }
        if let cdSet = cdSetBrightness, CGDisplayIsBuiltin(targetId) != 0 {
            cdSet(targetId, Double(level))
            return true
        }
        return false
    }

    private func runAsyncTool(_ path: String, args: [String]) {
        DispatchQueue.global(qos: .userInitiated).async {
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: path)
            proc.arguments = args
            proc.standardOutput = FileHandle.nullDevice
            proc.standardError = FileHandle.nullDevice
            try? proc.run()
        }
    }
}
