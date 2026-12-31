import Foundation

enum ControlProtocol {
    static let clientHeaderName = "X-LMC-Client"
    static let clientHeaderValue = "soundisle-v4"
    static let defaultLeaseTtlMs = 8000
}

struct LeaseRequest: Codable {
    var clientId: String = ""
    var topics: [String] = []
    var ttlMs: Int = ControlProtocol.defaultLeaseTtlMs
}

struct LeaseResponse: Codable {
    var ok: Bool = true
    var activeTopics: [String] = []
    var ttlMs: Int = ControlProtocol.defaultLeaseTtlMs
}

struct AudioDeviceInfo: Codable, Identifiable, Equatable {
    var id: String = ""
    var name: String = ""
    var kind: String = "output"
    var isDefault: Bool = false
}

struct AudioSessionInfo: Codable, Identifiable, Equatable {
    var id: String = ""
    var pid: Int = 0
    var name: String = ""
    var volume: Double = 1.0
    var muted: Bool = false
    var active: Bool = false
}

struct AudioSnapshot: Codable, Equatable {
    var ok: Bool = true
    var error: String = ""
    var supported: Bool = true
    var supportsAppMixer: Bool = false
    var note: String = ""
    var masterVolume: Double = 0
    var masterMuted: Bool = false
    var devices: [AudioDeviceInfo] = []
    var sessions: [AudioSessionInfo] = []
    var updatedAt: Int64 = Int64(Date().timeIntervalSince1970 * 1000)
}

struct AudioActionRequest: Codable {
    var action: String
    var deviceId: String = ""
    var sessionId: String = ""
    var value: Double = 0
    var muted: Bool = false
}

struct DisplayInfo: Codable, Identifiable, Equatable {
    var id: String = ""
    var name: String = ""
    var brightness: Double = 1.0
    var supportsBrightness: Bool = false
    var isPrimary: Bool = false
}

struct DisplayPowerSnapshot: Codable, Equatable {
    var ok: Bool = true
    var error: String = ""
    var supported: Bool = true
    var allowRemotePower: Bool = true
    var keepAwake: Bool = false
    var pendingPowerAction: String = ""
    var pendingPowerRemainingSec: Int = 0
    var note: String = ""
    var displays: [DisplayInfo] = []
    var updatedAt: Int64 = Int64(Date().timeIntervalSince1970 * 1000)
}

struct DisplayPowerActionRequest: Codable {
    var action: String
    var displayId: String = ""
    var value: Double = 0
    var enabled: Bool = false
    var delaySec: Int = 5
}

struct SystemMetrics: Codable, Equatable {
    var cpuPct: Double = 0
    var memUsedMb: Int64 = 0
    var memTotalMb: Int64 = 0
    var netRxKbps: Double = 0
    var netTxKbps: Double = 0
    var diskReadKbps: Double = 0
    var diskWriteKbps: Double = 0
    var processCount: Int = 0
    var uptimeSec: Int64 = 0
}

struct ProcessItem: Codable, Identifiable, Equatable {
    var pid: Int = 0
    var name: String = ""
    var cpuPct: Double = 0
    var memMb: Double = 0
    var threads: Int = 0
    var hasWindow: Bool = false
    var isProtected: Bool = false
    var canFocus: Bool = false
    var path: String = ""

    var id: Int { pid }
}

struct LaunchableApp: Codable, Identifiable, Equatable {
    var id: String = ""
    var name: String = ""
    var subtitle: String = ""
}

struct ProcessSnapshot: Codable, Equatable {
    var ok: Bool = true
    var error: String = ""
    var supported: Bool = true
    var allowRemoteProcess: Bool = true
    var rev: Int64 = 0
    var unchanged: Bool = false
    var metrics: SystemMetrics = SystemMetrics()
    var processes: [ProcessItem] = []
    var apps: [LaunchableApp] = []
    var note: String = ""
    var updatedAt: Int64 = Int64(Date().timeIntervalSince1970 * 1000)
}

struct ProcessActionRequest: Codable {
    var action: String
    var pid: Int = 0
    var appId: String = ""
}

struct ClipboardSnapshot: Codable, Equatable {
    var ok: Bool = true
    var error: String = ""
    var supported: Bool = true
    var text: String = ""
    var hash: String = ""
    var autoSyncEnabled: Bool = false
    var sourceAlias: String = ""
    var updatedAt: Int64 = Int64(Date().timeIntervalSince1970 * 1000)
}

struct ClipboardPushRequest: Codable {
    var text: String
    var hash: String = ""
    var sourceDeviceId: String = ""
    var sourceAlias: String = ""
    var auto: Bool = false
}

struct OpenUrlRequest: Codable {
    var url: String
}

struct QuickActionItem: Codable, Identifiable, Equatable {
    var id: String = ""
    var name: String = ""
    var subtitle: String = ""
    var category: String = ""
}

struct ReceivedFileRecord: Codable, Identifiable, Equatable {
    var fileName: String = ""
    var sizeBytes: Int64 = 0
    var savedPath: String = ""
    var senderAlias: String = ""
    var receivedAt: Int64 = 0

    var id: String { "\(receivedAt)-\(fileName)" }
}

