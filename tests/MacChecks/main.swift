import Foundation
import CryptoKit
import Network

var passed = 0
func check(_ cond: Bool, _ name: String) {
    if !cond {
        fputs("FAIL: \(name)\n", stderr)
        exit(1)
    }
    passed += 1
    print("PASS \(passed)  \(name)")
}

// 1. LanGuard & ControlLeaseManager tests
check(LanGuard.isPrivateLanAddress("192.168.1.20") && LanGuard.isPrivateLanAddress("10.0.0.5") && LanGuard.isPrivateLanAddress("127.0.0.1"),
      "LanGuard accepts private RFC1918 and loopback addresses")
check(!LanGuard.isPrivateLanAddress("8.8.8.8") && !LanGuard.isPrivateLanAddress("1.1.1.1"),
      "LanGuard rejects public internet addresses")
check(LanGuard.hasValidClientHeader(["x-lmc-client": "soundisle-v4"]), "LanGuard accepts valid client header")
check(!LanGuard.hasValidClientHeader(["x-lmc-client": "evil"]), "LanGuard rejects forged client header")

let leases = ControlLeaseManager()
var events: [(String, Bool)] = []
leases.onTopicActivationChanged = { t, on in events.append((t, on)) }
_ = leases.renew(clientId: "win-1", topics: ["processes"], ttlMs: 4000, now: 1000)
check(leases.hasActiveLease("processes", now: 2000) && !leases.hasActiveLease("audio", now: 2000),
      "ControlLeaseManager activates only requested topic")
_ = leases.release(clientId: "win-1", now: 2100)
check(!leases.hasAnyLease(now: 2100) && events.count == 2 && events[0].1 == true && events[1].1 == false,
      "ControlLeaseManager release tears down topic immediately")

// 2. Binary ScreenStreamConst framing tests
let mouseBuf = ScreenStreamConst.encodeMouse(eventType: ScreenStreamConst.mouseWheel, normX: 0.25, normY: 0.75, wheelDelta: -3, wheelHDelta: 2, displayIndex: 1)
check(mouseBuf.count == 12 && mouseBuf[0] == ScreenStreamConst.mouseWheel && mouseBuf[10] == 1,
      "ScreenStreamConst encodes 12-byte big-endian mouse payload")
let keyBuf = ScreenStreamConst.encodeKey(eventType: ScreenStreamConst.keyTap, modifiers: ScreenStreamConst.modMeta, canonicalKey: ScreenStreamConst.keySlash)
check(keyBuf.count == 6 && keyBuf[0] == ScreenStreamConst.keyTap && keyBuf[1] == ScreenStreamConst.modMeta,
      "ScreenStreamConst encodes 6-byte punctuation key payload")
let frameBuf = ScreenStreamConst.encodeFrame(type: ScreenStreamConst.typeHelloConfig, flags: 0, seq: 7, payload: Data("abc".utf8))
check(frameBuf.count == 15 && frameBuf[0] == 0x4C && frameBuf[1] == 0x4D && frameBuf[2] == ScreenStreamConst.typeHelloConfig && frameBuf[11] == 3,
      "ScreenStreamConst encodes 12-byte binary wire frame header")

// 3. MacProcessTelemetryService native libproc + Mach + protection tests
let procSvc = MacProcessTelemetryService()
let pSnap1 = procSvc.getSnapshot(sinceRev: 0, sort: "mem", query: "", appsOnly: false, limit: 25)
check(pSnap1.ok && pSnap1.supported && pSnap1.metrics.memTotalMb > 0 && !pSnap1.processes.isEmpty && pSnap1.processes.count <= 25,
      "MacProcessTelemetryService reads real Mach memory and libproc top-N processes")
let pSnapDelta = procSvc.getSnapshot(sinceRev: pSnap1.rev, sort: "mem", query: "", appsOnly: false, limit: 25)
check(pSnapDelta.ok && pSnapDelta.unchanged && pSnapDelta.processes.isEmpty,
      "MacProcessTelemetryService incremental sinceRev short-circuits unchanged snapshot")
let killSelf = procSvc.executeAction(ProcessActionRequest(action: "kill", pid: Int(ProcessInfo.processInfo.processIdentifier)), isRemote: true)
check(!killSelf.ok, "MacProcessTelemetryService blocks terminating self PID")
let killLaunchd = procSvc.executeAction(ProcessActionRequest(action: "kill", pid: 1), isRemote: true)
check(!killLaunchd.ok, "MacProcessTelemetryService blocks terminating launchd PID 1")
let badLaunch = procSvc.executeAction(ProcessActionRequest(action: "launch", appId: "/bin/sh"), isRemote: true)
check(!badLaunch.ok, "MacProcessTelemetryService rejects unwhitelisted launch command")
procSvc.allowRemoteProcess = false
let deniedProc = procSvc.executeAction(ProcessActionRequest(action: "kill", pid: 99999), isRemote: true)
check(!deniedProc.ok, "MacProcessTelemetryService respects allowRemoteProcess=false")

// 4. MacDisplayPowerController safety guard tests
let dispSvc = MacDisplayPowerController()
dispSvc.allowRemotePower = false
let deniedPow = dispSvc.executeAction(DisplayPowerActionRequest(action: "shutdown", delaySec: 5), isRemote: true)
check(!deniedPow.ok && deniedPow.pendingPowerAction.isEmpty, "MacDisplayPowerController denies remote shutdown when disabled")
dispSvc.allowRemotePower = true
let armedPow = dispSvc.executeAction(DisplayPowerActionRequest(action: "restart", delaySec: 5), isRemote: true)
check(armedPow.ok && armedPow.pendingPowerAction == "restart" && armedPow.pendingPowerRemainingSec >= 4,
      "MacDisplayPowerController arms 5s cancellable restart countdown")
