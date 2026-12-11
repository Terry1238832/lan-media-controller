package com.local.lanmediacontroller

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
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import com.local.lanmediacontroller.ui.AcousticWaveView
import com.local.lanmediacontroller.ui.OpticalDialMarkView
import com.local.lanmediacontroller.ui.OpticalTheme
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

    // Strict Foreground-Only Animation Lifecycle State
    private var isForegroundResumed = false
    private var hasFocus = true
    private var isVisualsSuspended = false
    private var choreographerRunning = false
    private var lastFrameNanos = 0L
    private var scanAngleDeg = 0f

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
            mainHandler.postDelayed(this, 500)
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
                scanAngleDeg = (scanAngleDeg + (dt * 320.0).toFloat()) % 360f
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
        // Immediately cancel all 60fps animations & timers when leaving foreground
        Choreographer.getInstance().removeFrameCallback(frameCallback)
        choreographerRunning = false
        mainHandler.removeCallbacks(ticker)
        scanIcon.rotation = 0f
        scanAngleDeg = 0f
        super.onPause()
    }

    override fun onStop() {
        // Completely unload player deck views in background to minimize memory & render overhead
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

        // Slim Architectural Console Header (NO bloated settings card on top!)
        val header = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(16)
            }
        }

        header.addView(OpticalDialMarkView(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(34), dp(34)).apply { marginEnd = dp(11) }
        })

        val titleCol = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        headerTitleText = TextView(this).apply {
            text = "局域网媒体控制"
            textSize = 16f
            setTypeface(null, Typeface.BOLD)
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
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.COBALT, 3f)
            layoutParams = LinearLayout.LayoutParams(dp(5), dp(5)).apply { marginEnd = dp(6) }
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

        // Circular Radar Scan Icon Button
        scanIcon = VectorIconView(this, VectorGlyph.SCAN)
        scanBtnWrap = FrameLayout(this).apply {
            background = OpticalTheme.roundedBg(this@MainActivity, "#FFFFFF", 19f, OpticalTheme.HAIRLINE)
            elevation = dpf(1.5f)
            layoutParams = LinearLayout.LayoutParams(dp(38), dp(38)).apply { marginEnd = dp(8) }
            addView(scanIcon, FrameLayout.LayoutParams(dp(16), dp(16), Gravity.CENTER))
            OpticalTheme.attachTactilePress(this, 0.92f)
            setOnClickListener {
                SyncEngine.scanNearbyDevices()
                syncChoreographer()
            }
        }
        header.addView(scanBtnWrap)

        // Circular Preferences Drawer Toggle Button
        settingsIcon = VectorIconView(this, VectorGlyph.SLIDERS)
        settingsBtnWrap = FrameLayout(this).apply {
            background = OpticalTheme.roundedBg(this@MainActivity, "#FFFFFF", 19f, OpticalTheme.HAIRLINE)
            elevation = dpf(1.5f)
            layoutParams = LinearLayout.LayoutParams(dp(38), dp(38))
            addView(settingsIcon, FrameLayout.LayoutParams(dp(16), dp(16), Gravity.CENTER))
            OpticalTheme.attachTactilePress(this, 0.92f)
            setOnClickListener {
                val open = preferencesDrawer.visibility != View.VISIBLE
                preferencesDrawer.visibility = if (open) View.VISIBLE else View.GONE
                background = OpticalTheme.roundedBg(
                    this@MainActivity,
                    "#FFFFFF",
                    19f,
                    if (open) OpticalTheme.COBALT else OpticalTheme.HAIRLINE
                )
                settingsIcon.setTint(Color.parseColor(if (open) OpticalTheme.COBALT else OpticalTheme.INK_PRIMARY))
            }
        }
        header.addView(settingsBtnWrap)
        root.addView(header)

        // Notification Listener Permission Banner (shown only if not yet granted)
        permissionBanner = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(14), dp(11), dp(12), dp(11))
            background = OpticalTheme.roundedBg(this@MainActivity, "#FFFFFF", 16f, "#94C8FF")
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
                background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.COBALT, 10f)
                setPadding(dp(12), dp(6), dp(12), dp(6))
                minHeight = dp(34)
                minimumHeight = dp(34)
                setOnClickListener {
                    try { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) } catch (_: Exception) {}
                }
            })
        }
        root.addView(permissionBanner)

        // Collapsible Preferences Drawer (Hidden by default!)
        preferencesDrawer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            visibility = View.GONE
            setPadding(dp(18), dp(16), dp(18), dp(16))
            background = OpticalTheme.roundedBg(this@MainActivity, "#FFFFFF", 18f, OpticalTheme.HAIRLINE)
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
            background = OpticalTheme.tactileSecondaryDrawable(this@MainActivity, 11f)
            setPadding(dp(16), dp(6), dp(16), dp(6))
            minHeight = dp(38)
            minimumHeight = dp(38)
            OpticalTheme.attachTactilePress(this)
            setOnClickListener {
                SyncEngine.saveDeviceName(deviceNameEdit.text.toString())
                Toast.makeText(this@MainActivity, "已保存名称", Toast.LENGTH_SHORT).show()
            }
        }
        nameRow.addView(deviceNameEdit)
        nameRow.addView(saveBtn)
        preferencesDrawer.addView(nameRow)

        preferencesDrawer.addView(View(this).apply {
            setBackgroundColor(Color.parseColor("#EEF0F5"))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1)).apply { bottomMargin = dp(12) }
        })

        autoStartSwitch = Switch(this).apply {
            text = "开机自启（后台零动画渲染）"
            textSize = 12.5f
            setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
            thumbTintList = ColorStateList.valueOf(Color.WHITE)
            trackTintList = ColorStateList(
                arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf()),
                intArrayOf(Color.parseColor(OpticalTheme.COBALT), Color.parseColor("#D8DDE6"))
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
            setBackgroundColor(Color.parseColor("#EEF0F5"))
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
            background = OpticalTheme.roundedBg(this@MainActivity, OpticalTheme.COBALT, 11f)
            setPadding(dp(16), dp(6), dp(16), dp(6))
            minHeight = dp(38)
            minimumHeight = dp(38)
            OpticalTheme.attachTactilePress(this)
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

        scanBtnWrap.background = OpticalTheme.roundedBg(
            this,
            "#FFFFFF",
            19f,
            if (SyncEngine.isScanning) OpticalTheme.COBALT else OpticalTheme.HAIRLINE
        )
        scanIcon.setTint(Color.parseColor(if (SyncEngine.isScanning) OpticalTheme.COBALT else OpticalTheme.INK_PRIMARY))

        val desired = ArrayList<CardData>()
        desired.add(CardData(SyncEngine.deviceId, SyncEngine.deviceName, "android", "本机", SyncEngine.localPlayer))
        for (p in peers) {
            desired.add(CardData(p.deviceId, p.alias, p.platform, p.ip.ifBlank { "局域网" }, p.player))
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
        val player: PlayerState
    )

    private inner class PlayerDeckHolder(private val targetId: String) {
        val root: LinearLayout
        private val liveDot: View
        private val metaLeftText: TextView
        private val appLabelText: TextView
        private val titleText: TextView
        private val artistText: TextView
        private val waveView: AcousticWaveView
        private val scrubber: VernierDeckScrubber
        private val posText: TextView
        private val durText: TextView
        private val toggleWrap: LinearLayout
        private val toggleIcon: VectorIconView
        private val toggleText: TextView

        private var lastPlayer = PlayerState()

        init {
            root = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(19), dp(18), dp(19), dp(19))
                background = OpticalTheme.deckSurfaceDrawable(this@MainActivity, false)
                elevation = dpf(2.5f)
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(14)
                }
            }

            // Row 1: Quiet Swiss Hardware Meta Line (NO noisy boxes!)
            val metaRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(13)
                }
            }
            liveDot = View(this@MainActivity).apply {
                background = OpticalTheme.roundedBg(this@MainActivity, "#9AA4B2", 3f)
                layoutParams = LinearLayout.LayoutParams(dp(6), dp(6)).apply { marginEnd = dp(8) }
            }
            metaLeftText = TextView(this@MainActivity).apply {
                textSize = 11f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor(OpticalTheme.INK_SECONDARY))
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(8) }
            }
            appLabelText = TextView(this@MainActivity).apply {
                textSize = 11f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
                maxLines = 1
            }
            metaRow.addView(liveDot)
            metaRow.addView(metaLeftText)
            metaRow.addView(appLabelText)
            root.addView(metaRow)

            // Row 2: Hero Split Title + Artist + Organic Acoustic Wave
            val heroRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(14)
                }
            }
            val titleCol = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(10) }
            }
            titleText = TextView(this@MainActivity).apply {
                textSize = 18f
                setTypeface(null, Typeface.BOLD)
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
                    topMargin = dp(2)
                }
            }
            titleCol.addView(titleText)
            titleCol.addView(artistText)

            waveView = AcousticWaveView(this@MainActivity)
            heroRow.addView(titleCol)
            heroRow.addView(waveView)
            root.addView(heroRow)

            // Control 1: Precision Vernier Caliper Scrubber
            scrubber = VernierDeckScrubber(
                this@MainActivity,
                onPreview = { sec ->
                    posText.text = FormatUtil.formatSeconds(sec)
                    posText.setTextColor(Color.parseColor(OpticalTheme.COBALT))
                    syncChoreographer()
                },
                onCommit = { sec ->
                    SyncEngine.sendCommand(targetId, "seek", sec)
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
                    bottomMargin = dp(15)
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

            // Controls 2, 3, 4: Sculpted Tactile Vector Transport Dock (ZERO emojis!)
            val btnRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
            }

            val prevWrap = buildSecondaryTransportButton(VectorGlyph.PREV, "上一章", iconFirst = true) {
                SyncEngine.sendCommand(targetId, "prev", 0.0)
            }.apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(44), 1f).apply { marginEnd = dp(9) }
            }

            toggleIcon = VectorIconView(this@MainActivity, VectorGlyph.PLAY, Color.WHITE).apply {
                layoutParams = LinearLayout.LayoutParams(dp(13), dp(13)).apply { marginEnd = dp(7) }
            }
            toggleText = TextView(this@MainActivity).apply {
                text = "播放"
                textSize = 13.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.WHITE)
            }
            toggleWrap = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER
                background = OpticalTheme.heroActuatorDrawable(this@MainActivity, false)
                elevation = dpf(3f)
                layoutParams = LinearLayout.LayoutParams(0, dp(44), 1.24f).apply { marginEnd = dp(9) }
                addView(toggleIcon)
                addView(toggleText)
                OpticalTheme.attachTactilePress(this, 0.955f)
                setOnClickListener { SyncEngine.sendCommand(targetId, "toggle", 0.0) }
            }

            val nextWrap = buildSecondaryTransportButton(VectorGlyph.NEXT, "下一章", iconFirst = false) {
                SyncEngine.sendCommand(targetId, "next", 0.0)
            }.apply {
                layoutParams = LinearLayout.LayoutParams(0, dp(44), 1f)
            }

            btnRow.addView(prevWrap)
            btnRow.addView(toggleWrap)
            btnRow.addView(nextWrap)
            root.addView(btnRow)
        }

        private fun buildSecondaryTransportButton(
            glyph: VectorGlyph,
            label: String,
            iconFirst: Boolean,
            onClick: () -> Unit
        ): LinearLayout {
            return LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER
                background = OpticalTheme.tactileSecondaryDrawable(this@MainActivity, 14f)
                OpticalTheme.attachTactilePress(this, 0.96f)
                setOnClickListener { onClick() }

                val icon = VectorIconView(this@MainActivity, glyph).apply {
                    layoutParams = LinearLayout.LayoutParams(dp(12), dp(12)).apply {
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

        fun needsContinuousFrames(): Boolean = lastPlayer.isPlaying || scrubber.isDragging

        fun stepForegroundFrame(timeSec: Double, dt: Double): Boolean {
            if (!needsContinuousFrames()) return false
            scrubber.stepFrame(timeSec, dt)
            waveView.stepFrame(timeSec, dt)
            return true
        }

        fun update(item: CardData, nowMs: Long, snapAnimations: Boolean) {
            lastPlayer = item.player
            val plat = FormatUtil.platformDisplayName(item.platform).uppercase()
            metaLeftText.text = "${item.name}  ·  $plat  ·  ${item.subTag}"
            liveDot.background = OpticalTheme.roundedBg(
                this@MainActivity,
                if (item.player.isPlaying) OpticalTheme.COBALT else if (item.subTag == "本机") "#9AA4B2" else "#64A8FF",
                3f
            )

            appLabelText.text = item.player.appName
            appLabelText.setTextColor(Color.parseColor(if (item.player.isPlaying) "#1464E2" else OpticalTheme.INK_MUTED))

            if (!item.player.hasMedia && item.player.title.isBlank() && item.player.appName.isBlank()) {
                titleText.text = "等待媒体播放"
                titleText.setTextColor(Color.parseColor(OpticalTheme.INK_MUTED))
                artistText.text = "播放音乐或有声书后自动同步"
            } else {
                titleText.text = item.player.title.ifBlank { if (item.player.isPlaying) "正在播放" else "已暂停" }
                titleText.setTextColor(Color.parseColor(OpticalTheme.INK_PRIMARY))
                artistText.text = item.player.artist.ifBlank {
                    item.player.appName.ifBlank { if (item.player.isPlaying) "正在播放" else "已暂停" }
                }
            }

            waveView.setPlaying(item.player.isPlaying, snapAnimations)

            toggleIcon.setGlyph(if (item.player.isPlaying) VectorGlyph.PAUSE else VectorGlyph.PLAY, Color.WHITE)
            toggleText.text = if (item.player.isPlaying) "暂停" else "播放"
            toggleWrap.background = OpticalTheme.heroActuatorDrawable(this@MainActivity, item.player.isPlaying)
            toggleWrap.elevation = dpf(if (item.player.isPlaying) 5f else 2.5f)

            root.background = OpticalTheme.deckSurfaceDrawable(this@MainActivity, item.player.isPlaying)
            root.elevation = dpf(if (item.player.isPlaying) 5.5f else 2.5f)

            tickTimeline(nowMs, snapAnimations)
        }

        fun tickTimeline(nowMs: Long, snapImmediately: Boolean) {
            if (scrubber.isDragging) return
            val maxDur = max(1.0, if (lastPlayer.duration > 0) lastPlayer.duration else 300.0)
            val pos = min(maxDur, lastPlayer.livePosition(nowMs))
            scrubber.setTargetState(pos, maxDur, lastPlayer.isPlaying, snapImmediately)
            posText.text = FormatUtil.formatSeconds(pos)
            posText.setTextColor(Color.parseColor(if (lastPlayer.isPlaying) OpticalTheme.COBALT else OpticalTheme.INK_SECONDARY))
            durText.text = if (lastPlayer.duration > 0) FormatUtil.formatSeconds(lastPlayer.duration) else "--:--"
        }
    }
}
