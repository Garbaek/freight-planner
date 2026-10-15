package lan.asta.freightcopilot

import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorFilter
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PixelFormat
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.util.TypedValue
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.CheckBox
import android.widget.TextView

// The decoration drawn over a theme's background, inside the screen frame.
enum class Backdrop { NONE, HAZARD, GILT, CONTRABAND }

// Every colour the display uses, by role. The default palette is the original logistics terminal; the others are
// supporter themes. The layout XML is written in the default palette and recoloured from it when a theme loads.
data class Palette(
    val id: String,
    val name: String,
    val blurb: String,
    val window: Int, val bgTop: Int, val bgMid: Int, val bgBottom: Int, val frame: Int,
    val accent: Int, val accentBright: Int, val highlight: Int,
    val textBright: Int, val textPrimary: Int, val textBody: Int, val textCard: Int, val textSoft: Int,
    val textMuted: Int, val textDim: Int, val textHint: Int, val headline: Int,
    val error: Int, val success: Int, val packing: Int,
    val panelStart: Int, val panelEnd: Int, val panelStroke: Int,
    val brightStart: Int, val brightEnd: Int,
    val buttonStart: Int, val buttonEnd: Int, val buttonPressed: Int,
    val outlineFill: Int, val outlineStroke: Int, val outlinePressed: Int,
    val inputFill: Int,
    val card: Int, val cardCurrent: Int, val divider: Int, val dividerCurrent: Int, val sectionFill: Int,
    val sansFamily: String = "sans-serif-condensed",
    val corner: Int = 2,
    val backdrop: Backdrop = Backdrop.NONE,
    val supporter: Boolean = true
)

object Themes {
    val terminal = Palette(
        id = "terminal", name = "Logistics Terminal", blurb = "The standard cyan cockpit display.",
        window = 0xFF020708.toInt(), bgTop = 0xFF0B1C20.toInt(), bgMid = 0xFF061114.toInt(), bgBottom = 0xFF020708.toInt(), frame = 0xFF315A62.toInt(),
        accent = 0xFF65D8DE.toInt(), accentBright = 0xFFA8F5F3.toInt(), highlight = 0xFFE6C879.toInt(),
        textBright = 0xFFFFFFFF.toInt(), textPrimary = 0xFFEAF7F5.toInt(), textBody = 0xFFC8D8DA.toInt(), textCard = 0xFFD8E7E7.toInt(), textSoft = 0xFFAFC4C7.toInt(),
        textMuted = 0xFF8FB1B6.toInt(), textDim = 0xFF66878D.toInt(), textHint = 0xFF597B82.toInt(), headline = 0xFFF3EBC9.toInt(),
        error = 0xFFFF998D.toInt(), success = 0xFF7CD3B1.toInt(), packing = 0xFFC797C9.toInt(),
        panelStart = 0xFF10292F.toInt(), panelEnd = 0xFF0A1D22.toInt(), panelStroke = 0xFF315A62.toInt(),
        brightStart = 0xFF143A40.toInt(), brightEnd = 0xFF0C282D.toInt(),
        buttonStart = 0xFF1C4C53.toInt(), buttonEnd = 0xFF12343A.toInt(), buttonPressed = 0xFF2B6970.toInt(),
        outlineFill = 0xFF09181C.toInt(), outlineStroke = 0xFF416B73.toInt(), outlinePressed = 0xFF1A363C.toInt(),
        inputFill = 0xFF071518.toInt(),
        card = 0xFF08191D.toInt(), cardCurrent = 0xFF10353B.toInt(), divider = 0xFF23454B.toInt(), dividerCurrent = 0xFF37757C.toInt(), sectionFill = 0xFF061417.toInt(),
        supporter = false
    )

