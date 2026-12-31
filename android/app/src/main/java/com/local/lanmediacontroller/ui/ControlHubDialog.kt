package com.local.lanmediacontroller.ui

import android.app.Activity
import android.app.AlertDialog
import android.app.Dialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.provider.OpenableColumns
import android.text.Editable
import android.text.TextUtils
import android.text.TextWatcher
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.Window
import android.widget.*
import com.local.lanmediacontroller.*
import kotlin.math.roundToInt

/**
 * Full-screen native Android Control Hub overlay for Phase 1:
 * - Audio Mixer & Output Device Switching (remote Win/Mac + local Android media volume)
 * - Display Brightness, Screen Off/Wake, Keep Awake, Lock & Guarded 5s Power Controls
 * Exact rounded RippleDrawable bounds (>= 48dp) + explicit subtitles + automatic lease cleanup.
 */
class ControlHubDialog(
    private val activity: Activity,
    initialDeviceId: String,
    private val onRequestFilePick: () -> Unit = {},
    private val onDismissed: () -> Unit
) {
    private val main = Handler(Looper.getMainLooper())
    private var dialog: Dialog? = null
    private var targetId: String = initialDeviceId
    private var activeTab: String = "audio"
    private var audioSnap: AudioSnapshot? = null
    private var displaySnap: DisplayPowerSnapshot? = null
    private var processSnap: ProcessSnapshot? = null
    private var toolsSnap: ToolsSnapshot? = null
    private var lastProcessRev: Long = 0L
    private var procSort: String = "cpu"
    private var procQuery: String = ""
    private var procAppsOnly: Boolean = false
    private var showLaunchDrawer: Boolean = false
    private var sendingFile: Boolean = false
    private var sliderLockUntilMs: Long = 0L
    private var lastSliderSentMs: Long = 0L
    private var showing = false

    private var procRoot: LinearLayout? = null
    private var procBannerSlot: LinearLayout? = null
    private var procMetricsSlot: LinearLayout? = null
    private var procFilterRow: LinearLayout? = null
    private var procLaunchSlot: LinearLayout? = null
    private var procListHeader: TextView? = null
    private var procListSlot: LinearLayout? = null

    private var toolsRoot: LinearLayout? = null
    private var toolsBannerSlot: LinearLayout? = null
    private var toolsClipPreview: TextView? = null
    private var toolsClipInput: EditText? = null
    private var toolsUrlInput: EditText? = null
    private var toolsFileStatus: TextView? = null
    private var toolsRecentSlot: LinearLayout? = null
    private var toolsActionsSlot: LinearLayout? = null

    private var screenClient: ScreenStreamClient? = null
    private var screenRoot: LinearLayout? = null
    private var screenBannerSlot: LinearLayout? = null
    private var screenControlRow: LinearLayout? = null
    private var screenStatsText: TextView? = null
    private var screenImageView: ImageView? = null
    private var screenCursorDot: View? = null
    private var screenPlaceholder: TextView? = null
    private var screenTextInput: EditText? = null
    private var screenHostStatus: ScreenHostStatus? = null
    private var screenPresetIdx: Int = 1
    private var screenDisplayIdx: Int = 0
    private var screenTrackpadMode: Boolean = true
    private var cursorNormX: Double = 0.5
    private var cursorNormY: Double = 0.5
    private var screenLastError: String = ""
    private var lastTouchMoveMs: Long = 0L

    // In-place Audio & Display update bindings (zero flicker on 3s/1s polls)
    private var audioStructureKey: String = ""
    private var audioMasterSeek: SeekBar? = null
    private var audioMasterPct: TextView? = null
    private val audioSessionBindings = HashMap<String, Pair<SeekBar, TextView>>()

    private var displayStructureKey: String = ""
    private var displayCountdownBtn: TextView? = null
    private val displayBrightnessBindings = HashMap<String, Pair<SeekBar, TextView>>()

    private val powerCountdownTick = object : Runnable {
        override fun run() {
            if (!showing || activeTab != "display") return
            val snap = displaySnap ?: return
            if (snap.pendingPowerRemainingSec <= 1) {
                displaySnap = snap.copy(pendingPowerAction = "", pendingPowerRemainingSec = 0)
                renderDisplayTab(displaySnap!!)
                return
            }
            val next = snap.copy(pendingPowerRemainingSec = snap.pendingPowerRemainingSec - 1)
            displaySnap = next
            val label = if (next.pendingPowerAction == "restart") "重启" else "关机"
            displayCountdownBtn?.text = "目标电脑将在 ${next.pendingPowerRemainingSec} 秒后$label — 点击立即取消"
            main.postDelayed(this, 1000L)
        }
    }

    private val searchDebounce = Runnable {
        if (!showing || activeTab != "processes") return@Runnable
        lastProcessRev = 0L
        refreshActiveTab(renew = true)
    }

    private lateinit var subtitleView: TextView
    private lateinit var deviceBar: LinearLayout
    private lateinit var tabBar: LinearLayout
    private lateinit var bodyStack: LinearLayout

    private val bgDeep = Color.parseColor("#0A1120")
    private val bgSurface = Color.parseColor("#111B2F")
    private val bgCard = Color.parseColor("#18253E")
    private val borderSubtle = Color.parseColor("#2EFFFFFF")
    private val accentAmber = Color.parseColor("#E99853")
    private val accentAmberSoft = Color.parseColor("#2EE99853")
    private val accentSage = Color.parseColor("#8FCFB3")
    private val dangerCoral = Color.parseColor("#F06A6A")
    private val dangerSoft = Color.parseColor("#2AF06A6A")
    private val inkPrimary = Color.parseColor("#F8FAFF")
    private val inkSecondary = Color.parseColor("#B0C1DB")
    private val inkMuted = Color.parseColor("#8498B6")

    private val leasePoller = object : Runnable {
        override fun run() {
            if (!showing) return
            refreshActiveTab(renew = true)
            val delay = when (activeTab) {
                "processes" -> 2500L
                "tools" -> 5000L
                else -> 3000L
            }
            main.postDelayed(this, delay)
        }
    }

    private fun dp(v: Int) = (v * activity.resources.displayMetrics.density).roundToInt()

    private fun rippleSurface(fill: Int, stroke: Int, radiusDp: Int): RippleDrawable {
        val shape = GradientDrawable().apply {
            setColor(fill)
            setStroke(dp(1), stroke)
            cornerRadius = dp(radiusDp).toFloat()
        }
        return RippleDrawable(ColorStateList.valueOf(0x36FFFFFF), shape, null)
    }

    fun show() {
        val peers = SyncEngine.getNearbyPeersSnapshot()
        if (targetId.isEmpty() || targetId == SyncEngine.deviceId) {
            // Default to first desktop peer when available so phone acts as an instant remote hub.
            val desk = peers.firstOrNull { it.platform == "windows" || it.platform == "macos" }
            if (desk != null) targetId = desk.deviceId
            else if (targetId.isEmpty()) targetId = SyncEngine.deviceId
        }

        val dlg = Dialog(activity, android.R.style.Theme_DeviceDefault_NoActionBar_Fullscreen)
        dlg.requestWindowFeature(Window.FEATURE_NO_TITLE)
        dlg.setContentView(buildRoot())
        dlg.setOnDismissListener {
            showing = false
            main.removeCallbacks(leasePoller)
            main.removeCallbacks(searchDebounce)
            main.removeCallbacks(powerCountdownTick)
            resetTabCaches()
            screenClient?.release()
            screenClient = null
            SyncEngine.releaseLease(targetId)
            onDismissed()
        }
        dialog = dlg
        showing = true
        dlg.show()

        rebuildDevices()
        rebuildTabs()
        renderLoading()
        main.post(leasePoller)
    }

    private fun resetTabCaches() {
        main.removeCallbacks(powerCountdownTick)
        procRoot = null
        toolsRoot = null
        screenRoot = null
        audioStructureKey = ""
        audioMasterSeek = null
        audioMasterPct = null
        audioSessionBindings.clear()
        displayStructureKey = ""
        displayCountdownBtn = null
        displayBrightnessBindings.clear()
    }

    fun dismiss() {
        dialog?.dismiss()
        dialog = null
    }

    private fun buildRoot(): View {
        val root = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setBackgroundColor(bgSurface)
            setPadding(dp(16), dp(14), dp(16), dp(14))
        }

        // Header
        val header = LinearLayout(activity).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(0, 0, 0, dp(12))
        }
        val titleCol = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        titleCol.addView(TextView(activity).apply {
            text = "聚合中控台"
            textSize = 20f
            setTypeface(null, Typeface.BOLD)
            setTextColor(inkPrimary)
        })
        subtitleView = TextView(activity).apply {
            text = "按需租约采集 · 关闭自动释放"
            textSize = 12f
            setTextColor(inkSecondary)
            setSingleLine()
            ellipsize = TextUtils.TruncateAt.END
        }
        titleCol.addView(subtitleView)
        header.addView(titleCol, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))

        val refreshBtn = makePillButton("刷新", bgCard, borderSubtle, inkPrimary) { refreshActiveTab(renew = true) }
        refreshBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) }
        val closeBtn = makePillButton("关闭", bgCard, borderSubtle, inkPrimary) { dismiss() }
        closeBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44))
        header.addView(refreshBtn)
        header.addView(closeBtn)
        root.addView(header, MATCH_PARENT, WRAP_CONTENT)

        // Device switcher strip
        deviceBar = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        val devScroll = HorizontalScrollView(activity).apply {
            isHorizontalScrollBarEnabled = false
            addView(deviceBar)
        }
        root.addView(devScroll, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) })

        // Tabs (horizontally scrollable so all 5 clear 4-char labels fit cleanly without truncation)
        tabBar = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        val tabScroll = HorizontalScrollView(activity).apply {
            isHorizontalScrollBarEnabled = false
            addView(tabBar)
        }
        root.addView(tabScroll, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })

        // Scrollable body
        bodyStack = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        val scroll = ScrollView(activity).apply { addView(bodyStack) }
        root.addView(scroll, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        return root
    }

    private fun makePillButton(label: String, fill: Int, stroke: Int, textColor: Int, onClick: () -> Unit): TextView {
        return TextView(activity).apply {
            text = label
            textSize = 13.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(textColor)
            gravity = Gravity.CENTER
            minHeight = dp(44)
            setPadding(dp(14), dp(8), dp(14), dp(8))
            background = rippleSurface(fill, stroke, 12)
            isClickable = true
            isFocusable = true
            setOnClickListener { onClick() }
        }
    }

    private fun rebuildDevices() {
        deviceBar.removeAllViews()
        val list = ArrayList<DeviceRecord>()
        list.add(
            DeviceRecord(
                deviceId = SyncEngine.deviceId,
                alias = SyncEngine.deviceName,
                platform = "android",
                lanName = SyncEngine.displayedLanName,
                ip = "",
                subnet = "",
                port = SyncEngine.DEFAULT_PORT,
                lastSeen = System.currentTimeMillis(),
                lastPacketTs = System.currentTimeMillis(),
                player = SyncEngine.localPlayer,
                sources = SyncEngine.localSources
            )
        )
        list.addAll(SyncEngine.getNearbyPeersSnapshot())
        if (list.none { it.deviceId == targetId }) targetId = list[0].deviceId

        for (dev in list) {
            val selected = dev.deviceId == targetId
            val isLocal = dev.deviceId == SyncEngine.deviceId
            val pill = makePillButton(
                label = "${dev.alias} · ${if (isLocal) "本机" else FormatUtil.platformDisplayName(dev.platform)}",
                fill = if (selected) accentAmberSoft else bgCard,
                stroke = if (selected) accentAmber else borderSubtle,
                textColor = if (selected) inkPrimary else inkSecondary
            ) {
                if (targetId == dev.deviceId) return@makePillButton
                val prev = targetId
                targetId = dev.deviceId
                audioSnap = null
                displaySnap = null
                processSnap = null
                toolsSnap = null
                lastProcessRev = 0L
                resetTabCaches()
                screenLastError = ""
                screenHostStatus = null
                screenClient?.disconnect(silent = true)
                SyncEngine.releaseLease(prev)
                rebuildDevices()
                renderLoading()
                refreshActiveTab(renew = true)
            }
            pill.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) }
            deviceBar.addView(pill)
        }

        val active = list.firstOrNull { it.deviceId == targetId } ?: list[0]
        subtitleView.text = "当前目标：${active.alias}（${FormatUtil.platformDisplayName(active.platform)}） · 关闭即释放"
    }

    private fun rebuildTabs() {
        tabBar.removeAllViews()
        addTab("audio", "音频混音", addGap = true)
        addTab("processes", "任务管理", addGap = true)
        addTab("display", "屏幕电源", addGap = true)
        addTab("screen", "远程桌面", addGap = true)
        addTab("tools", "效率工具", addGap = false)
    }

    private fun addTab(id: String, title: String, addGap: Boolean) {
        val active = activeTab == id
        val btn = makePillButton(
            label = title,
            fill = if (active) bgCard else bgDeep,
            stroke = if (active) accentAmber else borderSubtle,
            textColor = if (active) accentAmber else inkSecondary
        ) {
            if (activeTab == id) return@makePillButton
            if (activeTab == "screen") screenClient?.disconnect(silent = true)
            activeTab = id
            lastProcessRev = 0L
            resetTabCaches()
            rebuildTabs()
            if (id == "screen") {
                renderScreenTab()
            } else {
                renderLoading()
                refreshActiveTab(renew = true)
            }
        }
        btn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(46)).apply {
            if (addGap) marginEnd = dp(8)
        }
        tabBar.addView(btn)
    }

    private fun renderLoading() {
        bodyStack.removeAllViews()
        bodyStack.addView(TextView(activity).apply {
            text = "正在读取目标设备状态…"
            textSize = 14f
            setTextColor(inkSecondary)
            setPadding(dp(4), dp(20), dp(4), dp(20))
        })
    }

    private fun refreshActiveTab(renew: Boolean) {
        if (!showing) return
        val tid = targetId
        val tab = activeTab
        if (tab == "screen") {
            if (screenRoot == null) renderScreenTab()
            return
        }
        if (renew) SyncEngine.renewLease(tid, listOf(tab))
        if (System.currentTimeMillis() < sliderLockUntilMs) return

        if (tab == "audio") {
            SyncEngine.fetchAudioSnapshot(tid) { snap ->
                main.post {
                    if (!showing || targetId != tid || activeTab != "audio") return@post
                    if (System.currentTimeMillis() < sliderLockUntilMs) return@post
                    audioSnap = snap
                    renderAudioTab(snap)
                }
            }
        } else if (tab == "processes") {
            SyncEngine.fetchProcessSnapshot(
                targetDeviceId = tid,
                sinceRev = lastProcessRev,
                sort = procSort,
                query = procQuery,
                appsOnly = procAppsOnly,
                limit = 80
            ) { snap ->
                main.post {
                    if (!showing || targetId != tid || activeTab != "processes") return@post
                    if (snap.unchanged && processSnap != null) {
                        processSnap = processSnap!!.copy(metrics = snap.metrics)
                        updateProcessMetricsOnly(processSnap!!)
                        return@post
                    }
                    processSnap = snap
                    lastProcessRev = snap.rev
                    renderProcessesTab(snap)
                }
            }
        } else if (tab == "tools") {
            SyncEngine.fetchToolsSnapshot(tid) { snap ->
                main.post {
                    if (!showing || targetId != tid || activeTab != "tools") return@post
                    toolsSnap = snap
                    renderToolsTab(snap)
                }
            }
        } else {
            SyncEngine.fetchDisplaySnapshot(tid) { snap ->
                main.post {
                    if (!showing || targetId != tid || activeTab != "display") return@post
                    if (System.currentTimeMillis() < sliderLockUntilMs) return@post
                    displaySnap = snap
                    renderDisplayTab(snap)
                }
            }
        }
    }

    private fun makeSectionCard(title: String, subtitle: String, danger: Boolean = false): LinearLayout {
        val card = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(14), dp(16), dp(14))
            background = GradientDrawable().apply {
                setColor(bgCard)
                setStroke(dp(1), if (danger) Color.parseColor("#55F06A6A") else borderSubtle)
                cornerRadius = dp(16).toFloat()
            }
        }
        card.addView(TextView(activity).apply {
            text = title
            textSize = 15.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(if (danger) Color.parseColor("#FFCACA") else inkPrimary)
        })
        card.addView(TextView(activity).apply {
            text = subtitle
            textSize = 12f
            setTextColor(inkSecondary)
            setPadding(0, dp(3), 0, dp(8))
        })
        bodyStack.addView(card, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })
        return card
    }

    private fun makeActionTile(title: String, subtitle: String, active: Boolean = false, danger: Boolean = false, onClick: () -> Unit): LinearLayout {
        val fill = when {
            danger -> dangerSoft
            active -> accentAmberSoft
            else -> bgDeep
        }
        val stroke = when {
            danger -> Color.parseColor("#88F06A6A")
            active -> accentAmber
            else -> borderSubtle
        }
        return LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_VERTICAL
            minimumHeight = dp(68)
            setPadding(dp(14), dp(12), dp(14), dp(12))
            background = rippleSurface(fill, stroke, 13)
            isClickable = true
            isFocusable = true
            setOnClickListener { onClick() }
            addView(TextView(activity).apply {
                text = title
                textSize = 14f
                setTypeface(null, Typeface.BOLD)
                setTextColor(if (danger) Color.parseColor("#FFD8D8") else if (active) accentAmber else inkPrimary)
            })
            addView(TextView(activity).apply {
                text = subtitle
                textSize = 11.5f
                setTextColor(if (danger) Color.parseColor("#EBB0B0") else inkSecondary)
                setPadding(0, dp(3), 0, 0)
            })
        }
    }

    private fun buildAudioStructureKey(snap: AudioSnapshot): String {
        val devs = snap.devices.joinToString("|") { "${it.id}:${if (it.isDefault) 1 else 0}:${it.name}" }
        val sess = snap.sessions.joinToString("|") { "${it.id}:${it.name}:${if (it.muted) 1 else 0}:${if (it.active) 1 else 0}" }
        return "${snap.ok}:${snap.supported}:${snap.error}:${snap.note}:${snap.masterMuted}::$devs::$sess"
    }

    private fun renderAudioTab(snap: AudioSnapshot) {
        main.removeCallbacks(powerCountdownTick)
        procRoot = null
        toolsRoot = null
        screenRoot = null
        displayStructureKey = ""

        val key = buildAudioStructureKey(snap)
        if (key == audioStructureKey && audioMasterSeek != null) {
            audioMasterSeek?.progress = (snap.masterVolume.coerceIn(0.0, 1.0) * 100).roundToInt()
            audioMasterPct?.text = "${(snap.masterVolume * 100).roundToInt()}%"
            for (s in snap.sessions) {
                audioSessionBindings[s.id]?.let { (sb, tv) ->
                    sb.progress = (s.volume.coerceIn(0.0, 1.0) * 100).roundToInt()
                    tv.text = "${(s.volume * 100).roundToInt()}%"
                }
            }
            return
        }
        audioStructureKey = key
        audioMasterSeek = null
        audioMasterPct = null
        audioSessionBindings.clear()
        bodyStack.removeAllViews()
        if (!snap.supported) {
            addBanner(if (snap.error.isNotEmpty()) snap.error else snap.note, !snap.ok)
            return
        }
        if (!snap.ok && snap.error.isNotEmpty()) addBanner(snap.error, true)

        // 1. Master Volume
        val masterCard = makeSectionCard("系统主音量", "拖动滑块调节默认输出设备总体音量，或点击按钮一键静音")
        val row = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        val muteBtn = makePillButton(
            label = if (snap.masterMuted) "已静音" else "静音",
            fill = if (snap.masterMuted) dangerSoft else bgDeep,
            stroke = if (snap.masterMuted) dangerCoral else borderSubtle,
            textColor = if (snap.masterMuted) dangerCoral else accentAmber
        ) {
            SyncEngine.sendAudioAction(targetId, "setMasterMute", muted = !snap.masterMuted) { next ->
                main.post { if (showing) { audioSnap = next; renderAudioTab(next) } }
            }
        }
        val pct = TextView(activity).apply {
            text = "${(snap.masterVolume * 100).roundToInt()}%"
            textSize = 15f
            setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
            setTextColor(if (snap.masterMuted) inkMuted else accentAmber)
            gravity = Gravity.END
        }
        val seek = makeVolumeSeek(snap.masterVolume) { value, ended ->
            pct.text = "${(value * 100).roundToInt()}%"
            throttledSlider(ended) {
                SyncEngine.sendAudioAction(targetId, "setMasterVolume", value = value) { next ->
                    main.post { if (showing && System.currentTimeMillis() >= sliderLockUntilMs) audioSnap = next }
                }
            }
        }
        row.addView(muteBtn, LinearLayout.LayoutParams(WRAP_CONTENT, dp(46)).apply { marginEnd = dp(8) })
        row.addView(seek, LinearLayout.LayoutParams(0, dp(48), 1f))
        row.addView(pct, LinearLayout.LayoutParams(dp(48), WRAP_CONTENT))
        audioMasterSeek = seek
        audioMasterPct = pct
        masterCard.addView(row, MATCH_PARENT, WRAP_CONTENT)

        // 2. Output Devices
        if (snap.devices.isNotEmpty()) {
            val devCard = makeSectionCard("音频输出设备", "点击任意设备立即切换目标电脑的声音输出（耳机 / 音箱 / 显示器）")
            for (dev in snap.devices) {
                val tile = makeActionTile(
                    title = if (dev.isDefault) "✓  ${dev.name}" else dev.name,
                    subtitle = if (dev.isDefault) "当前默认输出设备" else "点击切换到该音频输出",
                    active = dev.isDefault
                ) {
                    SyncEngine.sendAudioAction(targetId, "setDefaultDevice", deviceIdArg = dev.id) { next ->
                        main.post {
                            if (showing) {
                                audioSnap = next
                                renderAudioTab(next)
                                if (next.ok) Toast.makeText(activity, "已切换输出：${dev.name}", Toast.LENGTH_SHORT).show()
                            }
                        }
                    }
                }
                devCard.addView(tile, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
            }
        }

        // 3. Per-App Mixer
        val mixerCard = makeSectionCard("分应用音量混音", snap.note.ifEmpty { "单独调节每个正在发声应用的音量与静音，互不干扰" })
        if (snap.sessions.isEmpty()) {
            mixerCard.addView(TextView(activity).apply {
                text = "当前没有可独立调节的应用音频会话。"
                textSize = 13f
                setTextColor(inkMuted)
            })
        } else {
            for (s in snap.sessions) {
                val box = LinearLayout(activity).apply {
                    orientation = LinearLayout.VERTICAL
                    setPadding(dp(12), dp(10), dp(12), dp(8))
                    background = GradientDrawable().apply {
                        setColor(bgDeep)
                        setStroke(dp(1), borderSubtle)
                        cornerRadius = dp(12).toFloat()
                    }
                }
                val top = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
                val sName = TextView(activity).apply {
                    text = "${s.name}  ·  ${if (s.muted) "已静音" else if (s.active) "正在发声" else "空闲"}"
                    textSize = 13.5f
                    setTypeface(null, Typeface.BOLD)
                    setTextColor(if (s.muted) dangerCoral else inkPrimary)
                    setSingleLine()
                    ellipsize = TextUtils.TruncateAt.END
                }
                val sPct = TextView(activity).apply {
                    text = "${(s.volume * 100).roundToInt()}%"
                    textSize = 13f
                    setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
                    setTextColor(accentAmber)
                }
                top.addView(sName, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                top.addView(sPct)
                box.addView(top, MATCH_PARENT, WRAP_CONTENT)

                val bottom = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
                val sMute = makePillButton(
                    label = if (s.muted) "恢复" else "静音",
                    fill = if (s.muted) dangerSoft else bgCard,
                    stroke = if (s.muted) dangerCoral else borderSubtle,
                    textColor = if (s.muted) dangerCoral else inkPrimary
                ) {
                    SyncEngine.sendAudioAction(targetId, "setSessionMute", sessionId = s.id, muted = !s.muted) { next ->
                        main.post { if (showing) { audioSnap = next; renderAudioTab(next) } }
                    }
                }
                val sSeek = makeVolumeSeek(s.volume) { value, ended ->
                    sPct.text = "${(value * 100).roundToInt()}%"
                    throttledSlider(ended) {
                        SyncEngine.sendAudioAction(targetId, "setSessionVolume", sessionId = s.id, value = value) { next ->
                            main.post { if (showing && System.currentTimeMillis() >= sliderLockUntilMs) audioSnap = next }
                        }
                    }
                }
                bottom.addView(sMute, LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) })
                bottom.addView(sSeek, LinearLayout.LayoutParams(0, dp(48), 1f))
                audioSessionBindings[s.id] = sSeek to sPct
                box.addView(bottom, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(4) })
                mixerCard.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
            }
        }
    }

    private fun buildDisplayStructureKey(snap: DisplayPowerSnapshot): String {
        val disps = snap.displays.joinToString("|") { "${it.id}:${it.name}:${if (it.supportsBrightness) 1 else 0}:${if (it.isPrimary) 1 else 0}" }
        val hasCountdown = snap.pendingPowerAction.isNotEmpty() && snap.pendingPowerRemainingSec > 0
        return "${snap.ok}:${snap.supported}:${snap.error}:${snap.note}:${snap.allowRemotePower}:${snap.keepAwake}:$hasCountdown:${snap.pendingPowerAction}::$disps"
    }

    private fun renderDisplayTab(snap: DisplayPowerSnapshot) {
        procRoot = null
        toolsRoot = null
        screenRoot = null
        audioStructureKey = ""

        val key = buildDisplayStructureKey(snap)
        if (key == displayStructureKey && bodyStack.childCount > 0) {
            main.removeCallbacks(powerCountdownTick)
            if (snap.pendingPowerAction.isNotEmpty() && snap.pendingPowerRemainingSec > 0) {
                val label = if (snap.pendingPowerAction == "restart") "重启" else "关机"
                displayCountdownBtn?.text = "目标电脑将在 ${snap.pendingPowerRemainingSec} 秒后$label — 点击立即取消"
                main.postDelayed(powerCountdownTick, 1000L)
            }
            for (d in snap.displays) {
                displayBrightnessBindings[d.id]?.let { (sb, tv) ->
                    sb.progress = (d.brightness.coerceIn(0.0, 1.0) * 100).roundToInt()
                    tv.text = "${(d.brightness * 100).roundToInt()}%"
                }
            }
            return
        }
        main.removeCallbacks(powerCountdownTick)
        displayStructureKey = key
        displayCountdownBtn = null
        displayBrightnessBindings.clear()
        bodyStack.removeAllViews()
        if (!snap.supported) {
            addBanner(if (snap.error.isNotEmpty()) snap.error else snap.note, !snap.ok)
            return
        }
        if (!snap.ok && snap.error.isNotEmpty()) addBanner(snap.error, true)

        // Pending power countdown banner
        if (snap.pendingPowerAction.isNotEmpty() && snap.pendingPowerRemainingSec > 0) {
            val label = if (snap.pendingPowerAction == "restart") "重启" else "关机"
            val cancelBanner = makePillButton(
                label = "目标电脑将在 ${snap.pendingPowerRemainingSec} 秒后$label — 点击立即取消",
                fill = Color.parseColor("#C43E3E"),
                stroke = dangerCoral,
                textColor = Color.WHITE
            ) {
                SyncEngine.sendDisplayAction(targetId, "cancelPower") { next ->
                    main.post {
                        if (showing) {
                            displaySnap = next
                            renderDisplayTab(next)
                            Toast.makeText(activity, "已取消计划电源操作", Toast.LENGTH_SHORT).show()
                        }
                    }
                }
            }
            displayCountdownBtn = cancelBanner
            bodyStack.addView(cancelBanner, LinearLayout.LayoutParams(MATCH_PARENT, dp(52)).apply { bottomMargin = dp(12) })
            main.postDelayed(powerCountdownTick, 1000L)
        }

        // Brightness card
        val brightCard = makeSectionCard("显示器亮度", snap.note.ifEmpty { "按显示器独立调节屏幕背光亮度" })
        for (disp in snap.displays) {
            val box = LinearLayout(activity).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(12), dp(10), dp(12), dp(8))
                background = GradientDrawable().apply {
                    setColor(bgDeep)
                    setStroke(dp(1), borderSubtle)
                    cornerRadius = dp(12).toFloat()
                }
            }
            val top = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
            val name = TextView(activity).apply {
                text = if (disp.isPrimary) "${disp.name}（主屏）" else disp.name
                textSize = 13.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(inkPrimary)
            }
            val pct = TextView(activity).apply {
                text = if (disp.supportsBrightness) "${(disp.brightness * 100).roundToInt()}%" else "不支持调光"
                textSize = 13f
                setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
                setTextColor(if (disp.supportsBrightness) accentAmber else inkMuted)
            }
            top.addView(name, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            top.addView(pct)
            box.addView(top, MATCH_PARENT, WRAP_CONTENT)
            if (disp.supportsBrightness) {
                val bSeek = makeVolumeSeek(disp.brightness) { value, ended ->
                    pct.text = "${(value * 100).roundToInt()}%"
                    throttledSlider(ended) {
                        SyncEngine.sendDisplayAction(targetId, "setBrightness", displayId = disp.id, value = value) { next ->
                            main.post { if (showing && System.currentTimeMillis() >= sliderLockUntilMs) displaySnap = next }
                        }
                    }
                }
                displayBrightnessBindings[disp.id] = bSeek to pct
                box.addView(bSeek, LinearLayout.LayoutParams(MATCH_PARENT, dp(48)))
            } else {
                box.addView(TextView(activity).apply {
                    text = "外接显示器若支持 DDC/CI，请在机身菜单中开启后点右上角刷新。"
                    textSize = 11.5f
                    setTextColor(inkMuted)
                    setPadding(0, dp(4), 0, 0)
                })
            }
            brightCard.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
        }

        // Safe screen & awake controls
        val safeCard = makeSectionCard("屏幕与防休眠", "即时控制息屏、点亮、防休眠与锁屏，无数据丢失风险")
        safeCard.addView(makeActionTile("熄灭显示器", "立即关闭目标电脑屏幕背光，移动鼠标或点唤醒点亮") {
            sendDisplaySimple("displayOff", "已发送息屏指令")
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6) })
        safeCard.addView(makeActionTile("唤醒屏幕", "向目标电脑发送点亮信号恢复显示") {
            sendDisplaySimple("displayWake", "已唤醒显示器")
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
        safeCard.addView(makeActionTile(
            title = if (snap.keepAwake) "防休眠常亮 · 已开启" else "防休眠常亮 · 已关闭",
            subtitle = if (snap.keepAwake) "正在阻止自动息屏与休眠，点击恢复系统默认策略" else "开启后阻止自动息屏和睡眠，下载听歌不中断",
            active = snap.keepAwake
        ) {
            SyncEngine.sendDisplayAction(targetId, "setKeepAwake", enabled = !snap.keepAwake) { next ->
                main.post {
                    if (showing) {
                        displaySnap = next
                        renderDisplayTab(next)
                        Toast.makeText(activity, if (next.keepAwake) "已开启防休眠常亮" else "已关闭防休眠常亮", Toast.LENGTH_SHORT).show()
                    }
                }
            }
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
        safeCard.addView(makeActionTile("锁定屏幕", "立即锁定电脑回到登录界面，保护桌面隐私") {
            sendDisplaySimple("lock", "已锁定目标屏幕")
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })

        // Guarded power controls
        val powerSub = if (snap.allowRemotePower) "高危操作均有二次确认；重启与关机均带 5 秒可撤回倒计时"
        else "目标电脑已在设置中关闭远程电源权限"
        val powerCard = makeSectionCard("系统电源控制（高危操作）", powerSub, danger = true)
        powerCard.addView(makeActionTile("立即睡眠", "让电脑进入低功耗睡眠状态，随时按键唤醒", danger = true) {
            confirmPower("确认让目标电脑进入睡眠？", "电脑将进入低功耗睡眠，可随时唤醒。", "sleep")
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6) })
        powerCard.addView(makeActionTile("5 秒延迟重启", "先倒计时 5 秒再重启，倒计时结束前可随时取消", danger = true) {
            confirmPower("确认重启目标电脑？", "确认后将进入 5 秒倒计时，期间点击顶部红色横幅可随时取消。", "restart")
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
        powerCard.addView(makeActionTile("5 秒延迟关机", "先倒计时 5 秒再关机，倒计时结束前可随时取消", danger = true) {
            confirmPower("确认关闭目标电脑？", "关机后无法再通过局域网唤醒。确认后将进入 5 秒倒计时，期间可随时取消。", "shutdown")
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
    }

    private fun confirmPower(title: String, msg: String, action: String) {
        AlertDialog.Builder(activity)
            .setTitle(title)
            .setMessage(msg)
            .setNegativeButton("取消", null)
            .setPositiveButton("确认执行") { _, _ ->
                SyncEngine.sendDisplayAction(targetId, action, delaySec = 5) { next ->
                    main.post {
                        if (showing) {
                            displaySnap = next
                            renderDisplayTab(next)
                            if (!next.ok && next.error.isNotEmpty()) Toast.makeText(activity, next.error, Toast.LENGTH_SHORT).show()
                        }
                    }
                }
            }
            .show()
    }

    private fun sendDisplaySimple(action: String, okToast: String) {
        SyncEngine.sendDisplayAction(targetId, action) { next ->
            main.post {
                if (showing) {
                    displaySnap = next
                    Toast.makeText(activity, if (next.ok) okToast else next.error, Toast.LENGTH_SHORT).show()
                }
            }
        }
    }

    // ==================== Task Manager Tab (Persistent Search Input + Virtual Refresh) ====================

    private fun renderProcessesTab(snap: ProcessSnapshot) {
        main.removeCallbacks(powerCountdownTick)
        toolsRoot = null
        screenRoot = null
        audioStructureKey = ""
        displayStructureKey = ""
        if (!snap.supported) {
            procRoot = null
            bodyStack.removeAllViews()
            addBanner(if (snap.error.isNotEmpty()) snap.error else snap.note, !snap.ok)
            return
        }

        if (procRoot == null) {
            bodyStack.removeAllViews()
            val root = buildProcessTabShell()
            procRoot = root
            bodyStack.addView(root, MATCH_PARENT, WRAP_CONTENT)
        }

        val bannerSlot = procBannerSlot
        if (bannerSlot != null) {
            bannerSlot.removeAllViews()
            if (!snap.ok && snap.error.isNotEmpty()) {
                bannerSlot.addView(makeBannerView(snap.error, warning = true), MATCH_PARENT, WRAP_CONTENT)
            } else if (!snap.allowRemoteProcess) {
                bannerSlot.addView(makeBannerView("只读模式：目标电脑已关闭远程结束进程与启动应用权限（仍可查看实时监控）。", warning = false), MATCH_PARENT, WRAP_CONTENT)
            }
        }

        updateProcessMetricsOnly(snap)
        rebuildProcessFilters(snap.apps.size)
        rebuildLaunchDrawer(snap)
        rebuildProcessRows(snap)
    }

    private fun buildProcessTabShell(): LinearLayout {
        val root = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }

        procBannerSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        root.addView(procBannerSlot, MATCH_PARENT, WRAP_CONTENT)

        procMetricsSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        root.addView(procMetricsSlot, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) })

        // Persistent Search + Filter Card
        val toolCard = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), dp(12), dp(14), dp(12))
            background = GradientDrawable().apply {
                setColor(bgCard)
                setStroke(dp(1), borderSubtle)
                cornerRadius = dp(16).toFloat()
            }
        }
        val searchInput = EditText(activity).apply {
            hint = "搜索进程名称或 PID（如 chrome / qqmusic）"
            setHintTextColor(inkMuted)
            setTextColor(inkPrimary)
            textSize = 14f
            setSingleLine()
            setText(procQuery)
            setPadding(dp(14), dp(10), dp(14), dp(10))
            background = GradientDrawable().apply {
                setColor(bgDeep)
                setStroke(dp(1), borderSubtle)
                cornerRadius = dp(12).toFloat()
            }
            addTextChangedListener(object : TextWatcher {
                override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
                override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
                override fun afterTextChanged(s: Editable?) {
                    procQuery = s?.toString()?.trim() ?: ""
                    main.removeCallbacks(searchDebounce)
                    main.postDelayed(searchDebounce, 280L)
                }
            })
        }
        toolCard.addView(searchInput, LinearLayout.LayoutParams(MATCH_PARENT, dp(46)).apply { bottomMargin = dp(10) })

        procFilterRow = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        val filterScroll = HorizontalScrollView(activity).apply {
            isHorizontalScrollBarEnabled = false
            addView(procFilterRow)
        }
        toolCard.addView(filterScroll, MATCH_PARENT, WRAP_CONTENT)
        root.addView(toolCard, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })

        procLaunchSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        root.addView(procLaunchSlot, MATCH_PARENT, WRAP_CONTENT)

        val listCard = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), dp(14), dp(14), dp(14))
            background = GradientDrawable().apply {
                setColor(bgCard)
                setStroke(dp(1), borderSubtle)
                cornerRadius = dp(16).toFloat()
            }
        }
        procListHeader = TextView(activity).apply {
            text = "运行中进程"
            textSize = 15.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(inkPrimary)
        }
        listCard.addView(procListHeader)
        listCard.addView(TextView(activity).apply {
            text = "「温和关闭」允许保存，「强杀」将弹出二次确认"
            textSize = 12f
            setTextColor(inkSecondary)
            setPadding(0, dp(3), 0, dp(10))
        })
        procListSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        listCard.addView(procListSlot, MATCH_PARENT, WRAP_CONTENT)
        root.addView(listCard, MATCH_PARENT, WRAP_CONTENT)
        return root
    }

    private fun updateProcessMetricsOnly(snap: ProcessSnapshot) {
        val slot = procMetricsSlot ?: return
        slot.removeAllViews()
        val m = snap.metrics
        val memPct = if (m.memTotalMb > 0) ((m.memUsedMb.toDouble() / m.memTotalMb.toDouble()) * 100.0).coerceIn(0.0, 100.0) else 0.0
        val cpuTint = when { m.cpuPct >= 80 -> dangerCoral; m.cpuPct >= 50 -> accentAmber; else -> accentSage }
        val memTint = when { memPct >= 85 -> dangerCoral; memPct >= 65 -> accentAmber; else -> accentSage }

        val row1 = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        row1.addView(makeMetricBox("处理器 CPU", String.format("%.1f%%", m.cpuPct), "共 ${m.processCount} 个进程", m.cpuPct / 100.0, cpuTint),
            LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(8) })
        row1.addView(makeMetricBox("内存 RAM", String.format("%.0f%%", memPct), String.format("%.1f / %.1f GB", m.memUsedMb / 1024.0, m.memTotalMb / 1024.0), memPct / 100.0, memTint),
            LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        slot.addView(row1, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(8) })

        val row2 = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        row2.addView(makeMetricBox("网络流量", "↓ ${formatRate(m.netRxKbps)}", "↑ ${formatRate(m.netTxKbps)}", null, accentAmber),
            LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(8) })
        row2.addView(makeMetricBox("磁盘读写", "读 ${formatRate(m.diskReadKbps)}", "写 ${formatRate(m.diskWriteKbps)}", null, accentSage),
            LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        slot.addView(row2, MATCH_PARENT, WRAP_CONTENT)
    }

    private fun makeMetricBox(title: String, value: String, sub: String, fraction: Double?, tint: Int): LinearLayout {
        val box = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(12), dp(10), dp(12), dp(10))
            background = GradientDrawable().apply {
                setColor(bgCard)
                setStroke(dp(1), borderSubtle)
                cornerRadius = dp(14).toFloat()
            }
        }
        box.addView(TextView(activity).apply { text = title; textSize = 11.5f; setTextColor(inkSecondary) })
        box.addView(TextView(activity).apply {
            text = value; textSize = 18f; setTypeface(Typeface.MONOSPACE, Typeface.BOLD); setTextColor(tint)
            setPadding(0, dp(3), 0, dp(2))
            setSingleLine()
        })
        box.addView(TextView(activity).apply { text = sub; textSize = 11f; setTextColor(inkMuted); setSingleLine(); ellipsize = TextUtils.TruncateAt.END })
        if (fraction != null) {
            val pct = (fraction.coerceIn(0.0, 1.0) * 100.0).roundToInt().coerceIn(2, 100)
            val barRow = LinearLayout(activity).apply {
                orientation = LinearLayout.HORIZONTAL
                background = GradientDrawable().apply { setColor(Color.parseColor("#28FFFFFF")); cornerRadius = dp(3).toFloat() }
            }
            val filled = View(activity).apply {
                background = GradientDrawable().apply { setColor(tint); cornerRadius = dp(3).toFloat() }
            }
            barRow.addView(filled, LinearLayout.LayoutParams(0, dp(5), pct.toFloat()))
            if (pct < 100) barRow.addView(View(activity), LinearLayout.LayoutParams(0, dp(5), (100 - pct).toFloat()))
            box.addView(barRow, LinearLayout.LayoutParams(MATCH_PARENT, dp(5)).apply { topMargin = dp(7) })
        }
        return box
    }

    private fun rebuildProcessFilters(appCount: Int) {
        val row = procFilterRow ?: return
        row.removeAllViews()

        fun addChip(label: String, active: Boolean, tint: Int, onClick: () -> Unit) {
            val btn = makePillButton(
                label = label,
                fill = if (active) Color.argb(44, Color.red(tint), Color.green(tint), Color.blue(tint)) else bgDeep,
                stroke = if (active) tint else borderSubtle,
                textColor = if (active) tint else inkSecondary
            ) { onClick() }
            btn.textSize = 12.5f
            btn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(42)).apply { marginEnd = dp(8) }
            row.addView(btn)
        }

        addChip("按 CPU", procSort == "cpu", accentAmber) { procSort = "cpu"; lastProcessRev = 0L; refreshActiveTab(renew = true) }
        addChip("按内存", procSort == "mem", accentAmber) { procSort = "mem"; lastProcessRev = 0L; refreshActiveTab(renew = true) }
        addChip("按名称", procSort == "name", accentAmber) { procSort = "name"; lastProcessRev = 0L; refreshActiveTab(renew = true) }
        addChip(if (procAppsOnly) "仅桌面应用·开" else "仅桌面应用", procAppsOnly, accentSage) {
            procAppsOnly = !procAppsOnly; lastProcessRev = 0L; refreshActiveTab(renew = true)
        }
        addChip(if (showLaunchDrawer) "收起启动($appCount)" else "启动应用($appCount)", showLaunchDrawer, accentAmber) {
            showLaunchDrawer = !showLaunchDrawer
            processSnap?.let { rebuildProcessFilters(it.apps.size); rebuildLaunchDrawer(it) }
        }
    }

    private fun rebuildLaunchDrawer(snap: ProcessSnapshot) {
        val slot = procLaunchSlot ?: return
        slot.removeAllViews()
        if (!showLaunchDrawer) return

        val card = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), dp(12), dp(14), dp(12))
            background = GradientDrawable().apply {
                setColor(bgCard)
                setStroke(dp(1), borderSubtle)
                cornerRadius = dp(16).toFloat()
            }
        }
        card.addView(TextView(activity).apply { text = "快速启动应用"; textSize = 15f; setTypeface(null, Typeface.BOLD); setTextColor(inkPrimary) })
        card.addView(TextView(activity).apply { text = "仅启动目标电脑白名单内已安装应用"; textSize = 12f; setTextColor(inkSecondary); setPadding(0, dp(2), 0, dp(8)) })

        if (snap.apps.isEmpty()) {
            card.addView(TextView(activity).apply { text = "未发现可启动的应用。"; textSize = 13f; setTextColor(inkMuted) })
        } else {
            for (app in snap.apps) {
                val tile = makeActionTile(app.name, app.subtitle) {
                    runProcessAction("launch", appId = app.id, okToast = "已启动「${app.name}」")
                }
                card.addView(tile, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
            }
        }
        slot.addView(card, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })
    }

    private fun rebuildProcessRows(snap: ProcessSnapshot) {
        val slot = procListSlot ?: return
        slot.removeAllViews()
        procListHeader?.text = "运行中进程（显示 ${snap.processes.size} / 共 ${snap.metrics.processCount}）"

        if (snap.processes.isEmpty()) {
            slot.addView(TextView(activity).apply {
                text = "没有匹配当前条件的进程，可清空搜索词或关闭「仅桌面应用」。"
                textSize = 13f
                setTextColor(inkMuted)
                setPadding(dp(4), dp(10), dp(4), dp(6))
            })
            return
        }

        val canControl = snap.allowRemoteProcess
        for (proc in snap.processes) {
            val item = LinearLayout(activity).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(12), dp(10), dp(12), dp(10))
                background = GradientDrawable().apply {
                    setColor(bgDeep)
                    setStroke(dp(1), if (proc.hasWindow) Color.parseColor("#55E99853") else borderSubtle)
                    cornerRadius = dp(12).toFloat()
                }
            }
            val top = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
            val left = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
            val badge = when {
                proc.hasWindow -> " · 桌面应用"
                proc.isProtected -> " · 系统保护"
                else -> ""
            }
            left.addView(TextView(activity).apply {
                text = proc.name
                textSize = 14f
                setTypeface(null, Typeface.BOLD)
                setTextColor(inkPrimary)
                setSingleLine()
                ellipsize = TextUtils.TruncateAt.END
            })
            left.addView(TextView(activity).apply {
                text = "PID ${proc.pid} · ${proc.threads} 线程$badge"
                textSize = 11.5f
                setTextColor(if (proc.hasWindow) accentAmber else if (proc.isProtected) accentSage else inkMuted)
            })

            val right = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.END }
            right.addView(TextView(activity).apply {
                text = String.format("CPU %.1f%%", proc.cpuPct)
                textSize = 12.5f
                setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
                setTextColor(when { proc.cpuPct >= 40 -> dangerCoral; proc.cpuPct >= 10 -> accentAmber; else -> inkSecondary })
            })
            right.addView(TextView(activity).apply {
                text = formatMemory(proc.memMb)
                textSize = 12f
                setTypeface(Typeface.MONOSPACE, Typeface.NORMAL)
                setTextColor(inkPrimary)
            })
            top.addView(left, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginEnd = dp(8) })
            top.addView(right, WRAP_CONTENT, WRAP_CONTENT)
            item.addView(top, MATCH_PARENT, WRAP_CONTENT)

            val actions = LinearLayout(activity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
            }
            if (proc.canFocus && canControl) {
                val focusBtn = makePillButton("置顶", bgCard, borderSubtle, inkPrimary) {
                    runProcessAction("focus", pid = proc.pid, okToast = "已置顶「${proc.name}」")
                }
                focusBtn.textSize = 12.5f
                focusBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(42)).apply { marginEnd = dp(8) }
                actions.addView(focusBtn)
            }
            if (proc.isProtected) {
                actions.addView(TextView(activity).apply {
                    text = "系统关键进程 · 禁止远程结束"
                    textSize = 11.5f
                    setTextColor(accentSage)
                    setPadding(dp(8), dp(6), dp(8), dp(6))
                })
            } else if (canControl) {
                if (proc.hasWindow) {
                    val closeBtn = makePillButton("温和关闭", bgCard, borderSubtle, inkPrimary) {
                        runProcessAction("close", pid = proc.pid, okToast = "已温和关闭「${proc.name}」")
                    }
                    closeBtn.textSize = 12.5f
                    closeBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(42)).apply { marginEnd = dp(8) }
                    actions.addView(closeBtn)
                }
                val killBtn = makePillButton("强杀进程", dangerSoft, dangerCoral, Color.parseColor("#FFD6D6")) {
                    AlertDialog.Builder(activity)
                        .setTitle("确认强制结束「${proc.name}」？")
                        .setMessage("进程 PID：${proc.pid}。强杀会立即终止该程序，未保存的数据将会丢失；如仅需正常退出，请优先使用「温和关闭」。")
                        .setNegativeButton("取消", null)
                        .setPositiveButton("确认强杀") { _, _ ->
                            runProcessAction("kill", pid = proc.pid, okToast = "已强制结束「${proc.name}」")
                        }
                        .show()
                }
                killBtn.textSize = 12.5f
                killBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(42))
                actions.addView(killBtn)
            }
            if (actions.childCount > 0) {
                item.addView(actions, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
            }
            slot.addView(item, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(8) })
        }
    }

    private fun runProcessAction(action: String, pid: Int = 0, appId: String = "", okToast: String) {
        SyncEngine.sendProcessAction(targetId, action, pid = pid, appId = appId) { next ->
            main.post {
                if (!showing) return@post
                Toast.makeText(activity, if (next.ok) okToast else next.error, Toast.LENGTH_SHORT).show()
                if (activeTab == "processes") {
                    lastProcessRev = 0L
                    refreshActiveTab(renew = true)
                }
            }
        }
    }

    private fun makeBannerView(text: String, warning: Boolean): TextView = TextView(activity).apply {
        this.text = text
        textSize = 13f
        setTextColor(if (warning) Color.parseColor("#FFD6D6") else inkSecondary)
        setPadding(dp(14), dp(11), dp(14), dp(11))
        background = GradientDrawable().apply {
            setColor(if (warning) dangerSoft else bgCard)
            setStroke(dp(1), if (warning) dangerCoral else borderSubtle)
            cornerRadius = dp(13).toFloat()
        }
        layoutParams = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) }
    }

    private fun formatMemory(mb: Double): String = if (mb >= 1024.0) String.format("%.2f GB", mb / 1024.0) else String.format("%.0f MB", mb)
    private fun formatRate(kbps: Double): String = if (kbps >= 1024.0) String.format("%.1f MB/s", kbps / 1024.0) else String.format("%.0f KB/s", kbps)

    private fun formatBytes(bytes: Long): String = when {
        bytes >= 1_073_741_824L -> String.format("%.2f GB", bytes / 1_073_741_824.0)
        bytes >= 1_048_576L -> String.format("%.1f MB", bytes / 1_048_576.0)
        bytes >= 1024L -> String.format("%.0f KB", bytes / 1024.0)
        else -> "$bytes B"
    }

    // ==================== Productivity Tools Tab (Clipboard + Streaming File + URL + Whitelisted Actions) ====================

    fun onFilePicked(uri: Uri) {
        if (!showing || sendingFile) return
        val name = queryDisplayName(uri)
        sendingFile = true
        toolsFileStatus?.text = "正在 64KB 流式发送：$name …"
        SyncEngine.sendFileFromUri(activity, targetId, uri, name) { res ->
            main.post {
                sendingFile = false
                if (!showing) return@post
                Toast.makeText(activity, if (res.ok) "${res.message}（${formatBytes(res.sizeBytes)}）" else res.error, Toast.LENGTH_LONG).show()
                refreshActiveTab(renew = true)
            }
        }
    }

    private fun queryDisplayName(uri: Uri): String {
        runCatching {
            activity.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) {
                    val idx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    if (idx >= 0) return c.getString(idx) ?: "received-file.bin"
                }
            }
        }
        return uri.lastPathSegment?.substringAfterLast('/')?.ifBlank { "received-file.bin" } ?: "received-file.bin"
    }

    private fun readLocalClipboard(): String {
        val cm = activity.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager ?: return ""
        val clip = cm.primaryClip ?: return ""
        if (clip.itemCount <= 0) return ""
        return clip.getItemAt(0).coerceToText(activity)?.toString() ?: ""
    }

    private fun writeLocalClipboard(text: String) {
        val cm = activity.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager ?: return
        cm.setPrimaryClip(ClipData.newPlainText("SoundIsle", text))
    }

    private fun renderToolsTab(snap: ToolsSnapshot) {
        main.removeCallbacks(powerCountdownTick)
        procRoot = null
        screenRoot = null
        audioStructureKey = ""
        displayStructureKey = ""
        if (!snap.supported) {
            toolsRoot = null
            bodyStack.removeAllViews()
            addBanner(if (snap.error.isNotEmpty()) snap.error else snap.note, !snap.ok)
            return
        }

        if (toolsRoot == null) {
            bodyStack.removeAllViews()
            val root = buildToolsTabShell()
            toolsRoot = root
            bodyStack.addView(root, MATCH_PARENT, WRAP_CONTENT)
        }

        toolsBannerSlot?.let { slot ->
            slot.removeAllViews()
            if (!snap.ok && snap.error.isNotEmpty()) {
                slot.addView(makeBannerView(snap.error, warning = true), MATCH_PARENT, WRAP_CONTENT)
            }
        }

        toolsClipPreview?.apply {
            text = snap.clipboardPreview.ifBlank { "目标设备剪贴板当前为空或非文本" }
            setTextColor(if (snap.clipboardPreview.isBlank()) inkMuted else inkPrimary)
        }

        if (!sendingFile) {
            toolsFileStatus?.text = "接收目录：${snap.receiveDir.ifBlank { "Downloads/SoundIsle" }} · 64KB 流式直写 + SHA-256 校验"
        }

        toolsRecentSlot?.let { slot ->
            slot.removeAllViews()
            if (snap.recentFiles.isNotEmpty()) {
                slot.addView(TextView(activity).apply {
                    text = "目标设备最近收到的文件"
                    textSize = 12f
                    setTypeface(null, Typeface.BOLD)
                    setTextColor(inkSecondary)
                    setPadding(0, dp(4), 0, dp(6))
                })
                for (f in snap.recentFiles.take(5)) {
                    slot.addView(TextView(activity).apply {
                        text = "${f.fileName}  ·  ${formatBytes(f.sizeBytes)}"
                        textSize = 12f
                        setTextColor(inkPrimary)
                        setSingleLine()
                        ellipsize = TextUtils.TruncateAt.END
                        setPadding(dp(11), dp(8), dp(11), dp(8))
                        background = GradientDrawable().apply {
                            setColor(bgDeep)
                            setStroke(dp(1), borderSubtle)
                            cornerRadius = dp(10).toFloat()
                        }
                    }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(6) })
                }
            }
        }

        toolsActionsSlot?.let { slot ->
            slot.removeAllViews()
            for (act in snap.actions) {
                val tile = makeActionTile(act.name, act.subtitle) {
                    SyncEngine.runQuickAction(targetId, act.id) { res ->
                        main.post {
                            if (!showing) return@post
                            Toast.makeText(activity, if (res.ok) res.message else res.error, Toast.LENGTH_SHORT).show()
                            if (act.id == "empty_clipboard") refreshActiveTab(renew = true)
                        }
                    }
                }
                slot.addView(tile, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
            }
        }
    }

    private fun buildToolsTabShell(): LinearLayout {
        val root = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }

        toolsBannerSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        root.addView(toolsBannerSlot, MATCH_PARENT, WRAP_CONTENT)

        fun cardBox(title: String, sub: String): LinearLayout {
            val card = LinearLayout(activity).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(14), dp(14), dp(14), dp(14))
                background = GradientDrawable().apply {
                    setColor(bgCard)
                    setStroke(dp(1), borderSubtle)
                    cornerRadius = dp(16).toFloat()
                }
            }
            card.addView(TextView(activity).apply { text = title; textSize = 15.5f; setTypeface(null, Typeface.BOLD); setTextColor(inkPrimary) })
            card.addView(TextView(activity).apply { text = sub; textSize = 12f; setTextColor(inkSecondary); setPadding(0, dp(3), 0, dp(10)) })
            root.addView(card, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })
            return card
        }

        // 1. Clipboard Card
        val clipCard = cardBox("跨端剪贴板快传", "一键在手机与电脑之间互传剪贴板文字，自动做 SHA-256 防回环去重")
        toolsClipPreview = TextView(activity).apply {
            text = "正在读取…"
            textSize = 13f
            setTextColor(inkPrimary)
            maxLines = 3
            ellipsize = TextUtils.TruncateAt.END
            setPadding(dp(12), dp(10), dp(12), dp(10))
            background = GradientDrawable().apply { setColor(bgDeep); setStroke(dp(1), borderSubtle); cornerRadius = dp(11).toFloat() }
        }
        clipCard.addView(toolsClipPreview, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) })

        val clipBtnRow = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        val pushBtn = makePillButton("推本机 → 电脑", accentAmberSoft, accentAmber, accentAmber) {
            val txt = readLocalClipboard()
            if (txt.isEmpty()) { Toast.makeText(activity, "手机剪贴板为空", Toast.LENGTH_SHORT).show(); return@makePillButton }
            SyncEngine.pushClipboard(targetId, txt) { res ->
                main.post {
                    if (!showing) return@post
                    Toast.makeText(activity, if (res.ok) "已推送到电脑剪贴板" else res.error, Toast.LENGTH_SHORT).show()
                    refreshActiveTab(renew = true)
                }
            }
        }
        val pullBtn = makePillButton("拉电脑 → 本机", bgDeep, borderSubtle, inkPrimary) {
            SyncEngine.fetchRemoteClipboard(targetId) { res ->
                main.post {
                    if (!showing) return@post
                    if (!res.ok) Toast.makeText(activity, res.error, Toast.LENGTH_SHORT).show()
                    else if (res.text.isEmpty()) Toast.makeText(activity, "电脑剪贴板为空", Toast.LENGTH_SHORT).show()
                    else { writeLocalClipboard(res.text); Toast.makeText(activity, "已复制电脑剪贴板到手机", Toast.LENGTH_SHORT).show() }
                }
            }
        }
        clipBtnRow.addView(pushBtn, LinearLayout.LayoutParams(0, dp(46), 1f).apply { marginEnd = dp(8) })
        clipBtnRow.addView(pullBtn, LinearLayout.LayoutParams(0, dp(46), 1f))
        clipCard.addView(clipBtnRow, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) })

        val quickRow = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        toolsClipInput = EditText(activity).apply {
            hint = "输入文字直接写入电脑剪贴板"
            setHintTextColor(inkMuted); setTextColor(inkPrimary); textSize = 13.5f; setSingleLine()
            setPadding(dp(12), dp(9), dp(12), dp(9))
            background = GradientDrawable().apply { setColor(bgDeep); setStroke(dp(1), borderSubtle); cornerRadius = dp(11).toFloat() }
        }
        val sendTxtBtn = makePillButton("发送", accentAmberSoft, accentAmber, accentAmber) {
            val txt = toolsClipInput?.text?.toString() ?: ""
            if (txt.isBlank()) return@makePillButton
            SyncEngine.pushClipboard(targetId, txt) { res ->
                main.post {
                    if (!showing) return@post
                    if (res.ok) toolsClipInput?.setText("")
                    Toast.makeText(activity, if (res.ok) "已写入电脑剪贴板" else res.error, Toast.LENGTH_SHORT).show()
                    refreshActiveTab(renew = true)
                }
            }
        }
        quickRow.addView(toolsClipInput, LinearLayout.LayoutParams(0, dp(46), 1f).apply { marginEnd = dp(8) })
        quickRow.addView(sendTxtBtn, WRAP_CONTENT, dp(46))
        clipCard.addView(quickRow, MATCH_PARENT, WRAP_CONTENT)

        // 2. Open URL Card
        val urlCard = cardBox("推送网址到电脑浏览器", "安全护栏：仅放行 http:// 与 https:// 链接")
        val urlRow = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        toolsUrlInput = EditText(activity).apply {
            hint = "输入网址，如 https://github.com"
            setHintTextColor(inkMuted); setTextColor(inkPrimary); textSize = 13.5f; setSingleLine()
            setPadding(dp(12), dp(9), dp(12), dp(9))
            background = GradientDrawable().apply { setColor(bgDeep); setStroke(dp(1), borderSubtle); cornerRadius = dp(11).toFloat() }
        }
        val openUrlBtn = makePillButton("打开", accentAmberSoft, accentAmber, accentAmber) {
            val u = toolsUrlInput?.text?.toString()?.trim() ?: ""
            if (u.isEmpty()) return@makePillButton
            SyncEngine.sendOpenUrl(targetId, u) { res ->
                main.post {
                    if (!showing) return@post
                    if (res.ok) toolsUrlInput?.setText("")
                    Toast.makeText(activity, if (res.ok) res.message else res.error, Toast.LENGTH_SHORT).show()
                }
            }
        }
        urlRow.addView(toolsUrlInput, LinearLayout.LayoutParams(0, dp(46), 1f).apply { marginEnd = dp(8) })
        urlRow.addView(openUrlBtn, WRAP_CONTENT, dp(46))
        urlCard.addView(urlRow, MATCH_PARENT, WRAP_CONTENT)

        val clipLinkBtn = makePillButton("发送手机剪贴板里的网址到电脑打开", bgDeep, borderSubtle, inkPrimary) {
            val u = readLocalClipboard().trim()
            if (!u.startsWith("http://", true) && !u.startsWith("https://", true)) {
                Toast.makeText(activity, "手机剪贴板中未检测到 http/https 网址", Toast.LENGTH_SHORT).show()
                return@makePillButton
            }
            SyncEngine.sendOpenUrl(targetId, u) { res ->
                main.post { if (showing) Toast.makeText(activity, if (res.ok) res.message else res.error, Toast.LENGTH_SHORT).show() }
            }
        }
        urlCard.addView(clipLinkBtn, LinearLayout.LayoutParams(MATCH_PARENT, dp(44)).apply { topMargin = dp(8) })

        // 3. Streaming File Card
        val fileCard = cardBox("流式快传文件（不占内存）", "64KB 分块直写目标电脑 Downloads/SoundIsle 并校验 SHA-256")
        fileCard.addView(makeActionTile("选择文件发送到目标电脑", "支持相册、文档与大文件流式传输", active = true) {
            if (!sendingFile) onRequestFilePick()
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(8) })
        toolsFileStatus = TextView(activity).apply { textSize = 11.5f; setTextColor(inkMuted) }
        fileCard.addView(toolsFileStatus, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(6) })
        toolsRecentSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        fileCard.addView(toolsRecentSlot, MATCH_PARENT, WRAP_CONTENT)

        // 4. Whitelisted Quick Actions Card
        val actCard = cardBox("本机白名单快捷指令", "仅执行目标电脑本机预设白名单项，绝无远程 Shell")
        toolsActionsSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        actCard.addView(toolsActionsSlot, MATCH_PARENT, WRAP_CONTENT)

        return root
    }

    // ==================== Phase 4 Remote Desktop Tab (On-Demand TCP 53319 + Trackpad / Direct Touch) ====================

    private fun currentScreenPreset(): Triple<Int, Int, Int> = when (screenPresetIdx) {
        0 -> Triple(960, 15, 62)
        2 -> Triple(1600, 30, 80)
        else -> Triple(1280, 24, 72)
    }

    private fun renderScreenTab() {
        main.removeCallbacks(powerCountdownTick)
        procRoot = null
        toolsRoot = null
        audioStructureKey = ""
        displayStructureKey = ""

        val peer = SyncEngine.getNearbyPeersSnapshot().firstOrNull { it.deviceId == targetId }
        val isMobileTarget = targetId == SyncEngine.deviceId || peer?.platform == "ios" || peer?.platform == "android"
        if (isMobileTarget) {
            screenRoot = null
            bodyStack.removeAllViews()
            addBanner("手机端（Android / iOS）暂不作为远程桌面被控端；请切换到局域网 Windows 或 Mac 电脑即可开启实时看屏与触控操控。", false)
            return
        }

        if (screenRoot == null) {
            bodyStack.removeAllViews()
            val root = buildScreenTabShell()
            screenRoot = root
            bodyStack.addView(root, MATCH_PARENT, WRAP_CONTENT)
        }
        updateScreenControls()
    }

    private fun computeImageContentRect(iv: ImageView): android.graphics.RectF {
        val d = iv.drawable
        if (d == null || d.intrinsicWidth <= 0 || d.intrinsicHeight <= 0) {
            return android.graphics.RectF(0f, 0f, iv.width.toFloat(), iv.height.toFloat())
        }
        val rect = android.graphics.RectF(0f, 0f, d.intrinsicWidth.toFloat(), d.intrinsicHeight.toFloat())
        iv.imageMatrix.mapRect(rect)
        rect.offset(iv.paddingLeft.toFloat(), iv.paddingTop.toFloat())
        if (rect.width() < 4f || rect.height() < 4f) {
            return android.graphics.RectF(0f, 0f, iv.width.toFloat(), iv.height.toFloat())
        }
        return rect
    }

    private fun updateCursorDotPosition() {
        val dot = screenCursorDot ?: return
        val iv = screenImageView ?: return
        if (!screenTrackpadMode || screenClient?.isConnected != true || iv.drawable == null) {
            dot.visibility = View.GONE
            return
        }
        val rect = computeImageContentRect(iv)
        val cx = rect.left + (cursorNormX * rect.width()).toFloat()
        val cy = rect.top + (cursorNormY * rect.height()).toFloat()
        val half = dp(6)
        dot.translationX = (cx - half).coerceIn(0f, (iv.width - dp(12)).coerceAtLeast(0).toFloat())
        dot.translationY = (cy - half).coerceIn(0f, (iv.height - dp(12)).coerceAtLeast(0).toFloat())
        dot.visibility = View.VISIBLE
    }

    private fun ensureScreenClient(): ScreenStreamClient {
        screenClient?.let { return it }
        val c = ScreenStreamClient(
            onFrame = { bmp, _, _, stats ->
                main.post {
                    if (!showing || activeTab != "screen") return@post
                    screenImageView?.setImageBitmap(bmp)
                    screenPlaceholder?.visibility = View.GONE
                    screenStatsText?.text = stats
                    updateCursorDotPosition()
                }
            },
            onStatus = { st ->
                main.post {
                    if (!showing || activeTab != "screen") return@post
                    screenHostStatus = st
                    screenDisplayIdx = st.activeDisplayIndex
                    screenLastError = if (st.ok) "" else st.error
                    updateScreenControls()
                }
            },
            onDisconnected = { reason ->
                main.post {
                    if (!showing || activeTab != "screen") return@post
                    if (reason.isNotBlank()) screenLastError = reason
                    screenImageView?.setImageBitmap(null)
                    screenPlaceholder?.visibility = View.VISIBLE
                    screenCursorDot?.visibility = View.GONE
                    updateScreenControls()
                }
            },
            onKeepAlive = { stats ->
                main.post {
                    if (!showing || activeTab != "screen") return@post
                    screenStatsText?.text = stats
                }
            }
        )
        screenClient = c
        return c
    }

    private fun buildScreenTabShell(): LinearLayout {
        val root = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }

        screenBannerSlot = LinearLayout(activity).apply { orientation = LinearLayout.VERTICAL }
        root.addView(screenBannerSlot, MATCH_PARENT, WRAP_CONTENT)

        val topCard = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), dp(12), dp(14), dp(12))
            background = GradientDrawable().apply { setColor(bgCard); setStroke(dp(1), borderSubtle); cornerRadius = dp(16).toFloat() }
        }
        screenStatsText = TextView(activity).apply {
            text = "未连接 · 零带宽与 CPU 占用"
            textSize = 12f
            setTypeface(Typeface.MONOSPACE, Typeface.NORMAL)
            setTextColor(inkSecondary)
            setPadding(0, 0, 0, dp(8))
        }
        topCard.addView(screenStatsText)
        screenControlRow = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        val ctrlScroll = HorizontalScrollView(activity).apply { isHorizontalScrollBarEnabled = false; addView(screenControlRow) }
        topCard.addView(ctrlScroll, MATCH_PARENT, WRAP_CONTENT)
        root.addView(topCard, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) })

        // Interactive Desktop Canvas
        val frame = FrameLayout(activity).apply {
            background = GradientDrawable().apply { setColor(Color.parseColor("#060A13")); setStroke(dp(1), borderSubtle); cornerRadius = dp(16).toFloat() }
        }
        val iv = ImageView(activity).apply {
            scaleType = ImageView.ScaleType.FIT_CENTER
        }
        var downX = 0f
        var downY = 0f
        var startNormX = 0.5
        var startNormY = 0.5
        var moved = false

        iv.setOnTouchListener { v, ev ->
            val client = screenClient
            if (client == null || !client.isConnected || v.width <= 4 || v.height <= 4) return@setOnTouchListener false
            val contentRect = computeImageContentRect(iv)
            val cw = contentRect.width().coerceAtLeast(1f).toDouble()
            val ch = contentRect.height().coerceAtLeast(1f).toDouble()
            when (ev.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    v.parent?.requestDisallowInterceptTouchEvent(true)
                    downX = ev.x; downY = ev.y
                    startNormX = cursorNormX; startNormY = cursorNormY
                    moved = false
                    if (!screenTrackpadMode) {
                        cursorNormX = ((ev.x - contentRect.left) / cw).coerceIn(0.0, 1.0)
                        cursorNormY = ((ev.y - contentRect.top) / ch).coerceIn(0.0, 1.0)
                        client.sendMouse(ScreenStreamClient.MOUSE_LEFT_DOWN, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                    }
                    true
                }
                MotionEvent.ACTION_MOVE -> {
                    if (kotlin.math.abs(ev.x - downX) > dp(4) || kotlin.math.abs(ev.y - downY) > dp(4)) moved = true
                    if (screenTrackpadMode) {
                        cursorNormX = (startNormX + (ev.x - downX) / cw * 1.4).coerceIn(0.0, 1.0)
                        cursorNormY = (startNormY + (ev.y - downY) / ch * 1.4).coerceIn(0.0, 1.0)
                    } else {
                        cursorNormX = ((ev.x - contentRect.left) / cw).coerceIn(0.0, 1.0)
                        cursorNormY = ((ev.y - contentRect.top) / ch).coerceIn(0.0, 1.0)
                    }
                    updateCursorDotPosition()
                    val now = System.currentTimeMillis()
                    if (now - lastTouchMoveMs >= 20L) {
                        lastTouchMoveMs = now
                        client.sendMouse(ScreenStreamClient.MOUSE_MOVE, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                    }
                    true
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    v.parent?.requestDisallowInterceptTouchEvent(false)
                    if (screenTrackpadMode) {
                        if (!moved) {
                            client.sendMouse(ScreenStreamClient.MOUSE_LEFT_DOWN, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                            client.sendMouse(ScreenStreamClient.MOUSE_LEFT_UP, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                        }
                    } else {
                        client.sendMouse(ScreenStreamClient.MOUSE_LEFT_UP, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                    }
                    true
                }
                else -> false
            }
        }
        screenImageView = iv
        val dot = View(activity).apply {
            background = GradientDrawable().apply {
                shape = GradientDrawable.OVAL
                setColor(accentAmber)
                setStroke(dp(1), Color.WHITE)
            }
            visibility = View.GONE
            isClickable = false
            isFocusable = false
        }
        screenCursorDot = dot
        screenPlaceholder = TextView(activity).apply {
            text = "按需远程桌面已就绪（零采集、零流量）\n点击上方「连接远程桌面」开始实时看屏与触控\n画面静止自动 0 fps · 切离页面立即断开"
            textSize = 13f
            setTextColor(inkSecondary)
            gravity = Gravity.CENTER
            setPadding(dp(18), dp(24), dp(18), dp(24))
        }
        frame.addView(iv, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        frame.addView(dot, FrameLayout.LayoutParams(dp(12), dp(12)))
        frame.addView(screenPlaceholder, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        root.addView(frame, LinearLayout.LayoutParams(MATCH_PARENT, dp(248)).apply { bottomMargin = dp(10) })

        // Mouse Assist + Shortcut + Unicode Input Card
        val ctrlCard = LinearLayout(activity).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(14), dp(12), dp(14), dp(12))
            background = GradientDrawable().apply { setColor(bgCard); setStroke(dp(1), borderSubtle); cornerRadius = dp(16).toFloat() }
        }

        fun makeRowChips(items: List<Pair<String, () -> Unit>>): HorizontalScrollView {
            val row = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
            for ((label, fn) in items) {
                val b = makePillButton(label, bgDeep, borderSubtle, inkPrimary) { fn() }
                b.textSize = 12.5f
                b.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(42)).apply { marginEnd = dp(8) }
                row.addView(b)
            }
            return HorizontalScrollView(activity).apply { isHorizontalScrollBarEnabled = false; addView(row) }
        }

        ctrlCard.addView(makeRowChips(listOf(
            "左键单击" to {
                screenClient?.sendMouse(ScreenStreamClient.MOUSE_LEFT_DOWN, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                screenClient?.sendMouse(ScreenStreamClient.MOUSE_LEFT_UP, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
            },
            "双击" to { screenClient?.sendMouse(ScreenStreamClient.MOUSE_DOUBLE_CLICK, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte()) },
            "右键菜单" to {
                screenClient?.sendMouse(ScreenStreamClient.MOUSE_RIGHT_DOWN, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
                screenClient?.sendMouse(ScreenStreamClient.MOUSE_RIGHT_UP, cursorNormX, cursorNormY, displayIndex = screenDisplayIdx.toByte())
            },
            "上滚" to { screenClient?.sendMouse(ScreenStreamClient.MOUSE_WHEEL, cursorNormX, cursorNormY, wheelDelta = 3, displayIndex = screenDisplayIdx.toByte()) },
            "下滚" to { screenClient?.sendMouse(ScreenStreamClient.MOUSE_WHEEL, cursorNormX, cursorNormY, wheelDelta = -3, displayIndex = screenDisplayIdx.toByte()) }
        )), LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(8) })

        ctrlCard.addView(makeRowChips(listOf(
            "Esc" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_ESCAPE) },
            "回车" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_RETURN) },
            "退格" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_BACKSPACE) },
            "复制" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_COPY) },
            "粘贴" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_PASTE) },
            "撤销" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_UNDO) },
            "切窗口" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_TASK_SWITCH) },
            "显示桌面" to { screenClient?.sendKey(ScreenStreamClient.KEY_TAP, 0, ScreenStreamClient.KEY_SHOW_DESKTOP) }
        )), LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(10) })

        val txtRow = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        screenTextInput = EditText(activity).apply {
            hint = "输入中文、英文或符号键入电脑"
            setHintTextColor(inkMuted); setTextColor(inkPrimary); textSize = 13.5f; setSingleLine()
            setPadding(dp(12), dp(9), dp(12), dp(9))
            background = GradientDrawable().apply { setColor(bgDeep); setStroke(dp(1), borderSubtle); cornerRadius = dp(11).toFloat() }
        }
        val sendTxt = makePillButton("输入", accentAmberSoft, accentAmber, accentAmber) {
            val txt = screenTextInput?.text?.toString() ?: ""
            if (txt.isEmpty()) return@makePillButton
            val c = screenClient
            if (c == null || !c.isConnected) { Toast.makeText(activity, "请先连接远程桌面", Toast.LENGTH_SHORT).show(); return@makePillButton }
            c.sendText(txt)
            screenTextInput?.setText("")
        }
        txtRow.addView(screenTextInput, LinearLayout.LayoutParams(0, dp(46), 1f).apply { marginEnd = dp(8) })
        txtRow.addView(sendTxt, WRAP_CONTENT, dp(46))
        ctrlCard.addView(txtRow, MATCH_PARENT, WRAP_CONTENT)

        root.addView(ctrlCard, MATCH_PARENT, WRAP_CONTENT)
        return root
    }

    private fun updateScreenControls() {
        val row = screenControlRow ?: return
        row.removeAllViews()
        val connected = screenClient?.isConnected == true
        val connecting = screenClient?.isConnecting == true

        screenBannerSlot?.let { slot ->
            slot.removeAllViews()
            if (screenLastError.isNotBlank()) {
                slot.addView(makeBannerView(screenLastError, warning = true), MATCH_PARENT, WRAP_CONTENT)
            } else if (connected && screenHostStatus != null && screenHostStatus!!.note.isNotBlank()) {
                slot.addView(makeBannerView(screenHostStatus!!.note, warning = !screenHostStatus!!.inputAllowed), MATCH_PARENT, WRAP_CONTENT)
            }
        }
        if (!connected && !connecting) screenStatsText?.text = "未连接 · 零带宽与 CPU 占用"

        val connBtn = makePillButton(
            label = when {
                connected -> "断开连接"
                connecting -> "正在连接…"
                else -> "连接远程桌面"
            },
            fill = if (connected) dangerSoft else accentAmberSoft,
            stroke = if (connected) dangerCoral else accentAmber,
            textColor = if (connected) Color.parseColor("#FFD6D6") else accentAmber
        ) {
            if (screenClient?.isConnected == true || screenClient?.isConnecting == true) {
                screenLastError = ""
                screenClient?.disconnect()
                updateScreenControls()
            } else {
                val ep = SyncEngine.resolveStreamEndpoint(targetId)
                if (ep == null) {
                    screenLastError = "设备离线或未获取到局域网地址"
                    updateScreenControls()
                    return@makePillButton
                }
                screenLastError = ""
                screenStatsText?.text = "正在连接 ${ep.first}:${ep.second} …"
                val (w, fps, q) = currentScreenPreset()
                ensureScreenClient().connect(ep.first, ep.second, screenDisplayIdx, w, fps, q)
                updateScreenControls()
            }
        }
        connBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) }
        row.addView(connBtn)

        val presets = listOf("流畅 960p", "均衡 1280p", "清晰 1600p")
        presets.forEachIndexed { idx, label ->
            val on = screenPresetIdx == idx
            val b = makePillButton(label, if (on) accentAmberSoft else bgDeep, if (on) accentAmber else borderSubtle, if (on) accentAmber else inkSecondary) {
                screenPresetIdx = idx
                updateScreenControls()
                if (screenClient?.isConnected == true) {
                    val (w, fps, q) = currentScreenPreset()
                    screenClient?.reconfig(screenDisplayIdx, w, fps, q)
                }
            }
            b.textSize = 12.5f
            b.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) }
            row.addView(b)
        }

        val modeBtn = makePillButton(
            label = if (screenTrackpadMode) "触控板模式" else "直触模式",
            fill = if (screenTrackpadMode) Color.argb(44, 143, 207, 179) else bgDeep,
            stroke = if (screenTrackpadMode) accentSage else borderSubtle,
            textColor = if (screenTrackpadMode) accentSage else inkSecondary
        ) {
            screenTrackpadMode = !screenTrackpadMode
            updateCursorDotPosition()
            updateScreenControls()
            Toast.makeText(activity, if (screenTrackpadMode) "触控板模式：滑动移指针，轻点左键" else "直触模式：点击即定位并左键", Toast.LENGTH_SHORT).show()
        }
        modeBtn.textSize = 12.5f
        modeBtn.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) }
        row.addView(modeBtn)

        val displays = screenHostStatus?.displays ?: emptyList()
        if (connected && displays.size > 1) {
            for (d in displays) {
                val on = d.index == screenDisplayIdx
                val db = makePillButton(d.name, if (on) Color.argb(44, 143, 207, 179) else bgDeep, if (on) accentSage else borderSubtle, if (on) accentSage else inkSecondary) {
                    screenDisplayIdx = d.index
                    updateScreenControls()
                    val (w, fps, q) = currentScreenPreset()
                    screenClient?.reconfig(d.index, w, fps, q)
                }
                db.textSize = 12.5f
                db.layoutParams = LinearLayout.LayoutParams(WRAP_CONTENT, dp(44)).apply { marginEnd = dp(8) }
                row.addView(db)
            }
        }
    }

    private fun makeVolumeSeek(initial: Double, onChange: (Double, Boolean) -> Unit): SeekBar {
        return SeekBar(activity).apply {
            max = 100
            progress = (initial.coerceIn(0.0, 1.0) * 100).roundToInt()
            progressTintList = ColorStateList.valueOf(accentAmber)
            thumbTintList = ColorStateList.valueOf(accentAmber)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onStartTrackingTouch(sb: SeekBar) {
                    sliderLockUntilMs = System.currentTimeMillis() + 2000
                }
                override fun onProgressChanged(sb: SeekBar, p: Int, fromUser: Boolean) {
                    if (fromUser) onChange(p / 100.0, false)
                }
                override fun onStopTrackingTouch(sb: SeekBar) {
                    onChange(sb.progress / 100.0, true)
                }
            })
        }
    }

    private fun throttledSlider(ended: Boolean, work: () -> Unit) {
        val now = System.currentTimeMillis()
        sliderLockUntilMs = now + if (ended) 450L else 1200L
        if (ended || now - lastSliderSentMs >= 45L) {
            lastSliderSentMs = now
            work()
        }
    }

    private fun addBanner(text: String, warning: Boolean) {
        bodyStack.addView(TextView(activity).apply {
            this.text = text
            textSize = 13.5f
            setTextColor(if (warning) Color.parseColor("#FFD6D6") else inkSecondary)
            setPadding(dp(14), dp(12), dp(14), dp(12))
            background = GradientDrawable().apply {
                setColor(if (warning) dangerSoft else bgCard)
                setStroke(dp(1), if (warning) dangerCoral else borderSubtle)
                cornerRadius = dp(13).toFloat()
            }
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })
    }
}
