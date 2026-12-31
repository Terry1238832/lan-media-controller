import Foundation
import AppKit
import Darwin

/// Lease-driven, zero-subprocess macOS Task Manager telemetry and control service.
/// Uses native Darwin / Mach / libproc / NSWorkspace APIs with zero background work when unleased.
final class MacProcessTelemetryService {
    private static let protectedNames: Set<String> = [
        "kernel_task", "launchd", "windowserver", "loginwindow", "logd",
        "diskarbitrationd", "coreaudiod", "bluetoothd", "configd", "powerd",
        "notifyd", "securityd", "trustd", "usereventagent", "mds", "mds_stores",
        "lanmediacontroller"
    ]

    private let lock = NSLock()
    private let sampleQueue = DispatchQueue(label: "com.local.lanmediacontroller.proc-telemetry", qos: .utility)
    private var timer: DispatchSourceTimer?
    private var leaseActive = false

    private var rev: Int64 = 0
    private var lastContentSig: UInt64 = 0
    private var lastSampleMs: Int64 = 0
    private var prevCpuTicks: (user: UInt64, sys: UInt64, idle: UInt64, nice: UInt64)?
    private var prevNetBytes: (rx: UInt64, tx: UInt64)?
    private var prevProcCpuNs: [Int32: UInt64] = [:]
    private var prevProcIo: [Int32: (read: UInt64, write: UInt64)] = [:]

    private var cachedMetrics = SystemMetrics()
    private var cachedAll: [ProcessItem] = []
    private var launchableApps: [LaunchableApp] = []
    private var launchUrlById: [String: URL] = [:]
    private var appsScannedAtMs: Int64 = 0

    var allowRemoteProcess: Bool = true

    private let timebaseNumer: UInt64
    private let timebaseDenom: UInt64

    init() {
        var info = mach_timebase_info_data_t()
        mach_timebase_info(&info)
        self.timebaseNumer = UInt64(max(1, info.numer))
        self.timebaseDenom = UInt64(max(1, info.denom))
    }

    deinit {
        setLeaseActive(false)
    }

    func setLeaseActive(_ active: Bool) {
        lock.lock()
        if leaseActive == active {
            lock.unlock()
            return
        }
        leaseActive = active
        if active {
            timer?.cancel()
            let t = DispatchSource.makeTimerSource(queue: sampleQueue)
            t.schedule(deadline: .now(), repeating: .milliseconds(2200), leeway: .milliseconds(200))
            t.setEventHandler { [weak self] in
                self?.sampleOnce()
            }
            timer = t
            lock.unlock()
            t.resume()
        } else {
            timer?.cancel()
            timer = nil
            prevCpuTicks = nil
            prevNetBytes = nil
            prevProcCpuNs.removeAll()
            prevProcIo.removeAll()
            cachedAll.removeAll()
            lastSampleMs = 0
            lock.unlock()
        }
    }