    val industrialHauler = Palette(
        id = "industrial_hauler", name = "Industrial Hauler", blurb = "Steel grey and hazard yellow for bulk cargo work.",
        window = 0xFF0C0D0E.toInt(), bgTop = 0xFF22252A.toInt(), bgMid = 0xFF16181B.toInt(), bgBottom = 0xFF0C0D0E.toInt(), frame = 0xFF4E545B.toInt(),
        accent = 0xFFF5B800.toInt(), accentBright = 0xFFFFD84A.toInt(), highlight = 0xFFFF8A1F.toInt(),
        textBright = 0xFFFFFFFF.toInt(), textPrimary = 0xFFF2F0EA.toInt(), textBody = 0xFFD3D0C8.toInt(), textCard = 0xFFE2DFD8.toInt(), textSoft = 0xFFBDB9B0.toInt(),
        textMuted = 0xFFA29E95.toInt(), textDim = 0xFF7D7971.toInt(), textHint = 0xFF6E6A63.toInt(), headline = 0xFFFFE7A3.toInt(),
        error = 0xFFFF6E5E.toInt(), success = 0xFF9BD46A.toInt(), packing = 0xFF7DB6E8.toInt(),
        panelStart = 0xFF26292D.toInt(), panelEnd = 0xFF1C1E21.toInt(), panelStroke = 0xFF4E545B.toInt(),
        brightStart = 0xFF2F2B1E.toInt(), brightEnd = 0xFF221F16.toInt(),
        buttonStart = 0xFF57460A.toInt(), buttonEnd = 0xFF3B3007.toInt(), buttonPressed = 0xFF75600F.toInt(),
        outlineFill = 0xFF17191B.toInt(), outlineStroke = 0xFF5C6168.toInt(), outlinePressed = 0xFF2B2E32.toInt(),
        inputFill = 0xFF121315.toInt(),
        card = 0xFF1C1E21.toInt(), cardCurrent = 0xFF2D2817.toInt(), divider = 0xFF3A3D42.toInt(), dividerCurrent = 0xFF7A6214.toInt(), sectionFill = 0xFF151618.toInt(),
        corner = 1, backdrop = Backdrop.HAZARD
    )

    val luxuryTrader = Palette(
        id = "luxury_trader", name = "Luxury Trader", blurb = "Black, gold and serif lettering for high-margin runs.",
        window = 0xFF050403.toInt(), bgTop = 0xFF1A1610.toInt(), bgMid = 0xFF0D0B08.toInt(), bgBottom = 0xFF050403.toInt(), frame = 0xFF6B5A35.toInt(),
        accent = 0xFFE8C77A.toInt(), accentBright = 0xFFF8E3AE.toInt(), highlight = 0xFFC48A62.toInt(),
        textBright = 0xFFFFF8EA.toInt(), textPrimary = 0xFFF7F0E1.toInt(), textBody = 0xFFD9CFBD.toInt(), textCard = 0xFFE6DDCB.toInt(), textSoft = 0xFFC4B9A4.toInt(),
        textMuted = 0xFFA3977F.toInt(), textDim = 0xFF80755F.toInt(), textHint = 0xFF746A57.toInt(), headline = 0xFFF4DA94.toInt(),
        error = 0xFFE88B7E.toInt(), success = 0xFF8CCB9B.toInt(), packing = 0xFFA9B8D6.toInt(),
        panelStart = 0xFF1A1611.toInt(), panelEnd = 0xFF110E0A.toInt(), panelStroke = 0xFF5A4B2C.toInt(),
        brightStart = 0xFF241D12.toInt(), brightEnd = 0xFF17120B.toInt(),
        buttonStart = 0xFF6E5521.toInt(), buttonEnd = 0xFF4A3814.toInt(), buttonPressed = 0xFF8C6D2C.toInt(),
        outlineFill = 0xFF0F0C09.toInt(), outlineStroke = 0xFF6B5A35.toInt(), outlinePressed = 0xFF221B11.toInt(),
        inputFill = 0xFF0C0A07.toInt(),
        card = 0xFF14110C.toInt(), cardCurrent = 0xFF241C10.toInt(), divider = 0xFF3A3122.toInt(), dividerCurrent = 0xFF8A6D33.toInt(), sectionFill = 0xFF0E0C08.toInt(),
        sansFamily = "serif", corner = 4, backdrop = Backdrop.GILT
    )

