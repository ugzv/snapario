using SkiaSharp;
using Snapario.Core;
using Words = Snapario.Core.TextBox;

namespace Snapario.Notes;

/// <summary>
/// What marks look like on screen, both while capturing and in the editor. <c>Annotator</c> draws
/// the same on the picture that is sent. Everything here draws on a Skia canvas that counts in view
/// points from the top left: scale the canvas by the display's scale first. A rect is in points on
/// that canvas, so it is the picture's own size once the canvas is moved to the picture.
/// </summary>
static class MarkViews
{
    /// <summary>A number's radius on screen. The rest of a mark is measured from it.</summary>
    public const double Radius = 13;
    /// <summary>A note's words are semibold at this size, with this much room round them.</summary>
    public const double NoteFontSize = 13, NoteInsetX = 10, NoteInsetY = 6, NoteCorner = 10;
    /// <summary>Room after the last word, so the cursor has a place at the end of a line.</summary>
    public const double NoteTrail = 3;
    /// <summary>The widest a note runs before its words wrap, when the picture has not said.</summary>
    public const double NoteWidest = 240;

    /// <summary>
    /// How a note is set: one that suits a window, or one with the size its words have in the finished picture.
    /// </summary>
    public readonly record struct NoteLook(double Font, double InsetX, double InsetY, double Corner)
    {
        public static readonly NoteLook Window = new(NoteFontSize, NoteInsetX, NoteInsetY, NoteCorner);

        public static NoteLook Finished(double font) => new(font, font * 0.6, font * 0.35, font * 0.57);
    }

    public static string Title(this Marker.Styles style) => style switch
    {
        Marker.Styles.Outline => "Box",
        Marker.Styles.Arrow => "Arrow",
        Marker.Styles.Highlight => "Highlight",
        _ => "Pencil",
    };

    static SKRect Box(Rect rect) => new((float)rect.MinX, (float)rect.MinY, (float)rect.MaxX, (float)rect.MaxY);

