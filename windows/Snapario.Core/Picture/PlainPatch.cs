using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// A piece of a picture read as numbers, when what is behind its content is one plain
/// colour, as it is behind text on a page.
/// </summary>
public sealed class PlainPatch
{
    /// <summary>A pixel this far from the background colour counts as content.</summary>
    public const int ContentDistance = 28;

    public byte[] Pixels { get; }
    public int Columns { get; }
    public int Rows { get; }
    /// <summary>The colour behind the content, as red, green and blue.</summary>
    public int[] Background { get; }

    PlainPatch(byte[] pixels, int columns, int rows, int[] background) =>
        (Pixels, Columns, Rows, Background) = (pixels, columns, rows, background);

    /// <summary>Null when the piece is too small or has no plain background, such as a photo.</summary>
    public static PlainPatch? Of(PixelImage image, Rect area)
    {
        var crop = image.Cropping(area);
        if (crop is null) return null;
        int columns = crop.Width, rows = crop.Height;
        if (!(columns > 4 && rows > 4)) return null;
        var pixels = crop.Pixels;

        // The background is the most common colour, counted in coarse steps.
        int Key(int pixel) => pixels[pixel * 4] >> 3 << 10 | pixels[pixel * 4 + 1] >> 3 << 5 | pixels[pixel * 4 + 2] >> 3;
        var counts = new Dictionary<int, int>();
        for (var pixel = 0; pixel < columns * rows; pixel++)
        {
            var key = Key(pixel);
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        var common = counts.OrderBy(c => c.Key).Aggregate((best, next) => next.Value > best.Value ? next : best);
        if (!(common.Value * 100 >= columns * rows * 45)) return null;
        // Its exact value is the average of the pixels counted, so paint in it matches.
        var sums = new long[3];
        for (var pixel = 0; pixel < columns * rows; pixel++)
        {
            if (Key(pixel) != common.Key) continue;
            for (var channel = 0; channel < 3; channel++) sums[channel] += pixels[pixel * 4 + channel];
        }
        return new PlainPatch(pixels, columns, rows, sums.Select(s => (int)((double)s / common.Value).Rounded()).ToArray());
    }

    /// <summary>How far a pixel's colour is from the background.</summary>
    public int Distance(int pixel)
    {
        var most = 0;
        for (var channel = 0; channel < 3; channel++) most = Math.Max(most, Math.Abs(Pixels[pixel * 4 + channel] - Background[channel]));
        return most;
    }

    /// <summary>How far one pixel's colour is from another's.</summary>
    public int Difference(int pixel, int from)
    {
        var most = 0;
        for (var channel = 0; channel < 3; channel++) most = Math.Max(most, Math.Abs(Pixels[pixel * 4 + channel] - Pixels[from * 4 + channel]));
        return most;
    }

    public SKColor Color(int pixel) => new(Pixels[pixel * 4], Pixels[pixel * 4 + 1], Pixels[pixel * 4 + 2]);

    public SKColor BackgroundColor => new((byte)Background[0], (byte)Background[1], (byte)Background[2]);
}