    val smuggler = Palette(
        id = "smuggler", name = "Smuggler", blurb = "Black and signal red, with a manifest nobody asked to see.",
        window = 0xFF050202.toInt(), bgTop = 0xFF1C0B0C.toInt(), bgMid = 0xFF0F0607.toInt(), bgBottom = 0xFF050202.toInt(), frame = 0xFF5A2328.toInt(),
        accent = 0xFFE5484D.toInt(), accentBright = 0xFFFF8A8E.toInt(), highlight = 0xFFD6A04B.toInt(),
        textBright = 0xFFFFFFFF.toInt(), textPrimary = 0xFFF2E9E7.toInt(), textBody = 0xFFD4C6C4.toInt(), textCard = 0xFFE3D7D5.toInt(), textSoft = 0xFFBCA9A7.toInt(),
        textMuted = 0xFF9C8583.toInt(), textDim = 0xFF7A6462.toInt(), textHint = 0xFF6E5755.toInt(), headline = 0xFFF4E3D7.toInt(),
        error = 0xFFFFA07A.toInt(), success = 0xFF8FCF8A.toInt(), packing = 0xFFB08BD9.toInt(),
        panelStart = 0xFF1F0D0F.toInt(), panelEnd = 0xFF140809.toInt(), panelStroke = 0xFF5A2328.toInt(),
        brightStart = 0xFF2A1013.toInt(), brightEnd = 0xFF1B0A0C.toInt(),
        buttonStart = 0xFF6B1A20.toInt(), buttonEnd = 0xFF4A1116.toInt(), buttonPressed = 0xFF8A242B.toInt(),
        outlineFill = 0xFF120707.toInt(), outlineStroke = 0xFF6A2C31.toInt(), outlinePressed = 0xFF2A1214.toInt(),
        inputFill = 0xFF0E0506.toInt(),
        card = 0xFF170A0B.toInt(), cardCurrent = 0xFF2A0F12.toInt(), divider = 0xFF3D1A1D.toInt(), dividerCurrent = 0xFF8A2A31.toInt(), sectionFill = 0xFF110607.toInt(),
        corner = 0, backdrop = Backdrop.CONTRABAND
    )

    val all = listOf(terminal, industrialHauler, luxuryTrader, smuggler)

    fun byId(id: String?): Palette = all.firstOrNull { it.id == id } ?: terminal
}

// Builds a palette's drawables and recolours views that were inflated in the default palette.
class ThemePainter(private val palette: Palette, private val density: Float) {
    private fun dp(value: Int): Int = (value * density).toInt()

    fun background(): Drawable = ThemeBackdrop(palette, density)

    fun panel(bright: Boolean = false): Drawable = GradientDrawable(
        GradientDrawable.Orientation.LEFT_RIGHT,
        if (bright) intArrayOf(palette.brightStart, palette.brightEnd) else intArrayOf(palette.panelStart, palette.panelEnd)
    ).apply {
        cornerRadius = dp(palette.corner).toFloat()
        setStroke(dp(if (bright) 2 else 1), if (bright) palette.accent else palette.panelStroke)
    }

    fun card(fill: Int, stroke: Int, strokeWidth: Int = 1): Drawable = GradientDrawable().apply {
        cornerRadius = dp(palette.corner).toFloat()
        setColor(fill)
        setStroke(dp(strokeWidth), stroke)
    }

