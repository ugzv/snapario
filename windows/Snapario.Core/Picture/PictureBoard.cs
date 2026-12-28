using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Original pixel geometry matters for comparisons. Both images start at the
/// same top-left point. An extra strip in one image counts as a change.
/// </summary>
public static class PictureBoard
{
    public enum Modes { Wipe, Changes, Row, Column, Grid }

    public static string RawValue(this Modes mode) => mode switch
    {
        Modes.Wipe => "Slider", Modes.Changes => "Changes", Modes.Row => "Side by Side", Modes.Column => "Stacked", _ => "Grid",
    };

    /// <param name="Rounding">The radius of each picture's corners in shares of its shorter side, or null for what suits it.</param>
    public readonly record struct Request(IReadOnlyList<ShelfItem> Items, Modes Mode, double? Rounding = null)
    {
        public bool Equals(Request other) => Mode == other.Mode && Rounding == other.Rounding && Items.SequenceEqual(other.Items);

        public override int GetHashCode() => HashCode.Combine(Items.Count, Mode, Rounding);
    }

    /// <param name="Changes">How many parts differ.</param>
    /// <param name="Colors">Where the background's colours come from when two are compared, so neither the
    /// line nor what is drawn on a change decides them.</param>
    /// <param name="PerMetre">The density of the densest picture in it, so none shows larger than its pixels allow.</param>
    public sealed record Result(PixelImage Image, PixelImage? Before = null, int? Changes = null, PixelImage? Colors = null, double? PerMetre = null);

    public static bool Available(IReadOnlyList<ShelfItem> items) =>
        items.Count >= 2 && items.All(i => i.IsReadyPicture);

