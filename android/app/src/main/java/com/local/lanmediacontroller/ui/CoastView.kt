package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.*
import android.os.SystemClock
import android.view.MotionEvent
import android.view.View
import kotlin.math.*

enum class Coast(val asset: String, val title: String, val artist: String, val tint: Int) {
    SUNSET("Amber", "落日航线", "海浪与钢琴", 0xffffba80.toInt()),
    NIGHT("Polar", "极光之夜", "夜雨与弦乐", 0xff8cefdc.toInt()),
    DAY("Blue", "晴空海岸", "微风与风铃", 0xffabdcff.toInt())
}

class CoastView(context: Context) : View(context) {
    private fun layer(file: String): Bitmap = context.assets.open(file).use { BitmapFactory.decodeStream(it) }
    private val sail = layer("Sail.png")
    private var sky: Bitmap? = null
    private var island: Bitmap? = null
    private val density = resources.displayMetrics.density
    private val brush = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val rect = RectF()
    private val path = Path()
    private var fade: Shader? = null
    private var glow: Shader? = null
    private var beam: Shader? = null
    private var scene: Coast? = null
    var active = false
        set(value) { field = value; invalidate() }
    var focus = false
        set(value) { field = value; layoutCoast(); invalidate() }
    var ratio = 0f
        set(value) { field = value.coerceIn(0f, 1f); invalidate() }
    var seekable = false
    var scrub: (Float?, Boolean) -> Unit = { _, _ -> }
    private var dragging = false
    private var h = 0f
    private var s = 0f
    private var anchor = 0f
    private var lamp = 0f
    private var water = 0f
    private var span = 0f
    private val boatX get() = width * .115f + ratio * span

    fun change(value: Coast) {
        if (scene == value) return
        scene = value
        sky = layer(value.asset + ".jpg")
        island = layer(value.asset + ".png")
        invalidate()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) = layoutCoast()

    private fun layoutCoast() {
        if (width == 0 || height == 0) return
        val wide = width / density >= 730 && height / density >= 470
        val reserve = density * when {
            height / density < 470 -> 125
            wide -> 245
            else -> 300
        }
        h = if (focus) height.toFloat() else min(height.toFloat(), max(height * .68f, (height - reserve) / .59f))
        val portrait = width < h
        s = min(width / (if (portrait) 1030f else 1350f), h / 940f)
        anchor = width * (if (portrait) .85f else .783f)
        water = h * .565f
        lamp = water - 299f * s
        span = width * (if (portrait) .425f else .455f)
        beam = LinearGradient(anchor, 0f, .22f * width, 0f, 0x80ffdb8c.toInt(), 0x00ffdb8c, Shader.TileMode.CLAMP)
        glow = RadialGradient(anchor, lamp, 48 * s, intArrayOf(Color.WHITE, 0x66ffdc7a, 0x00ffdc7a), null, Shader.TileMode.CLAMP)
        fade = LinearGradient(0f, 0f, 0f, h, intArrayOf(
            0x94090f20.toInt(), 0x00090f20, 0x00090f20, if (focus) 0x17090f20 else 0x77090f20,
            if (focus) 0x55090f20 else 0xf6090f20.toInt(), NIGHT
        ), floatArrayOf(0f, .22f, .49f, .60f, .82f, 1f), Shader.TileMode.CLAMP)
    }

    override fun onDraw(canvas: Canvas) {
        canvas.drawColor(NIGHT)
        if (s <= 0) return
        val phase = if (active) SystemClock.elapsedRealtime() / 1000.0 else 0.0
        val middle = width * (if (width < h) .38f else .5f)
        val half = max(width / 2f, h * .8f)
        brush.style = Paint.Style.FILL
        brush.color = Color.WHITE
        rect.set(middle - half, 0f, middle + half, h)
        sky?.let { canvas.drawBitmap(it, null, rect, brush) }
        brush.color = 0x77090f20
        canvas.drawOval(anchor - 264*s, water + 5*s, anchor + 330*s, water + 64*s, brush)
        brush.color = Color.WHITE
        rect.set(anchor - 400*s, water - 400*s, anchor + 400*s, water + 80*s)
        island?.let { canvas.drawBitmap(it, null, rect, brush) }
        val reach = anchor - .22f * width
        val end = lamp + reach * (.07f + .09f * sin(phase * .43).toFloat())
        path.rewind()
        path.moveTo(anchor, lamp)
        path.lineTo(anchor - reach, end - reach * .075f)
        path.lineTo(anchor - reach, end + reach * .075f)
        path.close()
        brush.shader = beam
        canvas.drawPath(path, brush)
        brush.shader = glow
        canvas.drawCircle(anchor, lamp, 48 * s, brush)
        brush.shader = null
        brush.style = Paint.Style.STROKE
        brush.color = 0xde090f20.toInt()
        brush.strokeWidth = max(1.15f * density, 2 * s)
        for (i in 0..5) {
            val x = width * (.12f + .032f * i + .016f * sin(phase * .17).toFloat())
            val y = h * (.29f + .024f * sin(i * 2.6 + phase * .24).toFloat())
            val d = max(4f * density, 8 * s)
            val up = d * (.46f + .22f * sin(phase * 3 + i).toFloat())
            path.rewind()
            path.moveTo(x - d, y - up)
            path.quadTo(x - d / 3, y - up, x, y)
            path.quadTo(x + d / 3, y - up, x + d, y - up)
            canvas.drawPath(path, brush)
        }
        brush.color = Color.WHITE
        brush.style = Paint.Style.FILL
        val bx = boatX
        val by = water + s * 2 * sin(phase * 1.21).toFloat()
        canvas.save()
        canvas.rotate(2.4f * sin(phase * 1.64).toFloat(), bx, by)
        rect.set(bx - 48*s, by - 86*s, bx + 48*s, by + 10*s)
        canvas.drawBitmap(sail, null, rect, brush)
        canvas.restore()
        brush.shader = fade
        canvas.drawRect(0f, 0f, width.toFloat(), h, brush)
        brush.shader = null
        if (dragging) {
            brush.strokeWidth = density
            val start = width * .115f
            canvas.drawLine(start, water, start + span, water, brush)
        }
        if (active) postInvalidateDelayed(42)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                val radius = max(26 * density, 45 * s)
                if (!seekable || abs(event.x - boatX) > radius || abs(event.y - water + 34*s) > radius) return false
                dragging = true
            }
            MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP -> {
                if (!dragging) return false
                val done = event.actionMasked == MotionEvent.ACTION_UP
                dragging = !done
                scrub(((event.x - .115f * width) / span).coerceIn(0f, 1f), done)
            }
            MotionEvent.ACTION_CANCEL -> { dragging = false; scrub(null, false) }
        }
        invalidate()
        return true
    }

    companion object { val NIGHT = 0xff090f20.toInt() }
}
