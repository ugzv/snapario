using SkiaSharp;
using Snapario.Core;

namespace Snapario.Capture;

/// <summary>Draws a pick being marked: held still, with its boxes, numbers and notes.</summary>
sealed class MarkingOverlay
{
    SKImage? shown;
    PixelImage? source;

    public void Close()
    {
        shown?.Dispose();
        shown = null;
    }

    public void Draw(SKCanvas canvas, SelectionState.MarkSession marking, NoteField? editing, Rect screen)
    {
        var rect = marking.Rect;
        var radius = SelectionState.MarkSession.NumberRadius;
        var red = Annotator.MarkerColor;

        var whole = marking.Picture is null;
        Drawing.Dim(canvas, screen, whole ? rect : Rect.Zero, 0, Drawing.Black(whole ? 0.45 : 0.66));
        if (marking.Picture is { } picture)
        {
            if (!ReferenceEquals(picture, source))
            {
                shown?.Dispose();
                shown = picture.ToSkImage();
                source = picture;
            }
            canvas.DrawImage(shown, Drawing.R(rect), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        using (var edge = Drawing.Stroke(Drawing.White.Fade(0.9), 1))
            canvas.DrawRect(Drawing.R(rect.Inset(0.5)), edge);

        // What a click would put a box round.
        if (marking.Hover is { } hover) Shape(canvas, hover.Rect, rect, marking.Style, Drawing.Orange, radius, hover.CornerRadius ?? 4);
        if (marking.Draft is { } draft) Shape(canvas, draft, rect, marking.Style, Drawing.Orange, radius, 4);

        for (var index = 0; index < marking.Marks.Count; index++)
        {
            var mark = marking.Marks[index];
            Shape(canvas, mark.Rect, rect, mark.Style, red, radius, mark.CornerRadius ?? 4);
            // The number sits where the finished picture will have it.
            if (marking.Numbers) Drawing.Badge(canvas, index + 1, marking.NumberCentre(mark.Rect), radius, red);
            // A bare spot keeps a small pin, as there too.
            else if (mark.Rect.Width == 0) Pin(canvas, marking.NumberCentre(mark.Rect), radius * NoteSpot.PinRadius, red);
            // The note being typed is the field's to show.
            if (mark.Note.Length > 0 && marking.Editing != index) Note(canvas, mark.Note, marking.NotePlace(mark.Rect, NoteField.Size.Height), red);
        }
        editing?.Draw(canvas);
    }

    /// <summary>The box of a mark, with its arrow when it has one.</summary>
    static void Shape(SKCanvas canvas, Rect rect, Rect bounds, Marker.Styles style, SKColor color, double unit, double corner)
    {
        if (rect.IsEmpty) return;
        var highlighter = style == Marker.Styles.Highlight;
        // A highlight tints what is under it and keeps only a fine edge, as in the picture that is sent;
        // an outline is a bold line with a white edge.
        if (highlighter)
        {
            using var tint = Drawing.Fill(color.Fade(0.34));
            tint.BlendMode = SKBlendMode.Multiply;
            canvas.DrawRoundRect(Drawing.R(rect), (float)corner, (float)corner, tint);
        }
        else
        {
            using var white = Drawing.Stroke(Drawing.White, 5);
            canvas.DrawRoundRect(Drawing.R(rect), (float)corner, (float)corner, white);
        }
        using (var line = Drawing.Stroke(color.Fade(highlighter ? 0.85 : 1), highlighter ? 1.5 : 3))
            canvas.DrawRoundRect(Drawing.R(rect), (float)corner, (float)corner, line);
        if (style == Marker.Styles.Arrow && Marker.ArrowTo(rect, bounds, unit) is { } path)
        {
            using (path)
            {
                using var fill = Drawing.Fill(color);
                canvas.DrawPath(path, fill);
                using var edge = Drawing.Stroke(Drawing.White, 1.5);
                canvas.DrawPath(path, edge);
            }
        }
    }

    static void Pin(SKCanvas canvas, Point at, double radius, SKColor color)
    {
        using (var white = Drawing.Fill(Drawing.White)) canvas.DrawCircle((float)at.X, (float)at.Y, (float)radius + 1.5f, white);
        using var fill = Drawing.Fill(color);
        canvas.DrawCircle((float)at.X, (float)at.Y, (float)radius, fill);
    }

    static SKFont NoteFont => Drawing.Font(13, SKFontStyleWeight.SemiBold);

    /// <summary>Where the label of a written note lies, to draw it and to click it.</summary>
    public static Rect Bubble(string text, (bool Right, Point Centre) place)
    {
        var width = Math.Min(Drawing.Width(text, NoteFont) + 20, 280);
        return new Rect(place.Right ? place.Centre.X : place.Centre.X - width, place.Centre.Y - 16, width, 32);
    }

    /// <summary>The red label a note is shown in, on the picture, while marking.</summary>
    static void Note(SKCanvas canvas, string text, (bool Right, Point Centre) place, SKColor color)
    {
        var font = NoteFont;
        var box = Bubble(text, place);
        Drawing.Shadowed(canvas, box, 10, Drawing.Black(0.3), 8, 1);
        using (var fill = Drawing.Fill(color)) canvas.DrawRoundRect(Drawing.R(box), 10, 10, fill);
        using (var edge = Drawing.Stroke(Drawing.White, 1.5)) canvas.DrawRoundRect(Drawing.R(box.Inset(0.75)), 9.25f, 9.25f, edge);
        canvas.Save();
        canvas.ClipRect(Drawing.R(box.Inset(10, 0)));
        Drawing.Text(canvas, text, box.MinX + 10, Drawing.Middle(font, box.MinY, box.Height), font, Drawing.White);
        canvas.Restore();
    }
}
