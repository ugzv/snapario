namespace Snapario.Core;

/// <summary>
/// Fills a hole in a photo with what a small network paints there. The network is given a picture in
/// which the hole is already blank, so nothing of what was there can come back.
/// </summary>
public static class PhotoFill
{
    /// <summary>The side of the square picture the network works on.</summary>
    public const int Side = 512;

    /// <summary>
    /// Takes four planes of <see cref="Side"/> by <see cref="Side"/>: what is known (0.5) or not (-0.5),
    /// and the red, green and blue of what is known, from -1 to 1. Gives the three colours of the whole
    /// picture back.
    /// </summary>
    public delegate float[]? Painter(float[] input);

    internal static (PixelImage Image, Rect Rect)? Patch(Rect hole, IReadOnlyList<Rect> others, PixelImage image, Painter painter)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var longest = Math.Max(hole.Width, hole.Height);
        // Twice the hole is best. With more round it the hole is small to the network, and it
        // paints things that were never there.
        var reach = Math.Max(longest * 2, 256);
        var size = new Size(Math.Min(bounds.Width, reach.Rounded()), Math.Min(bounds.Height, reach.Rounded()));
        var area = new Rect(Math.Floor(Math.Min(Math.Max(0, hole.MidX - size.Width / 2), bounds.Width - size.Width)),
            Math.Floor(Math.Min(Math.Max(0, hole.MidY - size.Height / 2), bounds.Height - size.Height)), size.Width, size.Height);
        // It also paints a rim round the hole, where it runs into what is there.
        var rim = Math.Ceiling(longest * 0.03) + 3;
        var inside = new Rect(Point.Zero, size);
        var missing = others.Select(o => o.Inset(-2, -2).Integral()).Prepend(hole)
            .Select(o => o.Offset(-area.MinX, -area.MinY)).Where(o => o.Intersects(inside)).ToList();
        if (image.Cropping(area) is not { } crop) return null;
        int wide = crop.Width, tall = crop.Height;
        var blank = (byte[])crop.Pixels.Clone();
        foreach (var part in missing.Select(m => m.Intersection(inside)))
        {
            for (var y = (int)part.MinY; y < (int)part.MaxY; y++)
                for (var x = (int)part.MinX; x < (int)part.MaxX; x++)
                    blank.AsSpan((y * wide + x) * 4, 4).Fill(128);
        }
        var small = new PixelImage(wide, tall, blank).Resized(Side, Side, Quality.High);
        var bytes = small.Pixels;

        const int count = Side * Side;
        double across = Side / inside.Width, down = Side / inside.Height;
        var input = new float[count * 4];
        Array.Fill(input, 0.5f, 0, count);
        foreach (var part in missing.Select(m => m.Inset(-rim, -rim)))
        {
            for (var y = Math.Max(0, (int)(part.MinY * down)); y < Math.Min(Side, (int)Math.Ceiling(part.MaxY * down)); y++)
                for (var x = Math.Max(0, (int)(part.MinX * across)); x < Math.Min(Side, (int)Math.Ceiling(part.MaxX * across)); x++)
                    input[y * Side + x] = -0.5f;
        }
        var known = 0;
        for (var at = 0; at < count; at++)
        {
            if (!(input[at] > 0)) continue;
            known++;
            for (var c = 0; c < 3; c++) input[count * (c + 1) + at] = bytes[at * 4 + c] / 127.5f - 1;
        }
        if (!(known * 8 > count) || painter(input) is not { } output || output.Length != count * 3 || !output.All(float.IsFinite)) return null;

        static byte Channel(float value) => (byte)MathF.Round(Math.Clamp(value, 0, 255), MidpointRounding.AwayFromZero);
        var made = new byte[count * 4];
        for (var at = 0; at < count; at++)
        {
            for (var c = 0; c < 3; c++) made[at * 4 + c] = Channel((output[count * c + at] + 1) * 127.5f);
            made[at * 4 + 3] = 255;
        }
        var place = hole.Inset(-rim, -rim).Intersection(area).Integral();
        var painted = new PixelImage(Side, Side, made).Resized(wide, tall, Quality.High).Pixels;
        if (image.Cropping(place) is not { } old) return null;
        var avoid = others.Select(o => o.Inset(-2, -2)).ToList();
        var result = new byte[old.Width * old.Height * 4];
        for (var y = 0; y < old.Height; y++)
        {
            for (var x = 0; x < old.Width; x++)
            {
                var at = new Point(place.MinX + x + 0.5, place.MinY + y + 0.5);
                var off = Math.Max(Math.Max(hole.MinX - at.X, at.X - hole.MaxX), Math.Max(hole.MinY - at.Y, at.Y - hole.MaxY));
                // Another part that is still to go is not brought back in the rim either.
                var share = off <= 0 || avoid.Any(o => o.Contains(at)) ? 1f : (float)Math.Max(0, 1 - off / rim);
                var t = share * share * (3 - 2 * share);
                var from = ((y + (int)(place.MinY - area.MinY)) * wide + x + (int)(place.MinX - area.MinX)) * 4;
                var to = (y * old.Width + x) * 4;
                for (var c = 0; c < 3; c++) result[to + c] = Channel(painted[from + c] * t + old.Pixels[to + c] * (1 - t));
                result[to + 3] = 255;
            }
        }
        return (new PixelImage(old.Width, old.Height, result), place);
    }
}
