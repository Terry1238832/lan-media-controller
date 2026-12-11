package com.local.lanmediacontroller.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.view.View
import kotlin.math.exp
import kotlin.math.sin

/**
 * Foreground-only 4-bar spring-damped acoustic micro-equalizer.
 * Driven strictly by the Activity's foreground Choreographer; completely idle when paused or backgrounded.
 */
class AcousticWaveView(ctx: Context) : View(ctx) {
    private val barCount = 4
    private val heights = DoubleArray(barCount) { 3.5 }
    private val phases = doubleArrayOf(0.0, 1.45, 2.85, 4.15)
    private val freqs = doubleArrayOf(4.3, 5.7, 3.9, 5.1)
    private var isPlaying = false

    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val rect = RectF()

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(OpticalTheme.dp(context, 24), OpticalTheme.dp(context, 18))
    }

    fun setPlaying(playing: Boolean, snapImmediately: Boolean) {
        isPlaying = playing
        if (snapImmediately) {
            for (i in 0 until barCount) {
                heights[i] = if (playing) (if (i % 2 == 0) 11.5 else 7.5) else 3.5
            }
        }
        invalidate()
    }

    fun stepFrame(timeSec: Double, dt: Double) {
        val factor = 1.0 - exp(-14.0 * dt)
        for (i in 0 until barCount) {
            val target = if (isPlaying) {
                val wave = 0.5 + 0.5 * sin(timeSec * freqs[i] + phases[i])
                val harmonic = 0.5 + 0.5 * sin(timeSec * (freqs[i] * 0.53) + phases[i] * 1.7)
                4.0 + (wave * 0.65 + harmonic * 0.35) * 12.5
            } else {
                3.5
            }
            heights[i] += (target - heights[i]) * factor
        }
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val barW = OpticalTheme.dpf(context, 2.6f)
        val gap = OpticalTheme.dpf(context, 3.4f)
        val totalW = barCount * barW + (barCount - 1) * gap
        val startX = (width - totalW) * 0.5f
        val cy = height * 0.5f

        paint.color = Color.parseColor(if (isPlaying) OpticalTheme.COBALT else "#CBD2DD")

        for (i in 0 until barCount) {
            val hPx = OpticalTheme.dpf(context, heights[i].toFloat().coerceIn(3f, 17f))
            val x = startX + i * (barW + gap)
            rect.set(x, cy - hPx * 0.5f, x + barW, cy + hPx * 0.5f)
            canvas.drawRoundRect(rect, barW * 0.5f, barW * 0.5f, paint)
        }
    }
}
