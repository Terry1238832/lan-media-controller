package com.local.lanmediacontroller

import android.content.Context
import android.media.AudioManager
import android.os.Build
import org.json.JSONArray
import org.json.JSONObject
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.MulticastSocket
import java.net.ServerSocket
import java.net.URL
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.max

/**
 * LocalSend-style pure LAN discovery & direct HTTP media control engine for Android.
 */
object SyncEngine {
    const val DEFAULT_PORT = 53318
    const val MULTICAST_GROUP = "224.0.0.167"
    const val CLIENT_HEADER_NAME = "X-LMC-Client"
    const val CLIENT_HEADER_VALUE = "soundisle-v4"

    private const val PREFS = "lmc_v3_prefs"

    private val lock = Any()
    private val ioExecutor = Executors.newCachedThreadPool()
    private val scanPool = Executors.newFixedThreadPool(36)
    private val scheduler = Executors.newSingleThreadScheduledExecutor()

    private val nearbyPeers = HashMap<String, DeviceRecord>()
    private val pendingOutgoingCmds = HashMap<String, MutableList<CommandPacket>>()
    private val executedCmdIds = ConcurrentHashMap.newKeySet<String>()
    private val listeners = ConcurrentHashMap.newKeySet<() -> Unit>()
    private val scanningFlag = AtomicBoolean(false)
    private val startupMs = System.currentTimeMillis()

    @Volatile private var started = false
    @Volatile private var appContext: Context? = null
    @Volatile private var udpSocket: MulticastSocket? = null
    @Volatile private var httpServer: ServerSocket? = null
    @Volatile private var heartbeatFuture: ScheduledFuture<*>? = null
    @Volatile private var tickCount = 0

    @Volatile var deviceId: String = ""
        private set
    @Volatile var deviceName: String = ""
        private set
    @Volatile var displayedLanName: String = "正在检测局域网..."
        private set
    @Volatile var localPlayer: PlayerState = PlayerState()
        private set
    @Volatile var localSources: List<PlayerState> = emptyList()
        private set

    val isScanning: Boolean
        get() = scanningFlag.get()

    @Volatile private var localIp: String = ""
    @Volatile private var localSubnet: String = ""
    @Volatile private var resolvedRealSsid: String = ""
    @Volatile private var broadcastAddresses: List<String> = listOf("255.255.255.255")
    @Volatile private var httpPort: Int = DEFAULT_PORT

    fun addListener(cb: () -> Unit) { listeners.add(cb) }
    fun removeListener(cb: () -> Unit) { listeners.remove(cb) }

    private fun notifyUpdated() {
        for (cb in listeners) {
            try { cb() } catch (_: Exception) {}
        }
    }

    fun isAutoStartEnabled(context: Context): Boolean {
        return context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .getBoolean("auto_start", false)
    }

    fun setAutoStartEnabled(context: Context, enabled: Boolean) {
        context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .edit().putBoolean("auto_start", enabled).apply()
        notifyUpdated()
    }

    fun start(context: Context) {
        if (started) return
        synchronized(this) {
            if (started) return
            started = true
            appContext = context.applicationContext
        }

        val prefs = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        deviceId = prefs.getString("device_id", null)?.takeIf { it.isNotBlank() } ?: run {
            val id = "and-" + UUID.randomUUID().toString().replace("-", "").take(8)
            prefs.edit().putString("device_id", id).apply()
            id
        }
        deviceName = prefs.getString("device_name", null)?.takeIf { it.isNotBlank() } ?: run {
            val model = listOf(Build.MANUFACTURER, Build.MODEL)
                .map { it.trim() }
                .filterNot { it.isBlank() || it.equals(Build.UNKNOWN, ignoreCase = true) }
                .distinct()
                .joinToString(" ").ifEmpty { "Android 设备" }
            prefs.edit().putString("device_name", model).apply()
            model
        }

        refreshNetworkInfo()
        startUdp()
        startHttpServer()

        AndroidMediaController.init(context.applicationContext) { primary, sources ->
            localPlayer = primary
            localSources = sources
            notifyUpdated()
            ioExecutor.execute { syncAllKnownPeers() }
        }

        ioExecutor.execute {
            sendUdpAnnouncement(announce = true)
            scanNearbyDevices()
        }

        heartbeatFuture = scheduler.scheduleAtFixedRate({
            try {
                tickCount++
                if (tickCount % 12 == 0) refreshNetworkInfo()
                AndroidMediaController.refreshState()
                pruneStalePeers()

                val peers = synchronized(lock) { nearbyPeers.values.toList() }
                val hasPeers = peers.isNotEmpty()
                val playing = localPlayer.isPlaying || peers.any { it.player.isPlaying || it.sources.any { s -> s.isPlaying } }

                // Adaptive backoff on mobile battery: 1.5s when playing, 4.5s when idle with peers.
                if (hasPeers && (playing || tickCount % 3 == 0)) {
                    syncAllKnownPeers()
                }
                val announceStride = if (playing || hasPeers) 4 else 10 // 6s active, 15s idle
                if (tickCount % announceStride == 0) sendUdpAnnouncement(announce = false)
                // Only fallback /24 sweep once every ~3 min if zero peers exist.
                if (!hasPeers && tickCount % 120 == 0) scanNearbyDevices()
            } catch (_: Exception) {}
        }, 1500, 1500, TimeUnit.MILLISECONDS)
    }

    fun saveDeviceName(name: String) {
        val trimmed = name.trim()
        if (trimmed.isEmpty()) return
        deviceName = trimmed
        appContext?.getSharedPreferences(PREFS, Context.MODE_PRIVATE)?.edit()?.putString("device_name", trimmed)?.apply()
        notifyUpdated()
        ioExecutor.execute {
            sendUdpAnnouncement(announce = false)
            syncAllKnownPeers()
        }
    }

    fun getNearbyPeersSnapshot(): List<DeviceRecord> = synchronized(lock) {
        nearbyPeers.values.sortedBy { it.alias.lowercase() }
    }

