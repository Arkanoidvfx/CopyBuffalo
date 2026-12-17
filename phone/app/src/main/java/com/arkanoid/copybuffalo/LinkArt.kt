package com.arkanoid.copybuffalo

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.*
import android.util.AttributeSet
import android.view.View
import kotlin.math.min

/** Scalable, offline illustration. The two displays share one sunset. */
class LinkArt(context: Context, attrs: AttributeSet) : View(context, attrs) {
    private val ink = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val logo = BitmapFactory.decodeResource(resources, R.drawable.buffalo)
    private val backdrop = LinearGradient(30f, 0f, 330f, 200f, 0xFF241D37.toInt(), 0xFF632E36.toInt(), Shader.TileMode.CLAMP)
    private val sky = LinearGradient(0f, 37f, 0f, 144f, intArrayOf(0xFFB55969.toInt(),0xFFFFAF61.toInt(),0xFFFFDF92.toInt()),null,Shader.TileMode.CLAMP)
    private var travel = 1f
    private var paired = false
    private var entrance: ValueAnimator? = null

    fun display(connected: Boolean) {
        paired = connected
        requestLayout()
        entrance?.cancel()
        if (ValueAnimator.areAnimatorsEnabled()) {
            entrance = ValueAnimator.ofFloat(0f, 1f).apply {
                duration = 720
                addUpdateListener { travel = it.animatedValue as Float; invalidate() }
                start()
            }
        } else { travel = 1f; invalidate() }
    }

    override fun onDetachedFromWindow() { entrance?.cancel(); super.onDetachedFromWindow() }
    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w)
        setMeasuredDimension(width, (width * if (paired) .40f else .53f).toInt())
    }

    override fun onDraw(c: Canvas) {
        val scale = width / 360f
        val height = this.height / scale
        val bounds = RectF(0f, 0f, 360f, height)
        c.scale(scale, scale)
        c.clipPath(Path().apply { addRoundRect(bounds, 23f, 23f, Path.Direction.CW) })
        ink.shader = backdrop
        ink.alpha = 255
        c.drawRect(bounds,ink)
        ink.shader = null
        c.translate(180f, height/2f)
        val k = min(1f, height/175f)
        c.scale(k,k)
        c.translate(-180f,-96f)
        fun color(v: Long) { ink.color = v.toInt() }
        fun box(x: Int,y: Int,w: Int,h: Int,r: Int,fill: Long) {
            color(fill)
            c.drawRoundRect(x.toFloat(),y.toFloat(),(x+w).toFloat(),(y+h).toFloat(),r.toFloat(),r.toFloat(),ink)
        }
        fun dot(x: Float,y: Float,r: Float,fill: Long) {
            color(fill); c.drawCircle(x,y,r,ink)
        }
        ink.style = Paint.Style.STROKE
        ink.strokeWidth = .8f
        for (r in 60..280 step 29) dot(196f, 214f, r.toFloat(), 0x29FFBA87)
        ink.style = Paint.Style.FILL
        repeat(48) { i -> dot(((i*137)%408-24).toFloat(), ((i*61)%173+5).toFloat(), if (i%7==0) 1.4f else .7f,0x80FFD9B6) }
        dot(133f,43f,12f,0xFFFFCC88)
        fun screen(x: Int,y: Int,w: Int,h: Int,r: Int) {
            c.save()
            c.clipPath(Path().apply { addRoundRect(RectF(x.toFloat(), y.toFloat(), (x+w).toFloat(),(y+h).toFloat()),r.toFloat(),r.toFloat(),Path.Direction.CW) })
            ink.shader = sky; ink.alpha = 255; c.drawPaint(ink); ink.shader = null
            c.translate(x.toFloat(), y.toFloat())
            c.scale(w/140f, h/94f)
            dot(104f,45f,21f,0xFFFFE8A8)
            color(0xFFDF633C)
            c.drawPath(Path().apply { moveTo(0f,45f); cubicTo(56f,87f,72f,22f,140f,58f); lineTo(140f,94f); lineTo(0f,94f);close() },ink)
            color(0xFF91364A)
            c.drawPath(Path().apply { moveTo(0f,54f); cubicTo(50f,40f,63f,101f,140f,53f); lineTo(140f,94f);lineTo(0f,94f);close() },ink)
            color(0xFF48283E)
            c.drawPath(Path().apply { moveTo(0f,82f); cubicTo(82f,93f,90f,49f,140f,68f);lineTo(140f,94f);lineTo(0f,94f);close() },ink)
            c.restore()
        }
        box(220,126,26,29,4,0xFFDAB6A5)
        box(197,153,72,5,3,0xFFFFE6CD)
        box(153,31,161,107,10,0xFFFFE8D6)
        box(155,33,157,103,9,0xFF241A26)
        screen(159,37,149,95,6)
        c.save()
        c.rotate(-8f,82f,100f)
        box(49,39,68,119,13,0xFFFFE7CC)
        box(51,41,64,115,12,0xFF1E1824)
        screen(54,44,58,109,10)
        box(73,47,20,5,3,0xFF241A26)
        box(70,146,26,2,1,0xFFFFEEDD)
        c.restore()
        for (i in 0..6) dot(108f+i*12f,92f,2.3f,0xFFFFF0D7)
        c.translate((travel-1)*64f,0f)
        dot(149f,92f,24f,0x33120919)
        dot(149f,90f,23f,if(paired) 0xFFBDFFDE else 0xFFFFF7EC)
        if (paired) {
            ink.strokeWidth = 4f; ink.strokeCap = Paint.Cap.ROUND; color(0xFF124B38)
            c.drawLine(139f,90f,146f,97f,ink); c.drawLine(146f,97f,159f,83f,ink)
        } else c.drawBitmap(logo,null,RectF(132f,73f,166f,107f),ink)
    }
}
