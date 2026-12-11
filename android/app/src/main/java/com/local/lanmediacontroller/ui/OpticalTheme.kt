package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.LayerDrawable
import android.view.MotionEvent
import android.view.View
import kotlin.math.max

/**
 * Warm Listening Room Tokens (Anthropic/Oura Ivory Paper + Terracotta + Sage + Tactile 3D Keycaps).
 * Zero emojis, zero generic SaaS blue.
 */
object OpticalTheme {
    const val STAGE_BG = "#F4EFE6"
    const val DECK_TOP = "#FFFDF8"
    const val DECK_BOTTOM = "#FAF6EE"
    const val RECESSED_WELL = "#ECE5D8"
    const val HAIRLINE = "#E2DACB"
    const val ACTIVE_HAIRLINE = "#D99375"

    const val INK_PRIMARY = "#1C1917"
    const val INK_SECONDARY = "#635C52"
    const val INK_MUTED = "#968E82"

    const val TERRACOTTA = "#D9653B"
    const val TERRACOTTA_LIGHT = "#E7815A"
    const val TERRACOTTA_DEEP = "#BC4D26"
    const val SAGE = "#4B8361"

    fun dp(ctx: Context, v: Int): Int = (v * ctx.resources.displayMetrics.density).toInt()
    fun dpf(ctx: Context, v: Float): Float = v * ctx.resources.displayMetrics.density

    fun roundedBg(
        ctx: Context,
        colorHex: String,
        radiusDp: Float,
        strokeHex: String? = null,
        strokeDp: Float = 1f
    ): GradientDrawable {
        return GradientDrawable().apply {
            setColor(Color.parseColor(colorHex))
            cornerRadius = dpf(ctx, radiusDp)
            if (strokeHex != null) {
                setStroke(max(1, dpf(ctx, strokeDp).toInt()), Color.parseColor(strokeHex))
            }
        }
    }

    fun deckSurfaceDrawable(ctx: Context, isPlaying: Boolean): Drawable {
        val radius = dpf(ctx, 22f)
        val outer = GradientDrawable(
            GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(Color.parseColor(DECK_TOP), Color.parseColor(DECK_BOTTOM))
        ).apply {
            cornerRadius = radius
            setStroke(
                max(1, dpf(ctx, if (isPlaying) 1.15f else 1f).toInt()),
                Color.parseColor(if (isPlaying) ACTIVE_HAIRLINE else HAIRLINE)
            )
        }
        val innerBevel = GradientDrawable().apply {
            setColor(Color.TRANSPARENT)
            cornerRadius = dpf(ctx, 21f)
            setStroke(max(1, dpf(ctx, 1f).toInt()), Color.argb(230, 255, 255, 255))
        }
        val layer = LayerDrawable(arrayOf(outer, innerBevel))
        val inset = max(1, dpf(ctx, 1f).toInt())
        layer.setLayerInset(1, inset, inset, inset, inset)
        return layer
    }

    /** Tactile 3D physical oat-linen keycap with warm bottom lip. */
    fun oatKeycapDrawable(ctx: Context, radiusDp: Float = 14f): Drawable {
        val lip = GradientDrawable().apply {
            setColor(Color.parseColor("#D4C9B6"))
            cornerRadius = dpf(ctx, radiusDp)
        }
        val face = GradientDrawable(
            GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(Color.parseColor("#FAF6EE"), Color.parseColor("#EFE8DA"))
        ).apply {
            cornerRadius = dpf(ctx, radiusDp)
            setStroke(max(1, dpf(ctx, 1f).toInt()), Color.parseColor("#DDD4C3"))
        }
        val layer = LayerDrawable(arrayOf(lip, face))
        val lipPx = max(2, dpf(ctx, 2.5f).toInt())
        layer.setLayerInset(0, 0, lipPx, 0, 0)
        layer.setLayerInset(1, 0, 0, 0, lipPx)
        return layer
    }

