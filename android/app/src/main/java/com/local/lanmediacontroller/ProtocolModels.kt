package com.local.lanmediacontroller

import org.json.JSONArray
import org.json.JSONObject
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.min

data class PlayerState(
    val sourceId: String = "",
    val appName: String = "",
    val title: String = "",
    val artist: String = "",
    val isPlaying: Boolean = false,
    val position: Double = 0.0,
    val duration: Double = 0.0,
    val hasMedia: Boolean = false,
    val updatedAt: Long = System.currentTimeMillis()
) {
    val effectiveSourceId: String
        get() = sourceId.trim().ifEmpty { appName.trim() }.lowercase()

    fun livePosition(nowMs: Long): Double {
        if (!hasMedia && duration <= 0.0) return 0.0
        val base = max(0.0, position)
        if (!isPlaying) return if (duration > 0.0) min(duration, base) else base
        val elapsed = max(0.0, (nowMs - updatedAt) / 1000.0)
        val cur = base + elapsed
        return if (duration > 0.0) min(duration, cur) else cur
    }

    fun displayTrackLine(): String {
        if (!hasMedia && title.isBlank() && appName.isBlank()) return "暂无正在播放的媒体"
        val t = title.trim()
        val a = artist.trim()
        val main = when {
            t.isNotEmpty() && a.isNotEmpty() -> "$t - $a"
            t.isNotEmpty() -> t
            a.isNotEmpty() -> a
            else -> ""
        }
        return if (main.isNotEmpty()) main else if (isPlaying) "正在播放" else "已暂停"
    }

    fun toJson(): JSONObject = JSONObject().apply {
        if (sourceId.isNotEmpty()) put("sourceId", sourceId)
        put("appName", appName)
        put("title", title)
        put("artist", artist)
        put("isPlaying", isPlaying)
        put("position", position)
        put("duration", duration)
        put("hasMedia", hasMedia)
        put("updatedAt", updatedAt)
    }

    companion object {
        fun fromJson(obj: JSONObject?): PlayerState {
            if (obj == null) return PlayerState()
            return PlayerState(
                sourceId = obj.optString("sourceId", ""),
                appName = obj.optString("appName", ""),
                title = obj.optString("title", ""),
                artist = obj.optString("artist", ""),
                isPlaying = obj.optBoolean("isPlaying", false),
                position = obj.optDouble("position", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                duration = obj.optDouble("duration", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                hasMedia = obj.optBoolean("hasMedia", false),
                updatedAt = obj.optLong("updatedAt", System.currentTimeMillis())
            )
        }

        fun listFromJson(arr: JSONArray?): List<PlayerState> {
            if (arr == null || arr.length() == 0) return emptyList()
            val out = ArrayList<PlayerState>(arr.length())
            for (i in 0 until arr.length()) {
                arr.optJSONObject(i)?.let { out.add(fromJson(it)) }
            }
            return out
        }
    }
}

data class CommandPacket(
    val cmdId: String,
    val targetDeviceId: String,
    val sourceId: String = "",
    val action: String,
    val position: Double,
    val ts: Long
) {
    fun toJson(): JSONObject = JSONObject().apply {
        put("v", 3)
        put("cmdId", cmdId)
        put("targetDeviceId", targetDeviceId)
        if (sourceId.isNotEmpty()) put("sourceId", sourceId)
        put("action", action)
        put("position", position)
        put("ts", ts)
    }

    companion object {
        fun fromJson(obj: JSONObject): CommandPacket = CommandPacket(
            cmdId = obj.optString("cmdId", ""),
            targetDeviceId = obj.optString("targetDeviceId", ""),
            sourceId = obj.optString("sourceId", ""),
            action = obj.optString("action", "toggle"),
            position = obj.optDouble("position", 0.0).takeIf { !it.isNaN() } ?: 0.0,
            ts = obj.optLong("ts", 0L)
        )
    }
}

data class DeviceRecord(
    val deviceId: String,
    val alias: String,
    val platform: String,
    val lanName: String,
    val ip: String,
    val subnet: String,
    val port: Int,
    val streamPort: Int = 53319,
    val lastSeen: Long,
    val lastPacketTs: Long,
    val protocolRev: Int = 3,
    val capabilities: List<String> = emptyList(),
    val player: PlayerState,
    val sources: List<PlayerState> = emptyList()
)

data class AudioDeviceInfo(
    val id: String = "",
    val name: String = "",
    val kind: String = "output",
    val isDefault: Boolean = false
) {
    companion object {
        fun fromJson(o: JSONObject) = AudioDeviceInfo(
            id = o.optString("id", ""),
            name = o.optString("name", ""),
            kind = o.optString("kind", "output"),
            isDefault = o.optBoolean("isDefault", false)
        )
    }
}

data class AudioSessionInfo(
    val id: String = "",
    val pid: Int = 0,
    val name: String = "",
    val volume: Double = 1.0,
    val muted: Boolean = false,
    val active: Boolean = false
) {
    companion object {
        fun fromJson(o: JSONObject) = AudioSessionInfo(
            id = o.optString("id", ""),
            pid = o.optInt("pid", 0),
            name = o.optString("name", ""),
            volume = o.optDouble("volume", 1.0).takeIf { !it.isNaN() } ?: 1.0,
            muted = o.optBoolean("muted", false),
            active = o.optBoolean("active", false)
        )
    }
}

data class AudioSnapshot(
    val ok: Boolean = true,
    val error: String = "",
    val supported: Boolean = true,
    val supportsAppMixer: Boolean = false,
    val note: String = "",
    val masterVolume: Double = 0.0,
    val masterMuted: Boolean = false,
    val devices: List<AudioDeviceInfo> = emptyList(),
    val sessions: List<AudioSessionInfo> = emptyList(),
    val updatedAt: Long = System.currentTimeMillis()
) {
    fun toJson(): JSONObject = JSONObject().apply {
        put("ok", ok)
        put("error", error)
        put("supported", supported)
        put("supportsAppMixer", supportsAppMixer)
        put("note", note)
        put("masterVolume", masterVolume)
        put("masterMuted", masterMuted)
        put("devices", JSONArray().apply {
            for (d in devices) put(JSONObject().put("id", d.id).put("name", d.name).put("kind", d.kind).put("isDefault", d.isDefault))
        })
        put("sessions", JSONArray().apply {
            for (s in sessions) put(JSONObject().put("id", s.id).put("pid", s.pid).put("name", s.name).put("volume", s.volume).put("muted", s.muted).put("active", s.active))
        })
        put("updatedAt", updatedAt)
    }

    companion object {
        fun fromJson(o: JSONObject): AudioSnapshot {
            val devs = ArrayList<AudioDeviceInfo>()
            o.optJSONArray("devices")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { devs.add(AudioDeviceInfo.fromJson(it)) }
            }
            val sess = ArrayList<AudioSessionInfo>()
            o.optJSONArray("sessions")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { sess.add(AudioSessionInfo.fromJson(it)) }
            }
            return AudioSnapshot(
                ok = o.optBoolean("ok", true),
                error = o.optString("error", ""),
                supported = o.optBoolean("supported", true),
                supportsAppMixer = o.optBoolean("supportsAppMixer", false),
                note = o.optString("note", ""),
                masterVolume = o.optDouble("masterVolume", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                masterMuted = o.optBoolean("masterMuted", false),
                devices = devs,
                sessions = sess,
                updatedAt = o.optLong("updatedAt", System.currentTimeMillis())
            )
        }
    }
}

data class DisplayInfo(
    val id: String = "",
    val name: String = "",
    val brightness: Double = 1.0,
    val supportsBrightness: Boolean = false,
    val isPrimary: Boolean = false
) {
    companion object {
        fun fromJson(o: JSONObject) = DisplayInfo(
            id = o.optString("id", ""),
            name = o.optString("name", ""),
            brightness = o.optDouble("brightness", 1.0).takeIf { !it.isNaN() } ?: 1.0,
            supportsBrightness = o.optBoolean("supportsBrightness", false),
            isPrimary = o.optBoolean("isPrimary", false)
        )
    }
}

data class DisplayPowerSnapshot(
    val ok: Boolean = true,
    val error: String = "",
    val supported: Boolean = true,
    val allowRemotePower: Boolean = true,
    val keepAwake: Boolean = false,
    val pendingPowerAction: String = "",
    val pendingPowerRemainingSec: Int = 0,
    val note: String = "",
    val displays: List<DisplayInfo> = emptyList(),
    val updatedAt: Long = System.currentTimeMillis()
) {
    companion object {
        fun fromJson(o: JSONObject): DisplayPowerSnapshot {
            val list = ArrayList<DisplayInfo>()
            o.optJSONArray("displays")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { list.add(DisplayInfo.fromJson(it)) }
            }
            return DisplayPowerSnapshot(
                ok = o.optBoolean("ok", true),
                error = o.optString("error", ""),
                supported = o.optBoolean("supported", true),
                allowRemotePower = o.optBoolean("allowRemotePower", true),
                keepAwake = o.optBoolean("keepAwake", false),
                pendingPowerAction = o.optString("pendingPowerAction", ""),
                pendingPowerRemainingSec = o.optInt("pendingPowerRemainingSec", 0),
                note = o.optString("note", ""),
                displays = list,
                updatedAt = o.optLong("updatedAt", System.currentTimeMillis())
            )
        }
    }
}