    fun scanNearbyDevices() {
        if (!scanningFlag.compareAndSet(false, true)) return
        notifyUpdated()
        ioExecutor.execute {
            try {
                refreshNetworkInfo()
                sendUdpAnnouncement(announce = true)
                val subnet = localSubnet
                val selfIp = localIp
                if (subnet.isNotEmpty()) {
                    val payload = buildSelfAnnouncementJson(announce = false, forPeerId = null)
                    val targets = (1..254).map { "$subnet.$it" }.filter { it != selfIp }
                    val latch = CountDownLatch(targets.size)
                    for (ip in targets) {
                        scanPool.execute {
                            try {
                                registerWithPeer(ip, DEFAULT_PORT, payload, fast = true)
                            } finally {
                                latch.countDown()
                            }
                        }
                    }
                    latch.await(6, TimeUnit.SECONDS)
                }
            } catch (_: Exception) {
            } finally {
                scanningFlag.set(false)
                notifyUpdated()
            }
        }
    }

    fun connectManualIp(rawIp: String, onDone: (Boolean) -> Unit) {
        val ip = rawIp.trim()
        if (ip.split(".").size != 4) {
            onDone(false)
            return
        }
        ioExecutor.execute {
            val payload = buildSelfAnnouncementJson(announce = false, forPeerId = null)
            var ok = false
            for (port in DEFAULT_PORT..(DEFAULT_PORT + 4)) {
                if (registerWithPeer(ip, port, payload, fast = false)) {
                    ok = true
                    break
                }
            }
            onDone(ok)
        }
    }

    fun sendCommand(targetDeviceId: String, action: String, position: Double = 0.0, sourceId: String = "") {
        if (targetDeviceId == deviceId) {
            val (nextPrimary, nextSources) = applyOptimisticToDevice(localPlayer, localSources, sourceId, action, position)
            localPlayer = nextPrimary
            localSources = nextSources
            notifyUpdated()
            ioExecutor.execute {
                AndroidMediaController.executeCommand(action, position, sourceId)
                Thread.sleep(220)
                AndroidMediaController.refreshState()
                syncAllKnownPeers()
            }
            return
        }

        val cmd = CommandPacket(
            cmdId = "cmd-" + UUID.randomUUID().toString().replace("-", "").take(8),
            targetDeviceId = targetDeviceId,
            sourceId = sourceId,
            action = action,
            position = position,
            ts = System.currentTimeMillis()
        )
        executedCmdIds.add(cmd.cmdId)

        var peerIp = ""
        var peerPort = DEFAULT_PORT
        synchronized(lock) {
            val peer = nearbyPeers[targetDeviceId]
            if (peer != null) {
                val (np, ns) = applyOptimisticToDevice(peer.player, peer.sources, sourceId, action, position)
                nearbyPeers[targetDeviceId] = peer.copy(player = np, sources = ns)
                peerIp = peer.ip
                peerPort = if (peer.port > 0) peer.port else DEFAULT_PORT
            }
        }
        notifyUpdated()

        if (peerIp.isNotEmpty()) {
            synchronized(lock) {
                pendingOutgoingCmds.getOrPut(targetDeviceId) { mutableListOf() }.add(cmd)
            }
            ioExecutor.execute {
                val ok = postCommandDirect(cmd, peerIp, peerPort)
                if (ok) {
                    synchronized(lock) {
                        pendingOutgoingCmds[targetDeviceId]?.removeAll { it.cmdId == cmd.cmdId }
                    }
                }
            }
        }
    }

    private fun applyOptimisticToDevice(
        primary: PlayerState,
        sources: List<PlayerState>,
        sourceId: String,
        action: String,
        position: Double
    ): Pair<PlayerState, List<PlayerState>> {
        val key = sourceId.trim().lowercase()
        if (key.isNotEmpty() && sources.any { it.effectiveSourceId == key }) {
            val updatedList = sources.map { if (it.effectiveSourceId == key) applyOptimistic(it, action, position) else it }
            val updatedPrimary = if (primary.effectiveSourceId == key) applyOptimistic(primary, action, position) else primary
            return updatedPrimary to updatedList
        }
        return applyOptimistic(primary, action, position) to sources
    }

    private fun applyOptimistic(p: PlayerState, action: String, position: Double): PlayerState {
        val now = System.currentTimeMillis()
        return when (action) {
            "play" -> p.copy(position = p.livePosition(now), isPlaying = true, updatedAt = now)
            "pause" -> p.copy(position = p.livePosition(now), isPlaying = false, updatedAt = now)
            "toggle" -> p.copy(position = p.livePosition(now), isPlaying = !p.isPlaying, updatedAt = now)
            "seek" -> p.copy(position = max(0.0, position), isPlaying = true, updatedAt = now)
            "next", "prev" -> p.copy(position = 0.0, isPlaying = true, updatedAt = now)
            else -> p
        }
    }

    private fun syncAllKnownPeers() {
        val targets = synchronized(lock) {
            nearbyPeers.values.filter { it.ip.isNotEmpty() }
                .map { Triple(it.deviceId, it.ip, if (it.port > 0) it.port else DEFAULT_PORT) }
        }
        for ((peerId, ip, port) in targets) {
            ioExecutor.execute {
                val payload = buildSelfAnnouncementJson(announce = false, forPeerId = peerId)
                registerWithPeer(ip, port, payload, fast = false)
            }
        }
    }

    private fun buildSelfAnnouncementJson(announce: Boolean, forPeerId: String?): String {
        val pendingArr = JSONArray()
        if (!forPeerId.isNullOrEmpty()) {
            synchronized(lock) {
                val list = pendingOutgoingCmds[forPeerId]
                if (!list.isNullOrEmpty()) {
                    for (c in list) pendingArr.put(c.toJson())
                    list.clear()
                }
            }
        }
        val sourcesArr = JSONArray()
        for (s in localSources) sourcesArr.put(s.toJson())
        return JSONObject().apply {
            put("v", 3)
            put("protocolRev", 4)
            put("announce", announce)
            put("deviceId", deviceId)
            put("alias", deviceName)
            put("platform", "android")
            put("lanName", resolvedRealSsid)
            put("ip", localIp)
            put("subnet", localSubnet)
            put("port", httpPort)
            put("ts", System.currentTimeMillis())
            put("capabilities", JSONArray().put("media").put("audio"))
            put("player", localPlayer.toJson())
            if (sourcesArr.length() > 0) put("sources", sourcesArr)
            if (pendingArr.length() > 0) put("pendingCommands", pendingArr)
        }.toString()
    }

