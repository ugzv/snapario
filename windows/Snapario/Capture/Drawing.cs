using SkiaSharp;
using Snapario.Core;

namespace Snapario.Capture;

/// <summary>The small tools the overlay draws with. Everything is drawn in points: the canvas is scaled to the display.</summary>
static class Drawing
{
    public static readonly SKColor Orange = SKColor.Parse("#FF5424");
    public static readonly SKColor White = SKColors.White;
    public static SKColor Black(double alpha) => new(0, 0, 0, (byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)));
    public static SKColor Fade(this SKColor color, double alpha) => color.WithAlpha((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)));

    public static SKRect R(Rect rect) => new((float)rect.MinX, (float)rect.MinY, (float)rect.MaxX, (float)rect.MaxY);
    public static SKPoint P(Point point) => new((float)point.X, (float)point.Y);

    static readonly Dictionary<(int, SKFontStyleWeight), SKFont> fonts = [];

    /// <summary>The system font at a size in points. Edges are smoothed in grey: the overlay is see-through, where colour fringes show.</summary>
    public static SKFont Font(double size, SKFontStyleWeight weight = SKFontStyleWeight.Normal)
    {
        var key = ((int)Math.Round(size * 4), weight);
        if (fonts.TryGetValue(key, out var font)) return font;
        return fonts[key] = new SKFont(Fonts.Typeface(size, weight), (float)size) { Edging = SKFontEdging.Antialias, Subpixel = true, Hinting = SKFontHinting.None };
    }

    public static float Width(string text, SKFont font) => (float)TextBox.Width(text, font);

    /// <summary>Draws text with its left edge at x, or its middle when centred, on the baseline.</summary>
    public static void Text(SKCanvas canvas, string text, double x, double baseline, SKFont font, SKColor color, bool centered = false)
    {
        if (text.Length == 0) return;
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var left = centered ? x - Width(text, font) / 2 : x;
        TextBox.Draw(canvas, text, left, baseline, font, paint);
    }

    /// <summary>The baseline that puts a line of text in the middle of a box of this height.</summary>
    public static double Middle(SKFont font, double top, double height)
    {
        var m = font.Metrics;
        return top + height / 2 - (m.Ascent + m.Descent) / 2;
    }

    public static SKPaint Fill(SKColor color) => new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill };

    public static SKPaint Stroke(SKColor color, double width, bool round = false) => new()
    {
        Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)width,
        StrokeCap = round ? SKStrokeCap.Round : SKStrokeCap.Butt, StrokeJoin = round ? SKStrokeJoin.Round : SKStrokeJoin.Miter,
    };

    static readonly Dictionary<float, SKMaskFilter> blurs = [];

    /// <summary>The same paint, softened into a shadow of this blur. The few blurs there are stay made, as a frame needs several.</summary>
    public static SKPaint Blurred(this SKPaint paint, double sigma)
    {
        var key = (float)sigma;
        if (!blurs.TryGetValue(key, out var blur)) blurs[key] = blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, key);
        paint.MaskFilter = blur;
        return paint;
    }

    /// <summary>The dimmed screen with one clear hole, rounded at the corners.</summary>
    public static void Dim(SKCanvas canvas, Rect bounds, Rect cutout, double radius, SKColor color)
    {
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddRect(R(bounds));
        if (!cutout.IsEmpty) path.AddRoundRect(R(cutout), (float)radius, (float)radius);
        using var paint = Fill(color);
        canvas.DrawPath(path, paint);
    }

    /// <summary>A rounded box with a soft shadow under it.</summary>
    public static void Shadowed(SKCanvas canvas, Rect rect, double radius, SKColor shadow, double blur, double dy)
    {
        using var paint = Fill(shadow).Blurred(blur / 2);
        canvas.DrawRoundRect(R(rect.Offset(0, dy)), (float)radius, (float)radius, paint);
    }

    /// <summary>The dark capsule that holds a label: black with a fine light edge.</summary>
    public static void Capsule(SKCanvas canvas, Rect rect)
    {
        Shadowed(canvas, rect, rect.Height / 2, Black(0.3), 6, 2);
        using var fill = Fill(Black(0.74));
        canvas.DrawRoundRect(R(rect), (float)(rect.Height / 2), (float)(rect.Height / 2), fill);
        using var edge = Stroke(White.Fade(0.16), 1);
        canvas.DrawRoundRect(R(rect.Inset(0.5)), (float)(rect.Height / 2 - 0.5), (float)(rect.Height / 2 - 0.5), edge);
    }

    /// <summary>The orange outline of what a click or a release takes: a white line round it and orange inside.</summary>
    public static void FocusOutline(SKCanvas canvas, Rect rect, double radius)
    {
        using (var shadow = Stroke(Black(0.35), 1.5).Blurred(1))
            canvas.DrawRoundRect(R(rect.Offset(0, 1)), (float)radius, (float)radius, shadow);
        using (var white = Stroke(White.Fade(0.85), 1.5))
            canvas.DrawRoundRect(R(rect), (float)radius, (float)radius, white);
        var inside = rect.Inset(1);
        if (inside.IsNull) return;
        using var orange = Stroke(Orange, 2);
        canvas.DrawRoundRect(R(inside), (float)Math.Max(0, radius - 1), (float)Math.Max(0, radius - 1), orange);
    }

    /// <summary>One outward ripple of this progress, 0 to 1.</summary>
    public static void Pulse(SKCanvas canvas, Rect rect, double radius, SKColor color, double progress)
    {
        if (progress is <= 0 or >= 1) return;
        var spread = 9 * progress;
        var alpha = Math.Min(progress * 6, 1 - progress) * 0.85;
        var box = rect.Inset(-spread);
        using var glow = Stroke(color.Fade(alpha), 2 - progress).Blurred(2);
        canvas.DrawRoundRect(R(box), (float)(radius + spread), (float)(radius + spread), glow);
        using var line = Stroke(color.Fade(alpha), 2 - progress);
        canvas.DrawRoundRect(R(box), (float)(radius + spread), (float)(radius + spread), line);
    }

    /// <summary>A number in a filled circle, as a mark has on the picture.</summary>
    public static void Badge(SKCanvas canvas, int number, Point centre, double radius, SKColor color)
    {
        using (var shadow = Fill(Black(0.4)).Blurred(1.5))
            canvas.DrawCircle((float)centre.X, (float)(centre.Y + 1), (float)radius, shadow);
        using (var fill = Fill(color)) canvas.DrawCircle((float)centre.X, (float)centre.Y, (float)radius, fill);
        using (var edge = Stroke(White, radius * 0.16)) canvas.DrawCircle((float)centre.X, (float)centre.Y, (float)(radius - radius * 0.08), edge);
        var font = Font(radius * 1.1, SKFontStyleWeight.Bold);
        Text(canvas, number.ToString(), centre.X, Middle(font, centre.Y - radius, radius * 2), font, White, centered: true);
    }
}

static class Glyphs
{
    /// <summary>What a kind of thing is drawn as.</summary>
    public static Glyph Of(Thing thing) => thing switch
    {
        Thing.Text => Glyph.Text,
        Thing.Icon => Glyph.Star,
        Thing.Image => Glyph.Picture,
        Thing.Button => Glyph.Button,
        Thing.Bar => Glyph.Bar,
        Thing.Card => Glyph.Card,
        _ => Glyph.Group,
    };

    public static Glyph Of(Marker.Styles style) => style switch
    {
        Marker.Styles.Arrow => Glyph.Arrow,
        Marker.Styles.Highlight => Glyph.Highlighter,
        Marker.Styles.Pencil => Glyph.Pencil,
        _ => Glyph.Box,
    };
}
