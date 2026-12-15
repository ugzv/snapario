using SkiaSharp;

namespace Snapario.Core.Tests;

public class PixelsTests
{
    /// <summary>A PNG of 8 by 8 black pixels, stored the way the named kind of picture stores them.</summary>
    static byte[] Stored(string kind)
    {
        var (color, alpha) = kind switch
        {
            "gray" => (SKColorType.Gray8, SKAlphaType.Opaque),
            "palette" => (SKColorType.Rgba8888, SKAlphaType.Opaque),
            "transparent" => (SKColorType.Rgba8888, SKAlphaType.Premul),
            _ => (SKColorType.Bgra8888, SKAlphaType.Opaque),
        };
        using var bitmap = new SKBitmap(new SKImageInfo(8, 8, color, alpha));
        bitmap.Erase(kind == "transparent" ? SKColors.Transparent : SKColors.Black);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    /// Prevents notes and covers being left out of a palette or print picture, or a red note coming
    /// out gray on a gray one. Many PNGs from the web are stored this way.
    [Theory(DisplayName = "Any picture can be drawn on in colour")]
    [InlineData("gray")]
    [InlineData("palette")]
    [InlineData("transparent")]
    [InlineData("rgb")]
    public void DrawsInColourOnAnyPicture(string kind)
    {
        var picture = PixelImage.Decode(Stored(kind))!;
        var canvas = PixelImage.Draw(picture.Width, picture.Height, c =>
        {
            using var source = picture.ToSkImage();
            c.DrawImage(source, 0, 0);
            using var red = new SKPaint { Color = new SKColor(255, 0, 0) };
            c.DrawRect(new SKRect(0, 0, 8, 8), red);
        });
        var drawn = canvas.RgbaBytes(1, 1);
        Assert.True(drawn[0] > 200 && drawn[1] < 80 && drawn[2] < 80);
        Assert.Equal(4, picture.Scaled(0.5).Width);
    }
}
