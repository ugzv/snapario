namespace Snapario.Core;

/// <summary>
/// Pixel coordinates from the top left. Keep the same zoom across all
/// screenshots so type and controls stay comparable.
/// </summary>
public readonly record struct PicturePlan
{
    public enum Styles { Row, Column, Grid }

    public Size Size { get; }
    public Rect[] Frames { get; }

    PicturePlan(Size size, Rect[] frames) => (Size, Frames) = (size, frames);

    /// <summary>The plan for these pictures, or null when they cannot be laid out.</summary>
    public static PicturePlan? Create(IReadOnlyList<Size> sizes, Styles style, double gap, double limit = 6144)
    {
        if (!(sizes.Count >= 2 && double.IsFinite(limit) && limit > 0 && double.IsFinite(gap) && gap >= 0
              && sizes.All(s => double.IsFinite(s.Width) && double.IsFinite(s.Height) && Math.Min(s.Width, s.Height) > 0)))
            return null;
        var columns = style switch
        {
            Styles.Row => sizes.Count,
            Styles.Column => 1,
            _ => (int)Math.Ceiling(Math.Sqrt(sizes.Count)),
        };
        var rows = new List<Size[]>();
        for (var i = 0; i < sizes.Count; i += columns)
        {
            rows.Add(sizes.Skip(i).Take(Math.Min(i + columns, sizes.Count) - i).ToArray());
        }
        var widths = rows.Select(r => r.Aggregate(gap, (sum, s) => sum + gap + s.Width)).ToList();
        var heights = rows.Select(r => r.Select(s => s.Height).DefaultIfEmpty(0).Max()).ToList();
        var width = widths.DefaultIfEmpty(0).Max();
        var height = heights.Aggregate(gap, (sum, h) => sum + gap + h);
        if (!(double.IsFinite(width) && double.IsFinite(height))) return null;
        var scale = Math.Min(1, limit / Math.Max(width, height));
        var size = new Size(Math.Ceiling(width * scale), Math.Ceiling(height * scale));
        var positions = new List<Rect>();
        var y = gap;
        for (var index = 0; index < rows.Count; index++)
        {
            var x = gap + Math.Floor((width - widths[index]) / 2);
            foreach (var item in rows[index])
            {
                // Centred on a whole pixel: half a pixel off blurs the words.
                var top = y + Math.Floor((heights[index] - item.Height) / 2);
                positions.Add(new Rect(x * scale, top * scale, item.Width * scale, item.Height * scale));
                x += gap + item.Width;
            }
            y += gap + heights[index];
        }
        return new PicturePlan(size, positions.ToArray());
    }

    /// <summary>
    /// Compare premultiplied RGBA pixels on a common canvas. Keep unchanged
    /// regions legible in grayscale. Orange covers additions and removals.
    /// </summary>
    public static (byte[] Pixels, int Count)? Changes(byte[] before, byte[] after)
    {
        if (before.Length == 0 || before.Length != after.Length || before.Length % 4 != 0) return null;
        var result = (byte[])after.Clone();
        var count = 0;
        for (var i = 0; i < after.Length; i += 4)
        {
            var delta = 0;
            for (var c = i; c < i + 4; c++) delta = Math.Max(delta, Math.Abs(before[c] - after[c]));
            if (delta > 18)
            {
                result[i] = 255;
                result[i + 1] = 84;
                result[i + 2] = 36;
                result[i + 3] = 255;
                count++;
            }
            else
            {
                var value = (byte)((after[i] + 2 * after[i + 1] + after[i + 2]) / 4);
                result[i] = value;
                result[i + 1] = value;
                result[i + 2] = value;
            }
        }
        return (result, count);
    }
}
