package com.local.lanmediacontroller.ui

import android.app.Activity
import android.app.AlertDialog
import android.app.Dialog
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.os.Handler
import android.os.Looper
import android.text.TextUtils
import android.view.Gravity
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
    private val onDismissed: () -> Unit
) {
    private val main = Handler(Looper.getMainLooper())
    private var dialog: Dialog? = null
    private var targetId: String = initialDeviceId
    private var activeTab: String = "audio"
    private var audioSnap: AudioSnapshot? = null
    private var displaySnap: DisplayPowerSnapshot? = null
    private var sliderLockUntilMs: Long = 0L
    private var lastSliderSentMs: Long = 0L
    private var showing = false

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
            main.postDelayed(this, 3000)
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

        // Tabs
        tabBar = LinearLayout(activity).apply { orientation = LinearLayout.HORIZONTAL }
        root.addView(tabBar, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = dp(12) })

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
        addTab("audio", "音频与混音")
        addTab("display", "屏幕与电源")
    }

    private fun addTab(id: String, title: String) {
        val active = activeTab == id
        val btn = makePillButton(
            label = title,
            fill = if (active) bgCard else bgDeep,
            stroke = if (active) accentAmber else borderSubtle,
            textColor = if (active) accentAmber else inkSecondary
        ) {
            if (activeTab == id) return@makePillButton
            activeTab = id
            rebuildTabs()
            renderLoading()
            refreshActiveTab(renew = true)
        }
        btn.layoutParams = LinearLayout.LayoutParams(0, dp(46), 1f).apply {
            if (id == "audio") marginEnd = dp(8)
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

    private fun renderAudioTab(snap: AudioSnapshot) {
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
                box.addView(bottom, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(4) })
                mixerCard.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(8) })
            }
        }
    }

    private fun renderDisplayTab(snap: DisplayPowerSnapshot) {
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
            bodyStack.addView(cancelBanner, LinearLayout.LayoutParams(MATCH_PARENT, dp(52)).apply { bottomMargin = dp(12) })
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