    func getSnapshot(
        sinceRev: Int64 = 0,
        sort: String = "cpu",
        query: String = "",
        appsOnly: Bool = false,
        limit: Int = 80
    ) -> ProcessSnapshot {
        ensureFreshSample()
        ensureLaunchableApps()

        lock.lock()
        defer { lock.unlock() }

        if sinceRev > 0 && sinceRev == rev {
            return ProcessSnapshot(
                ok: true,
                error: "",
                supported: true,
                allowRemoteProcess: allowRemoteProcess,
                rev: rev,
                unchanged: true,
                metrics: cachedMetrics,
                processes: [],
                apps: [],
                note: "",
                updatedAt: lastSampleMs > 0 ? lastSampleMs : Self.nowMs()
            )
        }

        var filtered = cachedAll
        if appsOnly {
            filtered = filtered.filter(\.hasWindow)
        }
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if !q.isEmpty {
            filtered = filtered.filter {
                $0.name.lowercased().contains(q) || String($0.pid).contains(q)
            }
        }

        switch sort.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() {
        case "mem", "memory":
            filtered.sort { ($0.memMb, $0.cpuPct) > ($1.memMb, $1.cpuPct) }
        case "name":
            filtered.sort {
                let cmp = $0.name.localizedCaseInsensitiveCompare($1.name)
                if cmp == .orderedSame { return $0.cpuPct > $1.cpuPct }
                return cmp == .orderedAscending
            }
        default:
            filtered.sort { ($0.cpuPct, $0.memMb) > ($1.cpuPct, $1.memMb) }
        }

        let capped = min(120, max(10, limit <= 0 ? 80 : limit))
        let top = Array(filtered.prefix(capped))

        return ProcessSnapshot(
            ok: true,
            error: "",
            supported: true,
            allowRemoteProcess: allowRemoteProcess,
            rev: rev,
            unchanged: false,
            metrics: cachedMetrics,
            processes: top,
            apps: launchableApps,
            note: "原生 libproc + Mach 零子进程按需采集 · 切离任务管理页自动释放",
            updatedAt: lastSampleMs > 0 ? lastSampleMs : Self.nowMs()
        )
    }

    func executeAction(_ req: ProcessActionRequest, isRemote: Bool) -> ProcessSnapshot {
        let action = req.action.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if isRemote && !allowRemoteProcess {
            var denied = getSnapshot(limit: 80)
            denied.ok = false
            denied.error = "目标 Mac 已在设置中关闭「远程进程管理」权限"
            return denied
        }

        var ok = true
        var err = ""
        switch action {
        case "focus":
            (ok, err) = focusApp(pid: Int32(req.pid))
        case "close":
            (ok, err) = terminateProcess(pid: Int32(req.pid), force: false)
        case "kill":
            (ok, err) = terminateProcess(pid: Int32(req.pid), force: true)
        case "launch":
            (ok, err) = launchWhitelistedApp(appId: req.appId)
        default:
            ok = false
            err = "未知的进程操作：\(req.action)"
        }

        if ok && (action == "close" || action == "kill" || action == "launch") {
            Thread.sleep(forTimeInterval: 0.14)
            lock.lock(); lastContentSig = 0; lock.unlock()
            sampleOnce()
        }

        var snap = getSnapshot(sinceRev: 0, limit: 80)
        snap.ok = ok
        snap.error = err
        return snap
    }

    private func isProtected(pid: Int32, name: String) -> Bool {
        if pid <= 1 || pid == ProcessInfo.processInfo.processIdentifier { return true }
        return Self.protectedNames.contains(name.lowercased())
    }

    private func focusApp(pid: Int32) -> (Bool, String) {
        guard pid > 0 else { return (false, "无效的进程 PID") }
        var result = (false, "该进程不是可置顶的桌面应用")
        let work = {
            if let app = NSRunningApplication(processIdentifier: pid) {
                app.unhide()
                let activated = app.activate(options: [.activateIgnoringOtherApps])
                result = activated ? (true, "") : (false, "无法将该应用窗口切到前台")
            }
        }
        if Thread.isMainThread { work() } else { DispatchQueue.main.sync(execute: work) }
        return result
    }

    private func terminateProcess(pid: Int32, force: Bool) -> (Bool, String) {
        guard pid > 1 else { return (false, "系统内核关键进程受保护，禁止结束") }
        if pid == ProcessInfo.processInfo.processIdentifier {
            return (false, "不能通过中控台结束声屿自身进程")
        }

        let procName = readProcessName(pid: pid)
        if isProtected(pid: pid, name: procName) {
            return (false, "「\(procName)」属于 macOS 关键受保护进程，禁止远程结束")
        }

        var handledByApp = false
        var appOk = false
        let appWork = {
            if let app = NSRunningApplication(processIdentifier: pid) {
                handledByApp = true
                appOk = force ? app.forceTerminate() : app.terminate()
            }
        }
        if Thread.isMainThread { appWork() } else { DispatchQueue.main.sync(execute: appWork) }
        if handledByApp && appOk { return (true, "") }

        let sig = force ? SIGKILL : SIGTERM
        if Darwin.kill(pid, sig) == 0 {
            return (true, "")
        }
        let code = errno
        if code == ESRCH { return (true, "") } // Already exited
        if code == EPERM {
            return (false, "权限不足：目标进程属于系统或其他用户，请在 Mac 本机通过活动监视器操作")
        }
        return (false, "结束进程失败（错误码 \(code)）")
    }

