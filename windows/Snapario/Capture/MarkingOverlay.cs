using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;

namespace Snapario.Capture;

/// <summary>Draws a pick being marked: held still, with its marks and notes.</summary>
sealed class MarkingOverlay
{
    internal static readonly SKColor Grey = new(142, 142, 147);
    SKImage? shown;
    PixelImage? source;

    // What has been seen on the way, to animate from.
    /// <summary>When each mark came. One more is one just made.</summary>
    readonly List<double> since = [];
    SelectionState.Mark? hovered;
    readonly Eased hovering = new();
    readonly EasedRect drafted = new();
    Rect? draftHeld;

    public bool IsAnimating { get; private set; }

    public void Close()
    {
        shown?.Dispose();
        shown = null;
    }

    public void Draw(SKCanvas canvas, SelectionState.MarkSession marking, NoteField? editing, Rect screen, double now)
    {
        IsAnimating = false;
        var calm = Calm.On;
        var rect = marking.Rect;

        var whole = marking.Picture is null;
        Drawing.Dim(canvas, screen, whole ? rect : Rect.Zero, 0, Drawing.Black(whole ? 0.45 : 0.66));
        if ((marking.Covered?.Picture ?? marking.Picture) is { } picture)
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
        Hiding(canvas, marking);

        // What a click would leave, faintly, and then what the drag under way would.
        if (marking.Hover is { } hover) hovered = hover;
        hovering.To(marking.Hover is null ? 0 : 1, now, calm ? 0 : 0.14);
        IsAnimating |= hovering.Active(now);
        if (hovered is { } faint && hovering.At(now) is > 0 and var seen)
            Shape(canvas, marking, faint, seen * (faint.Style is Marker.Styles.Arrow or Marker.Styles.Pencil ? 0.55 : 0.8), faint: true);
        if (marking.Draft is { } draft) Shape(canvas, marking, Gliding(draft, marking.DraftHeld, now, calm));
        else drafted.Clear();

        while (since.Count > marking.Marks.Count) since.RemoveAt(since.Count - 1);
        while (since.Count < marking.Marks.Count) since.Add(calm ? double.NegativeInfinity : now);
        for (var index = 0; index < marking.Marks.Count; index++)
        {
            var passed = now - since[index];
            IsAnimating |= passed < Easing.SpringTime;
            Shape(canvas, marking, marking.Marks[index], Easing.Out(passed / 0.14));
        }
        // Words and numbers go on top of every line.
        for (var index = 0; index < marking.Marks.Count; index++)
        {
            var mark = marking.Marks[index];
            var color = marking.ColorOf(mark);
            if (marking.Numbers)
            {
                var center = marking.SpotOf(mark).Center.Offset(rect.MinX, rect.MinY);
                var size = 0.2 + 0.8 * Easing.Spring(now - since[index]);
                MarkViews.Number(canvas, center, index + 1, color, marking.Radius * size);
            }
            // The note being typed is the field's to show.
            if (mark.Note.Length > 0 && marking.Editing != index) Note(canvas, marking, mark, color);
        }
        editing?.Draw(canvas);
    }

    static void Hiding(SKCanvas canvas, SelectionState.MarkSession marking)
    {
        var rect = marking.Rect;
        foreach (var area in marking.Hidden)
        {
            // Grey until the picture with it hidden is ready. What was erased leaves nothing to
            // see, so while hiding it says where it was.
            var box = Drawing.R(area.Rect.ScaledTo(rect.Size).Offset(rect.MinX, rect.MinY));
            if (marking.Covered?.Areas.Contains(area) != true)
            {
                using var wait = Drawing.Fill(Grey.WithAlpha(140));
                canvas.DrawRoundRect(box, 3, 3, wait);
            }
            else if (marking.Hiding && area.Erased == true)
            {
                using var line = Drawing.Stroke(Grey.WithAlpha(153), 1);
                using var dash = SKPathEffect.CreateDash([2, 3], 0);
                line.PathEffect = dash;
                box.Inflate(-0.5f, -0.5f);
                canvas.DrawRoundRect(box, 3, 3, line);
            }
        }
        if (marking.Hides is not Rect hides) return;
        using var fill = Drawing.Fill(Drawing.Orange.Fade(0.18));
        canvas.DrawRoundRect(Drawing.R(hides), 4, 4, fill);
        using var edge = Drawing.Stroke(Drawing.Orange, 1.5);
        canvas.DrawRoundRect(Drawing.R(hides.Inset(0.75)), 4, 4, edge);
    }