    public static Result? Render(Request request, CancellationToken cancel = default)
    {
        var items = request.Items;
        if (!Available(items)) return null;
        var options = new Annotator.Options(context: false, shrink: false);
        var density = items.Max(i => Density.Of(i.Url));
        PicturePlan.Styles style;
        switch (request.Mode)
        {
            case Modes.Wipe or Modes.Changes:
                if (items.Count != 2 || Annotator.Render(items[0], options)?.Image is not { } first
                    || Annotator.Render(items[1], options)?.Image is not { } second) return null;
                return Compare(first, second, request.Mode == Modes.Changes, Card(items[0], first, request.Rounding)) is { } made
                    ? made with { PerMetre = density * made.Image.Width / Math.Max(first.Width, second.Width) } : null;
            case Modes.Column: style = PicturePlan.Styles.Column; break;
            case Modes.Row: style = PicturePlan.Styles.Row; break;
            default: style = PicturePlan.Styles.Grid; break;
        }
        // Old shelf entries may have no dimensions. A downloaded file may have changed.
        var sizes = new List<Size>();
        foreach (var item in items)
            if (Upright.PixelSize(item.Url) is { } pixels) sizes.Add(new Size(pixels.Width, pixels.Height));
        // Clear between the pictures, so whatever they are put on shows there.
        // Half as wide as the room the background gives around them.
        if (sizes.Count != items.Count || PicturePlan.Create(sizes, style, 0)?.Size is not { } close) return null;
        var gap = (new CaptureFrame(CaptureFrame.Backgrounds.Adaptive).Inset(Math.Min(close.Width, close.Height)) / 2).Rounded();
        // One radius for all, so they look like one set.
        var radius = (request.Rounding ?? 0.012) * sizes.Min(s => Math.Min(s.Width, s.Height));
        if (PicturePlan.Create(sizes, style, gap) is not { } plan) return null;
        int width = (int)plan.Size.Width, height = (int)plan.Size.Height;
        if (width <= 0 || height <= 0) return null;
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            for (var index = 0; index < items.Count; index++)
            {
                if (cancel.IsCancellationRequested || Annotator.Render(items[index], options)?.Image is not { } image) return null;
                var frame = plan.Frames[index];
                var share = Math.Max(radius / Math.Min(frame.Width, frame.Height), request.Rounding is null ? Card(items[index], image, null) : 0);
                Place(canvas, image, frame, share, PixelImage.Sampling(Quality.High));
            }
        }
        return PixelImage.From(bitmap) is { } done ? new Result(done, PerMetre: density * plan.Frames[0].Width / sizes[0].Width) : null;
    }

    /// <summary>The radius of a picture's corners, in shares of its shorter side.</summary>
    static double Card(ShelfItem item, PixelImage image, double? rounding) =>
        (new CaptureFrame(CaptureFrame.Backgrounds.Adaptive).Applying(item.Frame) with { Rounding = rounding }).Radius(1, image);

    /// <summary>Draws a picture there with round corners, their radius in shares of its shorter side.</summary>
    static void Place(SKCanvas canvas, PixelImage image, Rect frame, double share, SKSamplingOptions sampling)
    {
        var radius = (float)(share * Math.Min(frame.Width, frame.Height));
        using var picture = image.ToSkImage();
        using var paint = new SKPaint { IsAntialias = true };
        using var outline = new SKRoundRect(Ink.Box(frame), radius, radius);
        canvas.Save();
        if (radius > 0) canvas.ClipRoundRect(outline, SKClipOperation.Intersect, true);
        canvas.DrawImage(picture, Ink.Box(frame), sampling, paint);
        canvas.Restore();
    }

    /// <summary>How a name looks on a compared picture, in points: on screen and in the copy.</summary>
    public const double TagSize = 14, TagMargin = 12, TagSides = 8, TagRound = 4;

    /// <summary>
    /// The slider as a picture: the first picture up to <paramref name="share"/> of the width, a line there,
    /// and the rest of the second. Each name is cut off by the line with its own picture.
    /// <paramref name="unit"/> is a point in pixels.
    /// </summary>
    public static PixelImage? Split(Result result, double share, double unit, string left, string right)
    {
        if (result.Before is not { } before) return null;
        int width = result.Image.Width, height = result.Image.Height;
        var x = (share * width).Rounded();
        using SKImage first = before.ToSkImage(), second = result.Image.ToSkImage();
        return PixelImage.Draw(width, height, canvas =>
        {
            void Half(SKImage picture, string name, double from, double to, bool atEnd)
            {
                canvas.Save();
                canvas.ClipRect(Ink.Box(new Rect(from, 0, to - from, height)));
                canvas.DrawImage(picture, 0, 0);
                using var font = Fonts.Semibold(TagSize * unit);
                using var ink = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var plate = new SKPaint { Color = Ink.Gray(0, 0.66), IsAntialias = true };
                double wide = TextBox.Width(name, font) + 2 * TagSides * unit, line = TextBox.LineHeight(font), high = line + 7 * unit;
                double start = atEnd ? width - TagMargin * unit - wide : TagMargin * unit, top = height - TagMargin * unit - high;
                canvas.DrawRoundRect(Ink.Box(new Rect(start, top, wide, high)), (float)(TagRound * unit), (float)(TagRound * unit), plate);
                TextBox.Draw(canvas, name, start + TagSides * unit, top + 3 * unit + TextBox.Ascender(font), font, ink);
                canvas.Restore();
            }
            Half(first, left, 0, x, atEnd: false);
            Half(second, right, x, width, atEnd: true);
            using var orange = new SKPaint { Color = Orange };
            canvas.DrawRect(Ink.Box(new Rect(x - unit, 0, 2 * unit, height)), orange);
        });
    }

    static readonly SKColor Orange = new(255, 84, 36);

    public static Result? Compare(PixelImage first, PixelImage second, bool showChanges, double card = 0)
    {
        int w = Math.Max(first.Width, second.Width), h = Math.Max(first.Height, second.Height);
        var scale = Math.Min(1, 3072.0 / Math.Max(w, h));
        var width = (int)Math.Ceiling(w * scale);
        var height = (int)Math.Ceiling(h * scale);
        // Both start at the top left.
        PixelImage Aligned(PixelImage image) => PixelImage.Draw(width, height, canvas =>
            Place(canvas, image, new Rect(0, 0, image.Width * scale, image.Height * scale), card, PixelImage.Sampling(Quality.Default)));
        var before = Aligned(first);
        var after = Aligned(second);
        if (!showChanges) return new Result(after, before, Colors: after);
        if (PicturePlan.Changes(before.Pixels, after.Pixels, width) is not { } delta) return null;
        using var faded = new PixelImage(width, height, delta.Pixels).ToSkImage();
        var outlined = PixelImage.Draw(width, height, canvas =>
        {
            canvas.DrawImage(faded, 0, 0);
            var line = Math.Max(2, Math.Min(width, height) / 260.0);
            using var pen = new SKPaint { Color = Orange, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)line };
            foreach (var part in delta.Parts)
            {
                var box = part.Inset(line / 2);
                var radius = (float)Math.Min(line * 3, Math.Min(box.Width, box.Height) / 2);
                canvas.DrawRoundRect(Ink.Box(box), radius, radius, pen);
            }
        });
        // The background goes with the picture itself, not with the faded one.
        return new Result(outlined, Changes: delta.Parts.Count, Colors: after);
    }
}
