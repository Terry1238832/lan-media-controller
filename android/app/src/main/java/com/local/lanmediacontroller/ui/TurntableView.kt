package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Shader
import android.view.View
import kotlin.math.abs
import kotlin.math.exp

/**
 * Live Foreground-Only Vinyl Turntable Platter + Articulated Tonearm for Android:
 * - Spinning matte charcoal vinyl with engraved grooves, anisotropic sheen, terracotta paper label & index dot
 * - Articulated champagne tonearm smoothly pivots onto the grooves when playing and parks when paused
 * - Zero background frames: driven strictly by Activity's foreground Choreographer.
 */
class TurntableView(ctx: Context) : View(ctx) {
    private var isPlaying = false
    private var platterAngle = 0f
    private var armAngle = -24f

    private val wellPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#EBE4D7") }
    private val wellBorderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#DDD4C4")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 1f)
    }
    private val shadowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(46, 26, 22, 19) }
    private val vinylPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val groovePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(140, 62, 57, 52)
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 0.65f)
    }
    private val sheenPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.argb(26, 255, 246, 232) }
    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val labelRingPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(145, 250, 245, 235)
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 0.9f)
    }
    private val ivoryPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#FAF6EE") }
    private val pinPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#2B2724") }

    private val armShadowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(56, 28, 25, 23)
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 3.2f)
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val armPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#D8CFC0")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 2.5f)
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val armHighlightPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#FFFBF2")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 0.9f)
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val headshellPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#F7F2E8") }
    private val headshellBorder = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#C5BBAE")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 0.9f)
    }
    private val pivotPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#F5EFE3") }
    private val pivotBorder = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#D4CBB9")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 1.1f)
    }
    private val pivotDotPaint = Paint(Paint.ANTI_ALIAS_FLAG)

    private val rect = RectF()
    private val sheenPath = Path()
    private val armPath = Path()

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(OpticalTheme.dp(context, 74), OpticalTheme.dp(context, 68))
    }

    fun setPlaying(playing: Boolean, snapImmediately: Boolean) {
        isPlaying = playing
        if (snapImmediately) {
            armAngle = if (playing) 6f else -24f
        }
        invalidate()
    }

    fun needsArmAnimation(): Boolean {
        val target = if (isPlaying) 6f else -24f
        return abs(target - armAngle) > 0.1f
    }

    fun stepFrame(dt: Double) {
        if (isPlaying) {
            platterAngle = ((platterAngle + dt * 95.0) % 360.0).toFloat()
        }
        val target = if (isPlaying) 6f else -24f
        val diff = target - armAngle
        if (abs(diff) > 0.05f) {
            armAngle += (diff * (1.0 - exp(-9.5 * dt))).toFloat()
        }
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val u = OpticalTheme.dpf(context, 1f)
        val vcx = 33f * u
        val vcy = 34f * u

        // Recessed oat well
        canvas.drawCircle(vcx, vcy, 32.5f * u, wellPaint)
        canvas.drawCircle(vcx, vcy, 32.5f * u, wellBorderPaint)

        // Platter shadow
        canvas.drawCircle(vcx, vcy + 2f * u, 30f * u, shadowPaint)

        // Rotating Vinyl Platter
        canvas.save()
        canvas.rotate(platterAngle, vcx, vcy)

        val vr = 29.5f * u
        vinylPaint.shader = LinearGradient(
            vcx - vr, vcy - vr, vcx + vr, vcy + vr,
            Color.parseColor("#2E2A26"), Color.parseColor("#181513"),
            Shader.TileMode.CLAMP
        )
        canvas.drawCircle(vcx, vcy, vr, vinylPaint)

        for (rDp in floatArrayOf(25.5f, 22.5f, 19.5f, 16.5f)) {
            canvas.drawCircle(vcx, vcy, rDp * u, groovePaint)
        }

        // Anisotropic sheen wedges
        val sr = 28f * u
        rect.set(vcx - sr, vcy - sr, vcx + sr, vcy + sr)
        sheenPath.reset()
        sheenPath.moveTo(vcx, vcy)
        sheenPath.arcTo(rect, -135f, 36f)
        sheenPath.close()
        sheenPath.moveTo(vcx, vcy)
        sheenPath.arcTo(rect, 45f, 36f)
        sheenPath.close()
        canvas.drawPath(sheenPath, sheenPaint)

        // Record Label
        val lr = 12f * u
        if (isPlaying) {
            labelPaint.shader = LinearGradient(
                vcx - lr, vcy - lr, vcx + lr, vcy + lr,
                Color.parseColor(OpticalTheme.TERRACOTTA_LIGHT),
                Color.parseColor(OpticalTheme.TERRACOTTA_DEEP),
                Shader.TileMode.CLAMP
            )
        } else {
            labelPaint.shader = null
            labelPaint.color = Color.parseColor("#C6BDB0")
        }
        canvas.drawCircle(vcx, vcy, lr, labelPaint)
        canvas.drawCircle(vcx, vcy, 8.5f * u, labelRingPaint)

        // Label index dot (makes vinyl spin unmistakably legible)
        canvas.drawCircle(vcx, vcy - 7.5f * u, 1.3f * u, ivoryPaint)

        // Spindle & pin
        canvas.drawCircle(vcx, vcy, 3.7f * u, ivoryPaint)
        canvas.drawCircle(vcx, vcy, 1.6f * u, pinPaint)
        canvas.restore()

        // Articulated Tonearm pivoting around top-right gimbal (62, 11)
        val pivX = 62f * u
        val pivY = 11f * u
        canvas.save()
        canvas.rotate(armAngle, pivX, pivY)

        armPath.reset()
        armPath.moveTo(pivX, pivY)
        armPath.lineTo(60f * u, 36f * u)
        armPath.lineTo(51f * u, 46f * u)

        canvas.save()
        canvas.translate(0f, 1.6f * u)
        canvas.drawPath(armPath, armShadowPaint)
        canvas.restore()

        canvas.drawPath(armPath, armPaint)
        canvas.drawPath(armPath, armHighlightPaint)

        // Sculpted cartridge headshell
        canvas.save()
        canvas.translate(50.2f * u, 47.2f * u)
        canvas.rotate(40f)
        rect.set(-3.7f * u, -5.6f * u, 3.7f * u, 5.6f * u)
        canvas.drawRoundRect(rect, 2.2f * u, 2.2f * u, headshellPaint)
        canvas.drawRoundRect(rect, 2.2f * u, 2.2f * u, headshellBorder)
        canvas.restore()
        canvas.restore()

        // Stationary gimbal pivot base
        canvas.drawCircle(pivX, pivY, 7f * u, pivotPaint)
        canvas.drawCircle(pivX, pivY, 7f * u, pivotBorder)
        pivotDotPaint.color = Color.parseColor(if (isPlaying) OpticalTheme.TERRACOTTA else "#B5ACA0")
        canvas.drawCircle(pivX, pivY, 2.5f * u, pivotDotPaint)
    }
}
