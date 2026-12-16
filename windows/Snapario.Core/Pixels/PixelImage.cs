using SkiaSharp;

namespace Snapario.Core;

public enum Quality { None, Low, Default, High }

public enum ImageFormat { Png, Jpeg }

/// <summary>
/// A picture held as 8-bit pixels with premultiplied alpha: four bytes each (red, green, blue,
/// alpha), row after row from the top. It stands in for CGImage, and SkiaSharp draws it.
/// </summary>
public sealed class PixelImage
{
    public int Width { get; }
    public int Height { get; }
    /// <summary>Premultiplied RGBA, rows from the top. Treat as read-only.</summary>
    public byte[] Pixels { get; }

    public PixelImage(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (pixels.Length != width * height * 4) throw new ArgumentException("Wrong pixel count", nameof(pixels));
        (Width, Height, Pixels) = (width, height, pixels);
    }

    public Size Size => new(Width, Height);
    public Rect Bounds => new(0, 0, Width, Height);

    static SKImageInfo Info(int width, int height) => new(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);

    /// <summary>A copy SkiaSharp can draw with.</summary>
    public SKBitmap ToBitmap()
    {
        var bitmap = new SKBitmap(Info(Width, Height));
        System.Runtime.InteropServices.Marshal.Copy(Pixels, 0, bitmap.GetPixels(), Pixels.Length);
        return bitmap;
    }

    public SKImage ToSkImage() => SKImage.FromPixelCopy(Info(Width, Height), Pixels);

    /// <summary>The pixels of any Skia bitmap, turned into this layout.</summary>
    public static PixelImage? From(SKBitmap bitmap)
    {
        if (bitmap.Width <= 0 || bitmap.Height <= 0) return null;
        using var image = SKImage.FromBitmap(bitmap);
        return From(image);
    }

    public static PixelImage? From(SKImage image)
    {
        if (image.Width <= 0 || image.Height <= 0) return null;
        var pixels = new byte[image.Width * image.Height * 4];
        var info = Info(image.Width, image.Height);
        unsafe
        {
            fixed (byte* p = pixels)
            {
                if (!image.ReadPixels(info, (IntPtr)p, info.RowBytes, 0, 0)) return null;
            }
        }
        return new PixelImage(image.Width, image.Height, pixels);
    }

    /// <summary>
    /// A new picture drawn by <paramref name="draw"/> on a clear canvas, counted from the top
    /// left. CoreGraphics counts from the bottom left: flip y when porting drawing code.
    /// </summary>
    public static PixelImage Draw(int width, int height, Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(Info(width, height));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            draw(canvas);
        }
        return From(bitmap)!;
    }

    /// <summary>The picture drawn at this size and read as numbers, like CGImage.rgbaBytes.</summary>
    public byte[] RgbaBytes(int width, int height, Quality quality = Quality.Default)
    {
        if (width == Width && height == Height) return (byte[])Pixels.Clone();
        return Resized(width, height, quality).Pixels;
    }

    public PixelImage Resized(int width, int height, Quality quality = Quality.Default)
    {
        using var source = ToSkImage();
        return Draw(width, height, canvas =>
        {
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(source, new SKRect(0, 0, width, height), Sampling(quality), paint);
        });
    }

    internal static SKSamplingOptions Sampling(Quality quality) => quality switch
    {
        Quality.None => new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None),
        Quality.Low => new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None),
        Quality.High => new SKSamplingOptions(SKCubicResampler.Mitchell),
        _ => new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
    };

    /// <summary>A smaller or larger copy, scaled smoothly.</summary>
    public PixelImage Scaled(double scale) =>
        Resized((int)Math.Max(1, (Width * scale).Rounded()), (int)Math.Max(1, (Height * scale).Rounded()), Quality.High);

    /// <summary>The part inside <paramref name="rect"/> (pixels from the top left), as CGImage.cropping(to:): made whole, kept inside, null when nothing is left.</summary>
    public PixelImage? Cropping(Rect rect)
    {
        var r = rect.Integral().Intersection(Bounds);
        if (r.IsNull || r.IsEmpty) return null;
        int x0 = (int)r.X, y0 = (int)r.Y, w = (int)r.Width, h = (int)r.Height;
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            Buffer.BlockCopy(Pixels, ((y0 + y) * Width + x0) * 4, pixels, y * w * 4, w * 4);
        return new PixelImage(w, h, pixels);
    }

    /// <summary>The colour at a pixel, with alpha taken out: red, green, blue and alpha from 0 to 1.</summary>
    public (double R, double G, double B, double A) ColorAt(int x, int y)
    {
        var i = (y * Width + x) * 4;
        double a = Pixels[i + 3] / 255.0;
        if (a == 0) return (0, 0, 0, 0);
        return (Pixels[i] / 255.0 / a, Pixels[i + 1] / 255.0 / a, Pixels[i + 2] / 255.0 / a, a);
    }

    /// <summary>Use light lossless compression for a shot the person is waiting to paste.</summary>
    internal byte[]? CapturePng()
    {
        using var image = ToSkImage();
        using var pixels = image.PeekPixels();
        using var data = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 1));
        return data?.ToArray();
    }

    /// <summary>PNG keeps alpha. JPEG has none, so see-through corners go on white.</summary>
    public byte[]? Encoded(ImageFormat format)
    {
        using var image = format == ImageFormat.Png ? ToSkImage() : OnWhite();
        using var data = image.Encode(format == ImageFormat.Png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, format == ImageFormat.Png ? 100 : 90);
        return data?.ToArray();
    }

    SKImage OnWhite()
    {
        using var source = ToSkImage();
        using var surface = SKSurface.Create(Info(Width, Height));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawImage(source, 0, 0);
        return surface.Snapshot();
    }

    public bool WritePng(string path)
    {
        var data = Encoded(ImageFormat.Png);
        if (data is null) return false;
        try
        {
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>A picture read from encoded bytes, turned upright.</summary>
    public static PixelImage? Decode(byte[] data)
    {
        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream);
        return codec is null ? null : Upright.Read(codec, null);
    }
}
