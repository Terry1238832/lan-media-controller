package com.local.lanmediacontroller

import android.animation.Animator
import android.animation.AnimatorListenerAdapter
import android.animation.ValueAnimator
import android.app.Activity
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.text.TextUtils
import android.view.Choreographer
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.animation.DecelerateInterpolator
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import com.local.lanmediacontroller.ui.MiniTurntableEmblemView
import com.local.lanmediacontroller.ui.OpticalTheme
import com.local.lanmediacontroller.ui.TurntableView
import com.local.lanmediacontroller.ui.VectorGlyph
import com.local.lanmediacontroller.ui.VectorIconView
import com.local.lanmediacontroller.ui.VernierDeckScrubber
import kotlin.math.max
import kotlin.math.min

class MainActivity : Activity() {
    private val mainHandler = Handler(Looper.getMainLooper())
    private val cards = LinkedHashMap<String, PlayerDeckHolder>()

    private lateinit var headerTitleText: TextView
    private lateinit var lanSummaryText: TextView
    private lateinit var scanBtnWrap: FrameLayout
    private lateinit var scanIcon: VectorIconView
    private lateinit var settingsBtnWrap: FrameLayout
    private lateinit var settingsIcon: VectorIconView
    private lateinit var permissionBanner: LinearLayout
    private lateinit var preferencesDrawer: LinearLayout
    private lateinit var deviceNameEdit: EditText
    private lateinit var autoStartSwitch: Switch
    private lateinit var manualIpEdit: EditText
    private lateinit var playersContainer: LinearLayout

    private var isForegroundResumed = false
    private var hasFocus = true
    private var isVisualsSuspended = false
    private var choreographerRunning = false
    private var lastFrameNanos = 0L
    private var scanAngleDeg = 0f
    private var drawerOpen = false
    private var drawerAnimator: ValueAnimator? = null

    private val syncListener: () -> Unit = {
        mainHandler.post {
            if (!isVisualsSuspended) refreshUI()
        }
    }

    private val ticker = object : Runnable {
        override fun run() {
            if (isVisualsSuspended) return
            val now = System.currentTimeMillis()
            val snap = !isAnimationActive()
            for (card in cards.values) card.tickTimeline(now, snap)
            val delayMs = if (cards.values.any { it.needsContinuousFrames() }) 250L else 1000L
            mainHandler.postDelayed(this, delayMs)
        }
    }

    private val frameCallback = object : Choreographer.FrameCallback {
        override fun doFrame(frameTimeNanos: Long) {
            if (!isAnimationActive() || isVisualsSuspended) {
                choreographerRunning = false
                return
            }
            val dt = if (lastFrameNanos == 0L) 0.016 else ((frameTimeNanos - lastFrameNanos) / 1_000_000_000.0).coerceIn(0.001, 0.05)
            lastFrameNanos = frameTimeNanos
            val timeSec = frameTimeNanos / 1_000_000_000.0

            if (SyncEngine.isScanning) {
                scanAngleDeg = (scanAngleDeg + (dt * 300.0).toFloat()) % 360f
                scanIcon.rotation = scanAngleDeg
            } else if (scanAngleDeg > 0.5f) {
                scanAngleDeg = 0f
                scanIcon.rotation = 0f
            }

            var needsMoreFrames = SyncEngine.isScanning
            for (card in cards.values) {
                if (card.stepForegroundFrame(timeSec, dt)) {
                    needsMoreFrames = true
                }
            }

            if (needsMoreFrames && isAnimationActive()) {
                Choreographer.getInstance().postFrameCallback(this)
            } else {
                choreographerRunning = false
            }
        }
    }

    private fun isAnimationActive(): Boolean = isForegroundResumed && hasFocus && !isVisualsSuspended

    private fun syncChoreographer() {
        val shouldAnimate = isAnimationActive() && (SyncEngine.isScanning || cards.values.any { it.needsContinuousFrames() })
        if (shouldAnimate && !choreographerRunning) {
            choreographerRunning = true
            lastFrameNanos = 0L
            Choreographer.getInstance().postFrameCallback(frameCallback)
        } else if (!shouldAnimate && choreographerRunning) {
            Choreographer.getInstance().removeFrameCallback(frameCallback)
            choreographerRunning = false
            scanIcon.rotation = 0f
            scanAngleDeg = 0f
        }
    }

