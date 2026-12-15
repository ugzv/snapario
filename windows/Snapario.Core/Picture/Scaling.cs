using SkiaSharp;

namespace Snapario.Core;

/// <summary>Smaller copies of pictures that average what they cover, so a few pixels stand for all of a part.</summary>
static class Scaling
{
    /// <summary>
    /// The picture drawn at this size and read as numbers. Going smaller, each new pixel is the average of
    /// the old ones it covers, not a few of them picked, so thin lines and small text do not drop out.
    /// </summary>
    public static byte[] Bytes(PixelImage image, int width, int height, Quality quality = Quality.High) =>
        Shrunk(image, width, height, quality).Pixels;

    public static PixelImage Shrunk(PixelImage image, int width, int height, Quality quality = Quality.High)
    {
        if (width == image.Width && height == image.Height) return image;
        return width <= image.Width && height <= image.Height ? Averaged(image, width, height) : image.Resized(width, height, quality);
    }

    /// <summary>Each pixel of the result is the coverage-weighted average of the pixels under it.</summary>
    public static PixelImage Averaged(PixelImage image, int width, int height)
    {
        var source = image.Pixels;
        var result = new byte[width * height * 4];
        double sx = (double)image.Width / width, sy = (double)image.Height / height;
        // Horizontal pass into a column of sums for every row, then the vertical one.
        var across = new double[image.Height * width * 4];
        for (var row = 0; row < image.Height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                double from = column * sx, to = from + sx;
                int first = (int)from, last = Math.Min((int)Math.Ceiling(to), image.Width) - 1;
                double r = 0, g = 0, b = 0, a = 0;
                for (var x = first; x <= last; x++)
                {
                    var weight = Math.Min(x + 1, to) - Math.Max(x, from);
                    var i = (row * image.Width + x) * 4;
                    r += source[i] * weight;
                    g += source[i + 1] * weight;
                    b += source[i + 2] * weight;
                    a += source[i + 3] * weight;
                }
                var at = (row * width + column) * 4;
                (across[at], across[at + 1], across[at + 2], across[at + 3]) = (r / sx, g / sx, b / sx, a / sx);
            }
        }
        for (var row = 0; row < height; row++)
        {
            double from = row * sy, to = from + sy;
            int first = (int)from, last = Math.Min((int)Math.Ceiling(to), image.Height) - 1;
            for (var column = 0; column < width; column++)
            {
                double r = 0, g = 0, b = 0, a = 0;
                for (var y = first; y <= last; y++)
                {
                    var weight = Math.Min(y + 1, to) - Math.Max(y, from);
                    var i = (y * width + column) * 4;
                    r += across[i] * weight;
                    g += across[i + 1] * weight;
                    b += across[i + 2] * weight;
                    a += across[i + 3] * weight;
                }
                var at = (row * width + column) * 4;
                result[at] = (byte)Math.Min(255, r / sy + 0.5);
                result[at + 1] = (byte)Math.Min(255, g / sy + 0.5);
                result[at + 2] = (byte)Math.Min(255, b / sy + 0.5);
                result[at + 3] = (byte)Math.Min(255, a / sy + 0.5);
            }
        }
        return new PixelImage(width, height, result);
    }

    /// <summary>
    /// The picture with a Gaussian blur of this spread, as <c>clampedToExtent().applyingGaussianBlur</c> and a crop
    /// give it: the edge colours run on past the picture, so its sides do not fade towards see-through.
    /// </summary>
    public static PixelImage Blurred(PixelImage picture, double sigma, Quality sampling = Quality.Low)
    {
        var margin = (int)Math.Ceiling(sigma * 3);
        int width = picture.Width + margin * 2, height = picture.Height + margin * 2;
        using var image = picture.ToSkImage();
        var padded = PixelImage.Draw(width, height, canvas =>
        {
            using var shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, PixelImage.Sampling(Quality.None), SKMatrix.CreateTranslation(margin, margin));
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawRect(0, 0, width, height, paint);
        });
        using var source = padded.ToSkImage();
        var blurred = PixelImage.Draw(width, height, canvas =>
        {
            using var blur = SKImageFilter.CreateBlur((float)sigma, (float)sigma);
            using var paint = new SKPaint { ImageFilter = blur };
            canvas.DrawImage(source, 0, 0, paint);
        });
        return blurred.Cropping(new Rect(margin, margin, picture.Width, picture.Height))!;
    }
}
