using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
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
        if (pixels.Length != (long)width * height * 4) throw new ArgumentException("Wrong pixel count", nameof(pixels));
        (Width, Height, Pixels) = (width, height, pixels);
    }

    public Size Size => new(Width, Height);
    public Rect Bounds => new(0, 0, Width, Height);

    static SKImageInfo Info(int width, int height) => new(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);

    /// <summary>
    /// True when both show the same, pixel for pixel. A copy that went through the clipboard can be
    /// off by a rounding of its colours, which does not count.
    /// </summary>
    public bool LooksSame(PixelImage other)
    {
        if ((Width, Height) != (other.Width, other.Height)) return false;
        if (Pixels.AsSpan().SequenceEqual(other.Pixels)) return true;
        for (var i = 0; i < Pixels.Length; i++)
            if (Math.Abs(Pixels[i] - other.Pixels[i]) > 3) return false;
        return true;
    }

    /// <summary>A copy SkiaSharp can draw with.</summary>
    public SKBitmap ToBitmap()
    {
        var bitmap = new SKBitmap(Info(Width, Height));
        System.Runtime.InteropServices.Marshal.Copy(Pixels, 0, bitmap.GetPixels(), Pixels.Length);
        return bitmap;
    }

    public SKImage ToSkImage() => SKImage.FromPixelCopy(Info(Width, Height), Pixels);

    /// <summary>Copy a top-down Windows screen bitmap, replacing its unused fourth byte with opaque alpha.</summary>
    public static PixelImage FromBgrx(int width, int height, ReadOnlySpan<byte> source)
    {
        if (source.Length != checked(width * height * 4)) throw new ArgumentException("Wrong bitmap size", nameof(source));
        var pixels = GC.AllocateUninitializedArray<byte>(source.Length);
        // Convert four pixels at a time as they leave GDI, without a second full-screen pass.
        var input = MemoryMarshal.Cast<byte, Vector128<byte>>(source);
        var output = MemoryMarshal.Cast<byte, Vector128<byte>>(pixels.AsSpan());
        var order = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
        var alpha = Vector128.Create(0xff000000u).AsByte();
        for (var i = 0; i < input.Length; i++)
            output[i] = Vector128.Shuffle(input[i], order) | alpha;
        for (var i = input.Length * 16; i < pixels.Length; i += 4)
        {
            pixels[i] = source[i + 2];
            pixels[i + 1] = source[i + 1];
            pixels[i + 2] = source[i];
            pixels[i + 3] = 255;
        }
        return new PixelImage(width, height, pixels);
    }

    /// <summary>Copy straight to Windows' premultiplied BGRA layout.</summary>
    public void CopyBgra(Span<byte> destination)
    {
        if (destination.Length != Pixels.Length) throw new ArgumentException("Wrong bitmap size", nameof(destination));
        SKSwizzle.SwapRedBlue(destination, Pixels, Pixels.Length / 4);
    }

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
    public static unsafe PixelImage Draw(int width, int height, Action<SKCanvas> draw)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        // Draw into the final zero-filled array. Keep it pinned only while the surface is alive.
        var pixels = new byte[checked(width * height * 4)];
        fixed (byte* address = pixels)
        {
            using var surface = SKSurface.Create(Info(width, height), (IntPtr)address, width * 4);
            draw(surface.Canvas);
            surface.Canvas.Flush();
        }
        return new PixelImage(width, height, pixels);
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

    /// <summary>
    /// Draws a logo or an icon small and crisp. Halving it exactly until it is close to its size keeps
    /// every edge, where drawing it in one go blends two sizes and softens them.
    /// </summary>
    internal void DrawCrisp(SKCanvas canvas, SKRect target)
    {
        var fitted = this;
        while (fitted.Width >= target.Width * 2 && fitted.Height >= target.Height * 2 && fitted.Width > 1 && fitted.Height > 1)
            fitted = fitted.Resized((fitted.Width + 1) / 2, (fitted.Height + 1) / 2, Quality.Low);
        using var picture = fitted.ToSkImage();
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(picture, target, new SKSamplingOptions(SKCubicResampler.CatmullRom), paint);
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
    public byte[]? CapturePng()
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

    /// <summary>
    /// As a JPEG that looks the same, when that saves a lot. Photos and pages with grain make a heavy
    /// PNG, of <paramref name="png"/> bytes before packing. Text and flat colours do well as one, and stay exact.
    /// </summary>
    public byte[]? Lighter(int png)
    {
        if (png <= 3_000_000) return null;
        for (var i = 3; i < Pixels.Length; i += 4) if (Pixels[i] != 255) return null;
        using var image = ToSkImage();
        using var pixels = image.PeekPixels();
        // Colour in full. Halved, it dulls thin coloured lines and text.
        using var data = pixels.Encode(new SKJpegEncoderOptions(95, SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore));
        return data is not null && data.Size * 5 < png * 2L ? data.ToArray() : null;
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
