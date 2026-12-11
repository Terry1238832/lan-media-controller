package com.local.lanmediacontroller

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.text.TextUtils
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import kotlin.math.max
import kotlin.math.min

class MainActivity : Activity() {
    private val mainHandler = Handler(Looper.getMainLooper())
    private val cards = LinkedHashMap<String, PlayerCardHolder>()

    private lateinit var lanNameText: TextView
    private lateinit var permissionBanner: LinearLayout
    private lateinit var deviceNameEdit: EditText
    private lateinit var autoStartSwitch: Switch
    private lateinit var scanBtn: Button
    private lateinit var manualIpRow: LinearLayout
    private lateinit var manualIpEdit: EditText
    private lateinit var deviceCountText: TextView
    private lateinit var playersContainer: LinearLayout

    private val syncListener: () -> Unit = {
        mainHandler.post { refreshUI() }
    }

    private val ticker = object : Runnable {
        override fun run() {
            val now = System.currentTimeMillis()
            for (card in cards.values) card.tickTimeline(now)
            mainHandler.postDelayed(this, 500)
        }
    }

    private fun dp(v: Int): Int = (v * resources.displayMetrics.density).toInt()
    private fun dpf(v: Float): Float = v * resources.displayMetrics.density

    private fun roundedBg(
        colorHex: String,
        radiusDp: Int,
        strokeHex: String? = null,
        strokeWidthDp: Float = 1f
    ): GradientDrawable {
        return GradientDrawable().apply {
            setColor(Color.parseColor(colorHex))
            cornerRadius = dpf(radiusDp.toFloat())
            if (strokeHex != null) setStroke(max(1, dpf(strokeWidthDp).toInt()), Color.parseColor(strokeHex))
        }
    }

