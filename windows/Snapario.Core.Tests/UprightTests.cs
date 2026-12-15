using SkiaSharp;

namespace Snapario.Core.Tests;

public class UprightTests
{
    /// <summary>A JPEG with the tag that says how to turn it, which Skia's encoder does not write.</summary>
    static byte[] Jpeg(int width, int height, int orientation)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.Gray);
        using var image = SKImage.FromBitmap(bitmap);
        var plain = image.Encode(SKEncodedImageFormat.Jpeg, 90).ToArray();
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
