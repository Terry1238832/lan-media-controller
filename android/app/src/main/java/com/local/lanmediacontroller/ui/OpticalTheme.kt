package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.LayerDrawable
import android.view.MotionEvent
import android.view.View
import kotlin.math.max

/**
 * Architectural Porcelain + Single Optical Cobalt design tokens and crisp custom Canvas vector icons.
 * Zero emojis, zero purple/rainbow AI gradients.
 */
object OpticalTheme {
    const val STAGE_BG = "#F3F4F6"
    const val DECK_TOP = "#FFFFFF"
    const val DECK_BOTTOM = "#FAFBFD"
    const val RECESSED_WELL = "#EFF1F5"
    const val HAIRLINE = "#E1E5EC"
    const val ACTIVE_HAIRLINE = "#84BAFF"

    const val INK_PRIMARY = "#101318"
    const val INK_SECONDARY = "#5A6372"
    const val INK_MUTED = "#8E97A6"

    const val COBALT = "#1677FF"
    const val COBALT_LIGHT = "#42A5FF"
    const val COBALT_DEEP = "#0C56D9"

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

    /** Machined porcelain deck with outer hairline border + subtle 1dp inner top bevel highlight. */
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
            setStroke(max(1, dpf(ctx, 1f).toInt()), Color.argb(225, 255, 255, 255))
        }
        val layer = LayerDrawable(arrayOf(outer, innerBevel))
        val inset = max(1, dpf(ctx, 1f).toInt())
        layer.setLayerInset(1, inset, inset, inset, inset)
        return layer
    }

    fun tactileSecondaryDrawable(ctx: Context, radiusDp: Float = 14f): Drawable {
        val base = GradientDrawable(
            GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(Color.parseColor("#FAFBFD"), Color.parseColor("#EFF2F7"))
        ).apply {
            cornerRadius = dpf(ctx, radiusDp)
            setStroke(max(1, dpf(ctx, 1f).toInt()), Color.parseColor("#E0E4EC"))
        }
        val highlight = GradientDrawable().apply {
            setColor(Color.TRANSPARENT)
            cornerRadius = dpf(ctx, radiusDp - 1f)
            setStroke(max(1, dpf(ctx, 0.8f).toInt()), Color.argb(215, 255, 255, 255))
        }
        val layer = LayerDrawable(arrayOf(base, highlight))
        val inset = max(1, dpf(ctx, 1f).toInt())
        layer.setLayerInset(1, inset, inset, inset, inset)
        return layer
    }

    fun heroActuatorDrawable(ctx: Context, isPlaying: Boolean, radiusDp: Float = 14f): Drawable {
        val colors = if (isPlaying) {
            intArrayOf(Color.parseColor(COBALT_LIGHT), Color.parseColor(COBALT), Color.parseColor(COBALT_DEEP))
        } else {
            intArrayOf(Color.parseColor("#1D212A"), Color.parseColor("#0D1016"))
        }
        return GradientDrawable(
            if (isPlaying) GradientDrawable.Orientation.TL_BR else GradientDrawable.Orientation.TOP_BOTTOM,
            colors
        ).apply {
            cornerRadius = dpf(ctx, radiusDp)
            setStroke(
                max(1, dpf(ctx, 0.8f).toInt()),
                Color.argb(if (isPlaying) 70 else 36, 255, 255, 255)
            )
        }
    }

    /** Physical press depression feedback for any tactile button container. */
    fun attachTactilePress(view: View, pressedScale: Float = 0.96f) {
        view.setOnTouchListener { v, ev ->
            when (ev.action) {
                MotionEvent.ACTION_DOWN -> {
                    v.animate().scaleX(pressedScale).scaleY(pressedScale).alpha(0.92f).setDuration(90).start()
                }
                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                    v.animate().scaleX(1f).scaleY(1f).alpha(1f).setDuration(140).start()
                }
            }
            false
        }
    }
}

enum class VectorGlyph {
    PLAY, PAUSE, PREV, NEXT, SCAN, SLIDERS
}