    fun button(): Drawable = StateListDrawable().apply {
        addState(intArrayOf(android.R.attr.state_pressed), card(palette.buttonPressed, palette.accentBright))
        addState(intArrayOf(), GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT, intArrayOf(palette.buttonStart, palette.buttonEnd)).apply {
            cornerRadius = dp(palette.corner).toFloat()
            setStroke(dp(1), palette.accent)
        })
    }

    fun outlineButton(): Drawable = StateListDrawable().apply {
        addState(intArrayOf(android.R.attr.state_pressed), card(palette.outlinePressed, palette.highlight))
        addState(intArrayOf(), card(palette.outlineFill, palette.outlineStroke))
    }

    fun input(): Drawable = card(palette.inputFill, palette.outlineStroke).also {
        (it as GradientDrawable).setPadding(dp(12), dp(4), dp(12), dp(4))
    }

    fun typeface(monospace: Boolean, style: Int): Typeface =
        Typeface.create(if (monospace) "monospace" else palette.sansFamily, style)

    // The layout's tags name the drawable each view is given; its colours are the default palette's.
    fun applyTo(view: View) {
        when (view.tag) {
            "mfd_background" -> view.background = background()
            "mfd_panel" -> view.background = panel()
            "mfd_panel_bright" -> view.background = panel(bright = true)
            "mfd_button" -> view.background = button()
            "mfd_button_outline" -> view.background = outlineButton()
            "mfd_input" -> view.background = input()
            else -> (view.background as? ColorDrawable)?.let { view.setBackgroundColor(remap(it.color)) }
        }
        if (view is TextView) {
            view.setTextColor(remap(view.currentTextColor))
            view.setHintTextColor(remap(view.currentHintTextColor))
            val style = view.typeface?.style ?: Typeface.NORMAL
            view.typeface = typeface(isMonospace(view.typeface), style)
            // Button labels were sized for the condensed face; a wider one shrinks to stay on a single line.
            if (view is Button && view !is CheckBox) {
                view.maxLines = 1
                view.setAutoSizeTextTypeUniformWithConfiguration(8, maxOf(9, (view.textSize / view.resources.displayMetrics.scaledDensity).toInt()), 1, TypedValue.COMPLEX_UNIT_SP)
            }
        }
        if (view is CheckBox) view.buttonTintList = ColorStateList.valueOf(palette.accent)
        if (view is ViewGroup) for (index in 0 until view.childCount) applyTo(view.getChildAt(index))
    }

    private fun isMonospace(face: Typeface?): Boolean {
        val paint = Paint().apply { typeface = face }
        return paint.measureText("i") == paint.measureText("W")
    }

    private fun remap(color: Int): Int = when (color or 0xFF000000.toInt()) {
        Themes.terminal.accent -> palette.accent
        Themes.terminal.highlight -> palette.highlight
        Themes.terminal.textBright -> palette.textBright
        Themes.terminal.textPrimary -> palette.textPrimary
        Themes.terminal.textBody -> palette.textBody
        Themes.terminal.textSoft -> palette.textSoft
        Themes.terminal.textMuted -> palette.textMuted
        Themes.terminal.textDim -> palette.textDim
        Themes.terminal.textHint -> palette.textHint
        Themes.terminal.headline -> palette.headline
        Themes.terminal.error -> palette.error
        else -> color
    }
}

// The screen's backdrop: a dark vertical gradient, an inset frame, and the theme's decoration.
private class ThemeBackdrop(private val palette: Palette, private val density: Float) : Drawable() {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = Path()
    private val frame = RectF()

    override fun draw(canvas: Canvas) {
        val bounds = bounds
        val gradient = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, intArrayOf(palette.bgTop, palette.bgMid, palette.bgBottom))
        gradient.bounds = bounds
        gradient.draw(canvas)

