using SkiaSharp;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// A picture on its way out of the shelf: what is being handed over, held under the pointer as
/// the other app will get it. Several are held as a stack that shows how many they are. One that
/// nothing took turns back into its thumbnail on the way home. Sizes are in points.
/// </summary>
/// <param name="start">Its thumbnail's frame when the drag began, where the pointer is counted too.</param>
/// <param name="thumbnail">What its cell shows.</param>
/// <param name="face">What goes out, small. Null when that is the file as it is, which the thumbnail shows.</param>
/// <param name="place">Its place in the stack, the top one first, and how many are in it.</param>
/// <param name="scale">The screen's pixels to a point.</param>
sealed class DragLift(Rect start, PixelImage thumbnail, PixelImage? face, int place, int count, Point pointer, double scale)
{
    /// <summary>For a picture nothing took to be back in its cell.</summary>
    public const double Time = 0.22;
    /// <summary>Room round the picture for its shadow and the count.</summary>
    public const double Margin = 16;
    /// <summary>The longer side of a picture in the hand: large enough to know, small enough to see where it is going.</summary>
    const double LongSide = 200;
    /// <summary>As many pixels as a picture held in the hand shows.</summary>
    public const int FacePixels = 480;
    /// <summary>Those under the top one show at its lower right, this many of them.</summary>
    public const int Behind = 3;
    const double Step = 7;

    /// <summary>Where the pointer is on it, each 0 to 1. One that was not under the pointer is held by its middle.</summary>
    readonly Point grip = start.Contains(pointer) && start.Width > 0 && start.Height > 0
        ? new Point(Math.Clamp((pointer.X - start.MinX) / start.Width, 0.15, 0.85), Math.Clamp((pointer.Y - start.MinY) / start.Height, 0.15, 0.85))
        : new Point(0.5, 0.5);

    /// <summary>The size it is held at: its own shape, and no larger than it really is.</summary>
    Size Held
    {
        get
        {
            var (width, height) = face is null ? (start.Width * scale, start.Height * scale) : (face.Width, face.Height);
            var fit = Math.Min(count > 1 ? LongSide * 0.85 : LongSide, Math.Max(width, height) / scale) / Math.Max(Math.Max(width, height), 1);
            return new Size(Math.Max(1, width * fit), Math.Max(1, height * fit));
        }
    }

    /// <summary>The picture's frame while the pointer is at <paramref name="pointer"/>, without the margin.</summary>
    public Rect Frame(Point pointer)
    {
        var (held, step) = (Held, Math.Min(place, Behind) * Step);
        return new Rect(pointer.X - grip.X * held.Width + step, pointer.Y - grip.Y * held.Height + step, held.Width, held.Height);
    }

    /// <summary>
    /// Draws it in <paramref name="picture"/>, on a canvas in points. At <paramref name="progress"/> 0 it looks
    /// like its thumbnail, and at 1 as it is held.
    /// </summary>
    public void Draw(SKCanvas canvas, Rect picture, double progress)
    {
        var corner = (float)(7 + 2 * progress);
        var box = SKRect.Create((float)picture.X, (float)picture.Y, (float)picture.Width, (float)picture.Height);
        using var shape = new SKRoundRect(box, corner, corner);
        byte Alpha(double share) => (byte)(255 * Math.Clamp(share, 0, 1));
        if (progress > 0)
        {
            // In the hand it casts a shadow, which it did not on the shelf. Only outside itself, so
            // a picture that is see-through stays so.
            canvas.Save();
            canvas.ClipRoundRect(shape, SKClipOperation.Difference, antialias: true);
            canvas.Translate(0, (float)(4 * progress));
            using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)Math.Max(5.5 * progress, 0.01));
            using var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(Alpha(0.36 * progress)), MaskFilter = blur };
            canvas.DrawRoundRect(shape, shadow);
            canvas.Restore();
        }
        canvas.Save();
        canvas.ClipRoundRect(shape, SKClipOperation.Intersect, antialias: true);
        // Whole under the other until that covers it, or the desktop shows through both on the way.
        if (face is null || progress < 1) Fill(canvas, box, thumbnail, 1);
        if (face is not null) Fill(canvas, box, face, progress);
        canvas.Restore();
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 0.5f, Color = SKColors.Black.WithAlpha(Alpha(0.14)) };
        canvas.DrawRoundRect(shape, line);

        // How many are in the hand, on the top one's corner.
        var shown = Math.Clamp((progress - 0.4) / 0.6, 0, 1);
        if (count <= 1 || place != 0 || shown <= 0) return;
        var words = count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        var font = Capture.Drawing.Font(11, SKFontStyleWeight.Bold);
        var width = Math.Max(20, Capture.Drawing.Width(words, font) + 11);
        var badge = SKRect.Create((float)(picture.MaxX - width + 7), (float)(picture.MinY - 7), (float)width, 20);
        using (var pill = Capture.Drawing.Fill(new SKColor(Brand.Orange.R, Brand.Orange.G, Brand.Orange.B, Alpha(shown)))) canvas.DrawRoundRect(badge, 10, 10, pill);
        using (var edge = Capture.Drawing.Stroke(SKColors.White.WithAlpha(Alpha(shown)), 1.5)) canvas.DrawRoundRect(badge, 10, 10, edge);
        Capture.Drawing.Text(canvas, words, badge.MidX, Capture.Drawing.Middle(font, badge.Top, 20), font, SKColors.White.WithAlpha(Alpha(shown)), centered: true);
    }

    /// <summary>Covers <paramref name="box"/> with the picture, cut evenly at the sides that do not fit.</summary>
    static void Fill(SKCanvas canvas, SKRect box, PixelImage picture, double strength)
    {
        if (strength <= 0 || picture.Width == 0 || picture.Height == 0) return;
        using var image = picture.ToSkImage();
        var fit = Math.Max(box.Width / picture.Width, box.Height / picture.Height);
        float width = picture.Width * fit, height = picture.Height * fit;
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)) };
        canvas.DrawImage(image, SKRect.Create(box.MidX - width / 2, box.MidY - height / 2, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }
}