    private fun refreshNetworkInfo() {
        val ctx = appContext ?: return
        val snap = AndroidNetworkInfo.readSnapshot(ctx)
        localIp = snap.ip
        localSubnet = snap.subnet
        broadcastAddresses = snap.broadcastAddresses
        if (AndroidNetworkInfo.isValidSsid(snap.ssid)) resolvedRealSsid = snap.ssid
        updateDisplayedLanName()
    }

    private fun updateDisplayedLanName() {
        val next = when {
            AndroidNetworkInfo.isValidSsid(resolvedRealSsid) -> resolvedRealSsid
            localIp.isNotEmpty() -> "Wi-Fi · $localIp"
            else -> "本地局域网"
        }
        if (displayedLanName != next) {
            displayedLanName = next
            notifyUpdated()
        }
    }

    private fun registerWithPeer(ip: String, port: Int, payloadJson: String, fast: Boolean): Boolean {
        var conn: HttpURLConnection? = null
        return try {
            conn = (URL("http://$ip:$port/api/lmc/v1/register").openConnection() as HttpURLConnection).apply {
                requestMethod = "POST"
                connectTimeout = if (fast) 450 else 1500
                readTimeout = if (fast) 650 else 2000
                doOutput = true
                setRequestProperty("Content-Type", "application/json; charset=utf-8")
            }
            conn.outputStream.use { it.write(payloadJson.toByteArray(Charsets.UTF_8)) }
            if (conn.responseCode == 200) {
                val respBody = BufferedReader(InputStreamReader(conn.inputStream, Charsets.UTF_8)).use { it.readText() }
                if (respBody.isNotBlank()) ingestAnnouncementJson(respBody, ip, replyIfAnnounce = false)
                true
            } else {
                false
            }
        } catch (_: Exception) {
            false
        } finally {
            try { conn?.disconnect() } catch (_: Exception) {}
        }
    }

    private fun postCommandDirect(cmd: CommandPacket, ip: String, port: Int): Boolean {
        var conn: HttpURLConnection? = null
        return try {
            conn = (URL("http://$ip:$port/api/lmc/v1/command").openConnection() as HttpURLConnection).apply {
                requestMethod = "POST"
                connectTimeout = 1500
                readTimeout = 2000
                doOutput = true
                setRequestProperty("Content-Type", "application/json; charset=utf-8")
            }
            conn.outputStream.use { it.write(cmd.toJson().toString().toByteArray(Charsets.UTF_8)) }
            if (conn.responseCode == 200) {
                val respBody = BufferedReader(InputStreamReader(conn.inputStream, Charsets.UTF_8)).use { it.readText() }
                if (respBody.isNotBlank()) ingestAnnouncementJson(respBody, ip, replyIfAnnounce = false)
                true
            } else {
                false
            }
        } catch (_: Exception) {
            false
        } finally {
            try { conn?.disconnect() } catch (_: Exception) {}
        }
    }

    private fun startUdp() {
        ioExecutor.execute {
            try {
                val sock = MulticastSocket(null)
                sock.reuseAddress = true
                sock.broadcast = true
                sock.bind(InetSocketAddress(DEFAULT_PORT))
                try { sock.joinGroup(InetAddress.getByName(MULTICAST_GROUP)) } catch (_: Exception) {}
                udpSocket = sock

                val buf = ByteArray(8192)
                while (started && !sock.isClosed) {
                    val pkt = DatagramPacket(buf, buf.size)
                    sock.receive(pkt)
                    val msg = String(pkt.data, 0, pkt.length, Charsets.UTF_8)
                    val senderIp = pkt.address?.hostAddress ?: ""
                    ingestAnnouncementJson(msg, senderIp, replyIfAnnounce = true)
                }
            } catch (_: Exception) {}
        }
    }

    private fun sendUdpAnnouncement(announce: Boolean) {
        val bytes = buildSelfAnnouncementJson(announce = announce, forPeerId = null).toByteArray(Charsets.UTF_8)
        val targets = linkedSetOf<String>()
        targets.addAll(broadcastAddresses)
        targets.add(MULTICAST_GROUP)
        targets.add("255.255.255.255")
        for (host in targets) {
            try {
                val pkt = DatagramPacket(bytes, bytes.size, InetAddress.getByName(host), DEFAULT_PORT)
                val sock = udpSocket
                if (sock != null && !sock.isClosed) sock.send(pkt)
                else DatagramSocket().use { it.broadcast = true; it.send(pkt) }
            } catch (_: Exception) {}
        }
    }

