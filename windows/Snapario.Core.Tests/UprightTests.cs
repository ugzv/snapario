using SkiaSharp;

namespace Snapario.Core.Tests;

public class UprightTests
{
    /// <summary>A JPEG with the tag that says how to turn it, which Skia's encoder does not write.</summary>
    static byte[] Jpeg(int width, int height, int orientation)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.Red);
        bitmap.Erase(SKColors.Blue, new SKRectI(0, height / 2, width, height));
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        var plain = encoded.ToArray();
        // An Exif block holding one entry, the orientation, as little-endian TIFF.
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
            0x01, 0x00, 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        ];
        return [.. plain[..2], .. exif, .. plain[2..]];
    }

    [Theory]
    [InlineData(96)]
    [InlineData(311)]
    public void RotatedPhotoPreviewSkipsFullDecodeWithoutShrinkingOrClipping(int side)
    {
        var data = Jpeg(1441, 1921, 6);
        using var stream = new SKMemoryStream(data);
        using var codec = SKCodec.Create(stream);
        using var decoded = Upright.Decode(codec, side)!;
        Assert.InRange(decoded.Height, side, 960);
        using var next = new SKMemoryStream(data);
        using var source = SKCodec.Create(next);
        var preview = Upright.Read(source, side)!;
        Assert.Equal((side, (int)Math.Round(side * 1441d / 1921)), (preview.Width, preview.Height));
        Assert.True(preview.ColorAt(0, 0).B > 0.9);
        Assert.True(preview.ColorAt(preview.Width - 1, preview.Height - 1).R > 0.9);
        var full = PixelImage.Decode(data)!;
        Assert.Equal((1921, 1441), (full.Width, full.Height));
    }

    /// Prevents hidden boxes landing beside the text on a photo stored on its side, which left
    /// the private detail readable.
    [Theory(DisplayName = "A picture is read the way it is shown, whichever way it is stored")]
    // The stored width and height, the tag saying how to turn it, and the size as shown.
    [InlineData(40, 20, 1, 40, 20)]
    [InlineData(20, 40, 6, 40, 20)]
    [InlineData(20, 40, 8, 40, 20)]
    [InlineData(40, 20, 3, 40, 20)]
    public void ReadsUpright(int width, int height, int orientation, int shownWidth, int shownHeight)
    {
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.jpg");
        try
        {
            File.WriteAllBytes(file, Jpeg(width, height, orientation));
            var image = Upright.Image(file)!;
            Assert.True(image.Width == shownWidth && image.Height == shownHeight);
            Assert.Equal((shownWidth, shownHeight), Upright.PixelSize(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
