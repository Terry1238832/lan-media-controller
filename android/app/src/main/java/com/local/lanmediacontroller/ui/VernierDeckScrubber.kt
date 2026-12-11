package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.view.MotionEvent
import android.view.View
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

/**
 * Precision Machined Vernier Caliper Scrubber for Android:
 * - 45 rhythmic precision ticks (every 5th tall, smooth cosine edge fade-out, subtle lens magnification)
 * - Recessed machined track channel + cobalt optical fill
 * - 60fps exponentially damped liquid-glass bead thumb driven strictly in foreground
 */
class VernierDeckScrubber(
    ctx: Context,
    private val onPreview: (Double) -> Unit,
    private val onCommit: (Double) -> Unit
) : View(ctx) {
    private val tickCount = 45
    private var maxVal = 300.0
    private var targetVal = 0.0
    private var visualRatio = 0.0
    private var visualThumbScale = 1.0
    private var initialized = false
    private var isPlaying = false
    private var breathPhase = 0.0

    var isDragging = false
        private set

    private val wellPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#E6E9F0") }
    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val tickPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val thumbFillPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val thumbRimPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 1.4f)
    }
    private val specPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(230, 255, 255, 255) }
    private val dotPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor(OpticalTheme.COBALT) }
    private val rect = RectF()

    fun setTargetState(value: Double, maximum: Double, playing: Boolean, snapImmediately: Boolean) {
        maxVal = max(1.0, maximum)
        isPlaying = playing
        if (!isDragging) {
            targetVal = value.coerceIn(0.0, maxVal)
            val targetRatio = targetVal / maxVal
            if (!initialized || snapImmediately) {
                visualRatio = targetRatio
                initialized = true
                invalidate()
            }
        }
    }

    fun stepFrame(timeSec: Double, dt: Double) {
        val targetRatio = (targetVal / maxVal).coerceIn(0.0, 1.0)
        val speed = if (isDragging) 28.0 else 12.0
        val alpha = 1.0 - exp(-speed * dt)
        visualRatio += (targetRatio - visualRatio) * alpha

        val targetScale = if (isDragging) 1.18 else 1.0
        visualThumbScale += (targetScale - visualThumbScale) * (1.0 - exp(-18.0 * dt))

        breathPhase = if (isPlaying) (0.5 + 0.5 * sin(timeSec * (2.0 * PI / 5.0))) else 0.0
        invalidate()
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(MeasureSpec.getSize(widthMeasureSpec), OpticalTheme.dp(context, 36))
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val pad = OpticalTheme.dpf(context, 11f)
        val usable = max(1f, width - pad * 2f)
        fun calcVal(x: Float): Double {
            val r = ((x - pad) / usable).coerceIn(0f, 1f)
            return r.toDouble() * maxVal
        }

        when (event.action) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                isDragging = true
                targetVal = calcVal(event.x)
                onPreview(targetVal)
                invalidate()
                return true
            }
            MotionEvent.ACTION_MOVE -> {
                if (isDragging) {
                    targetVal = calcVal(event.x)
                    onPreview(targetVal)
                    invalidate()
                    return true
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                if (isDragging) {
                    targetVal = calcVal(event.x)
                    isDragging = false
                    parent?.requestDisallowInterceptTouchEvent(false)
                    invalidate()
                    onCommit(targetVal)
                    return true
                }
            }
        }
        return super.onTouchEvent(event)
    }

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        if (w <= OpticalTheme.dpf(context, 24f)) return

        val pad = OpticalTheme.dpf(context, 11f)
        val usable = max(1f, w - pad * 2f)
        val ratio = visualRatio.toFloat().coerceIn(0f, 1f)
        val thumbX = pad + ratio * usable
        val trackY = OpticalTheme.dpf(context, 23f)
        val trackH = OpticalTheme.dpf(context, 3.5f)

        // Recessed channel
        rect.set(pad, trackY - trackH * 0.5f, pad + usable, trackY + trackH * 0.5f)
        canvas.drawRoundRect(rect, trackH * 0.5f, trackH * 0.5f, wellPaint)

        // Cobalt active fill
        val fillW = max(0f, ratio * usable)
        if (fillW > 1f) {
            fillPaint.shader = LinearGradient(
                pad, trackY, pad + fillW, trackY,
                Color.parseColor("#53AEFF"), Color.parseColor(OpticalTheme.COBALT_DEEP),
                Shader.TileMode.CLAMP
            )
            rect.set(pad, trackY - trackH * 0.5f, pad + fillW, trackY + trackH * 0.5f)
            canvas.drawRoundRect(rect, trackH * 0.5f, trackH * 0.5f, fillPaint)
        }

        // 45 precision rhythmic ticks (every 5th tall + cosine fade-out + optical lens magnification)
        for (i in 0 until tickCount) {
            val frac = i.toFloat() / (tickCount - 1)
            val tx = pad + frac * usable
            val major = (i % 5 == 0)
            val passed = frac <= ratio + 0.004f

            val edgeDist = min(frac, 1f - frac)
            val tEdge = (edgeDist / 0.18f).coerceIn(0f, 1f)
            val edgeAlpha = 0.16 + 0.84 * (0.5 - 0.5 * cos(tEdge * PI))

            val distToLens = abs(frac - ratio)
            val nearLens = max(0f, 1f - distToLens / 0.075f)

            val tw = OpticalTheme.dpf(context, if (major) 1.5f else 1f)
            val th = OpticalTheme.dpf(context, (if (major) 12.5f else 6f) + nearLens * 2.5f)
            val ty = OpticalTheme.dpf(context, (if (major) 3f else 8f) - nearLens * 1.2f)

            tickPaint.color = when {
                passed && major -> Color.parseColor(OpticalTheme.COBALT)
                passed -> Color.parseColor("#82C0FF")
                major -> Color.parseColor("#B3BCCB")
                else -> Color.parseColor("#D7DCE5")
            }
            tickPaint.alpha = (min(1.0, edgeAlpha + nearLens * 0.25) * 255.0).toInt()
            rect.set(tx - tw * 0.5f, ty, tx + tw * 0.5f, ty + th)
            canvas.drawRoundRect(rect, tw * 0.5f, tw * 0.5f, tickPaint)
        }

        // Refractive liquid-glass lens thumb + two-layer shadow
        val thumbR = OpticalTheme.dpf(context, (9.5 * visualThumbScale).toFloat())
        val causticAlpha = if (isDragging) 90 else if (isPlaying) (54 + (breathPhase * 30).toInt()) else 28
        glowPaint.color = Color.argb(causticAlpha, 22, 119, 255)
        canvas.drawCircle(thumbX, trackY + OpticalTheme.dpf(context, 2f), thumbR + OpticalTheme.dpf(context, 3.8f), glowPaint)
        glowPaint.color = Color.argb(18, 15, 23, 42)
        canvas.drawCircle(thumbX, trackY + OpticalTheme.dpf(context, 1f), thumbR + OpticalTheme.dpf(context, 1.2f), glowPaint)

        thumbFillPaint.shader = LinearGradient(
            thumbX - thumbR, trackY - thumbR, thumbX + thumbR, trackY + thumbR,
            Color.WHITE, Color.parseColor("#DCEEFF"),
            Shader.TileMode.CLAMP
        )
        canvas.drawCircle(thumbX, trackY, thumbR, thumbFillPaint)

        thumbRimPaint.color = Color.parseColor(if (isPlaying || isDragging) OpticalTheme.COBALT else "#8CC4FF")
        canvas.drawCircle(thumbX, trackY, thumbR - OpticalTheme.dpf(context, 0.7f), thumbRimPaint)

        // Top-left optical specular crescent
        val specW = OpticalTheme.dpf(context, 3.4f)
        val specH = OpticalTheme.dpf(context, 1.9f)
        rect.set(
            thumbX - thumbR * 0.45f - specW * 0.5f,
            trackY - thumbR * 0.48f - specH * 0.5f,
            thumbX - thumbR * 0.45f + specW * 0.5f,
            trackY - thumbR * 0.48f + specH * 0.5f
        )
        canvas.drawOval(rect, specPaint)

        canvas.drawCircle(thumbX, trackY, OpticalTheme.dpf(context, 2.75f), dotPaint)
    }
}