    private fun startHttpServer() {
        ioExecutor.execute {
            var server: ServerSocket? = null
            for (port in DEFAULT_PORT..(DEFAULT_PORT + 4)) {
                try {
                    server = ServerSocket(port)
                    httpPort = port
                    httpServer = server
                    break
                } catch (_: Exception) {}
            }
            val srv = server ?: return@execute
            while (started && !srv.isClosed) {
                try {
                    val client = srv.accept()
                    ioExecutor.execute {
                        try {
                            client.soTimeout = 2500
                            val inp = client.getInputStream()
                            val rawBytes = readHttpRequestBytes(inp)
                            var callerId: String? = null
                            var statusCode = 200
                            var customBody: String? = null
                            if (rawBytes.isNotEmpty()) {
                                val raw = String(rawBytes, Charsets.UTF_8)
                                val sep = raw.indexOf("\r\n\r\n")
                                val headerPart = if (sep >= 0) raw.substring(0, sep) else raw
                                val headerLines = headerPart.lines()
                                val reqLine = headerLines.firstOrNull() ?: ""
                                val headers = HashMap<String, String>()
                                for (i in 1 until headerLines.size) {
                                    val idx = headerLines[i].indexOf(':')
                                    if (idx > 0) {
                                        headers[headerLines[i].substring(0, idx).trim().lowercase()] =
                                            headerLines[i].substring(idx + 1).trim()
                                    }
                                }
                                val body = if (sep >= 0) raw.substring(sep + 4) else ""
                                val remoteIp = client.inetAddress?.hostAddress ?: ""
                                val parts = reqLine.split(" ").filter { it.isNotBlank() }
                                val method = parts.getOrNull(0)?.uppercase() ?: "GET"
                                val path = parts.getOrNull(1) ?: "/"

                                if (path.lowercase().startsWith("/api/lmc/v2/")) {
                                    val res = handleV2Request(method, path, headers, body, remoteIp)
                                    statusCode = res.first
                                    customBody = res.second
                                } else if (reqLine.contains("/api/lmc/v1/command")) {
                                    if (body.isNotBlank()) {
                                        executeIncomingCommand(CommandPacket.fromJson(JSONObject(body)))
                                    }
                                } else if (reqLine.contains("/api/lmc/v1/register")) {
                                    if (body.isNotBlank()) {
                                        callerId = ingestAnnouncementJson(body, remoteIp, replyIfAnnounce = false)
                                    }
                                }
                            }
                            val respText = customBody ?: buildSelfAnnouncementJson(announce = false, forPeerId = callerId)
                            val respBody = respText.toByteArray(Charsets.UTF_8)
                            val statusText = when (statusCode) {
                                200 -> "OK"
                                403 -> "Forbidden"
                                404 -> "Not Found"
                                else -> "Error"
                            }
                            val header = "HTTP/1.1 $statusCode $statusText\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: ${respBody.size}\r\nConnection: close\r\n\r\n"
                                .toByteArray(Charsets.UTF_8)
                            client.getOutputStream().write(header)
                            client.getOutputStream().write(respBody)
                            client.getOutputStream().flush()
                        } catch (_: Exception) {
                        } finally {
                            try { client.close() } catch (_: Exception) {}
                        }
                    }
                } catch (_: Exception) {}
            }
        }
    }

    private fun readHttpRequestBytes(inp: java.io.InputStream): ByteArray {
        val out = java.io.ByteArrayOutputStream()
        val buf = ByteArray(8192)
        var headerEnd = -1
        var contentLength = 0
        val maxBytes = 65536
        while (out.size() < maxBytes) {
            val n = inp.read(buf)
            if (n <= 0) break
            out.write(buf, 0, n)
            val arr = out.toByteArray()
            if (headerEnd < 0) {
                for (i in 0..(arr.size - 4)) {
                    if (arr[i] == 13.toByte() && arr[i + 1] == 10.toByte() && arr[i + 2] == 13.toByte() && arr[i + 3] == 10.toByte()) {
                        headerEnd = i + 4
                        val hdrText = String(arr, 0, i, Charsets.UTF_8)
                        for (line in hdrText.lines().drop(1)) {
                            val idx = line.indexOf(':')
                            if (idx > 0 && line.substring(0, idx).trim().equals("Content-Length", ignoreCase = true)) {
                                contentLength = line.substring(idx + 1).trim().toIntOrNull()?.coerceIn(0, maxBytes) ?: 0
                            }
                        }
                        break
                    }
                }
            }
            if (headerEnd >= 0 && arr.size >= headerEnd + contentLength) break
        }
        return out.toByteArray()
    }

    internal fun buildReleaseLeasePath(cid: String): String {
        val enc = java.net.URLEncoder.encode(cid, "UTF-8")
        return "/api/lmc/v2/lease?clientId=$enc"
    }

    private fun isPrivateLanAddress(rawIp: String): Boolean {
        var ip = rawIp.trim().substringBefore('%')
        if (ip.startsWith("::ffff:")) ip = ip.removePrefix("::ffff:")
        if (ip == "127.0.0.1" || ip == "::1" || ip == "localhost") return true
        val parts = ip.split('.').mapNotNull { it.toIntOrNull() }
        if (parts.size == 4) {
            val a = parts[0]
            val b = parts[1]
            return a == 10 || (a == 172 && b in 16..31) || (a == 192 && b == 168) || (a == 169 && b == 254)
        }
        val lower = ip.lowercase()
        return lower.startsWith("fe80:") || lower.startsWith("fc") || lower.startsWith("fd")
    }

    private fun readLocalAndroidAudio(): AudioSnapshot {
        val ctx = appContext ?: return AudioSnapshot(ok = false, supported = false, error = "未初始化音频上下文")
        val am = ctx.getSystemService(Context.AUDIO_SERVICE) as? AudioManager
            ?: return AudioSnapshot(ok = false, supported = false, error = "无法访问系统音量服务")
        val maxVol = max(1, am.getStreamMaxVolume(AudioManager.STREAM_MUSIC))
        val curVol = am.getStreamVolume(AudioManager.STREAM_MUSIC)
        val muted = am.isStreamMute(AudioManager.STREAM_MUSIC) || curVol == 0
        return AudioSnapshot(
            ok = true,
            supported = true,
            supportsAppMixer = false,
            note = "Android 支持调节本机媒体音量；切换到 Windows 或 Mac 设备可控制完整分应用混音与音频输出切换。",
            masterVolume = (curVol.toDouble() / maxVol.toDouble()).coerceIn(0.0, 1.0),
            masterMuted = muted,
            updatedAt = System.currentTimeMillis()
        )
    }

    private fun executeLocalAndroidAudio(action: String, value: Double, muted: Boolean): AudioSnapshot {
        val ctx = appContext
        val am = ctx?.getSystemService(Context.AUDIO_SERVICE) as? AudioManager
        if (am != null) {
            val maxVol = max(1, am.getStreamMaxVolume(AudioManager.STREAM_MUSIC))
            when (action.lowercase()) {
                "setmastervolume" -> {
                    val idx = (value.coerceIn(0.0, 1.0) * maxVol).toInt().coerceIn(0, maxVol)
                    am.setStreamVolume(AudioManager.STREAM_MUSIC, idx, 0)
                }
                "setmastermute" -> {
                    am.adjustStreamVolume(
                        AudioManager.STREAM_MUSIC,
                        if (muted) AudioManager.ADJUST_MUTE else AudioManager.ADJUST_UNMUTE,
                        0
                    )
                }
            }
        }
        return readLocalAndroidAudio()
    }

