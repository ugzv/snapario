using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// A picture the way it is shown. Phones often store a photo on its side with a note to
/// turn it, and text recognition, notes and hidden boxes all count from the picture as
/// shown: drawing on the stored pixels would cover the wrong place.
/// </summary>
public static class Upright
{
    static bool OnItsSide(SKEncodedOrigin origin) => origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
        or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>The picture's size the way it is shown: a photo stored on its side counts upright.</summary>
    public static (int Width, int Height)? PixelSize(string path)
    {
        using var codec = Open(path);
        if (codec is null) return null;
        var (w, h) = (codec.Info.Width, codec.Info.Height);
        return OnItsSide(codec.EncodedOrigin) ? (h, w) : (w, h);
    }

    /// <summary>The whole picture, or with a <paramref name="limit"/> a copy no longer than that on either side.</summary>
    public static PixelImage? Image(string path, int? limit = null)
    {
        using var codec = Open(path);
        return codec is null ? null : Read(codec, limit);
    }

    static SKCodec? Open(string path)
    {
        try { return File.Exists(path) ? SKCodec.Create(path) : null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal static SKBitmap? Decode(SKCodec codec, int? limit)
    {
        var info = codec.Info;
        var longest = Math.Max(info.Width, info.Height);
        if (limit is > 0 && limit < longest && codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
        {
            // JPEG decodes in eighths. Round up so the final resize never has to enlarge a preview.
            var scale = (float)Math.Ceiling(8d * limit.Value / longest) / 8;
            var size = codec.GetScaledDimensions(scale);
            if (size.Width < info.Width && Math.Max(size.Width, size.Height) >= limit
                && SKBitmap.Decode(codec, info.WithSize(size)) is { } preview) return preview;
        }
        return SKBitmap.Decode(codec);
    }

    internal static PixelImage? Read(SKCodec codec, int? limit)
    {
        using var stored = Decode(codec, limit);
        if (stored is null) return null;
        // Let Skia share the decoded pixels when wrapping them in an image.
        stored.SetImmutable();
        var origin = codec.EncodedOrigin;
        var side = OnItsSide(origin);
        var info = codec.Info;
        int w = side ? info.Height : info.Width, h = side ? info.Width : info.Height;
        double scale = limit is int l && Math.Max(w, h) > l ? (double)l / Math.Max(w, h) : 1;
        int ow = Math.Max(1, (int)Math.Round(w * scale)), oh = Math.Max(1, (int)Math.Round(h * scale));
        if (origin == SKEncodedOrigin.TopLeft && scale == 1) return PixelImage.From(stored);
        using var source = SKImage.FromBitmap(stored);
        return PixelImage.Draw(ow, oh, canvas =>
        {
            // Odd source dimensions may have rounded differently in the decoder.
            canvas.Scale((float)ow / (side ? stored.Height : stored.Width), (float)oh / (side ? stored.Width : stored.Height));
            canvas.SetMatrix(canvas.TotalMatrix.PreConcat(Turn(origin, stored.Width, stored.Height)));
            canvas.DrawImage(source, 0, 0, PixelImage.Sampling(Quality.High));
        });
    }

    /// <summary>The turn from the stored pixels to the picture as shown, EXIF orientations 1 to 8.</summary>
    static SKMatrix Turn(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