/** Razor-sharp custom Canvas geometric vector icons (ZERO emojis). */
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
        fillPaint.color = tintColor
        strokePaint.color = tintColor
        strokePaint.strokeWidth = max(1.5f, s * 0.115f)

        when (glyph) {
            VectorGlyph.PLAY -> {
                path.reset()
                path.moveTo(ox + s * 0.24f, oy + s * 0.14f)
                path.lineTo(ox + s * 0.86f, oy + s * 0.50f)
                path.lineTo(ox + s * 0.24f, oy + s * 0.86f)
                path.close()
                canvas.drawPath(path, fillPaint)
            }
            VectorGlyph.PAUSE -> {
                val r = s * 0.08f
                rect.set(ox + s * 0.22f, oy + s * 0.16f, ox + s * 0.42f, oy + s * 0.84f)
                canvas.drawRoundRect(rect, r, r, fillPaint)
                rect.set(ox + s * 0.58f, oy + s * 0.16f, ox + s * 0.78f, oy + s * 0.84f)
                canvas.drawRoundRect(rect, r, r, fillPaint)
            }
            VectorGlyph.PREV -> {
                val r = s * 0.06f
                rect.set(ox + s * 0.14f, oy + s * 0.18f, ox + s * 0.26f, oy + s * 0.82f)
                canvas.drawRoundRect(rect, r, r, fillPaint)
                path.reset()
                path.moveTo(ox + s * 0.84f, oy + s * 0.18f)
                path.lineTo(ox + s * 0.34f, oy + s * 0.50f)
                path.lineTo(ox + s * 0.84f, oy + s * 0.82f)
                path.close()
                canvas.drawPath(path, fillPaint)
            }
            VectorGlyph.NEXT -> {
                val r = s * 0.06f
                rect.set(ox + s * 0.74f, oy + s * 0.18f, ox + s * 0.86f, oy + s * 0.82f)
                canvas.drawRoundRect(rect, r, r, fillPaint)
                path.reset()
                path.moveTo(ox + s * 0.16f, oy + s * 0.18f)
                path.lineTo(ox + s * 0.66f, oy + s * 0.50f)
                path.lineTo(ox + s * 0.16f, oy + s * 0.82f)
                path.close()
                canvas.drawPath(path, fillPaint)
            }
            VectorGlyph.SCAN -> {
                val pad = s * 0.16f
                rect.set(ox + pad, oy + pad, ox + s - pad, oy + s - pad)
                canvas.drawArc(rect, 35f, 290f, false, strokePaint)
                // Arrowhead at top-right
                path.reset()
                path.moveTo(ox + s * 0.76f, oy + s * 0.14f)
                path.lineTo(ox + s * 0.76f, oy + s * 0.34f)
                path.lineTo(ox + s * 0.56f, oy + s * 0.34f)
                canvas.drawPath(path, strokePaint)
            }
            VectorGlyph.SLIDERS -> {
                val y1 = oy + s * 0.26f
                val y2 = oy + s * 0.50f
                val y3 = oy + s * 0.74f
                canvas.drawLine(ox + s * 0.14f, y1, ox + s * 0.86f, y1, strokePaint)
                canvas.drawLine(ox + s * 0.14f, y2, ox + s * 0.86f, y2, strokePaint)
                canvas.drawLine(ox + s * 0.14f, y3, ox + s * 0.86f, y3, strokePaint)
                val knob = s * 0.10f
                canvas.drawLine(ox + s * 0.34f, y1 - knob, ox + s * 0.34f, y1 + knob, strokePaint)
                canvas.drawLine(ox + s * 0.68f, y2 - knob, ox + s * 0.68f, y2 + knob, strokePaint)
                canvas.drawLine(ox + s * 0.42f, y3 - knob, ox + s * 0.42f, y3 + knob, strokePaint)
            }
        }
    }
}

/** Mini sculpted porcelain dial brand mark matching the app icon. */
class OpticalDialMarkView(ctx: Context) : View(ctx) {
    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
    private val borderPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor(OpticalTheme.HAIRLINE)
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 1f)
    }
    private val ringPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.parseColor("#E1E6F0")
        style = Paint.Style.STROKE
        strokeWidth = OpticalTheme.dpf(ctx, 0.9f)
    }
    private val discPaint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val playPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
    private val triPath = Path()

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        val cx = w * 0.5f
        val cy = h * 0.5f
        val r = minOf(w, h) * 0.5f - OpticalTheme.dpf(context, 0.8f)

        canvas.drawCircle(cx, cy, r, bgPaint)
        canvas.drawCircle(cx, cy, r, borderPaint)
        canvas.drawCircle(cx, cy, r * 0.68f, ringPaint)

        val lensR = r * 0.41f
        discPaint.shader = LinearGradient(
            cx - lensR, cy - lensR, cx + lensR, cy + lensR,
            Color.parseColor("#63B8FF"), Color.parseColor("#0A45D8"),
            Shader.TileMode.CLAMP
        )
        canvas.drawCircle(cx, cy, lensR, discPaint)

        val ps = lensR * 0.42f
        triPath.reset()
        triPath.moveTo(cx - ps * 0.5f, cy - ps * 0.95f)
        triPath.lineTo(cx - ps * 0.5f, cy + ps * 0.95f)
        triPath.lineTo(cx + ps * 1.0f, cy)
        triPath.close()
        canvas.drawPath(triPath, playPaint)
    }
}