    private fun handleV2Request(method: String, path: String, headers: Map<String, String>, body: String, remoteIp: String): Pair<Int, String> {
        if (!isPrivateLanAddress(remoteIp)) return 403 to "{\"ok\":false,\"error\":\"仅允许局域网私网访问\"}"
        val clientHdr = headers[CLIENT_HEADER_NAME.lowercase()]?.trim()?.lowercase() ?: ""
        if (clientHdr != CLIENT_HEADER_VALUE) return 403 to "{\"ok\":false,\"error\":\"缺少合法客户端校验头\"}"
        val route = path.substringBefore('?').trimEnd('/').lowercase()
        return when {
            route == "/api/lmc/v2/lease" -> 200 to "{\"ok\":true,\"activeTopics\":[],\"ttlMs\":8000}"
            route == "/api/lmc/v2/audio" && method == "GET" -> 200 to readLocalAndroidAudio().toJson().toString()
            route == "/api/lmc/v2/audio/action" && method == "POST" -> {
                val obj = if (body.isNotBlank()) JSONObject(body) else JSONObject()
                200 to executeLocalAndroidAudio(obj.optString("action", ""), obj.optDouble("value", 0.0), obj.optBoolean("muted", false)).toJson().toString()
            }
            route == "/api/lmc/v2/display" -> 200 to "{\"ok\":true,\"supported\":false,\"note\":\"Android 设备不支持远程关机或系统锁屏，请切换到 Windows / Mac 设备控制。\"}"
            route == "/api/lmc/v2/processes" -> 200 to "{\"ok\":true,\"supported\":false,\"note\":\"Android 系统权限限制无法枚举其他应用进程，请切换到 Windows / Mac 设备管理任务。\"}"
            route == "/api/lmc/v2/tools" -> 200 to "{\"ok\":true,\"supported\":false,\"note\":\"请切换到 Windows 或 Mac 设备互传剪贴板、文件、网页链接与快捷指令。\"}"
            else -> 404 to "{\"ok\":false,\"error\":\"未知控制接口\"}"
        }
    }

    private fun sendV2Http(method: String, ip: String, port: Int, path: String, bodyJson: String? = null): JSONObject? {
        var conn: HttpURLConnection? = null
        return try {
            conn = (URL("http://$ip:$port$path").openConnection() as HttpURLConnection).apply {
                requestMethod = method
                connectTimeout = 1500
                readTimeout = 2500
                setRequestProperty(CLIENT_HEADER_NAME, CLIENT_HEADER_VALUE)
                if (bodyJson != null) {
                    doOutput = true
                    setRequestProperty("Content-Type", "application/json; charset=utf-8")
                }
            }
            if (bodyJson != null) {
                conn.outputStream.use { it.write(bodyJson.toByteArray(Charsets.UTF_8)) }
            }
            val stream = if (conn.responseCode in 200..299) conn.inputStream else conn.errorStream
            val text = stream?.let { BufferedReader(InputStreamReader(it, Charsets.UTF_8)).readText() } ?: ""
            if (text.isNotBlank()) JSONObject(text) else null
        } catch (_: Exception) {
            null
        } finally {
            conn?.disconnect()
        }
    }

    private fun resolvePeerEndpoint(targetDeviceId: String): Pair<String, Int>? {
        synchronized(lock) {
            val peer = nearbyPeers[targetDeviceId] ?: return null
            if (peer.ip.isEmpty()) return null
            return peer.ip to (if (peer.port > 0) peer.port else DEFAULT_PORT)
        }
    }

    fun resolveStreamEndpoint(targetDeviceId: String): Pair<String, Int>? {
        synchronized(lock) {
            val peer = nearbyPeers[targetDeviceId] ?: return null
            if (peer.ip.isEmpty()) return null
            return peer.ip to (if (peer.streamPort > 0) peer.streamPort else ScreenStreamClient.DEFAULT_STREAM_PORT)
        }
    }

    fun renewLease(targetDeviceId: String, topics: List<String>) {
        if (targetDeviceId == deviceId) return
        val (ip, port) = resolvePeerEndpoint(targetDeviceId) ?: return
        ioExecutor.execute {
            val payload = JSONObject()
                .put("clientId", deviceId)
                .put("topics", JSONArray(topics))
                .put("ttlMs", 8000)
                .toString()
            sendV2Http("POST", ip, port, "/api/lmc/v2/lease", payload)
        }
    }

    fun releaseLease(targetDeviceId: String) {
        if (targetDeviceId == deviceId) return
        val (ip, port) = resolvePeerEndpoint(targetDeviceId) ?: return
        ioExecutor.execute {
            // Android HttpURLConnection rejects DELETE with request body (ProtocolException); pass clientId via query string.
            sendV2Http("DELETE", ip, port, buildReleaseLeasePath(deviceId), bodyJson = null)
        }
    }

