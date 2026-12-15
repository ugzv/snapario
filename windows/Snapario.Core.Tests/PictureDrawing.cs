using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>
/// Draws the made-up pictures the selection tests look at, with the state a CoreGraphics context
/// keeps: the colour last set is the one the next fill uses. Counted from the top left.
/// </summary>
internal sealed class Pen(SKCanvas canvas)
{
    public SKCanvas Canvas { get; } = canvas;
    public SKColor FillColor { get; set; } = SKColors.Black;
    public SKColor StrokeColor { get; set; } = SKColors.Black;

    static byte Channel(double value) => (byte)Math.Min(255, Math.Max(0, Math.Floor(value * 255 + 0.5)));

    static double Encode(double linear) => linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;

    /// <summary><c>CGColor(gray:alpha:)</c> as it lands in an sRGB picture: its gray is not sRGB's, so it comes out lighter.</summary>
    public static SKColor Gray(double gray, double alpha = 1)
    {
        var value = Channel(Encode(Math.Pow(gray, 1.8)));
        return new SKColor(value, value, value, Channel(alpha));
    }

    /// <summary><c>setFillColor(gray:alpha:)</c> and <c>CGColor(srgbRed:...)</c>: the numbers go in as they are.</summary>
    public static SKColor Srgb(double red, double green, double blue, double alpha = 1) =>
        new(Channel(red), Channel(green), Channel(blue), Channel(alpha));

    public static SKColor Plain(double gray, double alpha = 1) => Srgb(gray, gray, gray, alpha);

    SKPaint FillPaint() => new() { Color = FillColor, IsAntialias = true, Style = SKPaintStyle.Fill };

    public void Fill(double x, double y, double width, double height)
    {
        using var paint = FillPaint();
        Canvas.DrawRect((float)x, (float)y, (float)width, (float)height, paint);
    }

    public void Fill(Rect rect) => Fill(rect.X, rect.Y, rect.Width, rect.Height);

    public void FillEllipse(double x, double y, double width, double height)
    {
        using var paint = FillPaint();
        Canvas.DrawOval(new SKRect((float)x, (float)y, (float)(x + width), (float)(y + height)), paint);
    }

    /// <summary>
    /// A soft shadow as <c>setShadow(offset:blur:color:)</c> casts it: CoreGraphics counts the offset from the
    /// bottom left, so a positive one moves the shadow up the picture, and a blur of 12 is a sigma of 6.
    /// </summary>
    public readonly record struct Shadow(double Up, double Blur, SKColor Color);

    SKPaint FillPaint(Shadow? shadow)
    {
        var paint = FillPaint();
        if (shadow is { } s)
        {
            paint.ImageFilter = SKImageFilter.CreateDropShadow(0, (float)-s.Up, (float)(s.Blur / 2), (float)(s.Blur / 2), s.Color);
        }
        return paint;
    }

