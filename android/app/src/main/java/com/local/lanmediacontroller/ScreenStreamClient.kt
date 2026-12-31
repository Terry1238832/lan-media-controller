package com.local.lanmediacontroller

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.DataInputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger

/**
 * Android TCP 53319 Remote Desktop binary stream client:
 * - Connects on demand with TCP_NODELAY, sends HELLO_CONFIG, maintains 1s KEEPALIVE_ACK
 * - Decodes adaptive JPEG frames cleanly on a background thread and delivers Bitmap + live FPS/KBps stats
 */
class ScreenStreamClient(
    private val onFrame: (bitmap: Bitmap, width: Int, height: Int, stats: String) -> Unit,
    private val onStatus: (ScreenHostStatus) -> Unit,
    private val onDisconnected: (reason: String) -> Unit,
    private val onKeepAlive: ((stats: String) -> Unit)? = null
) {
    companion object {
        const val DEFAULT_STREAM_PORT = 53319
        const val MAGIC_0: Byte = 0x4C
        const val MAGIC_1: Byte = 0x4D
        const val HEADER_SIZE = 12
        const val VIDEO_META_SIZE = 8
        const val MAX_PAYLOAD = 16 * 1024 * 1024

        const val TYPE_HELLO: Byte = 0x01
        const val TYPE_VIDEO: Byte = 0x02
        const val TYPE_MOUSE: Byte = 0x03
        const val TYPE_KEY: Byte = 0x04
        const val TYPE_TEXT: Byte = 0x05
        const val TYPE_KEEPALIVE: Byte = 0x06
        const val TYPE_RECONFIG: Byte = 0x07
        const val TYPE_STATUS: Byte = 0x08

        const val MOUSE_MOVE: Byte = 0
        const val MOUSE_LEFT_DOWN: Byte = 1
        const val MOUSE_LEFT_UP: Byte = 2
        const val MOUSE_RIGHT_DOWN: Byte = 3
        const val MOUSE_RIGHT_UP: Byte = 4
        const val MOUSE_WHEEL: Byte = 7
        const val MOUSE_DOUBLE_CLICK: Byte = 8

        const val KEY_TAP: Byte = 2
        const val KEY_ESCAPE: Int = 1
        const val KEY_RETURN: Int = 2
        const val KEY_TAB: Int = 3
        const val KEY_BACKSPACE: Int = 4
        const val KEY_COPY: Int = 100
        const val KEY_PASTE: Int = 101
        const val KEY_UNDO: Int = 102
        const val KEY_TASK_SWITCH: Int = 104
        const val KEY_SHOW_DESKTOP: Int = 105
    }

    private val connected = AtomicBoolean(false)
    private val connecting = AtomicBoolean(false)
    private val sessionGen = AtomicInteger(0)
    private val lastSeq = AtomicInteger(0)
    private val outSeq = AtomicInteger(1)
    private val writeLock = Any()
    private val ioExec = Executors.newSingleThreadExecutor()
    private val sendExec = Executors.newSingleThreadExecutor()
    private val keepAliveExec = Executors.newSingleThreadScheduledExecutor()

    @Volatile private var socket: Socket? = null
    @Volatile private var outStream: OutputStream? = null
    @Volatile private var keepAliveFuture: ScheduledFuture<*>? = null
    @Volatile private var released = false

    val isConnected: Boolean get() = connected.get()
    val isConnecting: Boolean get() = connecting.get()

    fun connect(hostIp: String, streamPort: Int, displayIndex: Int, maxWidth: Int, maxFps: Int, quality: Int) {
        if (released) return
        disconnect(silent = true)
        val gen = sessionGen.incrementAndGet()
        connecting.set(true)
        ioExec.execute {
            val port = if (streamPort > 0) streamPort else DEFAULT_STREAM_PORT
            var sock: Socket? = null
            var dropReason = ""
            try {
                sock = Socket().apply {
                    tcpNoDelay = true
                    keepAlive = true
                    // Never set a short read soTimeout: static desktop sends 0 fps video frames by design
                    // (host emits 12-byte keepalive pings and TCP detects dead peers cleanly).
                    soTimeout = 0
                    connect(InetSocketAddress(hostIp, port), 3500)
                }
                if (sessionGen.get() != gen || released) {
                    try { sock.close() } catch (_: Exception) {}
                    return@execute
                }
                socket = sock
                outStream = sock.getOutputStream()
                connecting.set(false)
                connected.set(true)

                val hello = JSONObject().apply {
                    put("client", SyncEngine.CLIENT_HEADER_VALUE)
                    put("displayIndex", displayIndex)
                    put("maxWidth", maxWidth)
                    put("maxFps", maxFps)
                    put("quality", quality)
                    put("codec", "auto")
                }.toString().toByteArray(Charsets.UTF_8)
                writeFrameLocked(TYPE_HELLO, hello)

                keepAliveFuture = keepAliveExec.scheduleAtFixedRate({
                    if (sessionGen.get() != gen || !connected.get()) return@scheduleAtFixedRate
                    val buf = ByteBuffer.allocate(4).order(ByteOrder.BIG_ENDIAN).putInt(lastSeq.get()).array()
                    sendAsync(TYPE_KEEPALIVE, buf)
                }, 1, 1, TimeUnit.SECONDS)

                val din = DataInputStream(BufferedInputStream(sock.getInputStream(), 65536))
                val hdr = ByteArray(HEADER_SIZE)
                var frames = 0
                var bytes = 0L
                var winStart = System.currentTimeMillis()
                var lastStats = "已连接"
                var lastW = 0
                var lastH = 0

                while (sessionGen.get() == gen && connected.get() && !sock.isClosed) {
                    din.readFully(hdr)
                    if (hdr[0] != MAGIC_0 || hdr[1] != MAGIC_1) break
                    val type = hdr[2]
                    val bb = ByteBuffer.wrap(hdr).order(ByteOrder.BIG_ENDIAN)
                    val seq = bb.getInt(4)
                    val len = bb.getInt(8)
                    if (len < 0 || len > MAX_PAYLOAD) break
                    val payload = ByteArray(len)
                    if (len > 0) din.readFully(payload)

                    if (type == TYPE_STATUS) {
                        val st = ScreenHostStatus.fromJson(JSONObject(String(payload, Charsets.UTF_8)))
                        onStatus(st)
                        if (!st.ok) {
                            dropReason = st.error.ifBlank { "目标电脑拒绝了远程桌面连接" }
                            break
                        }
                    } else if (type == TYPE_KEEPALIVE) {
                        if (lastW > 0 && lastH > 0) {
                            onKeepAlive?.invoke("0 fps（画面静止节能中）· ${lastW}×${lastH}")
                        }
                    } else if (type == TYPE_VIDEO && payload.size > VIDEO_META_SIZE) {
                        lastSeq.set(seq)
                        val mbb = ByteBuffer.wrap(payload, 0, VIDEO_META_SIZE).order(ByteOrder.BIG_ENDIAN)
                        val w = mbb.short.toInt() and 0xFFFF
                        val h = mbb.short.toInt() and 0xFFFF
                        lastW = w
                        lastH = h
                        val imgLen = payload.size - VIDEO_META_SIZE
                        val bmp = BitmapFactory.decodeByteArray(payload, VIDEO_META_SIZE, imgLen)
                        if (bmp != null) {
                            frames++
                            bytes += imgLen
                            val now = System.currentTimeMillis()
                            if (now - winStart >= 1000) {
                                val sec = ((now - winStart) / 1000.0).coerceAtLeast(0.5)
                                lastStats = String.format("%.0f fps · %.0f KB/s · %d×%d", frames / sec, bytes / sec / 1024.0, w, h)
                                frames = 0
                                bytes = 0L
                                winStart = now
                            } else if (lastStats == "已连接") {
                                lastStats = "${w}×${h} · 已连接"
                            }
                            onFrame(bmp, w, h, lastStats)
                        }
                    }
                }
            } catch (e: Exception) {
                if (sessionGen.get() == gen && (connected.get() || connecting.get())) {
                    dropReason = "远程桌面连接中断：${e.message ?: "网络异常"}"
                }
            } finally {
                try { sock?.close() } catch (_: Exception) {}
                if (sessionGen.get() == gen) {
                    val was = connected.getAndSet(false) || connecting.getAndSet(false)
                    keepAliveFuture?.cancel(false)
                    keepAliveFuture = null
                    socket = null
                    outStream = null
                    if (was) onDisconnected(dropReason)
                }
            }
        }
    }

    fun disconnect(silent: Boolean = false) {
        sessionGen.incrementAndGet()
        val was = connected.getAndSet(false) || connecting.getAndSet(false)
        keepAliveFuture?.cancel(false)
        keepAliveFuture = null
        try { socket?.close() } catch (_: Exception) {}
        socket = null
        outStream = null
        if (was && !silent) onDisconnected("")
    }

    fun release() {
        released = true
        disconnect(silent = true)
        ioExec.shutdownNow()
        sendExec.shutdownNow()
        keepAliveExec.shutdownNow()
    }

    fun sendMouse(eventType: Byte, normX: Double, normY: Double, wheelDelta: Short = 0, wheelHDelta: Short = 0, displayIndex: Byte = 0) {
        if (!connected.get()) return
        val ux = (normX.coerceIn(0.0, 1.0) * 65535.0).toInt().coerceIn(0, 65535)
        val uy = (normY.coerceIn(0.0, 1.0) * 65535.0).toInt().coerceIn(0, 65535)
        val buf = ByteBuffer.allocate(12).order(ByteOrder.BIG_ENDIAN).apply {
            put(eventType)
            put(0)
            putShort(ux.toShort())
            putShort(uy.toShort())
            putShort(wheelDelta)
            putShort(wheelHDelta)
            put(displayIndex)
            put(0)
        }.array()
        sendAsync(TYPE_MOUSE, buf)
    }

    fun sendKey(eventType: Byte, modifiers: Byte, canonicalKey: Int) {
        if (!connected.get()) return
        val buf = ByteBuffer.allocate(6).order(ByteOrder.BIG_ENDIAN).apply {
            put(eventType)
            put(modifiers)
            putShort(canonicalKey.toShort())
            putShort(0)
        }.array()
        sendAsync(TYPE_KEY, buf)
    }

    fun sendText(text: String) {
        if (!connected.get() || text.isEmpty()) return
        sendAsync(TYPE_TEXT, text.toByteArray(Charsets.UTF_8))
    }

    fun reconfig(displayIndex: Int, maxWidth: Int, maxFps: Int, quality: Int) {
        if (!connected.get()) return
        val json = JSONObject().apply {
            put("client", SyncEngine.CLIENT_HEADER_VALUE)
            put("displayIndex", displayIndex)
            put("maxWidth", maxWidth)
            put("maxFps", maxFps)
            put("quality", quality)
        }.toString().toByteArray(Charsets.UTF_8)
        sendAsync(TYPE_RECONFIG, json)
    }

    private fun sendAsync(type: Byte, payload: ByteArray) {
        sendExec.execute {
            if (!connected.get()) return@execute
            try { writeFrameLocked(type, payload) }
            catch (_: Exception) { disconnect() }
        }
    }

    private fun writeFrameLocked(type: Byte, payload: ByteArray) {
        synchronized(writeLock) {
            val os = outStream ?: return
            val hdr = ByteBuffer.allocate(HEADER_SIZE).order(ByteOrder.BIG_ENDIAN).apply {
                put(MAGIC_0)
                put(MAGIC_1)
                put(type)
                put(0)
                putInt(outSeq.getAndIncrement())
                putInt(payload.size)
            }.array()
            os.write(hdr)
            if (payload.isNotEmpty()) os.write(payload)
            os.flush()
        }
    }
}