data class SystemMetrics(
    val cpuPct: Double = 0.0,
    val memUsedMb: Long = 0L,
    val memTotalMb: Long = 0L,
    val netRxKbps: Double = 0.0,
    val netTxKbps: Double = 0.0,
    val diskReadKbps: Double = 0.0,
    val diskWriteKbps: Double = 0.0,
    val processCount: Int = 0,
    val uptimeSec: Long = 0L
) {
    companion object {
        fun fromJson(o: JSONObject?): SystemMetrics {
            if (o == null) return SystemMetrics()
            return SystemMetrics(
                cpuPct = o.optDouble("cpuPct", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                memUsedMb = o.optLong("memUsedMb", 0L),
                memTotalMb = o.optLong("memTotalMb", 0L),
                netRxKbps = o.optDouble("netRxKbps", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                netTxKbps = o.optDouble("netTxKbps", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                diskReadKbps = o.optDouble("diskReadKbps", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                diskWriteKbps = o.optDouble("diskWriteKbps", 0.0).takeIf { !it.isNaN() } ?: 0.0,
                processCount = o.optInt("processCount", 0),
                uptimeSec = o.optLong("uptimeSec", 0L)
            )
        }
    }
}

data class ProcessItem(
    val pid: Int = 0,
    val name: String = "",
    val cpuPct: Double = 0.0,
    val memMb: Double = 0.0,
    val threads: Int = 0,
    val hasWindow: Boolean = false,
    val isProtected: Boolean = false,
    val canFocus: Boolean = false,
    val path: String = ""
) {
    companion object {
        fun fromJson(o: JSONObject) = ProcessItem(
            pid = o.optInt("pid", 0),
            name = o.optString("name", ""),
            cpuPct = o.optDouble("cpuPct", 0.0).takeIf { !it.isNaN() } ?: 0.0,
            memMb = o.optDouble("memMb", 0.0).takeIf { !it.isNaN() } ?: 0.0,
            threads = o.optInt("threads", 0),
            hasWindow = o.optBoolean("hasWindow", false),
            isProtected = o.optBoolean("isProtected", false),
            canFocus = o.optBoolean("canFocus", false),
            path = o.optString("path", "")
        )
    }
}

data class LaunchableApp(
    val id: String = "",
    val name: String = "",
    val subtitle: String = ""
) {
    companion object {
        fun fromJson(o: JSONObject) = LaunchableApp(
            id = o.optString("id", ""),
            name = o.optString("name", ""),
            subtitle = o.optString("subtitle", "")
        )
    }
}

data class ProcessSnapshot(
    val ok: Boolean = true,
    val error: String = "",
    val supported: Boolean = true,
    val allowRemoteProcess: Boolean = true,
    val rev: Long = 0L,
    val unchanged: Boolean = false,
    val metrics: SystemMetrics = SystemMetrics(),
    val processes: List<ProcessItem> = emptyList(),
    val apps: List<LaunchableApp> = emptyList(),
    val note: String = "",
    val updatedAt: Long = System.currentTimeMillis()
) {
    companion object {
        fun fromJson(o: JSONObject): ProcessSnapshot {
            val procs = ArrayList<ProcessItem>()
            o.optJSONArray("processes")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { procs.add(ProcessItem.fromJson(it)) }
            }
            val apps = ArrayList<LaunchableApp>()
            o.optJSONArray("apps")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { apps.add(LaunchableApp.fromJson(it)) }
            }
            return ProcessSnapshot(
                ok = o.optBoolean("ok", true),
                error = o.optString("error", ""),
                supported = o.optBoolean("supported", true),
                allowRemoteProcess = o.optBoolean("allowRemoteProcess", true),
                rev = o.optLong("rev", 0L),
                unchanged = o.optBoolean("unchanged", false),
                metrics = SystemMetrics.fromJson(o.optJSONObject("metrics")),
                processes = procs,
                apps = apps,
                note = o.optString("note", ""),
                updatedAt = o.optLong("updatedAt", System.currentTimeMillis())
            )
        }
    }
}

data class ClipboardSnapshot(
    val ok: Boolean = true,
    val error: String = "",
    val supported: Boolean = true,
    val text: String = "",
    val hash: String = "",
    val autoSyncEnabled: Boolean = false,
    val sourceAlias: String = "",
    val updatedAt: Long = System.currentTimeMillis()
) {
    companion object {
        fun fromJson(o: JSONObject) = ClipboardSnapshot(
            ok = o.optBoolean("ok", true),
            error = o.optString("error", ""),
            supported = o.optBoolean("supported", true),
            text = o.optString("text", ""),
            hash = o.optString("hash", ""),
            autoSyncEnabled = o.optBoolean("autoSyncEnabled", false),
            sourceAlias = o.optString("sourceAlias", ""),
            updatedAt = o.optLong("updatedAt", System.currentTimeMillis())
        )
    }
}

data class QuickActionItem(
    val id: String = "",
    val name: String = "",
    val subtitle: String = "",
    val category: String = ""
) {
    companion object {
        fun fromJson(o: JSONObject) = QuickActionItem(
            id = o.optString("id", ""),
            name = o.optString("name", ""),
            subtitle = o.optString("subtitle", ""),
            category = o.optString("category", "")
        )
    }
}

data class ReceivedFileRecord(
    val fileName: String = "",
    val sizeBytes: Long = 0L,
    val savedPath: String = "",
    val senderAlias: String = "",
    val receivedAt: Long = 0L
) {
    companion object {
        fun fromJson(o: JSONObject) = ReceivedFileRecord(
            fileName = o.optString("fileName", ""),
            sizeBytes = o.optLong("sizeBytes", 0L),
            savedPath = o.optString("savedPath", ""),
            senderAlias = o.optString("senderAlias", ""),
            receivedAt = o.optLong("receivedAt", 0L)
        )
    }
}

data class ToolsSnapshot(
    val ok: Boolean = true,
    val error: String = "",
    val supported: Boolean = true,
    val autoClipboardSync: Boolean = false,
    val clipboardPreview: String = "",
    val clipboardHash: String = "",
    val receiveDir: String = "",
    val actions: List<QuickActionItem> = emptyList(),
    val recentFiles: List<ReceivedFileRecord> = emptyList(),
    val note: String = "",
    val updatedAt: Long = System.currentTimeMillis()
) {
    companion object {
        fun fromJson(o: JSONObject): ToolsSnapshot {
            val acts = ArrayList<QuickActionItem>()
            o.optJSONArray("actions")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { acts.add(QuickActionItem.fromJson(it)) }
            }
            val files = ArrayList<ReceivedFileRecord>()
            o.optJSONArray("recentFiles")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { files.add(ReceivedFileRecord.fromJson(it)) }
            }
            return ToolsSnapshot(
                ok = o.optBoolean("ok", true),
                error = o.optString("error", ""),
                supported = o.optBoolean("supported", true),
                autoClipboardSync = o.optBoolean("autoClipboardSync", false),
                clipboardPreview = o.optString("clipboardPreview", ""),
                clipboardHash = o.optString("clipboardHash", ""),
                receiveDir = o.optString("receiveDir", ""),
                actions = acts,
                recentFiles = files,
                note = o.optString("note", ""),
                updatedAt = o.optLong("updatedAt", System.currentTimeMillis())
            )
        }
    }
}

