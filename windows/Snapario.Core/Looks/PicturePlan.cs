namespace Snapario.Core;

/// <summary>
/// Pixel coordinates from the top left. Keep the same zoom across all
/// screenshots so type and controls stay comparable. The gap is only between them:
/// the room around them belongs to the background they are put on.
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
        var widths = rows.Select(r => r.Aggregate(-gap, (sum, s) => sum + gap + s.Width)).ToList();
        var heights = rows.Select(r => r.Select(s => s.Height).DefaultIfEmpty(0).Max()).ToList();
        var width = widths.DefaultIfEmpty(0).Max();
        var height = heights.Aggregate(-gap, (sum, h) => sum + gap + h);
        if (!(double.IsFinite(width) && double.IsFinite(height))) return null;
        var scale = Math.Min(1, limit / Math.Max(width, height));
        var size = new Size(Math.Ceiling(width * scale), Math.Ceiling(height * scale));
        var positions = new List<Rect>();
        var y = 0.0;
        for (var index = 0; index < rows.Count; index++)
        {
            var x = Math.Floor((width - widths[index]) / 2);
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
    /// What is different in <paramref name="after"/>, as premultiplied RGBA pixels from the top left: the
    /// parts that changed, close ones as one, and <paramref name="after"/> with all the rest faded to gray, so
    /// they stand out and can still be read. Something removed is a part too, showing what is there now.
    /// </summary>
    public static (byte[] Pixels, List<Rect> Parts)? Changes(byte[] before, byte[] after, int width)
    {
        if (width <= 0 || after.Length == 0 || before.Length != after.Length || after.Length % (width * 4) != 0) return null;
        var height = after.Length / 4 / width;
        var cell = Math.Max(4, Math.Max(width, height) / 100);
        int columns = (width + cell - 1) / cell, rows = (height + cell - 1) / cell;
        // The pixels that changed in each cell: left, top, right and bottom.
        var found = new (int Left, int Top, int Right, int Bottom)?[columns * rows];
        long light = 0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                light += after[i + 1];
                // Compression noise is no change.
                var delta = 0;
                for (var c = i; c < i + 4; c++) delta = Math.Max(delta, Math.Abs(before[c] - after[c]));
                if (delta <= 18) continue;
                var at = y / cell * columns + x / cell;
                var old = found[at] ?? (x, y, x, y);
                found[at] = (Math.Min(old.Left, x), Math.Min(old.Top, y), Math.Max(old.Right, x), Math.Max(old.Bottom, y));
            }
        var parts = new List<Rect>();
        const int reach = 2;
        for (var start = 0; start < found.Length; start++)
        {
            if (found[start] is not { } box) continue;
            found[start] = null;
            var open = new Stack<int>([start]);
            while (open.TryPop(out var at))
                for (var row = Math.Max(0, at / columns - reach); row <= Math.Min(rows - 1, at / columns + reach); row++)
                    for (var column = Math.Max(0, at % columns - reach); column <= Math.Min(columns - 1, at % columns + reach); column++)
                    {
                        var next = row * columns + column;
                        if (found[next] is not { } more) continue;
                        box = (Math.Min(box.Left, more.Left), Math.Min(box.Top, more.Top), Math.Max(box.Right, more.Right), Math.Max(box.Bottom, more.Bottom));
                        found[next] = null;
                        open.Push(next);
                    }
            var part = new Rect(box.Left, box.Top, box.Right - box.Left + 1, box.Bottom - box.Top + 1).Inset(-cell);
            // One round thing may reach into another's box.
            while (parts.FindIndex(p => p.Intersects(part)) is >= 0 and var other)
            {
                part = part.Union(parts[other]);
                parts.RemoveAt(other);
            }
            parts.Add(part);
        }
        var all = new Rect(0, 0, width, height);
        parts = parts.ConvertAll(p => p.Intersection(all));
        // Toward white on a light picture and toward black on a dark one.
        var paper = light / (width * height) > 127 ? 255 : 0;
        var result = (byte[])after.Clone();
        for (var i = 0; i < after.Length; i += 4)
        {
            var gray = (after[i] + 2 * after[i + 1] + after[i + 2]) / 4;
            result[i] = result[i + 1] = result[i + 2] = (byte)((gray * 45 + paper * after[i + 3] / 255 * 55) / 100);
        }
        foreach (var part in parts)
            for (var y = (int)part.MinY; y < (int)part.MaxY; y++)
                Array.Copy(after, (y * width + (int)part.MinX) * 4, result, (y * width + (int)part.MinX) * 4, (int)part.Width * 4);
        return (result, parts);
    }
}
