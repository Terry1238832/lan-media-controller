package com.local.lanmediacontroller

import android.animation.ValueAnimator
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.os.*
import android.provider.Settings
import android.text.TextUtils
import android.view.*
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.*
import com.local.lanmediacontroller.ui.*
import kotlin.math.*

class MainActivity : Activity() {
    private lateinit var session: IslePlayback
    private lateinit var coast: CoastView
    private lateinit var panel: LinearLayout
    private lateinit var focus: LinearLayout
    private lateinit var title: TextView
    private lateinit var artist: TextView
    private lateinit var focusTitle: TextView
    private lateinit var focusArtist: TextView
    private lateinit var source: TextView
    private lateinit var device: TextView
    private lateinit var scene: TextView
    private lateinit var status: TextView
    private lateinit var timer: TextView
    private lateinit var elapsed: TextView
    private lateinit var duration: TextView
    private lateinit var seek: SeekBar
    private lateinit var wave: IsleKey
    private lateinit var play: IsleKey
    private lateinit var back: IsleKey
    private lateinit var ahead: IsleKey
    private lateinit var prev: IsleKey
    private lateinit var next: IsleKey
    private var preview: Float? = null
    private var dragTarget: Pair<String, String>? = null
    private var controlHub: ControlHubDialog? = null
    private val compact get() = resources.configuration.screenHeightDp < 470
    private val wide get() = resources.configuration.screenWidthDp >= 730 && !compact
    private val main = Handler(Looper.getMainLooper())
    private var resumed = false
    private val tick = object : Runnable {
        override fun run() {
            if (!resumed) return
            refresh()
            main.postDelayed(this, 350)
        }
    }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).roundToInt()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        runCatching { startForegroundService(Intent(this, LanSyncService::class.java)) }
        SyncEngine.start(applicationContext)
        session = lastNonConfigurationInstance as? IslePlayback ?: IslePlayback(applicationContext)
        savedInstanceState?.let {
            if (lastNonConfigurationInstance == null)
                session.select(it.getString("device") ?: SyncEngine.deviceId, it.getString("source").orEmpty())
        }
        layout()
        setFocus(savedInstanceState?.getBoolean("focus") == true)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        outState.putString("device", session.device)
        outState.putString("source", session.source)
        outState.putBoolean("focus", coast.focus)
        super.onSaveInstanceState(outState)
    }

    override fun onRetainNonConfigurationInstance(): Any = session

    override fun onResume() {
        super.onResume()
        resumed = true
        AndroidMediaController.tryBindSessions(applicationContext)
        main.post(tick)
        motion()
    }

    override fun onPause() {
        resumed = false
        main.removeCallbacks(tick)
        motion()
        super.onPause()
    }

    override fun onDestroy() {
        controlHub?.dismiss()
        controlHub = null
        if (!isChangingConfigurations) session.release()
        super.onDestroy()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        motion()
    }

    private fun motion() {
        if (::coast.isInitialized) coast.active = resumed && hasWindowFocus() && !session.still && controlHub == null && ValueAnimator.areAnimatorsEnabled()
    }

    private fun row() = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
    private fun column() = row().apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.START }
    private fun LinearLayout.space() = addView(Space(context), LinearLayout.LayoutParams(0, 0, 1f))
    private fun LinearLayout.flex(view: View) = addView(view, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))

    private fun label(size: Int, bold: Boolean = false, value: String = "") = TextView(this).apply {
        text = value
        textSize = size.toFloat()
        setTextColor(0xfffff8f1.toInt())
        setSingleLine()
        ellipsize = TextUtils.TruncateAt.END
        setShadowLayer(dp(6).toFloat(), 0f, 1f, 0xaa090f20.toInt())
        if (bold) typeface = Typeface.DEFAULT_BOLD
        gravity = Gravity.CENTER_VERTICAL
    }

    private fun LinearLayout.key(glyph: Glyph, box: Int = 44, size: Int = 23, click: (() -> Unit)? = null): IsleKey {
        val key = IsleKey(this@MainActivity, glyph, size.toFloat())
        if (click != null) {
            key.isFocusable = true
            key.setOnClickListener { click() }
        } else key.importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
        addView(key, dp(box), dp(box))
        return key
    }

    private fun LinearLayout.menu(icon: Glyph?, limit: Int, onTap: () -> Unit): TextView {
        val group = row()
        group.isFocusable = true
        group.setOnClickListener { onTap() }
        if (icon != null) group.key(icon, 27, 21)
        val title = label(14, true).apply { maxWidth = dp(limit); setPadding(dp(4), 0, dp(3), 0) }
        group.addView(title)
        group.key(Glyph.DOWN, 15, 14)
        addView(group, WRAP_CONTENT, dp(44))
        return title
    }

    private fun layout() {
        val root = FrameLayout(this)
        coast = CoastView(this).apply { scrub = ::scrubPosition }
        root.addView(coast, MATCH_PARENT, MATCH_PARENT)
        val edge = dp((resources.configuration.screenWidthDp * .052).toInt().coerceIn(16, 60))
        panel = column().apply { setPadding(edge, dp(if (compact) 0 else 10), edge, dp(if (compact) 2 else 16)) }
        root.addView(panel, MATCH_PARENT, MATCH_PARENT)
        panel.addView(row().apply {
            key(Glyph.LOGO, 38, 38)
            addView(label(22, true, " 声屿"))
            space()
            if (compact) {
                device = menu(Glyph.DEVICE, 85, ::devices)
                timers()
            }
            key(Glyph.HUB, click = ::openControlHub)
            scene = menu(Glyph.SUN, 91, ::scenes)
            key(Glyph.SETTINGS, click = ::settings)
        }, MATCH_PARENT, WRAP_CONTENT)
        panel.space()
        val info = column().apply {
            addView(row().apply {
                wave = key(Glyph.WAVE, 22, 22)
                status = label(14, true)
                addView(status)
                addView(label(13, false, "   ·  "))
                source = menu(null, 130, ::sources)
            })
            title = label(if (compact) 23 else if (wide) 45 else 35, true).also {
                it.setAutoSizeTextTypeUniformWithConfiguration(dp(if (compact) 16 else 21), max(dp(23), it.textSize.roundToInt()), 1, android.util.TypedValue.COMPLEX_UNIT_PX)
                addView(it, MATCH_PARENT, dp(if (compact) 33 else if (wide) 66 else 54))
            }
            artist = label(16).apply { alpha = .84f }
            if (!compact) addView(artist, MATCH_PARENT, dp(32))
        }
        if (compact) {
            panel.addView(row().apply {
                flex(info)
                addView(controls(), dp(273), WRAP_CONTENT)
            }, MATCH_PARENT, WRAP_CONTENT)
        } else panel.addView(info, MATCH_PARENT, WRAP_CONTENT)
        panel.addView(row().apply {
            elapsed = label(13).apply { typeface = Typeface.MONOSPACE }
            duration = label(13).apply { typeface = Typeface.MONOSPACE }
            addView(elapsed)
            seek = SeekBar(context).apply {
                max = 10000
                contentDescription = "播放进度"
                setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                    override fun onStartTrackingTouch(v: SeekBar) { beginDrag() }
                    override fun onProgressChanged(v: SeekBar, n: Int, user: Boolean) {
                        if (user) scrubPosition(n / 10000f, dragTarget == null)
                    }
                    override fun onStopTrackingTouch(v: SeekBar) { scrubPosition(v.progress / 10000f, true) }
                })
            }
            addView(seek, LinearLayout.LayoutParams(0, dp(48), 1f))
            addView(duration)
        }, MATCH_PARENT, WRAP_CONTENT)
        if (!compact) {
            val footer = row().apply {
                device = menu(Glyph.DEVICE, if (wide) 116 else 126, ::devices)
                space()
                timers()
            }
            if (wide) {
                panel.addView(FrameLayout(this).apply {
                    addView(footer, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.CENTER))
                    addView(controls(), FrameLayout.LayoutParams(dp(320), WRAP_CONTENT, Gravity.CENTER))
                }, MATCH_PARENT, dp(75))
            } else {
                val center = LinearLayout.LayoutParams(min(dp(390), resources.displayMetrics.widthPixels - edge * 2), dp(84))
                center.gravity = Gravity.CENTER_HORIZONTAL
                panel.addView(controls(), center)
                panel.addView(footer, MATCH_PARENT, WRAP_CONTENT)
            }
        }
        focus = column().apply {
            setPadding(edge, dp(8), edge, dp(30))
            addView(row().apply { space(); key(Glyph.EXIT) { setFocus(false) } }, MATCH_PARENT, WRAP_CONTENT)
            space()
            focusTitle = label(22, true).apply { gravity = Gravity.CENTER }
            focusArtist = label(15).apply { gravity = Gravity.CENTER; alpha = .85f }
            addView(focusTitle, MATCH_PARENT, WRAP_CONTENT)
            addView(focusArtist, MATCH_PARENT, WRAP_CONTENT)
        }
        root.addView(focus, MATCH_PARENT, MATCH_PARENT)
        setContentView(root)
    }

    private fun LinearLayout.timers() {
        timer = label(13).also { addView(it) }
        key(Glyph.TIMER) {
            val times = listOf(15, 30, 45, 60, 0)
            choose("定时暂停", times.map { if (it == 0) "取消定时" else "$it 分钟后暂停" }) { session.schedule(times[it]) }
        }
        key(Glyph.FOCUS) { setFocus(true) }
    }

    private fun setFocus(on: Boolean) {
        panel.visibility = if (on) View.GONE else View.VISIBLE
        focus.visibility = if (on) View.VISIBLE else View.GONE
        coast.focus = on
    }

    private fun controls() = row().apply {
        back = key(Glyph.BACK) { jump(-15) }
        space()
        prev = key(Glyph.PREV) { command("prev") }
        space()
        play = key(Glyph.PLAY, if (compact) 52 else 66, 31) { command(if (session.track?.isPlaying == true) "pause" else "play") }
        space()
        next = key(Glyph.NEXT) { command("next") }
        space()
        ahead = key(Glyph.AHEAD) { jump(15) }
    }

    private fun beginDrag() {
        dragTarget = session.track?.let { session.device to (it.effectiveSourceId + "|" + it.title) }
    }

    private fun scrubPosition(value: Float?, done: Boolean) {
        if (dragTarget == null) beginDrag()
        val p = session.track
        val valid = p != null && dragTarget == (session.device to (p.effectiveSourceId + "|" + p.title))
        preview = if (done || !valid) null else value
        if (done && value != null && valid && p.duration > 0) session.command("seek", p.duration * value)
        if (done || value == null) dragTarget = null
        refresh()
    }

    private fun jump(delta: Int) {
        val track = session.track ?: return
        session.command("seek", track.livePosition(System.currentTimeMillis()) + delta)
        refresh()
    }

    private fun command(action: String) {
        session.command(action)
        refresh()
    }

    private fun TextView.update(value: CharSequence) {
        if (!TextUtils.equals(text, value)) text = value
    }

    private fun refresh() {
        val target = session.target
        val p = session.track
        val length = p?.duration?.takeIf { it.isFinite() && it > 0 } ?: 0.0
        val pos = preview?.let { it * length } ?: p?.livePosition(System.currentTimeMillis()) ?: 0.0
        val ratio = if (length > 0) (pos / length).toFloat().coerceIn(0f, 1f) else 0f
        val tint = session.scene.tint
        if (scene.text != session.scene.title) {
            coast.change(session.scene)
            scene.text = session.scene.title
            status.setTextColor(tint)
            wave.tint = tint
            seek.progressTintList = ColorStateList.valueOf(tint)
            seek.thumbTintList = ColorStateList.valueOf(tint)
        }
        device.update(if (target?.id == SyncEngine.deviceId) "本机" else target?.name ?: "重新连接")
        coast.seekable = length > 0
        coast.ratio = ratio
        if (preview == null) seek.progress = (ratio * 10000).roundToInt()
        seek.isEnabled = length > 0
        elapsed.update(FormatUtil.formatSeconds(pos))
        duration.update(if (length > 0) FormatUtil.formatSeconds(length) else "--:--")
        source.update(p?.appName?.ifBlank { "系统播放器" } ?: "切换音源")
        status.update(when {
            p == null -> " 未连接"
            p.isPlaying -> " 正在播放"
            pos > 0 -> " 已暂停"
            else -> " 准备播放"
        })
        title.update(when {
            target == null -> "设备已离线"
            p == null -> "音源已断开"
            p.title.isNotBlank() -> p.title
            p.hasMedia && p.appName.isNotBlank() -> p.appName
            else -> "等待播放"
        })
        artist.update(when {
            p == null -> "请重新选择设备或音源"
            p.artist.isNotBlank() -> p.artist
            p.appName.isNotBlank() -> p.appName
            else -> "请在设备上打开播放器"
        })
        focusTitle.update(title.text)
        focusArtist.update(artist.text)
        val glyph = if (p?.isPlaying == true) Glyph.PAUSE else Glyph.PLAY
        if (play.icon != glyph) play.icon = glyph
        for (key in listOf(play, prev, next, back, ahead)) {
            key.isEnabled = p != null && (length > 0 || (key != back && key != ahead))
            key.alpha = if (key.isEnabled) 1f else .36f
        }
        timer.update(if (session.deadline > 0) "${max(1L, (session.deadline - SystemClock.elapsedRealtime() + 59999) / 60000)}′" else "")
    }

    private fun choose(title: String, items: List<String>, select: (Int) -> Unit) {
        AlertDialog.Builder(this).setTitle(title).setItems(items.toTypedArray()) { _, index ->
            select(index)
            refresh()
        }.show()
    }

    private fun scenes() {
        choose("海景", Coast.entries.map { it.title + "   ·   " + it.artist }) { session.change(Coast.entries[it]) }
    }

    private fun devices() {
        val list = session.devices
        val items = list.map { (if (it.id == session.device) "✓   " else "") + it.name + "   ·   " + it.platform }
        choose("播放设备", items + listOf(if (SyncEngine.isScanning) "正在搜索…" else "搜索附近设备", "手动连接…")) { index ->
            when (index) {
                list.size -> { SyncEngine.scanNearbyDevices(); toast("正在搜索，稍后重新打开设备列表") }
                list.size + 1 -> settings()
                else -> session.select(list[index].id, "")
            }
        }
    }

    private fun sources() {
        val t = session.target ?: return devices()
        val choices = mutableListOf(IslePlayback.SYSTEM to "跟随系统播放器")
        choices.addAll(t.tracks.map { it.effectiveSourceId to it.appName.ifBlank { it.title } })
        val local = t.id == SyncEngine.deviceId
        if (local) choices.add(IslePlayback.LOOP to "声屿 · 本地声景")
        val items = choices.map { it.second }.toMutableList()
        if (local && !AndroidMediaController.isNotificationAccessGranted(this)) items.add("开启媒体访问权限…")
        choose("音源", items) { if (it == choices.size) access() else session.select(t.id, choices[it].first) }
    }

    private fun access() {
        runCatching { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) }
            .onFailure { toast("请在系统设置中打开声屿的通知使用权") }
    }

    private fun toast(message: String) = Toast.makeText(this, message, Toast.LENGTH_SHORT).show()

    private fun openControlHub() {
        controlHub?.dismiss()
        val hub = ControlHubDialog(
            activity = this,
            initialDeviceId = session.device,
            onRequestFilePick = {
                val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                    addCategory(Intent.CATEGORY_OPENABLE)
                    type = "*/*"
                }
                runCatching { startActivityForResult(intent, REQ_PICK_FILE) }
                    .onFailure { toast("无法打开系统文件选择器") }
            },
            onDismissed = {
                controlHub = null
                motion()
            }
        )
        controlHub = hub
        motion()
        hub.show()
    }

    @Suppress("DEPRECATION")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQ_PICK_FILE && resultCode == RESULT_OK) {
            data?.data?.let { uri -> controlHub?.onFilePicked(uri) }
        }
    }

    companion object {
        private const val REQ_PICK_FILE = 4109
    }

    private fun settings() {
        val content = column().apply { setPadding(dp(22), dp(12), dp(22), dp(8)) }
        fun action(name: String, click: () -> Unit) = Button(this).apply {
            text = name
            isAllCaps = false
            setOnClickListener { click() }
            content.addView(this, MATCH_PARENT, WRAP_CONTENT)
        }
        fun toggle(name: String, checked: Boolean, change: (Boolean) -> Unit) {
            content.addView(Switch(this).apply {
                text = name
                isChecked = checked
                setOnCheckedChangeListener { _, value -> change(value) }
            }, MATCH_PARENT, dp(50))
        }
        fun input(name: String, value: String) = EditText(this).apply {
            hint = name
            setSingleLine()
            setText(value)
            content.addView(this, MATCH_PARENT, WRAP_CONTENT)
        }
        val name = input("设备名称", SyncEngine.deviceName)
        action("保存设备名称") {
            if (name.text.isBlank()) toast("请输入设备名称")
            else { SyncEngine.saveDeviceName(name.text.toString()); toast("已保存") }
        }
        if (!AndroidMediaController.isNotificationAccessGranted(this)) action("开启通知使用权，控制本机播放器", ::access)
        toggle("开机自动启动", SyncEngine.isAutoStartEnabled(this)) { SyncEngine.setAutoStartEnabled(this, it) }
        content.addView(label(14, false, SyncEngine.displayedLanName))
        val address = input("设备 IP 地址", "")
        action("手动连接") {
            SyncEngine.connectManualIp(address.text.toString()) { ok ->
                runOnUiThread { if (!isDestroyed) toast(if (ok) "已连接，可在设备菜单中切换" else "连接失败，请检查地址和网络") }
            }
        }
        toggle("静态海景", session.still) { session.still = it; motion() }
        content.addView(label(15, false, "声景音量"))
        content.addView(SeekBar(this).apply {
            contentDescription = "声景音量"
            progress = (session.volume * 100).roundToInt()
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onStartTrackingTouch(v: SeekBar) {}
                override fun onStopTrackingTouch(v: SeekBar) {}
                override fun onProgressChanged(v: SeekBar, n: Int, user: Boolean) { if (user) session.volume = n / 100f }
            })
        }, MATCH_PARENT, dp(48))
        content.addView(TextView(this).apply { text = "拖动海上的帆船可调整进度。切换设备或音源会取消定时暂停。" })
        AlertDialog.Builder(this).setTitle("声屿设置")
            .setView(ScrollView(this).apply { addView(content) }).setPositiveButton("完成", null).show()
    }
}