    /** Tactile 3D physical circular keycap for header scan & sliders icons. */
    fun circularKeycapDrawable(ctx: Context, active: Boolean): Drawable {
        val r = dpf(ctx, 19f)
        val lip = GradientDrawable().apply {
            setColor(Color.parseColor(if (active) "#B6522E" else "#D5CBB9"))
            cornerRadius = r
        }
        val face = GradientDrawable().apply {
            setColor(Color.parseColor(DECK_TOP))
            cornerRadius = r
            setStroke(max(1, dpf(ctx, 1f).toInt()), Color.parseColor(if (active) TERRACOTTA else "#DCD3C3"))
        }
        val layer = LayerDrawable(arrayOf(lip, face))
        val lipPx = max(2, dpf(ctx, 2f).toInt())
        layer.setLayerInset(0, 0, lipPx, 0, 0)
        layer.setLayerInset(1, 0, 0, 0, lipPx)
        return layer
    }

    /** Hero 3D keycap actuator (Espresso when paused, Terracotta Coral when playing). */
    fun heroKeycapDrawable(ctx: Context, isPlaying: Boolean, radiusDp: Float = 14f): Drawable {
        val lip = GradientDrawable().apply {
            setColor(Color.parseColor(if (isPlaying) "#A6401D" else "#0E0C0B"))
            cornerRadius = dpf(ctx, radiusDp)
        }
        val face = GradientDrawable(
            if (isPlaying) GradientDrawable.Orientation.TL_BR else GradientDrawable.Orientation.TOP_BOTTOM,
            if (isPlaying) {
                intArrayOf(Color.parseColor(TERRACOTTA_LIGHT), Color.parseColor(TERRACOTTA), Color.parseColor(TERRACOTTA_DEEP))
            } else {
                intArrayOf(Color.parseColor("#2A2623"), Color.parseColor("#181513"))
            }
        ).apply {
            cornerRadius = dpf(ctx, radiusDp)
            setStroke(max(1, dpf(ctx, 0.8f).toInt()), Color.argb(if (isPlaying) 60 else 32, 255, 255, 255))
        }
        val layer = LayerDrawable(arrayOf(lip, face))
        val lipPx = max(2, dpf(ctx, 2.5f).toInt())
        layer.setLayerInset(0, 0, lipPx, 0, 0)
        layer.setLayerInset(1, 0, 0, 0, lipPx)
        return layer
    }

    fun attachKeycapPress(view: View) {
        val dropPx = dpf(view.context, 1.8f)
        view.setOnTouchListener { v, ev ->
            when (ev.action) {
                MotionEvent.ACTION_DOWN -> {
                    v.animate().translationY(dropPx).alpha(0.95f).setDuration(80).start()
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    v.animate().translationY(0f).alpha(1f).setDuration(130).start()
                }
            }
            false
        }
    }
}

enum class VectorGlyph {
    PLAY, PAUSE, PREV, NEXT, SCAN, SLIDERS
}