        val inset = 5 * density
        frame.set(bounds.left + inset, bounds.top + inset, bounds.right - inset, bounds.bottom - inset)
        when (palette.backdrop) {
            Backdrop.HAZARD -> drawHazard(canvas)
            Backdrop.GILT -> drawGilt(canvas)
            Backdrop.CONTRABAND -> drawContraband(canvas)
            Backdrop.NONE -> {}
        }
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = density
        paint.color = palette.frame
        canvas.drawRoundRect(frame, 3 * density, 3 * density, paint)
    }

    // Yellow and black chevron tape along the bottom edge.
    private fun drawHazard(canvas: Canvas) {
        val band = 7 * density
        val stripe = 14 * density
        val top = frame.bottom - band
        canvas.save()
        canvas.clipRect(frame.left, top, frame.right, frame.bottom)
        paint.style = Paint.Style.FILL
        paint.color = 0xFF111111.toInt()
        canvas.drawRect(frame.left, top, frame.right, frame.bottom, paint)
        paint.color = Color.argb(150, Color.red(palette.accent), Color.green(palette.accent), Color.blue(palette.accent))
        var x = frame.left - band
        while (x < frame.right) {
            path.reset()
            path.moveTo(x, frame.bottom)
            path.lineTo(x + band, top)
            path.lineTo(x + band + stripe / 2, top)
            path.lineTo(x + stripe / 2, frame.bottom)
            path.close()
            canvas.drawPath(path, paint)
            x += stripe
        }
        canvas.restore()
    }

    // A thin second frame inside the first, with gold corner pieces.
    private fun drawGilt(canvas: Canvas) {
        val inner = RectF(frame.left + 5 * density, frame.top + 5 * density, frame.right - 5 * density, frame.bottom - 5 * density)
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = density
        paint.color = Color.argb(110, Color.red(palette.accent), Color.green(palette.accent), Color.blue(palette.accent))
        canvas.drawRect(inner, paint)
        paint.color = palette.accent
        paint.strokeWidth = 2 * density
        corners(canvas, inner, 22 * density)
    }

    // Faint scan lines, red corner brackets and an off-the-books stamp.
    private fun drawContraband(canvas: Canvas) {
        paint.style = Paint.Style.FILL
        paint.color = Color.argb(10, 255, 255, 255)
        var y = frame.top
        while (y < frame.bottom) {
            canvas.drawRect(frame.left, y, frame.right, y + density, paint)
            y += 4 * density
        }
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = 2 * density
        paint.color = palette.accent
        corners(canvas, RectF(frame.left + 4 * density, frame.top + 4 * density, frame.right - 4 * density, frame.bottom - 4 * density), 28 * density)

        val stamp = "NO MANIFEST  //  NO QUESTIONS"
        paint.style = Paint.Style.FILL
        paint.typeface = Typeface.create("monospace", Typeface.BOLD)
        paint.textSize = frame.width() / stamp.length * 1.25f
        paint.textAlign = Paint.Align.CENTER
        paint.color = Color.argb(16, Color.red(palette.accent), Color.green(palette.accent), Color.blue(palette.accent))
        canvas.save()
        canvas.rotate(-12f, frame.centerX(), frame.centerY())
        canvas.drawText(stamp, frame.centerX(), frame.centerY() + paint.textSize / 3, paint)
        canvas.restore()
    }

    private fun corners(canvas: Canvas, box: RectF, length: Float) {
        canvas.drawLine(box.left, box.top, box.left + length, box.top, paint)
        canvas.drawLine(box.left, box.top, box.left, box.top + length, paint)
        canvas.drawLine(box.right, box.top, box.right - length, box.top, paint)
        canvas.drawLine(box.right, box.top, box.right, box.top + length, paint)
        canvas.drawLine(box.left, box.bottom, box.left + length, box.bottom, paint)
        canvas.drawLine(box.left, box.bottom, box.left, box.bottom - length, paint)
        canvas.drawLine(box.right, box.bottom, box.right - length, box.bottom, paint)
        canvas.drawLine(box.right, box.bottom, box.right, box.bottom - length, paint)
    }

    override fun setAlpha(alpha: Int) {}
    override fun setColorFilter(colorFilter: ColorFilter?) {}
    @Deprecated("Deprecated in Java")
    override fun getOpacity(): Int = PixelFormat.OPAQUE
}