let cancelledPow = dispSvc.executeAction(DisplayPowerActionRequest(action: "cancelPower"), isRemote: true)
check(cancelledPow.ok && cancelledPow.pendingPowerAction.isEmpty, "MacDisplayPowerController cancels scheduled restart cleanly")
let awakeOn = dispSvc.executeAction(DisplayPowerActionRequest(action: "setKeepAwake", enabled: true), isRemote: false)
let awakeOff = dispSvc.executeAction(DisplayPowerActionRequest(action: "setKeepAwake", enabled: false), isRemote: false)
check(awakeOn.keepAwake && !awakeOff.keepAwake, "MacDisplayPowerController toggles IOPMAssertion keep-awake cleanly")
dispSvc.stop()

// 5. MacToolsService URL guard, path sanitization, streaming SHA-256 & deadlock-free auto-sync
let toolsSvc = MacToolsService()
check(MacToolsService.sanitizeFileName("../../etc/passwd\\evil.txt") == "evil.txt",
      "MacToolsService sanitizes path-traversal filenames")
check(!toolsSvc.openUrl("file:///etc/hosts").ok && !toolsSvc.openUrl("javascript:alert(1)").ok,
      "MacToolsService rejects non-http/https URLs")
check(!toolsSvc.runQuickAction("rm -rf /").ok, "MacToolsService rejects unwhitelisted quick actions")

let testPayload = Data((0..<131072).map { UInt8($0 & 0xFF) })
let goodSha = SHA256.hash(data: testPayload).map { String(format: "%02x", $0) }.joined()
let (sessOk, initErr) = toolsSvc.beginStreamingFile(rawFileName: "../unit-test-mac.bin", contentLength: Int64(testPayload.count), expectedSha256: goodSha, senderAlias: "CI")
check(sessOk != nil && initErr == nil, "MacToolsService opens streaming file session")
if let sess = sessOk {
    try! sess.append(testPayload.prefix(65536))
    try! sess.append(testPayload.suffix(65536))
    let res = toolsSvc.finalizeStreamingFile(sess)
    check(res.ok && res.sizeBytes == Int64(testPayload.count) && FileManager.default.fileExists(atPath: res.savedPath),
          "MacToolsService writes multi-chunk file directly to disk with valid SHA-256")
    try? FileManager.default.removeItem(atPath: res.savedPath)
}

let (sessBad, _) = toolsSvc.beginStreamingFile(rawFileName: "corrupt-mac.bin", contentLength: 64, expectedSha256: String(repeating: "0", count: 64), senderAlias: "CI")
if let sess = sessBad {
    try! sess.append(Data(repeating: 0xAA, count: 64))
    let badRes = toolsSvc.finalizeStreamingFile(sess)
    check(!badRes.ok && !FileManager.default.fileExists(atPath: sess.partURL.path),
          "MacToolsService rejects SHA-256 mismatch and deletes temporary .part file")
}

// Verify setAutoClipboardSync(true) does not deadlock when invoked on main or background thread
toolsSvc.setAutoClipboardSync(true)
check(toolsSvc.autoClipboardSync, "MacToolsService enables auto clipboard sync without deadlock")
toolsSvc.setAutoClipboardSync(false)

// 6. MacScreenStreamHost TCP loopback handshake + AllowRemoteScreen=false denial test
let host = MacScreenStreamHost()
host.allowRemoteScreen = false
host.start(startingPort: 53345)

let deadline = Date().addingTimeInterval(2.5)
while !host.isListening && Date() < deadline {
    Thread.sleep(forTimeInterval: 0.05)
}
check(host.isListening && host.actualPort >= 53345, "MacScreenStreamHost listener binds requested port cleanly")

let sem = DispatchSemaphore(value: 0)
var gotStatus: ScreenHostStatus? = nil
let testQueue = DispatchQueue(label: "macchecks.tcp")

let port = NWEndpoint.Port(rawValue: host.actualPort)!
let conn = NWConnection(host: "127.0.0.1", port: port, using: .tcp)
conn.stateUpdateHandler = { state in
    if case .ready = state {
        let hello = (try? JSONEncoder().encode(ScreenHelloConfig())) ?? Data()
        let frame = ScreenStreamConst.encodeFrame(type: ScreenStreamConst.typeHelloConfig, flags: 0, seq: 1, payload: hello)
        conn.send(content: frame, completion: .contentProcessed { _ in
            conn.receive(minimumIncompleteLength: 12, maximumLength: 4096) { data, _, _, _ in
                if let d = data, d.count > 12, d[0] == 0x4C, d[1] == 0x4D, d[2] == ScreenStreamConst.typeHostStatus {
                    let body = d.subdata(in: 12..<d.count)
                    gotStatus = try? JSONDecoder().decode(ScreenHostStatus.self, from: body)
                }
                conn.cancel()
                sem.signal()
            }
        })
    }
}
conn.start(queue: testQueue)

let waited = sem.wait(timeout: .now() + 4.0)
host.stop()
check(waited == .success && gotStatus != nil && gotStatus?.ok == false,
      "MacScreenStreamHost TCP loopback denies connection cleanly when allowRemoteScreen is false")

// 7. MacAudioController basic CoreAudio call sanity (must not crash even on headless CI VM)
let audioSvc = MacAudioController()
let aSnap = audioSvc.getSnapshot()
check(aSnap.supported, "MacAudioController snapshot executes cleanly on macOS")

print("ALL \(passed) MACOS CHECKS PASSED")