/** Mathematically dead-center 16x16 vector icons (exact center = 8,8; zero wobble on rotation). */
class VectorIconView(
    ctx: Context,
    private var glyph: VectorGlyph,
    private var tintColor: Int = Color.parseColor(OpticalTheme.INK_PRIMARY)
) : View(ctx) {
    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.FILL }
    private val strokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val path = Path()
    private val rect = RectF()

    fun setGlyph(nextGlyph: VectorGlyph, nextColor: Int = tintColor) {
        glyph = nextGlyph
        tintColor = nextColor
        invalidate()
    }

    fun setTint(color: Int) {
        tintColor = color
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        val s = minOf(w, h)
        if (s <= 0f) return

        val ox = (w - s) * 0.5f
        val oy = (h - s) * 0.5f
        val u = s / 16f
        fun px(x: Float) = ox + x * u
        fun py(y: Float) = oy + y * u

        fillPaint.color = tintColor
        strokePaint.color = tintColor
        strokePaint.strokeWidth = max(1.5f, 1.55f * u)

        when (glyph) {
            VectorGlyph.PLAY -> {
                path.reset()
                path.moveTo(px(5.0f), py(2.8f))
                path.lineTo(px(13.4f), py(8.0f))
                path.lineTo(px(5.0f), py(13.2f))
                path.close()
                canvas.drawPath(path, fillPaint)
            }
            VectorGlyph.PAUSE -> {
                val r = 1.0f * u
                rect.set(px(4.2f), py(2.8f), px(6.9f), py(13.2f))
                canvas.drawRoundRect(rect, r, r, fillPaint)
                rect.set(px(9.1f), py(2.8f), px(11.8f), py(13.2f))
                canvas.drawRoundRect(rect, r, r, fillPaint)
            }
            VectorGlyph.PREV -> {
                val r = 0.8f * u
                rect.set(px(3.0f), py(3.2f), px(4.8f), py(12.8f))
                canvas.drawRoundRect(rect, r, r, fillPaint)
                path.reset()
                path.moveTo(px(13.0f), py(3.5f))
                path.lineTo(px(6.0f), py(8.0f))
                path.lineTo(px(13.0f), py(12.5f))
                path.close()
                canvas.drawPath(path, fillPaint)
            }
            VectorGlyph.NEXT -> {
                val r = 0.8f * u
                rect.set(px(11.2f), py(3.2f), px(13.0f), py(12.8f))
                canvas.drawRoundRect(rect, r, r, fillPaint)
                path.reset()
                path.moveTo(px(3.0f), py(3.5f))
                path.lineTo(px(10.0f), py(8.0f))
                path.lineTo(px(3.0f), py(12.5f))
                path.close()
                canvas.drawPath(path, fillPaint)
            }
            VectorGlyph.SCAN -> {
                // Exact 2-fold 180-degree symmetric dual arcs around dead-center (8, 8)
                val r = 4.8f * u
                val cx = px(8f)
                val cy = py(8f)
                rect.set(cx - r, cy - r, cx + r, cy + r)
                canvas.drawArc(rect, 205f, 135f, false, strokePaint)
                canvas.drawArc(rect, 25f, 135f, false, strokePaint)

                // Top-right arrowhead
                path.reset()
                path.moveTo(px(12.9f), py(3.7f))
                path.lineTo(px(12.55f), py(6.35f))
                path.lineTo(px(9.9f), py(6.1f))
                // Exact 180-deg reflected bottom-left arrowhead
                path.moveTo(px(3.1f), py(12.3f))
                path.lineTo(px(3.45f), py(9.65f))
                path.lineTo(px(6.1f), py(9.9f))
                canvas.drawPath(path, strokePaint)
            }
            VectorGlyph.SLIDERS -> {
                canvas.drawLine(px(2.5f), py(4f), px(13.5f), py(4f), strokePaint)
                canvas.drawLine(px(2.5f), py(8f), px(13.5f), py(8f), strokePaint)
                canvas.drawLine(px(2.5f), py(12f), px(13.5f), py(12f), strokePaint)
                canvas.drawLine(px(5.5f), py(2.3f), px(5.5f), py(5.7f), strokePaint)
                canvas.drawLine(px(10.8f), py(6.3f), px(10.8f), py(9.7f), strokePaint)
                canvas.drawLine(px(6.8f), py(10.3f), px(6.8f), py(13.7f), strokePaint)
            }
        }
    }
}

/** Mini Turntable Brand Emblem in header matching the app icon. */
class MiniTurntableEmblemView(ctx: Context) : View(ctx) {
    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#FAF5EB") }
    private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#DDD4C3")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 1f)
    }
    private val vinylPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#221F1D") }
    private val labelPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor(OpticalTheme.TERRACOTTA) }
    private val spindlePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.parseColor("#FAF5EB") }
    private val armPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#C7BDB0")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 1.7f)
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private val rect = RectF()
    private val armPath = Path()

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        val rad = OpticalTheme.dpf(context, 11f)
        rect.set(OpticalTheme.dpf(context, 0.6f), OpticalTheme.dpf(context, 0.6f), w - OpticalTheme.dpf(context, 0.6f), h - OpticalTheme.dpf(context, 0.6f))
        canvas.drawRoundRect(rect, rad, rad, bgPaint)
        canvas.drawRoundRect(rect, rad, rad, borderPaint)

        val vcx = w * 0.44f
        val vcy = h * 0.52f
        canvas.drawCircle(vcx, vcy, w * 0.31f, vinylPaint)
        canvas.drawCircle(vcx, vcy, w * 0.14f, labelPaint)
        canvas.drawCircle(vcx, vcy, w * 0.045f, spindlePaint)

        armPath.reset()
        armPath.moveTo(w * 0.78f, h * 0.23f)
        armPath.lineTo(w * 0.75f, h * 0.56f)
        armPath.lineTo(w * 0.64f, h * 0.67f)
        canvas.drawPath(armPath, armPaint)
        canvas.drawCircle(w * 0.78f, h * 0.23f, w * 0.07f, labelPaint)
    }
}
