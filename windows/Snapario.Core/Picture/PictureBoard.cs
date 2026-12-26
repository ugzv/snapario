using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Original pixel geometry matters for comparisons. Both images start at the
/// same top-left point. An extra strip in one image counts as a change.
/// </summary>
public static class PictureBoard
{
    public enum Modes { Wipe, Changes, Row, Column, Grid }

    public enum Papers { Light, Dark, Clear }

    /// <summary>The words the person sees for a mode, which are also what the Mac saves it under.</summary>
    public static string RawValue(this Modes mode) => mode switch
    {
        Modes.Wipe => "Slider", Modes.Changes => "What Changed", Modes.Row => "Side by Side", Modes.Column => "Top to Bottom", _ => "Grid",
    };

    public static string RawValue(this Papers paper) => paper switch
    {
        Papers.Light => "Light", Papers.Dark => "Dark", _ => "None",
    };

    public readonly record struct Request(IReadOnlyList<ShelfItem> Items, Modes Mode, int Gap, Papers Paper)
    {
        public bool Equals(Request other) =>
            Mode == other.Mode && Gap == other.Gap && Paper == other.Paper && Items.SequenceEqual(other.Items);

        public override int GetHashCode() => HashCode.Combine(Items.Count, Mode, Gap, Paper);
    }

    /// <param name="PerMetre">The density of the densest picture in it, so none shows larger than its pixels allow.</param>
    public sealed record Result(PixelImage Image, PixelImage? Before = null, int? Changes = null, double? PerMetre = null);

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
                return Compare(first, second, request.Mode == Modes.Changes) is { } made
                    ? made with { PerMetre = density * made.Image.Width / Math.Max(first.Width, second.Width) } : null;
            case Modes.Column: style = PicturePlan.Styles.Column; break;
            case Modes.Row: style = PicturePlan.Styles.Row; break;
            default: style = PicturePlan.Styles.Grid; break;
        }
        // Old shelf entries may have no dimensions. A downloaded file may have changed.
        var sizes = new List<Size>();
        foreach (var item in items)
            if (Upright.PixelSize(item.Url) is { } pixels) sizes.Add(new Size(pixels.Width, pixels.Height));
        if (sizes.Count != items.Count || PicturePlan.Create(sizes, style, request.Gap) is not { } plan) return null;
        int width = (int)plan.Size.Width, height = (int)plan.Size.Height;
        if (width <= 0 || height <= 0) return null;
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(request.Paper switch
            {
                Papers.Clear => SKColors.Transparent,
                // Gray as the numbers stand, not as CGColor(gray:) would turn them.
                Papers.Light => Ink.Srgb(0.97, 0.97, 0.97),
                _ => Ink.Srgb(0.11, 0.11, 0.11),
            });
            for (var index = 0; index < items.Count; index++)
            {
                if (cancel.IsCancellationRequested || Annotator.Render(items[index], options)?.Image is not { } image) return null;
                var frame = plan.Frames[index];
                using var skImage = image.ToSkImage();
                using var paint = new SKPaint { IsAntialias = true };
                canvas.DrawImage(skImage, Ink.Box(frame), PixelImage.Sampling(Quality.High), paint);
            }
        }
        return PixelImage.From(bitmap) is { } done ? new Result(done, PerMetre: density * plan.Frames[0].Width / sizes[0].Width) : null;
    }

    public static Result? Compare(PixelImage first, PixelImage second, bool showChanges)
    {
        int w = Math.Max(first.Width, second.Width), h = Math.Max(first.Height, second.Height);
        var scale = Math.Min(1, 3072.0 / Math.Max(w, h));
        var width = (int)Math.Ceiling(w * scale);
        var height = (int)Math.Ceiling(h * scale);
        PixelImage Aligned(PixelImage image)
        {
            using var picture = image.ToSkImage();
            return PixelImage.Draw(width, height, canvas =>
            {
                // Both start at the top left.
                using var paint = new SKPaint { IsAntialias = true };
                canvas.DrawImage(picture, new SKRect(0, 0, (float)(image.Width * scale), (float)(image.Height * scale)), PixelImage.Sampling(Quality.Default), paint);
            });
        }
        var before = Aligned(first);
        var after = Aligned(second);
        if (!showChanges) return new Result(after, before);
        if (PicturePlan.Changes(before.Pixels, after.Pixels) is not { } delta) return null;
        return new Result(new PixelImage(width, height, delta.Pixels), Changes: delta.Count);
    }
}
