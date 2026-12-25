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

/// <summary>The little pictures on the buttons and labels, drawn from lines so they need no icon font.</summary>
static class Glyphs
{
    static readonly SKPathEffect Dashes = SKPathEffect.CreateDash([0.13f, 0.1f], 0);

    /// <summary>Draws the named glyph in a box of <paramref name="size"/> points round the centre.</summary>
    public static void Draw(SKCanvas canvas, string name, double cx, double cy, double size, SKColor color)
    {
        canvas.Save();
        canvas.Translate((float)cx, (float)cy);
        canvas.Scale((float)size, (float)size);
        // One unit is the whole glyph, so a line's width is a share of it.
        var line = 0.09;
        using var stroke = Drawing.Stroke(color, line, round: true);
        using var fill = Drawing.Fill(color);
        SKRect Box(double x, double y, double w, double h) => new((float)x, (float)y, (float)(x + w), (float)(y + h));
        void Lines(params (double X, double Y)[] points)
        {
            using var path = new SKPath();
            path.MoveTo((float)points[0].X, (float)points[0].Y);
            foreach (var point in points.Skip(1)) path.LineTo((float)point.X, (float)point.Y);
            canvas.DrawPath(path, stroke);
        }
        switch (name)
        {
            case "camera":
                canvas.DrawRoundRect(Box(-0.5, -0.28, 1, 0.68), 0.1f, 0.1f, stroke);
                Lines((-0.2, -0.28), (-0.12, -0.42), (0.12, -0.42), (0.2, -0.28));
                canvas.DrawCircle(0, 0.06f, 0.17f, stroke);
                break;
            case "video":
                canvas.DrawRoundRect(Box(-0.5, -0.27, 0.68, 0.54), 0.1f, 0.1f, stroke);
                Lines((0.18, -0.08), (0.5, -0.26), (0.5, 0.26), (0.18, 0.08));
                break;
            case "outline":
                canvas.DrawRoundRect(Box(-0.46, -0.36, 0.92, 0.72), 0.08f, 0.08f, stroke);
                break;
            case "pencil":
                Lines((-0.42, 0.42), (-0.34, 0.12), (0.2, -0.42), (0.42, -0.2), (-0.12, 0.34), (-0.42, 0.42));
                Lines((0.06, -0.28), (0.28, -0.06));
                break;
            case "dot":
                canvas.DrawCircle(0, 0, 0.44f, fill);
                break;
            case "area":
            {
                using var dashed = Drawing.Stroke(color, line, round: false);
                dashed.PathEffect = Dashes;
                canvas.DrawRoundRect(Box(-0.46, -0.36, 0.92, 0.72), 0.08f, 0.08f, dashed);
                break;
            }
            case "window":
                canvas.DrawRoundRect(Box(-0.5, -0.38, 1, 0.76), 0.1f, 0.1f, stroke);
                Lines((-0.5, -0.16), (0.5, -0.16));
                canvas.DrawCircle(-0.36f, -0.27f, 0.035f, fill);
                canvas.DrawCircle(-0.24f, -0.27f, 0.035f, fill);
                break;
            case "screen":
                canvas.DrawRoundRect(Box(-0.5, -0.38, 1, 0.76), 0.1f, 0.1f, stroke);
                canvas.DrawRoundRect(Box(-0.36, -0.24, 0.72, 0.48), 0.05f, 0.05f, fill);
                break;
            case "stack":
                canvas.DrawRoundRect(Box(-0.2, -0.5, 0.7, 0.7), 0.09f, 0.09f, stroke);
                canvas.DrawRoundRect(Box(-0.5, -0.2, 0.7, 0.7), 0.09f, 0.09f, stroke);
                break;
            case "mark":
                Lines((-0.4, 0.4), (-0.4, 0.22), (0.22, -0.4), (0.4, -0.22), (-0.22, 0.4), (-0.4, 0.4));
                Lines((0.1, -0.28), (0.28, -0.1));
                break;
            case "number":
                Lines((-0.08, -0.4), (-0.22, 0.4));
                Lines((0.22, -0.4), (0.08, 0.4));
                Lines((-0.32, -0.13), (0.38, -0.13));
                Lines((-0.38, 0.13), (0.32, 0.13));
                break;
            case "scroll":
                Lines((0, -0.46), (0, 0.18));
                Lines((-0.24, -0.04), (0, 0.2), (0.24, -0.04));
                Lines((-0.34, 0.42), (0.34, 0.42));
                break;
            case "xmark":
                Lines((-0.34, -0.34), (0.34, 0.34));
                Lines((0.34, -0.34), (-0.34, 0.34));
                break;
            case "trash":
                Lines((-0.42, -0.3), (0.42, -0.3));
                Lines((-0.15, -0.3), (-0.15, -0.46), (0.15, -0.46), (0.15, -0.3));
                Lines((-0.32, -0.3), (-0.26, 0.46), (0.26, 0.46), (0.32, -0.3));
                break;
            case "undo":
            {
                Lines((-0.18, -0.36), (-0.42, -0.12), (-0.18, 0.12));
                using var path = new SKPath();
                path.MoveTo(-0.42f, -0.12f);
                path.LineTo(0.12f, -0.12f);
                path.QuadTo(0.46f, -0.12f, 0.46f, 0.18f);
                path.QuadTo(0.46f, 0.4f, 0.1f, 0.4f);
                path.LineTo(-0.1f, 0.4f);
                canvas.DrawPath(path, stroke);
                break;
            }
            case "back":
                Lines((0.14, -0.38), (-0.24, 0), (0.14, 0.38));
                break;
            case "check":
                Lines((-0.4, 0.04), (-0.12, 0.32), (0.42, -0.3));
                break;
            case "arrow":
                Lines((-0.36, 0.36), (0.36, -0.36));
                Lines((-0.04, -0.36), (0.36, -0.36), (0.36, 0.04));
                break;
            case "highlight":
                // A marker pen over its line, as in the editor.
                Lines((-0.2, -0.04), (0.18, -0.46), (0.46, -0.2), (0.08, 0.22), (-0.2, -0.04));
                Lines((-0.2, -0.04), (-0.3, 0.24), (0.08, 0.22));
                Lines((-0.46, 0.46), (0.3, 0.46));
                break;
            case "text":
                Lines((-0.42, -0.3), (0.42, -0.3));
                Lines((-0.42, -0.1), (0.3, -0.1));
                Lines((-0.42, 0.1), (0.42, 0.1));
                Lines((-0.42, 0.3), (0.16, 0.3));
                break;
            case "icon":
            {
                using var star = new SKPath();
                for (var i = 0; i < 10; i++)
                {
                    var r = i % 2 == 0 ? 0.5 : 0.22;
                    var a = -Math.PI / 2 + i * Math.PI / 5;
                    var (x, y) = ((float)(r * Math.Cos(a)), (float)(r * Math.Sin(a) + 0.03));
                    if (i == 0) star.MoveTo(x, y); else star.LineTo(x, y);
                }
                star.Close();
                canvas.DrawPath(star, stroke);
                break;
            }
            case "image":
                canvas.DrawRoundRect(Box(-0.5, -0.4, 1, 0.8), 0.08f, 0.08f, stroke);
                Lines((-0.5, 0.24), (-0.18, -0.06), (0.04, 0.16), (0.2, 0.02), (0.5, 0.3));
                canvas.DrawCircle(0.22f, -0.18f, 0.07f, fill);
                break;
            case "button":
                canvas.DrawRoundRect(Box(-0.5, -0.2, 1, 0.4), 0.2f, 0.2f, stroke);
                Lines((-0.22, 0), (0.22, 0));
                break;
            case "bar":
                canvas.DrawRoundRect(Box(-0.5, -0.32, 1, 0.64), 0.08f, 0.08f, stroke);
                Lines((-0.5, -0.1), (0.5, -0.1));
                break;
            case "card":
                canvas.DrawRoundRect(Box(-0.5, -0.42, 1, 0.84), 0.1f, 0.1f, stroke);
                Lines((-0.5, 0.06), (0.5, 0.06));
                Lines((-0.3, 0.24), (0.3, 0.24));
                break;
            case "group":
                canvas.DrawRoundRect(Box(-0.5, -0.4, 0.44, 0.34), 0.06f, 0.06f, stroke);
                canvas.DrawRoundRect(Box(0.06, -0.4, 0.44, 0.34), 0.06f, 0.06f, stroke);
                canvas.DrawRoundRect(Box(-0.5, 0.06, 1, 0.34), 0.06f, 0.06f, stroke);
                break;
            case "scope":
                canvas.DrawCircle(0, 0, 0.3f, stroke);
                Lines((0, -0.5), (0, -0.2));
                Lines((0, 0.2), (0, 0.5));
                Lines((-0.5, 0), (-0.2, 0));
                Lines((0.2, 0), (0.5, 0));
                break;
            case "levels":
                Lines((-0.3, -0.12), (0, -0.4), (0.3, -0.12));
                Lines((-0.3, 0.12), (0, 0.4), (0.3, 0.12));
                break;
        }
        canvas.Restore();
    }

    /// <summary>What a kind of thing is drawn as.</summary>
    public static string Of(Thing thing) => thing switch
    {
        Thing.Text => "text",
        Thing.Icon => "icon",
        Thing.Image => "image",
        Thing.Button => "button",
        Thing.Bar => "bar",
        Thing.Card => "card",
        _ => "group",
    };

    public static string Of(Marker.Styles style) => style switch
    {
        Marker.Styles.Arrow => "arrow",
        Marker.Styles.Highlight => "highlight",
        Marker.Styles.Pencil => "pencil",
        _ => "outline",
    };
}