data class ToolActionResult(
    val ok: Boolean = true,
    val error: String = "",
    val message: String = "",
    val savedPath: String = "",
    val sizeBytes: Long = 0L
) {
    companion object {
        fun fromJson(o: JSONObject) = ToolActionResult(
            ok = o.optBoolean("ok", true),
            error = o.optString("error", ""),
            message = o.optString("message", ""),
            savedPath = o.optString("savedPath", ""),
            sizeBytes = o.optLong("sizeBytes", 0L)
        )
    }
}

data class ScreenDisplayDescriptor(
    val index: Int = 0,
    val name: String = "",
    val width: Int = 0,
    val height: Int = 0,
    val isPrimary: Boolean = false
) {
    companion object {
        fun fromJson(o: JSONObject) = ScreenDisplayDescriptor(
            index = o.optInt("index", 0),
            name = o.optString("name", ""),
            width = o.optInt("width", 0),
            height = o.optInt("height", 0),
            isPrimary = o.optBoolean("isPrimary", false)
        )
    }
}

data class ScreenHostStatus(
    val ok: Boolean = true,
    val error: String = "",
    val hostPlatform: String = "",
    val codec: String = "jpeg",
    val inputAllowed: Boolean = true,
    val activeDisplayIndex: Int = 0,
    val displays: List<ScreenDisplayDescriptor> = emptyList(),
    val note: String = ""
) {
    companion object {
        fun fromJson(o: JSONObject): ScreenHostStatus {
            val list = ArrayList<ScreenDisplayDescriptor>()
            o.optJSONArray("displays")?.let { arr ->
                for (i in 0 until arr.length()) arr.optJSONObject(i)?.let { list.add(ScreenDisplayDescriptor.fromJson(it)) }
            }
            return ScreenHostStatus(
                ok = o.optBoolean("ok", true),
                error = o.optString("error", ""),
                hostPlatform = o.optString("hostPlatform", ""),
                codec = o.optString("codec", "jpeg"),
                inputAllowed = o.optBoolean("inputAllowed", true),
                activeDisplayIndex = o.optInt("activeDisplayIndex", 0),
                displays = list,
                note = o.optString("note", "")
            )
        }
    }
}

object FormatUtil {
    fun formatSeconds(seconds: Double): String {
        val clamped = max(0, floor(seconds).toInt())
        val h = clamped / 3600
        val m = (clamped % 3600) / 60
        val s = clamped % 60
        return if (h > 0) String.format("%d:%02d:%02d", h, m, s) else String.format("%02d:%02d", m, s)
    }

    fun platformDisplayName(platform: String): String = when (platform.lowercase()) {
        "windows" -> "Windows"
        "macos" -> "macOS"
        "ios" -> "iOS"
        "android" -> "Android"
        else -> platform
    }
}