    fun fetchAudioSnapshot(targetDeviceId: String, onResult: (AudioSnapshot) -> Unit) {
        ioExecutor.execute {
            if (targetDeviceId == deviceId) {
                onResult(readLocalAndroidAudio())
                return@execute
            }
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(AudioSnapshot(ok = false, supported = false, error = "设备离线或未找到地址"))
                return@execute
            }
            val json = sendV2Http("GET", ep.first, ep.second, "/api/lmc/v2/audio")
            onResult(if (json != null) AudioSnapshot.fromJson(json) else AudioSnapshot(ok = false, supported = false, error = "该设备暂不支持音频中控（请更新至 5.0）"))
        }
    }

    fun sendAudioAction(
        targetDeviceId: String,
        action: String,
        deviceIdArg: String = "",
        sessionId: String = "",
        value: Double = 0.0,
        muted: Boolean = false,
        onResult: (AudioSnapshot) -> Unit
    ) {
        ioExecutor.execute {
            if (targetDeviceId == deviceId) {
                onResult(executeLocalAndroidAudio(action, value, muted))
                return@execute
            }
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(AudioSnapshot(ok = false, supported = false, error = "设备离线"))
                return@execute
            }
            val body = JSONObject().apply {
                put("action", action)
                if (deviceIdArg.isNotEmpty()) put("deviceId", deviceIdArg)
                if (sessionId.isNotEmpty()) put("sessionId", sessionId)
                put("value", value)
                put("muted", muted)
            }.toString()
            val json = sendV2Http("POST", ep.first, ep.second, "/api/lmc/v2/audio/action", body)
            onResult(if (json != null) AudioSnapshot.fromJson(json) else AudioSnapshot(ok = false, supported = false, error = "音频指令发送失败"))
        }
    }

    fun fetchDisplaySnapshot(targetDeviceId: String, onResult: (DisplayPowerSnapshot) -> Unit) {
        ioExecutor.execute {
            if (targetDeviceId == deviceId) {
                onResult(DisplayPowerSnapshot(ok = true, supported = false, note = "Android 本机请使用系统快捷面板调节亮度；切换到 Windows 或 Mac 设备即可远程控制亮度、息屏、防休眠、锁屏与电源。"))
                return@execute
            }
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(DisplayPowerSnapshot(ok = false, supported = false, error = "设备离线或未找到地址"))
                return@execute
            }
            val json = sendV2Http("GET", ep.first, ep.second, "/api/lmc/v2/display")
            onResult(if (json != null) DisplayPowerSnapshot.fromJson(json) else DisplayPowerSnapshot(ok = false, supported = false, error = "该设备暂不支持屏幕与电源控制（请更新至 5.0）"))
        }
    }

    fun sendDisplayAction(
        targetDeviceId: String,
        action: String,
        displayId: String = "",
        value: Double = 0.0,
        enabled: Boolean = false,
        delaySec: Int = 5,
        onResult: (DisplayPowerSnapshot) -> Unit
    ) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(DisplayPowerSnapshot(ok = false, supported = false, error = "设备离线"))
                return@execute
            }
            val body = JSONObject().apply {
                put("action", action)
                if (displayId.isNotEmpty()) put("displayId", displayId)
                put("value", value)
                put("enabled", enabled)
                put("delaySec", delaySec)
            }.toString()
            val json = sendV2Http("POST", ep.first, ep.second, "/api/lmc/v2/display/action", body)
            onResult(if (json != null) DisplayPowerSnapshot.fromJson(json) else DisplayPowerSnapshot(ok = false, supported = false, error = "屏幕或电源指令发送失败"))
        }
    }

    fun fetchProcessSnapshot(
        targetDeviceId: String,
        sinceRev: Long = 0L,
        sort: String = "cpu",
        query: String = "",
        appsOnly: Boolean = false,
        limit: Int = 80,
        onResult: (ProcessSnapshot) -> Unit
    ) {
        ioExecutor.execute {
            if (targetDeviceId == deviceId) {
                onResult(
                    ProcessSnapshot(
                        ok = true,
                        supported = false,
                        allowRemoteProcess = false,
                        note = "Android 本机受系统沙盒限制无法列出其他应用进程；切换到 Windows 或 Mac 设备即可远程查看性能指标、结束进程或启动应用。"
                    )
                )
                return@execute
            }
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ProcessSnapshot(ok = false, supported = false, error = "设备离线或未找到地址"))
                return@execute
            }
            val encodedSort = java.net.URLEncoder.encode(sort, "UTF-8")
            val encodedQuery = java.net.URLEncoder.encode(query, "UTF-8")
            val path = "/api/lmc/v2/processes?sinceRev=$sinceRev&sort=$encodedSort&q=$encodedQuery&appsOnly=${if (appsOnly) 1 else 0}&limit=$limit"
            val json = sendV2Http("GET", ep.first, ep.second, path)
            onResult(
                if (json != null) ProcessSnapshot.fromJson(json)
                else ProcessSnapshot(ok = false, supported = false, error = "该设备暂不支持任务管理器（请更新至 5.0-alpha.2）")
            )
        }
    }

    fun sendProcessAction(
        targetDeviceId: String,
        action: String,
        pid: Int = 0,
        appId: String = "",
        onResult: (ProcessSnapshot) -> Unit
    ) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ProcessSnapshot(ok = false, supported = false, error = "设备离线"))
                return@execute
            }
            val body = JSONObject().apply {
                put("action", action)
                if (pid > 0) put("pid", pid)
                if (appId.isNotEmpty()) put("appId", appId)
            }.toString()
            val json = sendV2Http("POST", ep.first, ep.second, "/api/lmc/v2/processes/action", body)
            onResult(
                if (json != null) ProcessSnapshot.fromJson(json)
                else ProcessSnapshot(ok = false, supported = false, error = "进程操作发送失败")
            )
        }
    }

    fun fetchToolsSnapshot(targetDeviceId: String, onResult: (ToolsSnapshot) -> Unit) {
        ioExecutor.execute {
            if (targetDeviceId == deviceId) {
                onResult(
                    ToolsSnapshot(
                        ok = true,
                        supported = false,
                        note = "请切换到局域网 Windows 或 Mac 设备，即可互传剪贴板、流式发送文件、在电脑浏览器打开链接并触发电脑本机快捷指令。"
                    )
                )
                return@execute
            }
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ToolsSnapshot(ok = false, supported = false, error = "设备离线或未找到地址"))
                return@execute
            }
            val json = sendV2Http("GET", ep.first, ep.second, "/api/lmc/v2/tools")
            onResult(
                if (json != null) ToolsSnapshot.fromJson(json)
                else ToolsSnapshot(ok = false, supported = false, error = "该设备暂不支持效率工具（请更新至 5.0-alpha.3）")
            )
        }
    }

    fun fetchRemoteClipboard(targetDeviceId: String, onResult: (ClipboardSnapshot) -> Unit) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ClipboardSnapshot(ok = false, supported = false, error = "请先选择在线电脑设备"))
                return@execute
            }
            val json = sendV2Http("GET", ep.first, ep.second, "/api/lmc/v2/tools/clipboard")
            onResult(if (json != null) ClipboardSnapshot.fromJson(json) else ClipboardSnapshot(ok = false, supported = false, error = "读取对方剪贴板失败"))
        }
    }

    fun pushClipboard(targetDeviceId: String, text: String, onResult: (ClipboardSnapshot) -> Unit) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ClipboardSnapshot(ok = false, supported = false, error = "请先选择在线电脑设备"))
                return@execute
            }
            val hash = sha256Hex(text.toByteArray(Charsets.UTF_8))
            val body = JSONObject().apply {
                put("text", text)
                put("hash", hash)
                put("sourceDeviceId", deviceId)
                put("sourceAlias", deviceName)
                put("auto", false)
            }.toString()
            val json = sendV2Http("POST", ep.first, ep.second, "/api/lmc/v2/tools/clipboard", body)
            onResult(if (json != null) ClipboardSnapshot.fromJson(json) else ClipboardSnapshot(ok = false, supported = false, error = "推送剪贴板失败"))
        }
    }

    fun sendOpenUrl(targetDeviceId: String, url: String, onResult: (ToolActionResult) -> Unit) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ToolActionResult(ok = false, error = "请先选择在线电脑设备"))
                return@execute
            }
            val body = JSONObject().put("url", url).toString()
            val json = sendV2Http("POST", ep.first, ep.second, "/api/lmc/v2/tools/open-url", body)
            onResult(if (json != null) ToolActionResult.fromJson(json) else ToolActionResult(ok = false, error = "发送网页链接失败"))
        }
    }

    fun runQuickAction(targetDeviceId: String, actionId: String, onResult: (ToolActionResult) -> Unit) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ToolActionResult(ok = false, error = "请先选择在线电脑设备"))
                return@execute
            }
            val body = JSONObject().put("actionId", actionId).toString()
            val json = sendV2Http("POST", ep.first, ep.second, "/api/lmc/v2/tools/actions/run", body)
            onResult(if (json != null) ToolActionResult.fromJson(json) else ToolActionResult(ok = false, error = "执行快捷指令失败"))
        }
    }

    fun sendFileFromUri(
        context: Context,
        targetDeviceId: String,
        uri: android.net.Uri,
        displayName: String,
        onResult: (ToolActionResult) -> Unit
    ) {
        ioExecutor.execute {
            val ep = resolvePeerEndpoint(targetDeviceId)
            if (ep == null) {
                onResult(ToolActionResult(ok = false, error = "设备离线或未找到地址"))
                return@execute
            }
            var conn: HttpURLConnection? = null
            try {
                // Pass 1: stream file in 64 KB chunks to compute exact byte size + SHA-256 without loading into RAM
                val digest = java.security.MessageDigest.getInstance("SHA-256")
                var totalBytes = 0L
                val buf = ByteArray(65536)
                context.contentResolver.openInputStream(uri)?.use { inp ->
                    while (true) {
                        val n = inp.read(buf)
                        if (n <= 0) break
                        digest.update(buf, 0, n)
                        totalBytes += n
                    }
                } ?: run {
                    onResult(ToolActionResult(ok = false, error = "无法读取所选文件"))
                    return@execute
                }
                val shaHex = digest.digest().joinToString("") { "%02x".format(it) }
                val encName = java.net.URLEncoder.encode(displayName.ifBlank { "received-file.bin" }, "UTF-8").replace("+", "%20")
                val encSender = java.net.URLEncoder.encode(deviceName, "UTF-8").replace("+", "%20")

                // Pass 2: stream directly over HTTP using fixed-length streaming mode (zero RAM buffering)
                conn = (URL("http://${ep.first}:${ep.second}/api/lmc/v2/tools/file").openConnection() as HttpURLConnection).apply {
                    requestMethod = "POST"
                    connectTimeout = 4000
                    readTimeout = 120_000
                    doOutput = true
                    setFixedLengthStreamingMode(totalBytes)
                    setRequestProperty(CLIENT_HEADER_NAME, CLIENT_HEADER_VALUE)
                    setRequestProperty("Content-Type", "application/octet-stream")
                    setRequestProperty("X-LMC-Filename", encName)
                    setRequestProperty("X-LMC-Sha256", shaHex)
                    setRequestProperty("X-LMC-Sender", encSender)
                }
                conn.outputStream.use { out ->
                    context.contentResolver.openInputStream(uri)?.use { inp ->
                        while (true) {
                            val n = inp.read(buf)
                            if (n <= 0) break
                            out.write(buf, 0, n)
                        }
                    }
                    out.flush()
                }
                val stream = if (conn.responseCode in 200..299) conn.inputStream else conn.errorStream
                val text = stream?.let { BufferedReader(InputStreamReader(it, Charsets.UTF_8)).readText() } ?: ""
                val parsed = if (text.isNotBlank()) ToolActionResult.fromJson(JSONObject(text)) else null
                onResult(parsed ?: ToolActionResult(ok = conn.responseCode in 200..299, message = "已发送文件：$displayName", sizeBytes = totalBytes))
            } catch (e: Exception) {
                onResult(ToolActionResult(ok = false, error = "发送文件失败：${e.message ?: "网络异常"}"))
            } finally {
                try { conn?.disconnect() } catch (_: Exception) {}
            }
        }
    }

    private fun sha256Hex(bytes: ByteArray): String {
        val digest = java.security.MessageDigest.getInstance("SHA-256").digest(bytes)
        return digest.joinToString("") { "%02x".format(it) }
    }

    private fun ingestAnnouncementJson(raw: String, senderIp: String, replyIfAnnounce: Boolean): String? {
        return try {
            val obj = JSONObject(raw)
            val devId = obj.optString("deviceId", "")
            if (devId.isEmpty() || devId == deviceId) return null

            val peerSubnet = obj.optString("subnet", "")
            val peerLanName = obj.optString("lanName", "")
            if (!AndroidNetworkInfo.isValidSsid(resolvedRealSsid)
                && localSubnet.isNotEmpty()
                && peerSubnet == localSubnet
                && AndroidNetworkInfo.isValidSsid(peerLanName)) {
                resolvedRealSsid = peerLanName.trim()
                updateDisplayedLanName()
            }

            val pendingArr = obj.optJSONArray("pendingCommands")
            if (pendingArr != null) {
                for (i in 0 until pendingArr.length()) {
                    pendingArr.optJSONObject(i)?.let { executeIncomingCommand(CommandPacket.fromJson(it)) }
                }
            }

            val now = System.currentTimeMillis()
            val pktTs = obj.optLong("ts", now)
            val effIp = if (senderIp.isNotEmpty() && senderIp != "0.0.0.0" && senderIp != "127.0.0.1") senderIp else obj.optString("ip", "")
            val effPort = obj.optInt("port", DEFAULT_PORT).let { if (it > 0) it else DEFAULT_PORT }
            val effStreamPort = obj.optInt("streamPort", ScreenStreamClient.DEFAULT_STREAM_PORT).let { if (it > 0) it else ScreenStreamClient.DEFAULT_STREAM_PORT }
            val alias = obj.optString("alias", "").ifBlank { obj.optString("deviceName", "设备") }
            val rawPlayer = PlayerState.fromJson(obj.optJSONObject("player"))
            val rawSources = PlayerState.listFromJson(obj.optJSONArray("sources"))
            val announce = obj.optBoolean("announce", false)
            val protoRev = obj.optInt("protocolRev", 3)
            val caps = ArrayList<String>()
            obj.optJSONArray("capabilities")?.let { arr ->
                for (i in 0 until arr.length()) {
                    val c = arr.optString(i, "").trim()
                    if (c.isNotEmpty()) caps.add(c)
                }
            }

            fun findPrev(incoming: PlayerState, existing: DeviceRecord?): PlayerState? {
                if (existing == null) return null
                val key = incoming.effectiveSourceId
                return existing.sources.firstOrNull { it.effectiveSourceId == key }
                    ?: if (existing.player.effectiveSourceId == key) existing.player else null
            }

            fun reanchor(incoming: PlayerState, previous: PlayerState?): PlayerState {
                val senderRef = if (pktTs > 0L) pktTs else incoming.updatedAt
                val posAtSend = incoming.livePosition(senderRef)
                if (previous != null &&
                    incoming.isPlaying && previous.isPlaying &&
                    incoming.effectiveSourceId == previous.effectiveSourceId &&
                    incoming.title == previous.title &&
                    incoming.artist == previous.artist &&
                    kotlin.math.abs(incoming.duration - previous.duration) < 0.5
                ) {
                    val expected = previous.livePosition(now)
                    if (kotlin.math.abs(posAtSend - expected) < 1.0) {
                        return incoming.copy(position = previous.position, updatedAt = previous.updatedAt)
                    }
                }
                return incoming.copy(position = posAtSend, updatedAt = now)
            }

            var isNew = false
            synchronized(lock) {
                val existing = nearbyPeers[devId]
                if (existing != null) {
                    if (pktTs > 0 && pktTs < existing.lastPacketTs) return devId
                    val player = reanchor(rawPlayer, findPrev(rawPlayer, existing) ?: existing.player)
                    val sources = rawSources.map { reanchor(it, findPrev(it, existing)) }
                    nearbyPeers[devId] = existing.copy(
                        alias = alias.ifBlank { existing.alias },
                        platform = obj.optString("platform", existing.platform),
                        lanName = peerLanName,
                        ip = effIp.ifEmpty { existing.ip },
                        subnet = peerSubnet,
                        port = effPort,
                        streamPort = effStreamPort,
                        lastSeen = now,
                        lastPacketTs = pktTs,
                        protocolRev = protoRev,
                        capabilities = if (caps.isNotEmpty()) caps else existing.capabilities,
                        player = player,
                        sources = sources
                    )
                } else {
                    isNew = true
                    val player = reanchor(rawPlayer, null)
                    val sources = rawSources.map { reanchor(it, null) }
                    nearbyPeers[devId] = DeviceRecord(
                        deviceId = devId,
                        alias = alias,
                        platform = obj.optString("platform", "windows"),
                        lanName = peerLanName,
                        ip = effIp,
                        subnet = peerSubnet,
                        port = effPort,
                        streamPort = effStreamPort,
                        lastSeen = now,
                        lastPacketTs = pktTs,
                        protocolRev = protoRev,
                        capabilities = caps,
                        player = player,
                        sources = sources
                    )
                }
            }
            notifyUpdated()

            if (((replyIfAnnounce && announce) || isNew) && effIp.isNotEmpty()) {
                ioExecutor.execute {
                    val reply = buildSelfAnnouncementJson(announce = false, forPeerId = devId)
                    registerWithPeer(effIp, effPort, reply, fast = false)
                }
            }
            devId
        } catch (_: Exception) {
            null
        }
    }

    private fun executeIncomingCommand(cmd: CommandPacket) {
        if (cmd.cmdId.isEmpty()) return
        if (cmd.targetDeviceId.isNotEmpty() && cmd.targetDeviceId != deviceId) return
        if (!executedCmdIds.add(cmd.cmdId)) return

        val (np, ns) = applyOptimisticToDevice(localPlayer, localSources, cmd.sourceId, cmd.action, cmd.position)
        localPlayer = np
        localSources = ns
        notifyUpdated()
        ioExecutor.execute {
            AndroidMediaController.executeCommand(cmd.action, cmd.position, cmd.sourceId)
            Thread.sleep(220)
            AndroidMediaController.refreshState()
            syncAllKnownPeers()
        }
    }

    private fun pruneStalePeers() {
        val now = System.currentTimeMillis()
        var changed = false
        synchronized(lock) {
            val stale = nearbyPeers.filterValues { now - it.lastSeen > 20_000 }.keys.toList()
            for (id in stale) { nearbyPeers.remove(id); changed = true }
        }
        if (changed) notifyUpdated()
    }
}