    private fun cobaltGradientBg(radiusDp: Int): GradientDrawable {
        return GradientDrawable(
            GradientDrawable.Orientation.TL_BR,
            intArrayOf(Color.parseColor("#2D96FF"), Color.parseColor("#0F5FE6"))
        ).apply {
            cornerRadius = dpf(radiusDp.toFloat())
        }
    }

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
        SyncEngine.addListener(syncListener)
        refreshUI()
        mainHandler.postDelayed(ticker, 500)
    }

    override fun onResume() {
        super.onResume()
        AndroidMediaController.tryBindSessions(applicationContext)
        refreshUI()
    }

    override fun onDestroy() {
        SyncEngine.removeListener(syncListener)
        mainHandler.removeCallbacks(ticker)
        super.onDestroy()
    }

    private fun stylePillButton(btn: Button) {
        btn.isAllCaps = false
        btn.stateListAnimator = null
        btn.minHeight = dp(42)
        btn.minimumHeight = dp(42)
    }

    private fun buildLayout() {
        val scroll = ScrollView(this).apply {
            setBackgroundColor(Color.parseColor("#F7F9FC"))
            isFillViewport = true
        }
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(18), dp(20), dp(18), dp(30))
        }
        scroll.addView(root)

        // Optical Minimal Header
        val header = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(16)
            }
        }

        val logoView = OpticalLogoView(this).apply {
            layoutParams = LinearLayout.LayoutParams(dp(40), dp(40)).apply {
                marginEnd = dp(12)
            }
        }
        header.addView(logoView)

        val titleCol = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        }
        titleCol.addView(TextView(this).apply {
            text = "局域网媒体控制"
            textSize = 17f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor("#111418"))
        })
        titleCol.addView(TextView(this).apply {
            text = "LAN MEDIA · 发现即控 · 零配对"
            textSize = 10.5f
            setTextColor(Color.parseColor("#8C98A8"))
        })
        header.addView(titleCol)

        val lanPill = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(11), dp(6), dp(12), dp(6))
            background = roundedBg("#FFFFFF", 18, "#E5ECF5")
            elevation = dpf(1.5f)
        }
        lanPill.addView(View(this).apply {
            background = roundedBg("#1677FF", 4)
            layoutParams = LinearLayout.LayoutParams(dp(7), dp(7)).apply { marginEnd = dp(6) }
        })
        lanNameText = TextView(this).apply {
            text = "检测局域网..."
            textSize = 11.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor("#111418"))
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.END
            maxWidth = dp(120)
        }
        lanPill.addView(lanNameText)
        header.addView(lanPill)
        root.addView(header)

        // Clean Ice-Blue Notification Listener Permission Banner
        permissionBanner = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(14), dp(12), dp(12), dp(12))
            background = roundedBg("#EEF6FF", 14, "#CBE4FF")
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(14)
            }
            addView(TextView(context).apply {
                text = "授权“通知使用权”后可实时读取 QQ音乐/网易云 歌名与进度条"
                textSize = 12f
                setTextColor(Color.parseColor("#1261D9"))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                    marginEnd = dp(8)
                }
            })
            addView(Button(context).apply {
                text = "去开启"
                textSize = 12f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.WHITE)
                background = roundedBg("#1677FF", 10)
                setPadding(dp(12), dp(6), dp(12), dp(6))
                isAllCaps = false
                stateListAnimator = null
                minHeight = dp(34)
                minimumHeight = dp(34)
                setOnClickListener {
                    try { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) } catch (_: Exception) {}
                }
            })
        }
        root.addView(permissionBanner)

        // Local Identity, Auto-Start & LocalSend Scan Surface
        val panel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(16), dp(16), dp(16))
            background = roundedBg("#FFFFFF", 18, "#E6ECF4")
            elevation = dpf(2f)
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(16)
            }
        }

        val idHeader = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(10)
            }
            addView(TextView(context).apply {
                text = "本机名称"
                textSize = 12f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#5C6776"))
            })
            addView(TextView(context).apply {
                text = "Android"
                textSize = 10.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#3D4858"))
                setPadding(dp(8), dp(2), dp(8), dp(2))
                background = roundedBg("#F2F5F9", 7, "#E5EBF2")
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    marginStart = dp(8)
                }
            })
            addView(View(context).apply { layoutParams = LinearLayout.LayoutParams(0, 1, 1f) })
            autoStartSwitch = Switch(context).apply {
                text = "开机自启  "
                textSize = 12f
                setTextColor(Color.parseColor("#5C6776"))
                thumbTintList = ColorStateList.valueOf(Color.WHITE)
                trackTintList = ColorStateList(
                    arrayOf(intArrayOf(android.R.attr.state_checked), intArrayOf()),
                    intArrayOf(Color.parseColor("#1677FF"), Color.parseColor("#D5DEE9"))
                )
                setOnCheckedChangeListener { _, checked ->
                    SyncEngine.setAutoStartEnabled(this@MainActivity, checked)
                }
            }
            addView(autoStartSwitch)
        }
        panel.addView(idHeader)

        val nameRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(14)
            }
        }
        deviceNameEdit = EditText(this).apply {
            hint = "输入设备名称"
            setHintTextColor(Color.parseColor("#94A0B0"))
            setTextColor(Color.parseColor("#111418"))
            textSize = 13.5f
            isSingleLine = true
            setPadding(dp(12), dp(10), dp(12), dp(10))
            background = roundedBg("#F4F7FA", 12, "#E3E9F2")
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                marginEnd = dp(8)
            }
        }
        val saveBtn = Button(this).apply {
            text = "保存"
            textSize = 13f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor("#111418"))
            background = roundedBg("#F3F6FA", 12, "#E4EAF2")
            setPadding(dp(16), dp(8), dp(16), dp(8))
            stylePillButton(this)
            setOnClickListener {
                SyncEngine.saveDeviceName(deviceNameEdit.text.toString())
                Toast.makeText(this@MainActivity, "设备名称已保存", Toast.LENGTH_SHORT).show()
            }
        }
        nameRow.addView(deviceNameEdit)
        nameRow.addView(saveBtn)
        panel.addView(nameRow)

        panel.addView(View(this).apply {
            setBackgroundColor(Color.parseColor("#EEF2F7"))
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(1)).apply {
                bottomMargin = dp(14)
            }
        })

        // Scan + Manual IP Row
        val scanRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        scanBtn = Button(this).apply {
            text = "扫描附近设备"
            textSize = 13f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.WHITE)
            background = roundedBg("#111418", 12)
            stylePillButton(this)
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                marginEnd = dp(8)
            }
            setOnClickListener { SyncEngine.scanNearbyDevices() }
        }
        val toggleIpBtn = Button(this).apply {
            text = "+ 手动 IP"
            textSize = 12f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor("#111418"))
            background = roundedBg("#F3F6FA", 12, "#E4EAF2")
            setPadding(dp(14), dp(8), dp(14), dp(8))
            stylePillButton(this)
            setOnClickListener {
                manualIpRow.visibility = if (manualIpRow.visibility == View.VISIBLE) View.GONE else View.VISIBLE
            }
        }
        scanRow.addView(scanBtn)
        scanRow.addView(toggleIpBtn)
        panel.addView(scanRow)

        manualIpRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            visibility = View.GONE
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                topMargin = dp(12)
            }
        }
        manualIpEdit = EditText(this).apply {
            hint = "输入局域网 IP（如 10.0.0.206）"
            setHintTextColor(Color.parseColor("#94A0B0"))
            setTextColor(Color.parseColor("#111418"))
            textSize = 13f
            typeface = Typeface.MONOSPACE
            isSingleLine = true
            setPadding(dp(12), dp(10), dp(12), dp(10))
            background = roundedBg("#F4F7FA", 12, "#E3E9F2")
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                marginEnd = dp(8)
            }
        }
        val connectIpBtn = Button(this).apply {
            text = "直连"
            textSize = 13f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.WHITE)
            background = roundedBg("#1677FF", 12)
            setPadding(dp(16), dp(8), dp(16), dp(8))
            stylePillButton(this)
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
        manualIpRow.addView(manualIpEdit)
        manualIpRow.addView(connectIpBtn)
        panel.addView(manualIpRow)
        root.addView(panel)

        // Section Header
        val secRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                bottomMargin = dp(10)
                marginStart = dp(4)
                marginEnd = dp(4)
            }
        }
        secRow.addView(TextView(this).apply {
            text = "附近设备"
            textSize = 12.5f
            setTypeface(null, Typeface.BOLD)
            setTextColor(Color.parseColor("#5C6776"))
            layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        })
        deviceCountText = TextView(this).apply {
            text = "本机 · 0 台附近设备"
            textSize = 11.5f
            typeface = Typeface.MONOSPACE
            setTextColor(Color.parseColor("#8C98A8"))
        }
        secRow.addView(deviceCountText)
        root.addView(secRow)

        playersContainer = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        root.addView(playersContainer)

        setContentView(scroll)
    }

    private fun refreshUI() {
        lanNameText.text = SyncEngine.displayedLanName
        permissionBanner.visibility = if (AndroidMediaController.isNotificationAccessGranted(this)) View.GONE else View.VISIBLE
        scanBtn.text = if (SyncEngine.isScanning) "正在扫描局域网..." else "扫描附近设备"
        scanBtn.background = if (SyncEngine.isScanning) cobaltGradientBg(12) else roundedBg("#111418", 12)

        val peers = SyncEngine.getNearbyPeersSnapshot()
        deviceCountText.text = if (peers.isNotEmpty()) "在线 ${1 + peers.size} 台（含 ${peers.size} 台附近设备）" else "本机 · 0 台附近设备"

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
        for (item in desired) {
            val holder = cards.getOrPut(item.id) {
                val created = PlayerCardHolder(item.id)
                playersContainer.addView(created.root)
                created
            }
            holder.update(item, now)
        }
    }

    private data class CardData(
        val id: String,
        val name: String,
        val platform: String,
        val subTag: String,
        val player: PlayerState
    )

    private inner class OpticalLogoView(ctx: Context) : View(ctx) {
        private val cardPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
        private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#E5ECF5")
            style = Paint.Style.STROKE
            strokeWidth = dpf(1f)
        }
        private val ringPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = Color.parseColor("#DCE5F1")
            style = Paint.Style.STROKE
            strokeWidth = dpf(1f)
        }
        private val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(46, 22, 119, 255) }
        private val discPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        private val playPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
        private val cardRect = RectF()
        private val triPath = Path()

        override fun onDraw(canvas: Canvas) {
            val w = width.toFloat()
            val h = height.toFloat()
            val r = dpf(12f)
            cardRect.set(dpf(0.5f), dpf(0.5f), w - dpf(0.5f), h - dpf(0.5f))
            canvas.drawRoundRect(cardRect, r, r, cardPaint)
            canvas.drawRoundRect(cardRect, r, r, borderPaint)

            val cx = w * 0.5f
            val cy = h * 0.5f
            canvas.drawCircle(cx, cy, w * 0.35f, ringPaint)

            // Transmitted cool shadow under cobalt lens
            canvas.drawCircle(cx, cy + dpf(1.8f), w * 0.25f, glowPaint)

            val lensR = w * 0.23f
            discPaint.shader = LinearGradient(
                cx - lensR, cy - lensR, cx + lensR, cy + lensR,
                Color.parseColor("#63B8FF"), Color.parseColor("#0A45D8"),
                Shader.TileMode.CLAMP
            )
            canvas.drawCircle(cx, cy, lensR, discPaint)

            val ps = w * 0.085f
            triPath.reset()
            triPath.moveTo(cx - ps * 0.55f, cy - ps * 0.9f)
            triPath.lineTo(cx - ps * 0.55f, cy + ps * 0.9f)
            triPath.lineTo(cx + ps * 0.95f, cy)
            triPath.close()
            canvas.drawPath(triPath, playPaint)
        }
    }

    /**
     * Dinggao Precision Vernier Scrubber:
     * 41 rhythmic vertical ticks (every 5th tick elongated & stronger, edge alpha fade-out),
     * cobalt focus illumination, and optical liquid-glass bead thumb with soft cool glow.
     */
    private inner class VernierScrubberView(
        ctx: Context,
        private val onPreview: (Double) -> Unit,
        private val onCommit: (Double) -> Unit
    ) : View(ctx) {
        private val tickCount = 41
        private var maxVal = 300.0
        private var currentVal = 0.0
        private var isPlaying = false
        var isDragging = false
            private set

        private val trackPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        private val tickPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        private val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        private val thumbFillPaint = Paint(Paint.ANTI_ALIAS_FLAG)
        private val thumbRimPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            style = Paint.Style.STROKE
            strokeWidth = dpf(1.5f)
        }
        private val thumbDotPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#1677FF") }
        private val rect = RectF()

        fun setState(value: Double, maximum: Double, playing: Boolean) {
            maxVal = max(1.0, maximum)
            isPlaying = playing
            if (!isDragging) currentVal = value.coerceIn(0.0, maxVal)
            invalidate()
        }

        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val w = MeasureSpec.getSize(widthMeasureSpec)
            setMeasuredDimension(w, dp(34))
        }

        override fun onTouchEvent(event: MotionEvent): Boolean {
            val pad = dpf(11f)
            val usable = max(1f, width - pad * 2f)
            fun calcVal(x: Float): Double {
                val ratio = ((x - pad) / usable).coerceIn(0f, 1f)
                return ratio.toDouble() * maxVal
            }

            when (event.action) {
                MotionEvent.ACTION_DOWN -> {
                    parent?.requestDisallowInterceptTouchEvent(true)
                    isDragging = true
                    currentVal = calcVal(event.x)
                    onPreview(currentVal)
                    invalidate()
                    return true
                }
                MotionEvent.ACTION_MOVE -> {
                    if (isDragging) {
                        currentVal = calcVal(event.x)
                        onPreview(currentVal)
                        invalidate()
                        return true
                    }
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    if (isDragging) {
                        currentVal = calcVal(event.x)
                        isDragging = false
                        parent?.requestDisallowInterceptTouchEvent(false)
                        invalidate()
                        onCommit(currentVal)
                        return true
                    }
                }
            }
            return super.onTouchEvent(event)
        }

        override fun onDraw(canvas: Canvas) {
            val w = width.toFloat()
            if (w <= dpf(24f)) return

            val pad = dpf(11f)
            val usable = max(1f, w - pad * 2f)
            val ratio = (currentVal / maxVal).toFloat().coerceIn(0f, 1f)
            val thumbX = pad + ratio * usable
            val trackY = dpf(21f)
            val trackH = dpf(3f)

            // Base track
            trackPaint.color = Color.parseColor("#E8EEF6")
            rect.set(pad, trackY - trackH * 0.5f, pad + usable, trackY + trackH * 0.5f)
            canvas.drawRoundRect(rect, trackH * 0.5f, trackH * 0.5f, trackPaint)

            // Cobalt gradient active fill
            val fillW = max(0f, ratio * usable)
            if (fillW > 1f) {
                fillPaint.shader = LinearGradient(
                    pad, trackY, pad + fillW, trackY,
                    Color.parseColor("#3BA0FF"), Color.parseColor("#0F5FE6"),
                    Shader.TileMode.CLAMP
                )
                rect.set(pad, trackY - trackH * 0.5f, pad + fillW, trackY + trackH * 0.5f)
                canvas.drawRoundRect(rect, trackH * 0.5f, trackH * 0.5f, fillPaint)
            }

            // 41 precision rhythmic ticks (every 5th elongated, edge fade-out)
            for (i in 0 until tickCount) {
                val frac = i.toFloat() / (tickCount - 1)
                val tx = pad + frac * usable
                val major = (i % 5 == 0)
                val passed = frac <= ratio + 0.004f
                val edgeDist = min(frac, 1f - frac)
                val alpha = ((edgeDist / 0.16f).coerceIn(0.22f, 1f) * 255f).toInt()

                val tw = dpf(if (major) 1.5f else 1f)
                val th = dpf(if (major) 12f else 6f)
                val ty = dpf(if (major) 3f else 8f)

                val baseColor = when {
                    passed && major -> Color.parseColor("#1677FF")
                    passed -> Color.parseColor("#79BCFF")
                    major -> Color.parseColor("#BAC6D6")
                    else -> Color.parseColor("#DAE2EC")
                }
                tickPaint.color = baseColor
                tickPaint.alpha = alpha
                rect.set(tx - tw * 0.5f, ty, tx + tw * 0.5f, ty + th)
                canvas.drawRoundRect(rect, tw * 0.5f, tw * 0.5f, tickPaint)
            }

            // Optical Liquid-Glass Bead Thumb + soft two-layer transmitted shadow
            val thumbR = dpf(if (isDragging) 10.5f else 9f)
            val glowAlpha = if (isPlaying || isDragging) 56 else 28
            glowPaint.color = Color.argb(glowAlpha, 22, 119, 255)
            canvas.drawCircle(thumbX, trackY + dpf(2f), thumbR + dpf(3.5f), glowPaint)
            glowPaint.color = Color.argb(18, 15, 23, 42)
            canvas.drawCircle(thumbX, trackY + dpf(1f), thumbR + dpf(1.2f), glowPaint)

            thumbFillPaint.shader = LinearGradient(
                thumbX - thumbR, trackY - thumbR, thumbX + thumbR, trackY + thumbR,
                Color.WHITE, Color.parseColor("#E4F2FF"),
                Shader.TileMode.CLAMP
            )
            canvas.drawCircle(thumbX, trackY, thumbR, thumbFillPaint)

            thumbRimPaint.color = Color.parseColor(if (isPlaying || isDragging) "#1677FF" else "#74B9FF")
            canvas.drawCircle(thumbX, trackY, thumbR - dpf(0.75f), thumbRimPaint)

            canvas.drawCircle(thumbX, trackY, dpf(3f), thumbDotPaint)
        }
    }

    private inner class PlayerCardHolder(private val targetId: String) {
        val root: LinearLayout
        private val platformBadge: TextView
        private val nameText: TextView
        private val peerDot: View
        private val subTagText: TextView
        private val appBadge: TextView
        private val statusDot: View
        private val trackText: TextView
        private val scrubber: VernierScrubberView
        private val posText: TextView
        private val durText: TextView
        private val toggleBtn: Button

        private var lastPlayer = PlayerState()

        init {
            root = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(dp(16), dp(16), dp(16), dp(16))
                background = roundedBg("#FFFFFF", 18, "#E6ECF4")
                elevation = dpf(2f)
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(14)
                }
            }

            val topRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(10)
                }
            }
            platformBadge = TextView(this@MainActivity).apply {
                textSize = 10.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#3D4858"))
                background = roundedBg("#F2F5F9", 7, "#E5EBF2")
                setPadding(dp(8), dp(2), dp(8), dp(2))
            }
            nameText = TextView(this@MainActivity).apply {
                textSize = 15f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#111418"))
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
                    marginStart = dp(8)
                    marginEnd = dp(6)
                }
            }

            val subTagPill = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                background = roundedBg("#F5F7FA", 6)
                setPadding(dp(7), dp(2), dp(7), dp(2))
            }
            peerDot = View(this@MainActivity).apply {
                background = roundedBg("#1677FF", 3)
                layoutParams = LinearLayout.LayoutParams(dp(5), dp(5)).apply { marginEnd = dp(5) }
            }
            subTagText = TextView(this@MainActivity).apply {
                textSize = 10f
                typeface = Typeface.MONOSPACE
                setTextColor(Color.parseColor("#647082"))
            }
            subTagPill.addView(peerDot)
            subTagPill.addView(subTagText)

            appBadge = TextView(this@MainActivity).apply {
                textSize = 10.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#1261D9"))
                background = roundedBg("#EEF6FF", 7, "#D4E8FF")
                setPadding(dp(8), dp(2), dp(8), dp(2))
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    marginStart = dp(6)
                }
            }
            topRow.addView(platformBadge)
            topRow.addView(nameText)
            topRow.addView(subTagPill)
            topRow.addView(appBadge)
            root.addView(topRow)

            val trackRow = LinearLayout(this@MainActivity).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply {
                    bottomMargin = dp(8)
                }
            }
            statusDot = View(this@MainActivity).apply {
                background = roundedBg("#CBD5E1", 4)
                layoutParams = LinearLayout.LayoutParams(dp(7), dp(7)).apply { marginEnd = dp(8) }
            }
            trackText = TextView(this@MainActivity).apply {
                textSize = 13.5f
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            }
            trackRow.addView(statusDot)
            trackRow.addView(trackText)
            root.addView(trackRow)

            // Control 1: Precision Vernier Scrubber (seek + start playback)
            scrubber = VernierScrubberView(
                this@MainActivity,
                onPreview = { sec ->
                    posText.text = FormatUtil.formatSeconds(sec)
                    posText.setTextColor(Color.parseColor("#1677FF"))
                },
                onCommit = { sec ->
                    SyncEngine.sendCommand(targetId, "seek", sec)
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
                    bottomMargin = dp(12)
                    marginStart = dp(2)
                    marginEnd = dp(2)
                }
            }
            posText = TextView(this@MainActivity).apply {
                textSize = 11.5f
                typeface = Typeface.MONOSPACE
                fontFeatureSettings = "tnum"
                setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
                setTextColor(Color.parseColor("#5C6776"))
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            }
            durText = TextView(this@MainActivity).apply {
                textSize = 11.5f
                typeface = Typeface.MONOSPACE
                fontFeatureSettings = "tnum"
                setTextColor(Color.parseColor("#94A0B0"))
            }
            timeRow.addView(posText)
            timeRow.addView(durText)
            root.addView(timeRow)

            // Controls 2, 3, 4: Previous, Play/Pause, Next (Strictly ONLY 4 controls total!)
            val btnRow = LinearLayout(this@MainActivity).apply { orientation = LinearLayout.HORIZONTAL }
            val prevBtn = Button(this@MainActivity).apply {
                text = "⏮ 上一章"
                textSize = 13f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#111418"))
                background = roundedBg("#F3F6FA", 12, "#E4EAF2")
                stylePillButton(this)
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply { marginEnd = dp(8) }
                setOnClickListener { SyncEngine.sendCommand(targetId, "prev", 0.0) }
            }
            toggleBtn = Button(this@MainActivity).apply {
                text = "▶ 播放"
                textSize = 13.5f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.WHITE)
                background = roundedBg("#111418", 12)
                stylePillButton(this)
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1.18f).apply { marginEnd = dp(8) }
                setOnClickListener { SyncEngine.sendCommand(targetId, "toggle", 0.0) }
            }
            val nextBtn = Button(this@MainActivity).apply {
                text = "下一章 ⏭"
                textSize = 13f
                setTypeface(null, Typeface.BOLD)
                setTextColor(Color.parseColor("#111418"))
                background = roundedBg("#F3F6FA", 12, "#E4EAF2")
                stylePillButton(this)
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                setOnClickListener { SyncEngine.sendCommand(targetId, "next", 0.0) }
            }
            btnRow.addView(prevBtn)
            btnRow.addView(toggleBtn)
            btnRow.addView(nextBtn)
            root.addView(btnRow)
        }

        fun update(item: CardData, nowMs: Long) {
            lastPlayer = item.player
            platformBadge.text = FormatUtil.platformDisplayName(item.platform)
            nameText.text = item.name

            val isSelf = item.subTag == "本机"
            peerDot.visibility = if (isSelf) View.GONE else View.VISIBLE
            subTagText.text = item.subTag

            if (item.player.appName.isNotBlank()) {
                appBadge.text = item.player.appName
                appBadge.visibility = View.VISIBLE
            } else {
                appBadge.visibility = View.GONE
            }

            statusDot.background = roundedBg(if (item.player.isPlaying) "#1677FF" else "#CBD5E1", 4)
            trackText.text = item.player.displayTrackLine()
            trackText.setTextColor(Color.parseColor(if (item.player.hasMedia) "#111418" else "#94A0B0"))

            toggleBtn.text = if (item.player.isPlaying) "⏸ 暂停" else "▶ 播放"
            toggleBtn.background = if (item.player.isPlaying) cobaltGradientBg(12) else roundedBg("#111418", 12)

            root.background = roundedBg("#FFFFFF", 18, if (item.player.isPlaying) "#94C8FF" else "#E6ECF4", if (item.player.isPlaying) 1.2f else 1f)
            root.elevation = dpf(if (item.player.isPlaying) 4.5f else 2f)

            tickTimeline(nowMs)
        }

        fun tickTimeline(nowMs: Long) {
            if (scrubber.isDragging) return
            val maxDur = max(1.0, if (lastPlayer.duration > 0) lastPlayer.duration else 300.0)
            val pos = min(maxDur, lastPlayer.livePosition(nowMs))
            scrubber.setState(pos, maxDur, lastPlayer.isPlaying)
            posText.text = FormatUtil.formatSeconds(pos)
            posText.setTextColor(Color.parseColor(if (lastPlayer.isPlaying) "#1677FF" else "#5C6776"))
            durText.text = if (lastPlayer.duration > 0) FormatUtil.formatSeconds(lastPlayer.duration) else "--:--"
        }
    }
}
