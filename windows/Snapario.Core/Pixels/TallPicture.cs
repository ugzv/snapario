namespace Snapario.Core;

/// <summary>
/// What a picture much taller than a screen needs, such as a page captured by scrolling. Shown,
/// read or shrunk as a whole it would come down to a thread with nothing legible in it.
/// </summary>
public static class TallPicture
{
    /// <summary>Beyond twice its width a picture is read from the top down, not at a glance.</summary>
    public static bool IsTall(Size size) => size.Height > size.Width * 2;

    /// <summary>
    /// Rows to look at one stretch at a time, each from the first up to but not including the last.
    /// Each shares <paramref name="overlap"/> rows with the next, so what is cut by one is whole in the other.
    /// </summary>
    public static List<(int From, int To)> Stretches(int height, int each, int overlap)
    {
        var found = new List<(int From, int To)>();
        if (height <= each || each <= overlap) return [(0, height)];
        for (var from = 0; from < height - overlap; from += each - overlap) found.Add((from, Math.Min(from + each, height)));
        return found;
    }

    /// <summary>
    /// The picture in parts of at most <paramref name="most"/> rows, cut where the least is going on:
    /// between two lines of text rather than through one.
    /// </summary>
    public static List<(int From, int To)> Parts(PixelImage image, int most)
    {
        const int across = 160;
        var height = image.Height;
        if (height <= most || most <= 16) return [(0, height)];
        var small = image.Resized(across, height, Quality.Default).Pixels;
        // How much is going on from the top down to each row.
        var sums = new long[height + 1];
        for (var y = 0; y < height; y++)
        {
            int low = 255, high = 0;
            for (var x = 0; x < across; x++)
            {
                var i = (y * across + x) * 4;
                var gray = (small[i] * 54 + small[i + 1] * 183 + small[i + 2] * 19) >> 8;
                low = Math.Min(low, gray);
                high = Math.Max(high, gray);
            }
            sums[y + 1] = sums[y] + (high - low);
        }
        var parts = new List<(int From, int To)>();
        var start = 0;
        while (height - start > most)
        {
            const int reach = 4;
            var cut = start + most;
            var quietest = long.MaxValue;
            // From the bottom up, so that of two as quiet the lower one is taken.
            for (var row = start + most; row >= start + most * 2 / 3; row--)
            {
                var busy = sums[Math.Min(row + reach, height)] - sums[row - reach];
                if (busy < quietest) (quietest, cut) = (busy, row);
            }
            parts.Add((start, cut));
            start = cut;
        }
        parts.Add((start, height));
        return parts;
    }
}
