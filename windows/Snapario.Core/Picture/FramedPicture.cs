using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// A picture on its background, with its shadow, logo and info strip. This goes on the covered,
/// annotated copy: the saved pixels and every annotation keep the original's coordinates.
/// </summary>
public sealed partial class FramedPicture
{
    public PixelImage Image { get; }
    /// <summary>The part of the original that shows, in its pixels from the top left.</summary>
    public Rect Part { get; }
    readonly Size whole;
    readonly CaptureFrame frame;
    /// <summary>Whether its own outline is in its pixels already, so no corner needs cutting.</summary>
    readonly bool shaped;

    // Prepare the subject once, before sizing the canvas, shadow and footer.
    public FramedPicture(PixelImage original, CaptureFrame frame)
    {
        this.frame = frame;
        whole = new Size(original.Width, original.Height);
        if (frame.ExportCutout(original) is { } cut)
        {
            (Image, Part, shaped) = (cut.Image, cut.Rect, true);
        }
        else
        {
            (Image, Part) = (original, new Rect(Point.Zero, whole));
            shaped = frame.Rounding == null && original.Pixels[3] == 0;
        }
    }

    /// <summary>The sizes and places, in canvas coordinates counted from the bottom left, above the reserved footer.</summary>
    public CaptureFrame.Layout? Layout(double footer = 0) =>
        frame.LayoutFor(new Size(Image.Width, Image.Height), footer);

    /// <summary>
    /// Where the whole original lies on the finished picture, in shares of it from the top left.
    /// Margins that were trimmed off reach past what shows.
    /// </summary>
    public Rect? Place(double footer)
    {
        if (Layout(footer) is not { } plan || !(Part.Width > 0)) return null;
        var scale = plan.Picture.Width / Part.Width;
        return new Rect((plan.Picture.MinX - Part.MinX * scale) / plan.Size.Width,
                        (plan.Size.Height - plan.Picture.MaxY - Part.MinY * scale) / plan.Size.Height,
                        whole.Width * scale / plan.Size.Width, whole.Height * scale / plan.Size.Height);
    }

    /// <summary>
    /// <paramref name="colors"/> is the picture to take the background's colors from, when marks were drawn on this
    /// one. <paramref name="longSide"/> draws the same thing with fewer pixels, for a screen that shows no more.
    /// </summary>
    public PixelImage? Compose(PixelImage? wallpaper, PixelImage? logo, CaptureStrip? strip,
        CaptureStrip.SourceIcon? source = null, PixelImage? colors = null, int longSide = int.MaxValue)
    {
        if (!(frame.Decorated || strip != null))
        {
            var length = Math.Max(Image.Width, Image.Height);
            return length > longSide ? Image.Scaled((double)longSide / length) : Image;
        }
        var footer = strip?.Height ?? 0;
        if (Layout(footer) is not { } plan) return null;
        // Canvas coordinates below count from the bottom left, as the plan does. Skia counts from the top.
        double canvasWidth = plan.Size.Width, canvasHeight = plan.Size.Height;
        var detail = Math.Min(1, (double)longSide / Math.Max(canvasWidth, canvasHeight));
        int pixelWidth = (int)Math.Ceiling(canvasWidth * detail), pixelHeight = (int)Math.Ceiling(canvasHeight * detail);
        if (pixelWidth <= 0 || pixelHeight <= 0) return null;
        using var bitmap = new SKBitmap(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var context = new SKCanvas(bitmap);
        context.Clear(SKColors.Transparent);
        context.Scale((float)(pixelWidth / canvasWidth), (float)(pixelHeight / canvasHeight));
        SKRect Top(Rect r) => new((float)r.MinX, (float)(canvasHeight - r.MaxY), (float)r.MaxX, (float)(canvasHeight - r.MinY));
        var rect = plan.Picture;
        var shortSide = Math.Min(rect.Width, rect.Height);
        // A blended footer sits in the margin under the picture, centered between the picture and the
        // canvas edge. That margin is as wide as the one above, or taller only to hold the text.
        var held = strip?.Block ?? 0;
        var offset = strip?.Integrated == true ? Math.Max(0, ((rect.MinY - held) / 2).Rounded()) : 0;
        var reserved = held + offset;
        var content = new Rect(0, reserved, canvasWidth, canvasHeight - reserved);
        var subject = colors ?? Image;
        context.Save();
        if (strip is { Integrated: false } && frame.Background is CaptureFrame.Backgrounds.Clean or CaptureFrame.Backgrounds.Transparent)
        {
            // Only the strip gets a backdrop. Keep every transparent pixel above it.
            context.ClipRect(new SKRect(0, (float)content.Height, (float)canvasWidth, (float)canvasHeight));
            Background(new CaptureFrame(CaptureFrame.Backgrounds.Adaptive), context,
                new Rect(0, 0, canvasWidth, canvasHeight), null, subject, source);
        }
        else if (strip is { Integrated: false } && frame.Background != CaptureFrame.Backgrounds.Adaptive)
        {
            context.ClipRect(Top(content));
            Background(frame, context, new Rect(0, 0, content.Width, content.Height), wallpaper, subject, source);
        }
        else
        {
            Background(frame, context, new Rect(0, 0, canvasWidth, canvasHeight), wallpaper, subject, source, reserved);
        }
        context.Restore();
        bool? darkInk = strip?.PrepareBackground(context, bitmap, canvasHeight, offset);
        var radius = frame.Background == CaptureFrame.Backgrounds.Clean || shaped ? 0 : frame.Radius(shortSide, Image);
        context.Save();
        if (strip is not null && !strip.Integrated) context.ClipRect(Top(content));
        var clearance = Math.Min(plan.Gap, rect.MinY - reserved);
        var shadow = frame.ShadowStyle(shortSide, clearance, () => BackgroundLight(bitmap, context, rect, canvasHeight));
        var layers = 0;
        if (shadow is { } style)
        {
            // A soft cast shadow under a tighter contact shadow. Nest the layers
            // so transparent windows and cutouts are only drawn once. Shadows are measured
            // in pixels, whatever the scale.
            var soft = style.Blur > 0;
            var cast = soft ? style.Strength * 0.7 : style.Strength;
            if (soft)
            {
                Group(context, style.Drop, style.Blur, cast);
                layers++;
            }
            // The picture is clipped before it casts its shadow. Together the two layers reach the
            // chosen strength where they overlap.
            var contact = soft ? (style.Strength - cast) / (1 - cast) : cast;
            Group(context, soft ? style.Drop * 0.2 : style.Drop, soft ? style.Blur * 0.2 : style.Blur, contact);
            layers++;
        }
        if (radius > 0)
        {
            using var clip = new SKPath();
            clip.AddRoundRect(Top(rect), (float)radius, (float)radius);
            context.ClipPath(clip, SKClipOperation.Intersect, antialias: true);
        }
        using (var picture = Image.ToSkImage())
        using (var paint = new SKPaint { IsAntialias = true })
        {
            // Laid at its own size on whole pixels, it is copied as it is; a smoothing filter would soften it.
            var target = Top(rect);
            var (sx, sy) = (context.TotalMatrix.ScaleX, context.TotalMatrix.ScaleY);
            bool Whole(double v) => Math.Abs(v - Math.Round(v)) < 1e-4;
            var exact = Math.Abs(target.Width * sx - Image.Width) < 1e-4 && Math.Abs(target.Height * sy - Image.Height) < 1e-4
                && Whole(target.Left * sx) && Whole(target.Top * sy);
            context.DrawImage(picture, target, PixelImage.Sampling(exact ? Quality.None : Quality.High), paint);
        }
        for (; layers > 0; layers--) context.Restore();
        context.Restore();
        if (logo is not null)
        {
            var ratio = Math.Min(content.Width * 0.19 / logo.Width, content.Height * 0.09 / logo.Height);
            double w = logo.Width * ratio, h = logo.Height * ratio;
            var margin = Math.Min(content.Width, content.Height) * 0.035;
            var position = frame.Position ?? CaptureFrame.Positions.BottomRight;
            var left = position is CaptureFrame.Positions.BottomLeft or CaptureFrame.Positions.TopLeft;
            var top = position is CaptureFrame.Positions.TopLeft or CaptureFrame.Positions.TopRight;
            var place = new Rect(left ? margin : canvasWidth - margin - w, top ? content.MaxY - margin - h : content.MinY + margin, w, h);
            using var image = logo.ToSkImage();
            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.Faded(0.85) };
            context.DrawImage(image, Top(place), PixelImage.Sampling(Quality.Default), paint);
        }
        if (strip is not null && darkInk is bool ink) strip.Draw(context, canvasHeight, offset, ink);
        return PixelImage.From(bitmap);
    }