struct ToolsSnapshot: Codable, Equatable {
    var ok: Bool = true
    var error: String = ""
    var supported: Bool = true
    var autoClipboardSync: Bool = false
    var clipboardPreview: String = ""
    var clipboardHash: String = ""
    var receiveDir: String = ""
    var actions: [QuickActionItem] = []
    var recentFiles: [ReceivedFileRecord] = []
    var note: String = ""
    var updatedAt: Int64 = Int64(Date().timeIntervalSince1970 * 1000)
}

struct ToolRunRequest: Codable {
    var actionId: String
}

struct ToolActionResult: Codable, Equatable {
    var ok: Bool = true
    var error: String = ""
    var message: String = ""
    var savedPath: String = ""
    var sizeBytes: Int64 = 0
}

enum LanGuard {
    static func isPrivateLanAddress(_ rawIp: String) -> Bool {
        var ip = rawIp.trimmingCharacters(in: .whitespacesAndNewlines)
        if let pct = ip.firstIndex(of: "%") { ip = String(ip[..<pct]) }
        if ip.hasPrefix("::ffff:") { ip = String(ip.dropFirst("::ffff:".count)) }
        if ip == "127.0.0.1" || ip == "::1" || ip == "localhost" { return true }

        let parts = ip.split(separator: ".").compactMap { Int($0) }
        if parts.count == 4 {
            let a = parts[0], b = parts[1]
            if a == 10 { return true }
            if a == 172 && (16...31).contains(b) { return true }
            if a == 192 && b == 168 { return true }
            if a == 169 && b == 254 { return true }
            return false
        }

        let lower = ip.lowercased()
        if lower.hasPrefix("fe80:") || lower.hasPrefix("fc") || lower.hasPrefix("fd") {
            return true
        }
        return false
    }

    static func hasValidClientHeader(_ headers: [String: String]) -> Bool {
        guard let val = headers[ControlProtocol.clientHeaderName.lowercased()] else { return false }
        return val.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == ControlProtocol.clientHeaderValue
    }
}

/// Thread-safe on-demand lease tracker with automatic TTL expiration.
final class ControlLeaseManager {
    private struct Key: Hashable {
        let clientId: String
        let topic: String
    }

    private let lock = NSLock()
    private var leases: [Key: Int64] = [:]
    private var activeTopics: Set<String> = []
    var onTopicActivationChanged: ((String, Bool) -> Void)?

    private static func nowMs() -> Int64 { Int64(Date().timeIntervalSince1970 * 1000) }

    func renew(clientId: String, topics: [String], ttlMs: Int = ControlProtocol.defaultLeaseTtlMs, now: Int64? = nil) -> LeaseResponse {
        let cid = clientId.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let ts = now ?? Self.nowMs()
        let clampedTtl = min(20_000, max(2_000, ttlMs <= 0 ? ControlProtocol.defaultLeaseTtlMs : ttlMs))
        let exp = ts + Int64(clampedTtl)

        var changes: [(String, Bool)] = []
        var active: [String] = []
        lock.lock()
        if !cid.isEmpty {
            let norm = Set(topics.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }.filter { !$0.isEmpty })
            for key in leases.keys where key.clientId == cid && !norm.contains(key.topic) {
                leases.removeValue(forKey: key)
            }
            for topic in norm {
                leases[Key(clientId: cid, topic: topic)] = exp
            }
        }
        (changes, active) = recomputeLocked(now: ts)
        lock.unlock()

        for (topic, on) in changes { onTopicActivationChanged?(topic, on) }
        return LeaseResponse(ok: true, activeTopics: active, ttlMs: clampedTtl)
    }

    func release(clientId: String, now: Int64? = nil) -> LeaseResponse {
        let cid = clientId.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let ts = now ?? Self.nowMs()
        var changes: [(String, Bool)] = []
        var active: [String] = []
        lock.lock()
        if !cid.isEmpty {
            for key in leases.keys where key.clientId == cid {
                leases.removeValue(forKey: key)
            }
        }
        (changes, active) = recomputeLocked(now: ts)
        lock.unlock()

        for (topic, on) in changes { onTopicActivationChanged?(topic, on) }
        return LeaseResponse(ok: true, activeTopics: active, ttlMs: ControlProtocol.defaultLeaseTtlMs)
    }

    func pruneExpired(now: Int64? = nil) {
        let ts = now ?? Self.nowMs()
        var changes: [(String, Bool)] = []
        lock.lock()
        (changes, _) = recomputeLocked(now: ts)
        lock.unlock()
        for (topic, on) in changes { onTopicActivationChanged?(topic, on) }
    }

    func hasAnyLease(now: Int64? = nil) -> Bool {
        pruneExpired(now: now)
        lock.lock()
        defer { lock.unlock() }
        return !activeTopics.isEmpty
    }

    func hasActiveLease(_ topic: String, now: Int64? = nil) -> Bool {
        pruneExpired(now: now)
        lock.lock()
        defer { lock.unlock() }
        return activeTopics.contains(topic.lowercased())
    }

    private func recomputeLocked(now: Int64) -> ([(String, Bool)], [String]) {
        for (k, exp) in leases where exp <= now {
            leases.removeValue(forKey: k)
        }
        let next = Set(leases.keys.map(\.topic))
        var changes: [(String, Bool)] = []
        for t in next where !activeTopics.contains(t) { changes.append((t, true)) }
        for t in activeTopics where !next.contains(t) { changes.append((t, false)) }
        activeTopics = next
        return (changes, activeTopics.sorted())
    }
}
