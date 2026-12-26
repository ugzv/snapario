using SkiaSharp;

namespace Snapario.Core.Tests;

public class PixelsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(7)]
    public void CaptureKeepsEveryPixelAndIgnoresTheUnusedWindowsAlphaByte(int width)
    {
        var source = new byte[width * 3 * 4];
        new Random(11).NextBytes(source);
        var rgba = PixelImage.FromBgrx(width, 3, source).Pixels;
        for (int i = 0; i < rgba.Length; i += 4)
            Assert.Equal(new byte[] { source[i + 2], source[i + 1], source[i], 255 }, rgba[i..(i + 4)]);
    }

    [Fact]
    public void WindowsPreviewSwapsRedAndBlueWithoutChangingTheOriginalOrAlpha()
    {
        var image = new PixelImage(2, 1, [80, 16, 4, 100, 1, 2, 250, 255]);
        var output = new byte[8];
        image.CopyBgra(output);
        Assert.Equal(new byte[] { 4, 16, 80, 100, 250, 2, 1, 255 }, output);
        Assert.Equal(new byte[] { 80, 16, 4, 100, 1, 2, 250, 255 }, image.Pixels);
        Assert.Throws<ArgumentException>(() => image.CopyBgra(new byte[4]));
    }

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

    /// Prevents a screenshot being deleted as a copy of another one, and one that was both copied and
    /// saved showing twice because its colours were rounded on the way.
    [Theory(DisplayName = "Two pictures are the same only when every pixel is")]
    [InlineData(128, true)]
    [InlineData(129, true)]
    [InlineData(153, false)]
    public void LooksSame(byte gray, bool same)
    {
        static PixelImage Picture(int size, byte changed = 128)
        {
            var pixels = new byte[size * size * 4];
            Array.Fill(pixels, (byte)128);
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            for (var c = 0; c < 3; c++) pixels[(4 * size + 3) * 4 + c] = changed;
            return new PixelImage(size, size, pixels);
        }
        Assert.Equal(same, Picture(8).LooksSame(Picture(8, gray)));
        Assert.False(Picture(8).LooksSame(Picture(9)));
    }

    /// <summary>Failure: a blend behind a picture shows steps, or whole colours come out a shade off.</summary>
    [Theory]
    [InlineData(100, 0)]
    [InlineData(100, 1)]
    [InlineData(100, 2)]
    [InlineData(100, 3)]
    [InlineData(255, 0)]
    [InlineData(0, 0)]
    public void AFineShadeIsShownAsItsNeighboursByTurns(int shade, int quarter)
    {
        var fine = new ushort[8 * 8 * 4];
        Array.Fill(fine, (ushort)(shade * 257 + quarter * 257 / 4));
        for (var i = 3; i < fine.Length; i += 4) fine[i] = ushort.MaxValue;
        var shown = FramedPicture.Dithered(fine, 8, 8).Pixels.Chunk(4).ToArray();
        Assert.All(shown, pixel => Assert.InRange(pixel[0], shade, quarter == 0 ? shade : shade + 1));
        Assert.All(shown, pixel => Assert.Equal(255, pixel[3]));
        Assert.Equal(shade + quarter / 4.0, shown.Average(pixel => pixel[0]), 0.05);
    }
}