    /// <summary>
    /// Everything drawn until the matching restore is one group, shown with a shadow under it of
    /// this strength: <paramref name="drop"/> below it, softened over <paramref name="blur"/> (a
    /// CoreGraphics blur is twice the Gaussian's spread).
    /// </summary>
    static void Group(SKCanvas context, double drop, double blur, double strength)
    {
        using var filter = SKImageFilter.CreateDropShadow(0, (float)drop, (float)(blur / 2), (float)(blur / 2), Ink.Gray(0, strength));
        using var paint = new SKPaint { ImageFilter = filter };
        context.SaveLayer(paint);
    }

    /// <summary>
    /// Sample the finished backdrop where the shadow falls. Give the lower edge
    /// twice the weight of either side. Transparent exports have no known backdrop.
    /// </summary>
    static unsafe double BackgroundLight(SKBitmap bitmap, SKCanvas context, Rect rect, double canvasHeight)
    {
        var bytes = (byte*)bitmap.GetPixels();
        // The rect in the bitmap's pixels, counted from the bottom left like the plan.
        double sx = context.TotalMatrix.ScaleX, sy = context.TotalMatrix.ScaleY;
        double minX = rect.MinX * sx, maxX = rect.MaxX * sx, minY = rect.MinY * sy, height = rect.Height * sy, width = rect.Width * sx;
        double Light(double x, double y)
        {
            var row = bitmap.Height - 1 - Math.Min(bitmap.Height - 1, Math.Max(0, (int)y));
            var i = row * bitmap.RowBytes + Math.Min(bitmap.Width - 1, Math.Max(0, (int)x)) * 4;
            double r = bytes[i], g = bytes[i + 1], b = bytes[i + 2];
            return (0.2126 * r + 0.7152 * g + 0.0722 * b + 0.5 * (255 - (double)bytes[i + 3])) / 255;
        }
        const int count = 24;
        double total = 0;
        for (var i = 0; i < count; i++)
        {
            var t = (i + 0.5) / count;
            var y = minY + t * height;
            total += Light(minX, y) + Light(maxX, y) + 2 * Light(minX + t * width, minY);
        }
        return total / (4 * count);
    }
}