    /// <summary>A box glides to what it catches on and back; otherwise it is under the hand.</summary>
    SelectionState.Mark Gliding(SelectionState.Mark draft, Rect? held, double now, bool calm)
    {
        if (draft.Style is not (Marker.Styles.Outline or Marker.Styles.Highlight)) return draft;
        var glides = !calm && drafted.Has && held != draftHeld;
        drafted.To(draft.Rect, draft.CornerRadius ?? 4, now, glides ? 0.16 : 0);
        draftHeld = held;
        IsAnimating |= drafted.Active(now);
        var (rect, corner) = drafted.At(now);
        return draft with { Rect = rect, CornerRadius = corner };
    }

    /// <summary>Drawn from the mark as it will be saved, so this is what the picture gets.</summary>
    static void Shape(SKCanvas canvas, SelectionState.MarkSession marking, SelectionState.Mark mark, double opacity = 1, bool faint = false)
    {
        var color = marking.ColorOf(mark);
        var origin = marking.Rect.Origin;
        canvas.Save();
        if (opacity < 1)
        {
            // A highlight darkens what is under it, so its layer has to as well.
            using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * opacity)) };
            if (mark.Style == Marker.Styles.Highlight) layer.BlendMode = SKBlendMode.Multiply;
            canvas.SaveLayer(layer);
        }
        if (mark.Style is Marker.Styles.Arrow or Marker.Styles.Pencil)
        {
            var marker = mark.ToMarker(marking.Rect);
            canvas.Translate((float)origin.X, (float)origin.Y);
            using var path = marker.StrokePath(marking.Rect.Size) ?? marker.ArrowPath(marking.Rect.Size, marking.Radius);
            if (path is not null && mark.Style == Marker.Styles.Pencil) MarkViews.Pencil(canvas, path, color, marking.Radius);
            else if (path is not null) MarkViews.Arrow(canvas, path, color);
        }
        else MarkViews.Shape(canvas, mark.Rect, marking.Rect, mark.Style, color, marking.Radius, mark.CornerRadius ?? 4, multiply: opacity >= 1, faint);
        if (opacity < 1) canvas.Restore();
        canvas.Restore();
    }

    /// <summary>A written note, on one line: it says it all in the finished picture.</summary>
    static void Note(SKCanvas canvas, SelectionState.MarkSession marking, SelectionState.Mark mark, SKColor color)
    {
        var look = MarkViews.NoteLook.Finished(marking.Font);
        var place = marking.PlaceOf(marking.Bubble(mark.Note), mark);
        MarkViews.NoteBubble(canvas, place, color, look);
        var font = Drawing.Font(marking.Font, SKFontStyleWeight.SemiBold);
        Drawing.Text(canvas, Shortened(mark.Note, font, place.Width - look.InsetX * 2), place.MinX + look.InsetX,
            Drawing.Middle(font, place.MinY, place.Height), font, Drawing.White);
    }

    /// <summary>The words that fit in this width, with an ellipsis where they end early.</summary>
    static string Shortened(string text, SKFont font, double width)
    {
        if (Drawing.Width(text, font) <= width) return text;
        var fits = (int)font.BreakText(text, (float)Math.Max(width - Drawing.Width("…", font), 0));
        if (fits > 0 && char.IsHighSurrogate(text[fits - 1])) fits--;
        return text[..fits].TrimEnd() + "…";
    }
}