    private fun dp(v: Int): Int = OpticalTheme.dp(this, v)
    private fun dpf(v: Float): Float = OpticalTheme.dpf(this, v)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O_MR1) {
            @Suppress("DEPRECATION")
            window.decorView.systemUiVisibility =
                window.decorView.systemUiVisibility or
                View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or
                View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
        }

        val svcIntent = Intent(this, LanSyncService::class.java)
        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) startForegroundService(svcIntent)
            else startService(svcIntent)
        } catch (_: Exception) {}
        SyncEngine.start(applicationContext)

        buildLayout()
        deviceNameEdit.setText(SyncEngine.deviceName)
        autoStartSwitch.isChecked = SyncEngine.isAutoStartEnabled(this)
    }

    override fun onStart() {
        super.onStart()
        isVisualsSuspended = false
        SyncEngine.addListener(syncListener)
        refreshUI()
    }

    override fun onResume() {
        super.onResume()
        isForegroundResumed = true
        isVisualsSuspended = false
        AndroidMediaController.tryBindSessions(applicationContext)
        refreshUI()
        mainHandler.removeCallbacks(ticker)
        mainHandler.postDelayed(ticker, 500)
        syncChoreographer()
    }

    override fun onPause() {
        isForegroundResumed = false
        drawerAnimator?.cancel()
        Choreographer.getInstance().removeFrameCallback(frameCallback)
        choreographerRunning = false
        mainHandler.removeCallbacks(ticker)
        scanIcon.rotation = 0f
        scanAngleDeg = 0f
        super.onPause()
    }

    override fun onStop() {
        isVisualsSuspended = true
        SyncEngine.removeListener(syncListener)
        Choreographer.getInstance().removeFrameCallback(frameCallback)
        choreographerRunning = false
        mainHandler.removeCallbacks(ticker)
        playersContainer.removeAllViews()
        cards.clear()
        super.onStop()
    }

    override fun onWindowFocusChanged(hasWindowFocus: Boolean) {
        super.onWindowFocusChanged(hasWindowFocus)
        hasFocus = hasWindowFocus
        syncChoreographer()
    }

    override fun onDestroy() {
        SyncEngine.removeListener(syncListener)
        Choreographer.getInstance().removeFrameCallback(frameCallback)
        mainHandler.removeCallbacks(ticker)
        super.onDestroy()
    }

    private fun buildLayout() {
        val scroll = ScrollView(this).apply {
            setBackgroundColor(Color.parseColor(OpticalTheme.STAGE_BG))
            isFillViewport = true
        }
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(18), dp(18), dp(28))
        }
        scroll.addView(root)

        // Slim Listening Room Header
        val header = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(16)
            }
        }

        header.addView(MiniTurntableEmblemView(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(36), dp(36)).apply { marginEnd = dp(12) }
        })

        val titleCol = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        headerTitleText = TextView(this).apply {
            text = "Listening Room"
            textSize = 16.5f
            setTypeface(Typeface.SERIF, Typeface.BOLD)
            setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
        }
        val subRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                topMargin = dp(2)
            }
        }
        subRow.addView(View(this).apply {
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.SAGE, 3f)
            layoutParams = LinearLayout.LayoutParams(dp(6), dp(6)).apply { marginEnd = dp(6) }
        })
        lanSummaryText = TextView(this).apply {
            text = "正在检测局域网..."
            textSize = 11.5f
            setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
        }
        subRow.addView(lanSummaryText)
        titleCol.addView(headerTitleText)
        titleCol.addView(subRow)
        header.addView(titleCol)

        // Dead-Center Symmetric Refresh Circular Keycap
        scanIcon = VectorIconView(this, VectorGlyph.SCAN)
        scanBtnWrap = FrameLayout(this).apply {
            background = OpticalTheme.circularKeycapDrawable(this@MainActivity, false)
            layoutParams = LinearLayout.LayoutParams(dp(38), dp(40)).apply { marginEnd = dp(8) }
            addView(scanIcon, FrameLayout.LayoutParams(dp(16), dp(16), Gravity.CENTER).apply { bottomMargin = dp(1) })
            OpticalTheme.attachKeycapPress(this)
            setOnClickListener {
                SyncEngine.scanNearbyDevices()
                syncChoreographer()
            }
        }
        header.addView(scanBtnWrap)

        // Centered Sliders Drawer Toggle Circular Keycap
        settingsIcon = VectorIconView(this, VectorGlyph.SLIDERS)
        settingsBtnWrap = FrameLayout(this).apply {
            background = OpticalTheme.circularKeycapDrawable(this@MainActivity, false)
            layoutParams = LinearLayout.LayoutParams(dp(38), dp(40))
            addView(settingsIcon, FrameLayout.LayoutParams(dp(16), dp(16), Gravity.CENTER).apply { bottomMargin = dp(1) })
            OpticalTheme.attachKeycapPress(this)
            setOnClickListener {
                togglePreferencesDrawer()
            }
        }
        header.addView(settingsBtnWrap)
        root.addView(header)

        // Notification Listener Permission Banner
        permissionBanner = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(14), dp(11), dp(12), dp(11))
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.DECK_TOP, 16f, OpticalTheme.ACTIVE_HAIRLINE)
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(14)
            }
            addView(TextView(context).apply {
                text = "授权“通知使用权”以读取 QQ音乐/网易云 歌名与进度"
                textSize = 12f
                setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(8) }
            })
            addView(Button(context).apply {
                text = "去开启"
                textSize = 12f
                isAllCaps = false
                stateListAnimator = null
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.WHITE)
                background = OpticalTheme.heroKeycapDrawable(this@MainActivity, true, 10f)
                setPadding(dp(12), dp(5), dp(12), dp(7))
                minHeight = dp(36)
                minimumHeight = dp(36)
                setOnClickListener {
                    try { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) } catch (_: Exception) {}
                }
            })
        }
        root.addView(permissionBanner)

        // Collapsible Warm Linen Preferences Drawer
        preferencesDrawer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            visibility = View.GONE
            setPadding(dp(18), dp(16), dp(18), dp(16))
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.DECK_TOP, 18f, OpticalTheme.HAIRLINE)
            elevation = dpf(2f)
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(16)
            }
        }

        preferencesDrawer.addView(TextView(this).apply {
            text = "本机名称"
            textSize = 11.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(7)
            }
        })

        val nameRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(14)
            }
        }
        deviceNameEdit = EditText(this).apply {
            hint = "输入设备名称"
            setHintTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
            setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
            textSize = 13.5f
            isSingleLine = true
            setPadding(dp(12), dp(9), dp(12), dp(9))
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.RECESSED_WELL, 11f, OpticalTheme.HAIRLINE)
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(8) }
        }
        val saveBtn = Button(this).apply {
            text = "保存"
            textSize = 12.5f
            isAllCaps = false
            stateListAnimator = null
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
            background = OpticalTheme.oatKeycapDrawable(this@MainActivity, 11f)
            setPadding(dp(16), dp(5), dp(16), dp(7))
            minHeight = dp(40)
            minimumHeight = dp(40)
            OpticalTheme.attachKeycapPress(this)
            setOnClickListener {
                SyncEngine.saveDeviceName(deviceNameEdit.text.toString())
                Toast.makeText(this@MainActivity, "已保存名称", Toast.LENGTH_SHORT).show()
            }
        }
        nameRow.addView(deviceNameEdit)
        nameRow.addView(saveBtn)
        preferencesDrawer.addView(nameRow)

        preferencesDrawer.addView(View(this).apply {
            setBackgroundColor(Color.parseColor("#EAE3D6"))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1)).apply { bottomMargin = dp(12) }
        })

        autoStartSwitch = Switch(this).apply {
            text = "开机自启（后台零动画渲染）"
            textSize = 12.5f
            setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
            thumbTintList = ColorStateList.valueOf(Color.parseColor("#FFFDF8"))
            trackTintList = ColorStateList(
                arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf()),
                intArrayOf(Color.parseColor(OpticalTheme.TERRACOTTA), Color.parseColor("#D6CEC0"))
            )
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(12)
            }
            setOnCheckedChangeListener { _, checked ->
                SyncEngine.setAutoStartEnabled(this@MainActivity, checked)
            }
        }
        preferencesDrawer.addView(autoStartSwitch)

        preferencesDrawer.addView(View(this).apply {
            setBackgroundColor(Color.parseColor("#EAE3D6"))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1)).apply { bottomMargin = dp(12) }
        })

        preferencesDrawer.addView(TextView(this).apply {
            text = "手动直连同局域网 IP"
            textSize = 11.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(7)
            }
        })

        val ipRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        manualIpEdit = EditText(this).apply {
            hint = "例如 10.0.0.206"
            setHintTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
            setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
            textSize = 13f
            typeface = Typeface.MONOSPACE
            isSingleLine = true
            setPadding(dp(12), dp(9), dp(12), dp(9))
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.RECESSED_WELL, 11f, OpticalTheme.HAIRLINE)
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(8) }
        }
        val connectIpBtn = Button(this).apply {
            text = "直连"
            textSize = 12.5f
            isAllCaps = false
            stateListAnimator = null
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.WHITE)
            background = OpticalTheme.heroKeycapDrawable(this@MainActivity, true, 11f)
            setPadding(dp(16), dp(5), dp(16), dp(7))
            minHeight = dp(40)
            minimumHeight = dp(40)
            OpticalTheme.attachKeycapPress(this)
            setOnClickListener {
                val target = manualIpEdit.text.toString()
                SyncEngine.connectManualIp(target) { ok ->
                    mainHandler.post {
                        Toast.makeText(this@MainActivity, if (ok) "已直连设备" else "该 IP 未响应", Toast.LENGTH_SHORT).show()
                        if (ok) manualIpEdit.setText("")
                    }
                }
            }
        }
        ipRow.addView(manualIpEdit)
        ipRow.addView(connectIpBtn)
        preferencesDrawer.addView(ipRow)
        root.addView(preferencesDrawer)

        playersContainer = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        root.addView(playersContainer)

        setContentView(scroll)
    }

    private fun togglePreferencesDrawer() {
        drawerOpen = !drawerOpen
        settingsBtnWrap.background = OpticalTheme.circularKeycapDrawable(this, drawerOpen)
        settingsIcon.setTint(Color.parseColor(if (drawerOpen) OpticalTheme.TERRACOTTA else OpticalTheme.INK_PRIMARY))

        drawerAnimator?.cancel()
        val widthSpec = View.MeasureSpec.makeMeasureSpec(
            max(1, (preferencesDrawer.parent as? View)?.width?.minus(dp(36)) ?: resources.displayMetrics.widthPixels - dp(36)),
            View.MeasureSpec.EXACTLY
        )
        val heightSpec = View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED)
        preferencesDrawer.measure(widthSpec, heightSpec)
        val targetH = max(1, preferencesDrawer.measuredHeight)

        if (drawerOpen) {
            val startH = if (preferencesDrawer.visibility == View.VISIBLE) max(0, preferencesDrawer.height) else 0
            preferencesDrawer.visibility = View.VISIBLE
            preferencesDrawer.layoutParams.height = startH
            preferencesDrawer.alpha = startH.toFloat() / targetH
            preferencesDrawer.translationY = -dpf(8f) * (1f - startH.toFloat() / targetH)
            preferencesDrawer.requestLayout()

            drawerAnimator = ValueAnimator.ofInt(startH, targetH).apply {
                duration = 250L
                interpolator = DecelerateInterpolator(2.4f)
                addUpdateListener { anim ->
                    val h = anim.animatedValue as Int
                    val p = (h.toFloat() / targetH).coerceIn(0f, 1f)
                    preferencesDrawer.layoutParams.height = h
                    preferencesDrawer.alpha = p
                    preferencesDrawer.translationY = -dpf(8f) * (1f - p)
                    preferencesDrawer.requestLayout()
                }
                addListener(object : AnimatorListenerAdapter() {
                    override fun onAnimationEnd(animation: Animator) {
                        if (drawerOpen) {
                            preferencesDrawer.layoutParams.height = ViewGroup.LayoutParams.WRAP_CONTENT
                            preferencesDrawer.alpha = 1f
                            preferencesDrawer.translationY = 0f
                            preferencesDrawer.requestLayout()
                        }
                    }
                })
                start()
            }
        } else {
            val startH = max(0, preferencesDrawer.height)
            drawerAnimator = ValueAnimator.ofInt(startH, 0).apply {
                duration = 200L
                interpolator = DecelerateInterpolator(2.2f)
                addUpdateListener { anim ->
                    val h = anim.animatedValue as Int
                    val p = if (targetH > 0) (h.toFloat() / targetH).coerceIn(0f, 1f) else 0f
                    preferencesDrawer.layoutParams.height = h
                    preferencesDrawer.alpha = p
                    preferencesDrawer.translationY = -dpf(8f) * (1f - p)
                    preferencesDrawer.requestLayout()
                }
                addListener(object : AnimatorListenerAdapter() {
                    override fun onAnimationEnd(animation: Animator) {
                        if (!drawerOpen) {
                            preferencesDrawer.visibility = View.GONE
                            preferencesDrawer.layoutParams.height = ViewGroup.LayoutParams.WRAP_CONTENT
                        }
                    }
                })
                start()
            }
        }
    }

    private fun refreshUI() {
        if (isVisualsSuspended) return

        val peers = SyncEngine.getNearbyPeersSnapshot()
        headerTitleText.text = SyncEngine.deviceName
        lanSummaryText.text = if (peers.isNotEmpty()) {
            "${SyncEngine.displayedLanName}  ·  ${1 + peers.size} 台在线"
        } else {
            "${SyncEngine.displayedLanName}  ·  仅本机"
        }

        permissionBanner.visibility = if (AndroidMediaController.isNotificationAccessGranted(this)) View.GONE else View.VISIBLE

        scanBtnWrap.background = OpticalTheme.circularKeycapDrawable(this, SyncEngine.isScanning)
        scanIcon.setTint(Color.parseColor(if (SyncEngine.isScanning) OpticalTheme.TERRACOTTA else OpticalTheme.INK_PRIMARY))

        val desired = ArrayList<CardData>()
        desired.add(CardData(SyncEngine.deviceId, SyncEngine.deviceName, "android", "本机", SyncEngine.localPlayer, SyncEngine.localSources))
        for (p in peers) {
            desired.add(CardData(p.deviceId, p.alias, p.platform, p.ip.ifBlank { "局域网" }, p.player, p.sources))
        }

        val desiredIds = desired.map { it.id }.toSet()
        val toRemove = cards.keys.filter { it !in desiredIds }
        for (id in toRemove) {
            cards.remove(id)?.let { playersContainer.removeView(it.root) }
        }

        val now = System.currentTimeMillis()
        val snap = !isAnimationActive()
        for (item in desired) {
            val holder = cards.getOrPut(item.id) {
                val created = PlayerDeckHolder(item.id)
                playersContainer.addView(created.root)
                created
            }
            holder.update(item, now, snap)
        }
        syncChoreographer()
    }

    private data class CardData(
        val id: String,
        val name: String,
        val platform: String,
        val subTag: String,
        val player: PlayerState,
        val sources: List<PlayerState>
    )

    private inner class PlayerDeckHolder(private val targetId: String) {
        val root: LinearLayout
        private val sourceBarScroll: HorizontalScrollView
        private val sourceBarRow: LinearLayout
        private val turntable: TurntableView
        private val liveDot: View
        private val metaLeftText: TextView
        private val appLabelText: TextView
        private val titleText: TextView
        private val artistText: TextView
        private val scrubber: VernierDeckScrubber
        private val posText: TextView
        private val durText: TextView
        private val toggleWrap: LinearLayout
        private val toggleIcon: VectorIconView
        private val toggleText: TextView

        private var lastItem: CardData? = null
        private var lastSources: List<PlayerState> = emptyList()
        private var lastPlayer = PlayerState()
        private var selectedSourceId: String? = null
        private var lastSourceBarSig: String = ""
        private var lastDisplayedPosSec: Long = -1L
        private var lastDisplayedDurSec: Long = -1L

        init {
            root = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(18), dp(17), dp(18), dp(18))
                background = OpticalTheme.deckSurfaceDrawable(this@MainActivity, false)
                elevation = dpf(2.5f)
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(15)
                }
            }

            // Option 1: Recessed Oat-Linen In-Card Source Switcher (shown ONLY when >= 2 active sources)
            sourceBarRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                setPadding(dp(3), dp(3), dp(3), dp(3))
            }
            sourceBarScroll = HorizontalScrollView(this@MainActivity).apply {
                isHorizontalScrollBarEnabled = false
                visibility = View.GONE
                background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.RECESSED_WELL, 11f, OpticalTheme.HAIRLINE)
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(13)
                }
                addView(sourceBarRow)
            }
            root.addView(sourceBarScroll)

            // Hero Row: Live Turntable Platter + Editorial Serif Track Typography
            val heroRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(14)
                }
            }

            turntable = TurntableView(this@MainActivity).apply {
                layoutParams = LinearLayout.LayoutParams(dp(74), dp(68)).apply { marginEnd = dp(13) }
            }

            val infoCol = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            }

            val metaRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(6)
                }
            }
            liveDot = View(this@MainActivity).apply {
                background = OpticalTheme.roundedBg(this@MainActivity, "#A39B8F", 3f)
                layoutParams = LinearLayout.LayoutParams(dp(6), dp(6)).apply { marginEnd = dp(7) }
            }
            metaLeftText = TextView(this@MainActivity).apply {
                textSize = 10.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(6) }
            }
            appLabelText = TextView(this@MainActivity).apply {
                textSize = 10.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
                maxLines = 1
            }
            metaRow.addView(liveDot)
            metaRow.addView(metaLeftText)
            metaRow.addView(appLabelText)

            titleText = TextView(this@MainActivity).apply {
                textSize = 18.5f
                setTypeface(Typeface.SERIF, Typeface.BOLD)
                setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
            }
            artistText = TextView(this@MainActivity).apply {
                textSize = 12.5f
                setTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    topMargin = dp(3)
                }
            }
            infoCol.addView(metaRow)
            infoCol.addView(titleText)
            infoCol.addView(artistText)

            heroRow.addView(turntable)
            heroRow.addView(infoCol)
            root.addView(heroRow)

            // Control 1: Warm Terracotta Vernier Tape Scrubber
            scrubber = VernierDeckScrubber(
                this@MainActivity,
                onPreview = { sec ->
                    lastDisplayedPosSec = -1L
                    posText.text = FormatUtil.formatSeconds(sec)
                    posText.setTextColor(Color.parseColor(OpticalTheme.TERRACOTTA))
                    syncChoreographer()
                },
                onCommit = { sec ->
                    SyncEngine.sendCommand(targetId, "seek", sec, lastPlayer.sourceId.ifEmpty { lastPlayer.effectiveSourceId })
                    syncChoreographer()
                }
            ).apply {
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(2)
                }
            }
            root.addView(scrubber)

            val timeRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(14)
                    marginStart = dp(2)
                    marginEnd = dp(2)
                }
            }
            posText = TextView(this@MainActivity).apply {
                textSize = 11.5f
                fontFeatureSettings = "tnum"
                setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
                setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            }
            durText = TextView(this@MainActivity).apply {
                textSize = 11.5f
                fontFeatureSettings = "tnum"
                typeface = Typeface.MONOSPACE
                setTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
            }
            timeRow.addView(posText)
            timeRow.addView(durText)
            root.addView(timeRow)

            // Controls 2, 3, 4: Tactile 3D Keycaps
            val btnRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
            }

            val prevWrap = buildOatKeycapButton(VectorGlyph.PREV, "上一章", iconFirst = true) {
                SyncEngine.sendCommand(targetId, "prev", 0.0, lastPlayer.sourceId.ifEmpty { lastPlayer.effectiveSourceId })
            }.apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(45), 1f).apply { marginEnd = dp(9) }
            }

            toggleIcon = VectorIconView(this@MainActivity, VectorGlyph.PLAY, Color.parseColor("#FFFDF8")).apply {
                layoutParams = LinearLayout.LayoutParams(dp(14), dp(14)).apply { marginEnd = dp(7) }
            }
            toggleText = TextView(this@MainActivity).apply {
                text = "播放"
                textSize = 13.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#FFFDF8"))
            }
            toggleWrap = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER
                setPadding(0, 0, 0, dp(2))
                background = OpticalTheme.heroKeycapDrawable(this@MainActivity, false)
                layoutParams = LinearLayout.LayoutParams(0, dp(45), 1.24f).apply { marginEnd = dp(9) }
                addView(toggleIcon)
                addView(toggleText)
                OpticalTheme.attachKeycapPress(this)
                setOnClickListener { SyncEngine.sendCommand(targetId, if (lastPlayer.isPlaying) "pause" else "play", 0.0, lastPlayer.sourceId.ifEmpty { lastPlayer.effectiveSourceId }) }
            }

            val nextWrap = buildOatKeycapButton(VectorGlyph.NEXT, "下一章", iconFirst = false) {
                SyncEngine.sendCommand(targetId, "next", 0.0, lastPlayer.sourceId.ifEmpty { lastPlayer.effectiveSourceId })
            }.apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(45), 1f)
            }

            btnRow.addView(prevWrap)
            btnRow.addView(toggleWrap)
            btnRow.addView(nextWrap)
            root.addView(btnRow)
        }

        private fun buildOatKeycapButton(
            glyph: VectorGlyph,
            label: String,
            iconFirst: Boolean,
            onClick: () -> Unit
        ): LinearLayout {
            return LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER
                setPadding(0, 0, 0, dp(2))
                background = OpticalTheme.oatKeycapDrawable(this@MainActivity, 14f)
                OpticalTheme.attachKeycapPress(this)
                setOnClickListener { onClick() }

                val icon = VectorIconView(this@MainActivity, glyph).apply {
                    layoutParams = LinearLayout.LayoutParams(dp(13), dp(13)).apply {
                        if (iconFirst) marginEnd = dp(6) else marginStart = dp(6)
                    }
                }
                val text = TextView(this@MainActivity).apply {
                    text = label
                    textSize = 12.5f
                    setTypeface(null, Typeface.BOLD)
                    setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
                }
                if (iconFirst) {
                    addView(icon)
                    addView(text)
                } else {
                    addView(text)
                    addView(icon)
                }
            }
        }

        fun needsContinuousFrames(): Boolean = lastPlayer.isPlaying || scrubber.isDragging || turntable.needsArmAnimation()

        fun stepForegroundFrame(timeSec: Double, dt: Double): Boolean {
            if (!needsContinuousFrames()) return false
            if (lastPlayer.isPlaying && !scrubber.isDragging) {
                val nowMs = System.currentTimeMillis()
                val maxDur = max(1.0, if (lastPlayer.duration > 0) lastPlayer.duration else 300.0)
                val pos = min(maxDur, lastPlayer.livePosition(nowMs))
                scrubber.setTargetState(pos, maxDur, true, false)
                val sec = pos.toLong().coerceAtLeast(0L)
                if (sec != lastDisplayedPosSec) {
                    lastDisplayedPosSec = sec
                    posText.text = FormatUtil.formatSeconds(pos)
                }
            }
            turntable.stepFrame(dt)
            scrubber.stepFrame(timeSec, dt)
            return true
        }

        fun update(item: CardData, nowMs: Long, snapAnimations: Boolean) {
            lastItem = item
            val list = if (item.sources.isNotEmpty()) item.sources else listOf(item.player)
            lastSources = list

            val sel = selectedSourceId
            val chosen = if (!sel.isNullOrEmpty()) {
                val matched = list.firstOrNull { it.effectiveSourceId == sel }
                if (matched != null) matched else {
                    selectedSourceId = null
                    list.firstOrNull { it.isPlaying } ?: item.player
                }
            } else {
                list.firstOrNull { it.isPlaying } ?: list[0]
            }

            rebuildSourceBarIfNeeded(list, chosen.effectiveSourceId)
            applyActiveSource(item, chosen, nowMs, snapAnimations)
        }

        private fun rebuildSourceBarIfNeeded(sources: List<PlayerState>, activeKey: String) {
            if (sources.size < 2) {
                sourceBarScroll.visibility = View.GONE
                lastSourceBarSig = ""
                return
            }
            sourceBarScroll.visibility = View.VISIBLE
            val sig = sources.joinToString("||") { "${it.effectiveSourceId}|${it.appName}|${it.isPlaying}|${it.effectiveSourceId == activeKey}" }
            if (sig == lastSourceBarSig) return
            lastSourceBarSig = sig

            sourceBarRow.removeAllViews()
            for (src in sources) {
                val key = src.effectiveSourceId
                val selected = (key == activeKey)
                val pill = LinearLayout(this@MainActivity).apply {
                    orientation = LinearLayout.HORIZONTAL
                    gravity = Gravity.CENTER_VERTICAL
                    setPadding(dp(10), dp(5), dp(10), dp(5))
                    background = if (selected) {
                        OpticalTheme.roundedBg(
                            this@MainActivity,
                            OpticalTheme.DECK_TOP,
                            8.5f,
                            if (src.isPlaying) "#DF9E82" else "#DDD4C4"
                        )
                    } else null
                    elevation = if (selected) dpf(1f) else 0f
                    layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                        marginEnd = dp(3)
                    }
                    addView(View(this@MainActivity).apply {
                        background = OpticalTheme.roundedBg(this@MainActivity, if (src.isPlaying) OpticalTheme.TERRACOTTA else "#B8B0A3", 3f)
                        layoutParams = LinearLayout.LayoutParams(dp(6), dp(6)).apply { marginEnd = dp(6) }
                    })
                    addView(TextView(this@MainActivity).apply {
                        text = src.appName.ifBlank { "音源" }
                        textSize = 11.5f
                        setTypeface(null, if (selected) Typeface.BOLD else Typeface.NORMAL)
                        setTextColor(Color.parseColor(if (selected) OpticalTheme.INK_PRIMARY else OpticalTheme.INK_SECONDARY))
                        maxLines = 1
                    })
                    setOnClickListener {
                        selectedSourceId = key
                        val curItem = lastItem ?: return@setOnClickListener
                        val picked = lastSources.firstOrNull { it.effectiveSourceId == key } ?: return@setOnClickListener
                        rebuildSourceBarIfNeeded(lastSources, key)
                        applyActiveSource(curItem, picked, System.currentTimeMillis(), snapAnimations = false)
                        syncChoreographer()
                    }
                }
                sourceBarRow.addView(pill)
            }
        }

        private fun applyActiveSource(item: CardData, player: PlayerState, nowMs: Long, snapAnimations: Boolean) {
            lastPlayer = player
            val plat = FormatUtil.platformDisplayName(item.platform).uppercase()
            metaLeftText.text = "${item.name} · $plat · ${item.subTag}"
            liveDot.background = OpticalTheme.roundedBg(
                this@MainActivity,
                if (player.isPlaying) OpticalTheme.TERRACOTTA else if (item.subTag == "本机") "#A39B8F" else OpticalTheme.SAGE,
                3f
            )

            appLabelText.text = player.appName
            appLabelText.setTextColor(Color.parseColor(if (player.isPlaying) OpticalTheme.TERRACOTTA else OpticalTheme.INK_MUTED))

            if (!player.hasMedia && player.title.isBlank() && player.appName.isBlank()) {
                titleText.text = "等待唱片落针"
                titleText.setTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
                artistText.text = "在任意设备上播放音乐或有声书即可同步"
            } else {
                titleText.text = player.title.ifBlank { if (player.isPlaying) "正在播放" else "已暂停" }
                titleText.setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
                artistText.text = player.artist.ifBlank {
                    player.appName.ifBlank { if (player.isPlaying) "正在播放" else "已暂停" }
                }
            }

            turntable.setPlaying(player.isPlaying, snapAnimations)

            toggleIcon.setGlyph(if (player.isPlaying) VectorGlyph.PAUSE else VectorGlyph.PLAY, Color.parseColor("#FFFDF8"))
            toggleText.text = if (player.isPlaying) "暂停" else "播放"
            toggleWrap.background = OpticalTheme.heroKeycapDrawable(this@MainActivity, player.isPlaying)

            root.background = OpticalTheme.deckSurfaceDrawable(this@MainActivity, player.isPlaying)
            root.elevation = dpf(if (player.isPlaying) 5f else 2.5f)

            tickTimeline(nowMs, snapAnimations)
        }

        fun tickTimeline(nowMs: Long, snapImmediately: Boolean) {
            if (scrubber.isDragging) return
            val maxDur = max(1.0, if (lastPlayer.duration > 0) lastPlayer.duration else 300.0)
            val pos = min(maxDur, lastPlayer.livePosition(nowMs))
            scrubber.setTargetState(pos, maxDur, lastPlayer.isPlaying, snapImmediately)
            val posSec = pos.toLong().coerceAtLeast(0L)
            if (posSec != lastDisplayedPosSec) {
                lastDisplayedPosSec = posSec
                posText.text = FormatUtil.formatSeconds(pos)
            }
            posText.setTextColor(Color.parseColor(if (lastPlayer.isPlaying) OpticalTheme.TERRACOTTA else OpticalTheme.INK_SECONDARY))
            val durSec = if (lastPlayer.duration > 0) lastPlayer.duration.toLong() else -2L
            if (durSec != lastDisplayedDurSec) {
                lastDisplayedDurSec = durSec
                durText.text = if (lastPlayer.duration > 0) FormatUtil.formatSeconds(lastPlayer.duration) else "--:--"
            }
        }
    }
}
