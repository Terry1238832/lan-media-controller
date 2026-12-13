package com.local.lanmediacontroller

import android.content.Context
import android.media.*
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.widget.Toast
import com.local.lanmediacontroller.ui.Coast

/** Survives rotation. Never retain the Activity or route a disconnected peer to this phone. */
class IslePlayback(private val app: Context) {
    data class Endpoint(val id: String, val name: String, val platform: String, val primary: PlayerState, val sources: List<PlayerState>) {
        val tracks get() = (listOf(primary) + sources).filter { it.hasMedia || it.appName.isNotBlank() }
            .distinctBy { it.effectiveSourceId }
    }

    val devices get() = listOf(Endpoint(SyncEngine.deviceId, SyncEngine.deviceName, "本机",
        SyncEngine.localPlayer, SyncEngine.localSources)) + SyncEngine.getNearbyPeersSnapshot().map {
        Endpoint(it.deviceId, it.alias, it.platform, it.player, it.sources)
    }
    var device = SyncEngine.deviceId
        private set
    var source = ""
        private set
    val target get() = devices.firstOrNull { it.id == device }
    val local get() = device == SyncEngine.deviceId && (source == LOOP ||
        (source.isEmpty() && target?.tracks?.isEmpty() == true))
    val track: PlayerState? get() {
        if (local) return PlayerState(LOOP, "本地声景", scene.title, scene.artist, player?.isPlaying == true,
            (player?.currentPosition ?: 0) / 1000.0, (player?.duration ?: 96000) / 1000.0, true)
        val endpoint = target ?: return null
        return if (source.isEmpty() || source == SYSTEM) endpoint.primary
            else endpoint.tracks.firstOrNull { it.effectiveSourceId == source }
    }

    private val prefs = app.getSharedPreferences("isle", Context.MODE_PRIVATE)
    var scene = Coast.entries.getOrNull(prefs.getInt("scene", 0)) ?: Coast.SUNSET
        private set
    var still = prefs.getBoolean("still", false)
        set(value) { field = value; prefs.edit().putBoolean("still", value).apply() }
    var volume = prefs.getFloat("volume", .55f)
        set(value) {
            field = value
            player?.setVolume(value, value)
            prefs.edit().putFloat("volume", value).apply()
        }

    private val manager = app.getSystemService(Context.AUDIO_SERVICE) as AudioManager
    private val attributes = AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build()
    private val request = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
        .setAudioAttributes(attributes)
        .setOnAudioFocusChangeListener { change -> if (change < 0) pause() }.build()
    private var player: MediaPlayer? = null
    private val handler = Handler(Looper.getMainLooper())
    var deadline = 0L
        private set

    fun select(id: String, key: String) {
        pause()
        schedule(0)
        device = id
        source = key
    }

    fun change(value: Coast) {
        if (scene == value) return
        val resume = player?.isPlaying == true
        player?.release()
        player = null
        scene = value
        prefs.edit().putInt("scene", value.ordinal).apply()
        if (resume) command("play")
    }

    private fun prepare(): MediaPlayer {
        player?.let { return it }
        val loop = MediaPlayer()
        try {
            loop.setAudioAttributes(attributes)
            app.assets.openFd(scene.asset + ".m4a").use {
                loop.setDataSource(it.fileDescriptor, it.startOffset, it.length)
            }
            loop.isLooping = true
            loop.setVolume(volume, volume)
            loop.setOnErrorListener { failed, _, _ ->
                if (failed == player) {
                    player = null
                    manager.abandonAudioFocusRequest(request)
                    failed.release()
                }
                true
            }
            loop.prepare()
            player = loop
            return loop
        } catch (e: Exception) {
            loop.release()
            throw e
        }
    }

    private fun pause() {
        if (player?.isPlaying == true) player?.pause()
        manager.abandonAudioFocusRequest(request)
    }

    fun command(action: String, value: Double = 0.0) {
        val current = track ?: return
        val seconds = value.coerceIn(0.0, current.duration.coerceAtLeast(0.0))
        if (current.sourceId != LOOP) {
            SyncEngine.sendCommand(device, action, seconds, current.sourceId.ifEmpty { current.effectiveSourceId })
            return
        }
        source = LOOP
        try {
            when (action) {
                "play" -> {
                    val loop = prepare()
                    if (manager.requestAudioFocus(request) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED) loop.start()
                    else Toast.makeText(app, "当前无法获得音频焦点", Toast.LENGTH_SHORT).show()
                }
                "pause" -> pause()
                "seek" -> prepare().seekTo((seconds * 1000).toLong().coerceAtMost(95999), MediaPlayer.SEEK_CLOSEST)
                "prev", "next" -> change(Coast.entries[(scene.ordinal + if (action == "next") 1 else 2) % 3])
            }
        } catch (_: Exception) {
            manager.abandonAudioFocusRequest(request)
            player?.release()
            player = null
            Toast.makeText(app, "无法播放声景", Toast.LENGTH_SHORT).show()
        }
    }

    fun schedule(minutes: Int) {
        handler.removeCallbacksAndMessages(null)
        deadline = 0
        if (minutes <= 0) return
        val current = track ?: return
        val id = device
        val loop = local
        deadline = SystemClock.elapsedRealtime() + minutes * 60000L
        handler.postDelayed({
            if (loop) pause() else SyncEngine.sendCommand(id, "pause", 0.0, current.sourceId.ifEmpty { current.effectiveSourceId })
            deadline = 0
        }, minutes * 60000L)
    }

    fun release() {
        schedule(0)
        pause()
        player?.release()
        player = null
    }

    companion object {
        const val LOOP = "@isle"
        const val SYSTEM = "@system"
    }
}
