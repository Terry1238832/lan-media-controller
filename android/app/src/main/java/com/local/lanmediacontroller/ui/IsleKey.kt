package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.*
import android.view.View
import androidx.core.graphics.PathParser
import kotlin.math.min

enum class Glyph(val label: String, svg: String, val solid: Boolean = false) {
    LOGO("声屿", "M2 15 Q7 12 12 15 T22 15 M5 19 Q8 17 12 19 T19 19"),
    SUN("海景", "M1 19 L8 7 L15 19 Z M12 14 L16 8 L23 19 H15 M15 5 a2 2 0 1 1 0.01 0"),
    SETTINGS("设置", "M4 6H8 M12 6H20 M4 18H12 M16 18H20 M4 12H14 M18 12H20 M8 4V8H12V4Z M14 10V14H18V10Z M12 16V20H16V16Z"),
    HUB("聚合中控台", "M3 4H10V11H3Z M14 4H21V11H14Z M3 14H10V21H3Z M14 14H21V21H14Z"),
    DEVICE("选择设备", "M3 4H21V17H3Z M12 17V20 M8 20H16"),
    WAVE("播放状态", "M3 10V14 M7 6V18 M12 3V21 M17 7V17 M21 10V14"),
    PLAY("播放", "M6 4 Q6 2 8 3 L21 11 Q22 12 21 13 L8 21 Q6 22 6 20 Z", true),
    PAUSE("暂停", "M5 4H10V20H5Z M14 4H19V20H14Z", true),
    PREV("上一首", "M4 4H7V20H4Z M7 12L20 4V20Z", true),
    NEXT("下一首", "M20 4H17V20H20Z M17 12L4 4V20Z", true),
    BACK("后退 15 秒", "M8 2V6H12 M8 6A9 9 0 1 1 4 10"),
    AHEAD("前进 15 秒", "M16 2V6H12 M16 6A9 9 0 1 0 20 10"),
    TIMER("定时暂停", "M9 2H15 M12 6A8 8 0 1 0 12.01 6 M12 9V14L15 16 M18 7L20 5"),
    FOCUS("沉浸模式", "M4 14V20H10 M14 4H20V10 M20 4L4 20"),
    EXIT("退出沉浸模式", "M4 10H10V4 M14 20V14H20 M4 4L10 10 M14 14L20 20"),
    DOWN("展开", "M6 9L12 15L18 9");

    val path: Path = requireNotNull(PathParser.createPathFromPathData(svg))
}

class IsleKey(context: Context, glyph: Glyph, private val sizeDp: Float = 23f) : View(context) {
    var icon = glyph
        set(value) {
            field = value
            contentDescription = value.label
            invalidate()
        }
    var tint = 0xfffff8f1.toInt()
        set(value) { field = value; invalidate() }
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        strokeWidth = 1.7f
        textSize = 8.7f
        textAlign = Paint.Align.CENTER
        typeface = Typeface.DEFAULT_BOLD
    }
    init { contentDescription = glyph.label }

    override fun drawableStateChanged() { super.drawableStateChanged(); invalidate() }

    override fun onDraw(c: Canvas) {
        val play = icon == Glyph.PLAY || icon == Glyph.PAUSE
        val r = min(width, height) / 2f
        c.save()
        c.translate(width / 2f, height / 2f)
        paint.style = Paint.Style.FILL
        if (play || isPressed || isFocused) {
            paint.color = if (play) (if (isPressed) 0xffffba80.toInt() else tint) else 0x30ffffff
            c.drawCircle(0f, 0f, r, paint)
        }
        val scale = min(2 * r, sizeDp * resources.displayMetrics.density) / 24
        c.scale(scale, scale)
        c.translate(-12f, -12f)
        if (icon == Glyph.LOGO) {
            paint.color = 0xffffba80.toInt()
            c.drawArc(5f, 5f, 19f, 19f, 180f, 180f, true, paint)
        }
        paint.color = if (play) CoastView.NIGHT else tint
        paint.style = if (icon.solid) Paint.Style.FILL else Paint.Style.STROKE
        c.drawPath(icon.path, paint)
        if (icon == Glyph.BACK || icon == Glyph.AHEAD) {
            paint.style = Paint.Style.FILL
            c.drawText("15", 12f, 16.5f, paint)
        }
        c.restore()
    }
}
