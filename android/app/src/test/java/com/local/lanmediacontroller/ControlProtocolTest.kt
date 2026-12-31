package com.local.lanmediacontroller

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.DataInputStream
import java.net.ServerSocket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

class ControlProtocolTest {

    @Test
    fun releaseLeaseUsesQueryParamWithoutDeleteBody() {
        val path = SyncEngine.buildReleaseLeasePath("and-9f8e7d")
        assertEquals("/api/lmc/v2/lease?clientId=and-9f8e7d", path)
    }

    @Test
    fun parseIosUnsupportedV2SnapshotsGracefully() {
        val audio = AudioSnapshot.fromJson(JSONObject("""{"ok":true,"supported":false,"note":"iOS 不支持"}"""))
        assertTrue(audio.ok)
        assertFalse(audio.supported)
        assertEquals("iOS 不支持", audio.note)

        val display = DisplayPowerSnapshot.fromJson(JSONObject("""{"ok":true,"supported":false,"allowRemotePower":false,"note":"iOS 不支持"}"""))
        assertFalse(display.supported)
        assertFalse(display.allowRemotePower)

        val procs = ProcessSnapshot.fromJson(JSONObject("""{"ok":true,"supported":false,"allowRemoteProcess":false,"note":"iOS 不支持"}"""))
        assertFalse(procs.supported)
    }

    @Test
    fun screenStreamClientSurvivesStaticDesktopKeepAliveAndForwardsInputs() {
        val server = ServerSocket(0)
        val port = server.localPort
        val helloClientHeader = AtomicReference<String>("")
        val gotMouseType = AtomicInteger(-1)
        val gotKeyCode = AtomicInteger(-1)
        val gotText = AtomicReference<String>("")
        val gotClientAck = AtomicInteger(0)
        val allInputsLatch = CountDownLatch(3)
        val hostDone = CountDownLatch(1)

        val serverThread = Thread {
            try {
                server.accept().use { sock ->
                    sock.soTimeout = 10_000
                    val din = DataInputStream(sock.getInputStream())
                    val out = sock.getOutputStream()

                    fun writeFrame(type: Byte, payload: ByteArray) {
                        val hdr = ByteBuffer.allocate(12).order(ByteOrder.BIG_ENDIAN).apply {
                            put(ScreenStreamClient.MAGIC_0)
                            put(ScreenStreamClient.MAGIC_1)
                            put(type)
                            put(0)
                            putInt(1)
                            putInt(payload.size)
                        }.array()
                        synchronized(out) {
                            out.write(hdr)
                            if (payload.isNotEmpty()) out.write(payload)
                            out.flush()
                        }
                    }

                    // 1. Read HELLO_CONFIG
                    val hdr = ByteArray(12)
                    din.readFully(hdr)
                    assertEquals(ScreenStreamClient.MAGIC_0, hdr[0])
                    assertEquals(ScreenStreamClient.MAGIC_1, hdr[1])
                    assertEquals(ScreenStreamClient.TYPE_HELLO, hdr[2])
                    val len = ByteBuffer.wrap(hdr).order(ByteOrder.BIG_ENDIAN).getInt(8)
                    val helloPayload = ByteArray(len)
                    din.readFully(helloPayload)
                    helloClientHeader.set(JSONObject(String(helloPayload, Charsets.UTF_8)).optString("client", ""))

                    // 2. Send HOST_STATUS(ok=true)
                    val statusJson = """{"ok":true,"hostPlatform":"windows","inputAllowed":true,"activeDisplayIndex":0,"displays":[{"index":0,"name":"主屏","width":1920,"height":1080,"isPrimary":true}]}"""
                    writeFrame(ScreenStreamClient.TYPE_STATUS, statusJson.toByteArray(Charsets.UTF_8))

                    // 3. Emit host keepalive pings while static (no video frames for 2.2s)
                    val pinger = Thread {
                        try {
                            repeat(3) {
                                Thread.sleep(600)
                                writeFrame(ScreenStreamClient.TYPE_KEEPALIVE, ByteArray(0))
                            }
                        } catch (_: Exception) {}
                    }
                    pinger.start()

                    // 4. Read client inputs and keepalive ACKs until closed
                    while (!sock.isClosed) {
                        din.readFully(hdr)
                        val t = hdr[2]
                        val plen = ByteBuffer.wrap(hdr).order(ByteOrder.BIG_ENDIAN).getInt(8)
                        val body = ByteArray(plen)
                        if (plen > 0) din.readFully(body)
                        when (t) {
                            ScreenStreamClient.TYPE_MOUSE -> {
                                gotMouseType.set(body[0].toInt() and 0xFF)
                                allInputsLatch.countDown()
                            }
                            ScreenStreamClient.TYPE_KEY -> {
                                val k = ByteBuffer.wrap(body).order(ByteOrder.BIG_ENDIAN).getShort(2).toInt() and 0xFFFF
                                gotKeyCode.set(k)
                                allInputsLatch.countDown()
                            }
                            ScreenStreamClient.TYPE_TEXT -> {
                                gotText.set(String(body, Charsets.UTF_8))
                                allInputsLatch.countDown()
                            }
                            ScreenStreamClient.TYPE_KEEPALIVE -> {
                                gotClientAck.incrementAndGet()
                            }
                        }
                    }
                }
            } catch (_: Exception) {
            } finally {
                hostDone.countDown()
                try { server.close() } catch (_: Exception) {}
            }
        }
        serverThread.start()

        val statusLatch = CountDownLatch(1)
        val statusRef = AtomicReference<ScreenHostStatus?>(null)
        val dropReason = AtomicReference<String?>(null)

        val client = ScreenStreamClient(
            onFrame = { _, _, _, _ -> },
            onStatus = { st -> statusRef.set(st); statusLatch.countDown() },
            onDisconnected = { reason -> dropReason.set(reason) }
        )

        client.connect("127.0.0.1", port, 0, 1280, 24, 72)
        assertTrue("Host status should arrive promptly", statusLatch.await(3, TimeUnit.SECONDS))
        assertEquals(SyncEngine.CLIENT_HEADER_VALUE, helloClientHeader.get())
        assertTrue(statusRef.get()?.ok == true)
        assertTrue("Client should remain connected during static screen", client.isConnected)

        client.sendMouse(ScreenStreamClient.MOUSE_RIGHT_DOWN, 0.4, 0.6, displayIndex = 0)
        client.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_PASTE)
        client.sendText("声屿5.0-Android")
        assertTrue("Mouse, key, and Chinese UTF-8 text should arrive at host", allInputsLatch.await(3, TimeUnit.SECONDS))
        assertEquals(ScreenStreamClient.MOUSE_RIGHT_DOWN.toInt(), gotMouseType.get())
        assertEquals(ScreenStreamClient.KEY_PASTE, gotKeyCode.get())
        assertEquals("声屿5.0-Android", gotText.get())

        // Wait past 1.5s to confirm client sends KeepAlive ACK and stays alive with zero video frames
        Thread.sleep(1500)
        assertTrue("Client must stay connected without video frames", client.isConnected)
        assertTrue("Client must emit periodic KeepAlive ACKs", gotClientAck.get() >= 1)
        assertNull("No unexpected disconnect error", dropReason.get())

        client.release()
        assertFalse("Client disconnected cleanly after release()", client.isConnected)
        assertTrue("Server socket observed clean close", hostDone.await(3, TimeUnit.SECONDS))
    }
}