    private func launchWhitelistedApp(appId: String) -> (Bool, String) {
        ensureLaunchableApps()
        let key = appId.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return (false, "未指定要启动的应用") }

        lock.lock()
        let url = launchUrlById[key]
        lock.unlock()
        guard let appURL = url else {
            return (false, "仅允许启动目标 Mac 本机已安装的应用白名单")
        }

        let config = NSWorkspace.OpenConfiguration()
        config.activates = true
        let sem = DispatchSemaphore(value: 0)
        var launchErr: String = ""
        NSWorkspace.shared.openApplication(at: appURL, configuration: config) { _, error in
            if let error { launchErr = "启动应用失败：\(error.localizedDescription)" }
            sem.signal()
        }
        _ = sem.wait(timeout: .now() + 2.0)
        return launchErr.isEmpty ? (true, "") : (false, launchErr)
    }

    private func ensureFreshSample() {
        let now = Self.nowMs()
        lock.lock()
        let need = lastSampleMs == 0 || (now - lastSampleMs) >= 1600 || cachedAll.isEmpty
        lock.unlock()
        if need { sampleOnce() }
    }

    private func sampleOnce() {
        let now = Self.nowMs()
        lock.lock()
        let prevMs = lastSampleMs
        let oldCpuTicks = prevCpuTicks
        let oldNet = prevNetBytes
        let oldProcCpu = prevProcCpuNs
        let oldProcIo = prevProcIo
        lock.unlock()

        let elapsedSec = prevMs > 0 ? max(0.25, Double(now - prevMs) / 1000.0) : 0
        let elapsedNs = elapsedSec * 1_000_000_000.0
        let cpuCores = Double(max(1, ProcessInfo.processInfo.processorCount))

        // 1. System CPU % (Mach host_statistics)
        let curCpu = readSystemCpuTicks()
        var sysCpuPct = 0.0
        if let cur = curCpu, let prev = oldCpuTicks, elapsedSec > 0 {
            let dUser = cur.user >= prev.user ? cur.user - prev.user : 0
            let dSys = cur.sys >= prev.sys ? cur.sys - prev.sys : 0
            let dNice = cur.nice >= prev.nice ? cur.nice - prev.nice : 0
            let dIdle = cur.idle >= prev.idle ? cur.idle - prev.idle : 0
            let dTotal = dUser + dSys + dNice + dIdle
            if dTotal > 0 {
                sysCpuPct = min(100, max(0, Double(dUser + dSys + dNice) / Double(dTotal) * 100.0))
            }
        }

        // 2. System RAM (host_statistics64 + physicalMemory)
        let (memUsedMb, memTotalMb) = readSystemMemoryMb()

        // 3. System Network RX/TX (getifaddrs)
        let curNet = readNetworkBytes()
        var netRxKbps = 0.0
        var netTxKbps = 0.0
        if let prev = oldNet, elapsedSec > 0 {
            if curNet.rx >= prev.rx { netRxKbps = Double(curNet.rx - prev.rx) / elapsedSec / 1024.0 }
            if curNet.tx >= prev.tx { netTxKbps = Double(curNet.tx - prev.tx) / elapsedSec / 1024.0 }
        }

        // 4. Running GUI apps map
        var guiInfoByPid: [Int32: (name: String, regular: Bool, path: String)] = [:]
        let collectGui = {
            for app in NSWorkspace.shared.runningApplications {
                let name = app.localizedName ?? ""
                let regular = app.activationPolicy == .regular
                let path = app.bundleURL?.path ?? ""
                guiInfoByPid[app.processIdentifier] = (name, regular, path)
            }
        }
        if Thread.isMainThread { collectGui() } else { DispatchQueue.main.sync(execute: collectGui) }

        // 5. Native libproc process enumeration
        var nextProcCpu: [Int32: UInt64] = [:]
        var nextProcIo: [Int32: (read: UInt64, write: UInt64)] = [:]
        var items: [ProcessItem] = []
        var totalReadDelta: UInt64 = 0
        var totalWriteDelta: UInt64 = 0

        let bufCount = proc_listallpids(nil, 0)
        if bufCount > 0 {
            var pids = [Int32](repeating: 0, count: Int(bufCount) + 64)
            let bytes = Int32(pids.count * MemoryLayout<Int32>.size)
            let actualCount = Int(proc_listallpids(&pids, bytes))
            let totalFound = max(0, min(actualCount, pids.count))
            items.reserveCapacity(totalFound)

            for i in 0..<totalFound {
                let pid = pids[i]
                if pid <= 0 { continue }

                var taskInfo = proc_taskinfo()
                let infoSize = Int32(MemoryLayout<proc_taskinfo>.size)
                let got = proc_pidinfo(pid, PROC_PIDTASKINFO, 0, &taskInfo, infoSize)

                let gui = guiInfoByPid[pid]
                let fallbackName = readProcessName(pid: pid)
                let displayName = (gui != nil && !gui!.name.isEmpty) ? gui!.name : (fallbackName.isEmpty ? "PID \(pid)" : fallbackName)

                var cpuPct = 0.0
                var memMb = 0.0
                var threads = 0

                if got == infoSize {
                    memMb = Double(taskInfo.pti_resident_size) / 1_048_576.0
                    threads = Int(taskInfo.pti_threadnum)
                    let rawTicks = taskInfo.pti_total_user &+ taskInfo.pti_total_system
                    // Convert Mach absolute time ticks to nanoseconds accurately on arm64 & x86_64
                    let cpuNs = (rawTicks / timebaseDenom) &* timebaseNumer
                    nextProcCpu[pid] = cpuNs
                    if elapsedNs > 0, let prevNs = oldProcCpu[pid], cpuNs >= prevNs {
                        cpuPct = min(100, max(0, Double(cpuNs - prevNs) / (elapsedNs * cpuCores) * 100.0))
                    }
                }

                var ru = rusage_info_v2()
                let rOk = withUnsafeMutablePointer(to: &ru) { ptr in
                    ptr.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) { rptr in
                        proc_pid_rusage(pid, RUSAGE_INFO_V2, rptr)
                    }
                }
                if rOk == 0 {
                    let rBytes = ru.ri_diskio_bytesread
                    let wBytes = ru.ri_diskio_byteswritten
                    nextProcIo[pid] = (rBytes, wBytes)
                    if elapsedSec > 0, let prevIo = oldProcIo[pid] {
                        if rBytes >= prevIo.read { totalReadDelta &+= (rBytes - prevIo.read) }
                        if wBytes >= prevIo.write { totalWriteDelta &+= (wBytes - prevIo.write) }
                    }
                }

                let hasWin = gui?.regular ?? false
                items.append(ProcessItem(
                    pid: Int(pid),
                    name: displayName,
                    cpuPct: (cpuPct * 10).rounded() / 10,
                    memMb: (memMb * 10).rounded() / 10,
                    threads: threads,
                    hasWindow: hasWin,
                    isProtected: isProtected(pid: pid, name: fallbackName.isEmpty ? displayName : fallbackName),
                    canFocus: hasWin,
                    path: gui?.path ?? ""
                ))
            }
        }

        let diskReadKbps = elapsedSec > 0 ? Double(totalReadDelta) / elapsedSec / 1024.0 : 0
        let diskWriteKbps = elapsedSec > 0 ? Double(totalWriteDelta) / elapsedSec / 1024.0 : 0

        lock.lock()
        prevCpuTicks = curCpu
        prevNetBytes = curNet
        prevProcCpuNs = nextProcCpu
        prevProcIo = nextProcIo
        cachedAll = items
        cachedMetrics = SystemMetrics(
            cpuPct: (sysCpuPct * 10).rounded() / 10,
            memUsedMb: memUsedMb,
            memTotalMb: memTotalMb,
            netRxKbps: (netRxKbps * 10).rounded() / 10,
            netTxKbps: (netTxKbps * 10).rounded() / 10,
            diskReadKbps: (diskReadKbps * 10).rounded() / 10,
            diskWriteKbps: (diskWriteKbps * 10).rounded() / 10,
            processCount: items.count,
            uptimeSec: Int64(ProcessInfo.processInfo.systemUptime)
        )
        lastSampleMs = now
        let sig = Self.computeListSignature(items)
        if rev == 0 || sig != lastContentSig {
            lastContentSig = sig
            rev += 1
        }
        lock.unlock()
    }

    private static func computeListSignature(_ items: [ProcessItem]) -> UInt64 {
        var h: UInt64 = 14695981039346656037 ^ UInt64(items.count)
        for p in items {
            let pidBits = UInt64(UInt32(bitPattern: Int32(p.pid))) << 32
            let winBit: UInt64 = p.hasWindow ? (1 << 31) : 0
            let cpuBits = UInt64(min(255, max(0, Int(p.cpuPct.rounded())))) << 20
            let memBits = UInt64(min(0xFFFFF, max(0, Int(p.memMb / 8.0))))
            h ^= (pidBits | winBit | cpuBits | memBits)
            h = h &* 1099511628211
        }
        return h
    }

    private func readProcessName(pid: Int32) -> String {
        var buf = [CChar](repeating: 0, count: 128)
        let len = proc_name(pid, &buf, UInt32(buf.count))
        if len > 0 { return String(cString: buf) }
        return ""
    }

    private func readSystemCpuTicks() -> (user: UInt64, sys: UInt64, idle: UInt64, nice: UInt64)? {
        var load = host_cpu_load_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout<host_cpu_load_info_data_t>.stride / MemoryLayout<integer_t>.stride)
        let kr = withUnsafeMutablePointer(to: &load) { ptr in
            ptr.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { iptr in
                host_statistics(mach_host_self(), HOST_CPU_LOAD_INFO, iptr, &count)
            }
        }
        guard kr == KERN_SUCCESS else { return nil }
        return (
            UInt64(load.cpu_ticks.0),
            UInt64(load.cpu_ticks.1),
            UInt64(load.cpu_ticks.2),
            UInt64(load.cpu_ticks.3)
        )
    }

    private func readSystemMemoryMb() -> (Int64, Int64) {
        let totalBytes = ProcessInfo.processInfo.physicalMemory
        let totalMb = Int64(totalBytes / 1_048_576)
        var vm = vm_statistics64()
        var count = mach_msg_type_number_t(MemoryLayout<vm_statistics64_data_t>.stride / MemoryLayout<integer_t>.stride)
        let kr = withUnsafeMutablePointer(to: &vm) { ptr in
            ptr.withMemoryRebound(to: integer_t.self, capacity: Int(count)) { iptr in
                host_statistics64(mach_host_self(), HOST_VM_INFO64, iptr, &count)
            }
        }
        guard kr == KERN_SUCCESS else { return (0, totalMb) }
        let pageSize = UInt64(vm_kernel_page_size)
        let usedPages = UInt64(vm.active_count) + UInt64(vm.wire_count) + UInt64(vm.compressor_page_count)
        let usedMb = min(totalMb, Int64((usedPages &* pageSize) / 1_048_576))
        return (usedMb, totalMb)
    }

    private func readNetworkBytes() -> (rx: UInt64, tx: UInt64) {
        var addrs: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&addrs) == 0, let first = addrs else { return (0, 0) }
        defer { freeifaddrs(first) }
        var rx: UInt64 = 0
        var tx: UInt64 = 0
        var cur: UnsafeMutablePointer<ifaddrs>? = first
        while let ptr = cur {
            let ifa = ptr.pointee
            let flags = Int32(ifa.ifa_flags)
            if (flags & IFF_UP) != 0 && (flags & IFF_LOOPBACK) == 0,
               let addr = ifa.ifa_addr, addr.pointee.sa_family == UInt8(AF_LINK),
               let dataPtr = ifa.ifa_data {
                let data = dataPtr.assumingMemoryBound(to: if_data.self).pointee
                rx &+= UInt64(data.ifi_ibytes)
                tx &+= UInt64(data.ifi_obytes)
            }
            cur = ifa.ifa_next
        }
        return (rx, tx)
    }

    private func ensureLaunchableApps() {
        let now = Self.nowMs()
        lock.lock()
        let fresh = !launchableApps.isEmpty && (now - appsScannedAtMs) < 60_000
        lock.unlock()
        if fresh { return }

        var apps: [LaunchableApp] = []
        var urls: [String: URL] = [:]
        var seen = Set<String>()

        func addBundle(url: URL, customName: String? = nil, subtitle: String) {
            guard FileManager.default.fileExists(atPath: url.path) else { return }
            let rawName = customName ?? url.deletingPathExtension().lastPathComponent
            let clean = rawName.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !clean.isEmpty, !seen.contains(clean.lowercased()) else { return }
            seen.insert(clean.lowercased())
            let id = "mac_" + clean.lowercased().replacingOccurrences(of: " ", with: "_")
            apps.append(LaunchableApp(id: id, name: clean, subtitle: subtitle))
            urls[id] = url
        }

        // Priority system apps
        addBundle(url: URL(fileURLWithPath: "/System/Library/CoreServices/Finder.app"), customName: "访达 (Finder)", subtitle: "打开文件管理窗口")
        addBundle(url: URL(fileURLWithPath: "/Applications/Safari.app"), customName: "Safari 浏览器", subtitle: "打开默认浏览器")
        addBundle(url: URL(fileURLWithPath: "/System/Applications/Music.app"), customName: "Apple Music", subtitle: "打开音乐播放器")
        addBundle(url: URL(fileURLWithPath: "/System/Applications/Notes.app"), customName: "备忘录", subtitle: "快速记录备忘事项")
        addBundle(url: URL(fileURLWithPath: "/System/Applications/Calculator.app"), customName: "计算器", subtitle: "打开系统计算器")
        addBundle(url: URL(fileURLWithPath: "/System/Applications/System Settings.app"), customName: "系统设置", subtitle: "打开 macOS 系统设置")
        addBundle(url: URL(fileURLWithPath: "/System/Applications/Utilities/Terminal.app"), customName: "终端 (Terminal)", subtitle: "打开 macOS 命令行终端")
        addBundle(url: URL(fileURLWithPath: "/System/Applications/Utilities/Activity Monitor.app"), customName: "活动监视器", subtitle: "在 Mac 桌面打开原生监控")

        // User-installed /Applications/*.app (top-level only, up to 24 total)
        if let entries = try? FileManager.default.contentsOfDirectory(at: URL(fileURLWithPath: "/Applications"), includingPropertiesForKeys: nil, options: [.skipsHiddenFiles]) {
            for url in entries.sorted(by: { $0.lastPathComponent.localizedCompare($1.lastPathComponent) == .orderedAscending }) {
                if apps.count >= 24 { break }
                guard url.pathExtension.lowercased() == "app" else { continue }
                addBundle(url: url, subtitle: "启动已安装的 macOS 应用")
            }
        }

        lock.lock()
        launchableApps = apps
        launchUrlById = urls
        appsScannedAtMs = now
        lock.unlock()
    }

    private static func nowMs() -> Int64 { Int64(Date().timeIntervalSince1970 * 1000) }
}
