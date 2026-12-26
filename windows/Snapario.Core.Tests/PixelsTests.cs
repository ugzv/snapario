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

    /// <summary>Failure: a packed picture loses a pixel or its density, or the only copy is damaged or comes back after it was deleted.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APackedPictureIsTheSamePicture(bool clear)
    {
        var folder = Directory.CreateTempSubdirectory("snapario-pack-").FullName;
        try
        {
            // Flat areas, a blend and noise, so every way of storing a row is used.
            var random = new Random(7);
            var pixels = new byte[300 * 200 * 4];
            for (var i = 0; i < 300 * 200; i++)
            {
                int x = i % 300, y = i / 300, alpha = clear && x < 40 ? 128 : 255;
                var gray = y < 60 ? 230 : y < 130 ? x * 255 / 300 : random.Next(256);
                (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) =
                    ((byte)(gray * alpha / 255), (byte)(100 * alpha / 255), (byte)((255 - gray) * alpha / 255), (byte)alpha);
            }
            var png = Density.Tagged(new PixelImage(300, 200, pixels).CapturePng()!, 5669);
            string file = Path.Combine(folder, "picture.png"), scratch = Path.Combine(folder, "scratch");
            File.WriteAllBytes(file, png);
            var made = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(file, made);

            Assert.True(PackedPng.Pack(file, scratch));
            var packed = File.ReadAllBytes(file);
            Assert.True(packed.Length < png.Length);
            Assert.Equal(PixelImage.Decode(png)!.Pixels, PixelImage.Decode(packed)!.Pixels);
            Assert.Equal(5669, Density.Of(file));
            Assert.Equal(made, File.GetLastWriteTimeUtc(file));
            // Another capture that took the name while this one was packed keeps it.
            Assert.False(PackedPng.Replace(file, png, png, scratch));
            Assert.Equal(packed, File.ReadAllBytes(file));
            Assert.Null(PackedPng.Pack(packed));
            Assert.Null(PackedPng.Pack(png[..(png.Length / 2)]));

            File.Delete(file);
            Assert.False(PackedPng.Pack(file, scratch));
            Assert.False(File.Exists(file));
            Assert.Empty(Directory.GetFiles(scratch));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>
    /// Failure: a photo or a grainy page goes out many times too heavy, or a lighter copy loses
    /// see-through parts or dulls thin coloured lines.
    /// </summary>
    [Fact]
    public void OnlyAHeavyOpaquePictureGoesOutLighterAndKeepsItsColours()
    {
        const int side = 1200;
        var random = new Random(7);
        var pixels = new byte[side * side * 4];
        Array.Fill(pixels, (byte)255);
        for (var i = 0; i < side * side; i++)
            if (i % side > 100) for (var channel = 0; channel < 3; channel++) pixels[i * 4 + channel] = (byte)(100 + random.Next(16));
        // A thin red line on white.
        for (var y = 0; y < side; y++) pixels[(y * side + 51) * 4 + 1] = pixels[(y * side + 51) * 4 + 2] = 0;
        var heavy = new PixelImage(side, side, pixels);
        var light = heavy.Lighter(4_000_000)!;
        var shown = PixelImage.Decode(light)!.Pixels;
        var line = (600 * side + 51) * 4;
        Assert.True(shown[line] > 230 && shown[line + 1] < 40 && shown[line + 2] < 40);
        Assert.Null(heavy.Lighter(2_000_000));
        // Saves too little to give up the exact picture.
        Assert.Null(heavy.Lighter(light.Length * 2));
        var clear = (byte[])pixels.Clone();
        Array.Clear(clear, 0, 4);
        Assert.Null(new PixelImage(side, side, clear).Lighter(4_000_000));
    }
}