    /// <summary>
    /// A box with round corners on whole pixels, antialiased by counting samples, so that its four
    /// corners are mirror images of one another as CoreGraphics draws them. Skia's own edges lean a little
    /// towards the top, and rules tuned on a picture of equal corners then see a difference that is not there.
    /// </summary>
    public void FillRounded(Rect rect, double radius, Shadow? shadow = null)
    {
        if (shadow is { } s)
        {
            using var shade = new SKPaint
            {
                IsAntialias = true,
                ImageFilter = SKImageFilter.CreateDropShadowOnly(0, (float)-s.Up, (float)(s.Blur / 2), (float)(s.Blur / 2), s.Color),
            };
            Canvas.DrawRoundRect(new SKRect((float)rect.MinX, (float)rect.MinY, (float)rect.MaxX, (float)rect.MaxY), (float)radius, (float)radius, shade);
        }
        var edge = (int)Math.Ceiling(radius);
        double x = rect.MinX, y = rect.MinY, w = rect.Width, h = rect.Height;
        if (edge <= 0 || 2 * edge > Math.Min(w, h))
        {
            using var plain = FillPaint();
            if (edge <= 0) Canvas.DrawRect((float)x, (float)y, (float)w, (float)h, plain);
            else Canvas.DrawRoundRect(new SKRect((float)rect.MinX, (float)rect.MinY, (float)rect.MaxX, (float)rect.MaxY), (float)radius, (float)radius, plain);
            return;
        }
        using var paint = FillPaint();
        Canvas.DrawRect((float)(x + edge), (float)y, (float)(w - 2 * edge), edge, paint);
        Canvas.DrawRect((float)(x + edge), (float)(y + h - edge), (float)(w - 2 * edge), edge, paint);
        Canvas.DrawRect((float)x, (float)(y + edge), (float)w, (float)(h - 2 * edge), paint);
        const int steps = 16;
        for (var j = 0; j < edge; j++)
        {
            for (var i = 0; i < edge; i++)
            {
                var inside = 0;
                for (var b = 0; b < steps; b++)
                {
                    for (var a = 0; a < steps; a++)
                    {
                        double px = i + (a + 0.5) / steps - radius, py = j + (b + 0.5) / steps - radius;
                        if (px >= 0 || py >= 0 || px * px + py * py <= radius * radius) inside += 1;
                    }
                }
                if (inside == 0) continue;
                paint.Color = FillColor.WithAlpha((byte)Math.Round(FillColor.Alpha * (double)inside / (steps * steps)));
                foreach (var (cx, cy) in new[] { (x + i, y + j), (x + w - 1 - i, y + j), (x + i, y + h - 1 - j), (x + w - 1 - i, y + h - 1 - j) })
                {
                    Canvas.DrawRect((float)cx, (float)cy, 1, 1, paint);
                }
            }
        }
    }

    /// <summary>One shape made of several boxes, with a shadow cast by the whole of it.</summary>
    public void FillBoxes(Shadow? shadow, params Rect[] boxes)
    {
        using var path = new SKPath();
        foreach (var box in boxes) path.AddRect(new SKRect((float)box.MinX, (float)box.MinY, (float)box.MaxX, (float)box.MaxY));
        using var paint = FillPaint(shadow);
        Canvas.DrawPath(path, paint);
    }

    public void FillPolygon(params (double X, double Y)[] corners)
    {
        using var path = new SKPath();
        path.MoveTo((float)corners[0].X, (float)corners[0].Y);
        foreach (var (x, y) in corners.Skip(1)) path.LineTo((float)x, (float)y);
        path.Close();
        using var paint = FillPaint();
        Canvas.DrawPath(path, paint);
    }

    /// <summary>A line of the stroke colour round the box, <paramref name="width"/> wide.</summary>
    public void Stroke(Rect rect, double width)
    {
        using var paint = new SKPaint { Color = StrokeColor, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)width };
        Canvas.DrawRect(new SKRect((float)rect.MinX, (float)rect.MinY, (float)rect.MaxX, (float)rect.MaxY), paint);
    }

    /// <summary>Makes what is in the box see-through again.</summary>
    public void Clear(double x, double y, double width, double height)
    {
        using var paint = new SKPaint { BlendMode = SKBlendMode.Clear };
        Canvas.DrawRect((float)x, (float)y, (float)width, (float)height, paint);
    }

    /// <summary>Fills <paramref name="rect"/> with grain of the size a photo has, from a fixed seed.</summary>
    public void Grain(Rect rect, double baseLevel = 0.5)
    {
        ulong seed = 7;
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        for (var y = (int)rect.MinY; y < (int)rect.MaxY; y++)
        {
            for (var x = (int)rect.MinX; x < (int)rect.MaxX; x++)
            {
                seed = unchecked(seed * 6364136223846793005UL + 1442695040888963407UL);
                var noise = (double)((seed >> 33) % 40) / 255;
                FillColor = Srgb(baseLevel + noise, baseLevel + noise * 0.8, baseLevel);
                paint.Color = FillColor;
                Canvas.DrawRect(x, y, 1, 1, paint);
            }
        }
    }
}

internal static class PictureDrawing
{
    /// <summary>A white page of 600 by 300, drawn on from the top left.</summary>
    public static PixelImage Canvas(Action<Pen> draw)
    {
        return PixelImage.Draw(600, 300, canvas =>
        {
            var pen = new Pen(canvas) { FillColor = Pen.Gray(1) };
            pen.Fill(0, 0, 600, 300);
            draw(pen);
        });
    }
}