    static SKPaint Fill(SKColor color, SKImageFilter? filter = null) =>
        new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill, ImageFilter = filter };

    static SKPaint Line(SKColor color, double width) =>
        new() { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)width };

    /// <summary>
    /// The box of a mark, with its arrow when it has one. A highlight tints what is under it and keeps
    /// only a fine edge, as in the picture that is sent; an outline is a bold line with a white edge.
    /// <paramref name="multiply"/> tints by multiplying, which needs the picture underneath on the same
    /// canvas: on a see-through layer pass false and the tint is laid over instead. <paramref name="faint"/> is only a
    /// fine line, for what is not there yet.
    /// </summary>
    public static void Shape(SKCanvas canvas, Rect rect, Rect bounds, Marker.Styles style, SKColor color,
        double unit, double corner = 4, bool multiply = true, bool faint = false)
    {
        if (rect.IsEmpty) return;
        var highlighter = style == Marker.Styles.Highlight;
        using var path = new SKPath();
        path.AddRoundRect(Box(rect), (float)corner, (float)corner);
        if (highlighter)
        {
            using var tint = Fill(color.WithAlpha(87));
            tint.BlendMode = multiply ? SKBlendMode.Multiply : SKBlendMode.SrcOver;
            canvas.DrawPath(path, tint);
        }
        else if (!faint)
        {
            using var edge = Line(SKColors.White, 5);
            canvas.DrawPath(path, edge);
        }
        using (var line = Line(highlighter ? color.WithAlpha(217) : color, highlighter || faint ? 1.5 : 3))
            canvas.DrawPath(path, line);
        if (style == Marker.Styles.Arrow && Marker.ArrowTo(rect, bounds, unit) is { } arrow)
        {
            using (arrow) Arrow(canvas, arrow, color);
        }
    }

    /// <summary>An arrow: the colour, with a thin white edge.</summary>
    public static void Arrow(SKCanvas canvas, SKPath path, SKColor color)
    {
        using (var fill = Fill(color)) canvas.DrawPath(path, fill);
        using var edge = Line(SKColors.White, 1.5);
        canvas.DrawPath(path, edge);
    }

    /// <summary>A line drawn by hand: the colour, on a white edge.</summary>
    public static void Pencil(SKCanvas canvas, SKPath path, SKColor color, double unit)
    {
        var width = unit * Core.Pencil.Width;
        foreach (var (ink, across) in new[] { (SKColors.White, width + 3), (color, width) })
        {
            using var line = Line(ink, across);
            (line.StrokeCap, line.StrokeJoin) = (SKStrokeCap.Round, SKStrokeJoin.Round);
            canvas.DrawPath(path, line);
        }
    }

    /// <summary>A mark's number, <paramref name="radius"/> from its middle to its edge.</summary>
    public static void Number(SKCanvas canvas, Point center, int number, SKColor color, double radius)
    {
        using (var shadow = SKImageFilter.CreateDropShadow(0, 1, 1.5f, 1.5f, new SKColor(0, 0, 0, 102)))
        using (var fill = Fill(color, shadow))
            canvas.DrawCircle((float)center.X, (float)center.Y, (float)radius, fill);
        var edge = radius * 0.16;
        using (var ring = Line(SKColors.White, edge))
            canvas.DrawCircle((float)center.X, (float)center.Y, (float)(radius - edge / 2), ring);
        using var font = Fonts.Bold(radius * 1.1);
        var text = number.ToString();
        Words.DrawLine(canvas, text, font, center.X - Words.Width(text, font) / 2, center.Y - Words.LineHeight(font) / 2, SKColors.White);
    }

    /// <summary>
    /// What stands in for a number when marks have none: a solid pin where the picture sent has one,
    /// and a faint dot on an arrow or a box without a note, which the picture sent leaves bare, so
    /// there is still something to grab.
    /// </summary>
    public static void Handle(SKCanvas canvas, Point center, SKColor color, double radius, bool pin, bool bare)
    {
        var opacity = pin ? 1 : bare ? 0.6 : 0;
        if (opacity == 0) return;
        var r = (float)(radius / 2);
        byte alpha = (byte)(opacity * 255);
        using (var shadow = pin ? SKImageFilter.CreateDropShadow(0, 1, 1, 1, new SKColor(0, 0, 0, 89)) : null)
        using (var fill = Fill(color.WithAlpha(alpha), shadow))
            canvas.DrawCircle((float)center.X, (float)center.Y, r, fill);
        using var ring = Line(SKColors.White.WithAlpha(alpha), 2);
        canvas.DrawCircle((float)center.X, (float)center.Y, r - 1, ring);
    }

    /// <summary>The end of an arrow whose note is open, to point it at something else.</summary>
    public static void Tip(SKCanvas canvas, Point center, SKColor color)
    {
        using (var shadow = SKImageFilter.CreateDropShadow(0, 1, 1, 1, new SKColor(0, 0, 0, 77)))
        using (var fill = Fill(SKColors.White, shadow))
            canvas.DrawCircle((float)center.X, (float)center.Y, 5.5f, fill);
        using var ring = Line(color, 2.5);
        canvas.DrawCircle((float)center.X, (float)center.Y, 4.25f, ring);
    }

    /// <summary>The room a note takes: its words, wrapped at <paramref name="widest"/>, inside the label.</summary>
    public static Size NoteSize(string text, double widest = NoteWidest, NoteLook? look = null)
    {
        var set = look ?? NoteLook.Window;
        using var font = Fonts.Semibold(set.Font);
        var measured = Words.Measure(text, font, Math.Max(widest - NoteTrail, 1));
        return new Size(Math.Ceiling(measured.Width) + NoteTrail + set.InsetX * 2, Math.Ceiling(measured.Height) + set.InsetY * 2);
    }

    /// <summary>The label a note is shown in, with no words: a coloured box with a white edge and a shadow.</summary>
    public static void NoteBubble(SKCanvas canvas, Rect bubble, SKColor color, NoteLook? look = null)
    {
        var corner = (look ?? NoteLook.Window).Corner;
        using var path = new SKPath();
        path.AddRoundRect(Box(bubble), (float)corner, (float)corner);
        using (var shadow = SKImageFilter.CreateDropShadow(0, 1, 2, 2, new SKColor(0, 0, 0, 77)))
        using (var fill = Fill(color, shadow))
            canvas.DrawPath(path, fill);
        using var edge = new SKPath();
        edge.AddRoundRect(Box(bubble.Inset(0.75)), (float)(corner - 0.75), (float)(corner - 0.75));
        using var line = Line(SKColors.White, 1.5);
        canvas.DrawPath(edge, line);
    }

    /// <summary>A note: its label, with <paramref name="text"/> in white. The label is as large as <see cref="NoteSize"/> says.</summary>
    public static void Note(SKCanvas canvas, Rect bubble, string text, SKColor color, NoteLook? look = null)
    {
        var set = look ?? NoteLook.Window;
        NoteBubble(canvas, bubble, color, set);
        if (text.Length == 0) return;
        using var font = Fonts.Semibold(set.Font);
        var lines = Words.Wrap(text, font, Math.Max(bubble.Width - set.InsetX * 2 - NoteTrail, 1));
        Words.DrawLines(canvas, lines, font, bubble.X + set.InsetX, bubble.Y + set.InsetY, SKColors.White);
    }

    /// <summary>Darkens everything in <paramref name="area"/> but <paramref name="cutout"/>.</summary>
    public static void Dim(SKCanvas canvas, Rect area, Rect cutout, double alpha, double corner = 0)
    {
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        path.AddRect(Box(area));
        if (!cutout.IsEmpty) path.AddRoundRect(Box(cutout), (float)corner, (float)corner);
        using var fill = Fill(SKColors.Black.WithAlpha((byte)(alpha * 255)));
        canvas.DrawPath(path, fill);
    }
}
