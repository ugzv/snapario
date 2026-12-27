namespace Snapario.Core;

public static class ScreenColours
{
    /// <summary>
    /// This picture of a window alone, with the colours the screen showed for it. Glass takes its
    /// colour from what is behind it, so alone it comes out grey. The outline stays the window's
    /// own, and so does what the screen does not show: past its edge, and under <paramref name="covers"/>.
    /// </summary>
    /// <param name="screen">The whole display, which nothing shows through.</param>
    /// <param name="origin">The window's top left on the screen's picture.</param>
    /// <param name="covers">What lies in front of it there. Both count the screen's pixels from its top left.</param>
    public static PixelImage Coloured(this PixelImage window, PixelImage screen, Point origin, IEnumerable<Rect>? covers = null)
    {
        var bounds = window.Bounds;
        var pixels = (byte[])window.Pixels.Clone();
        var row = window.Width * 4;
        int left = (int)origin.X, top = (int)origin.Y;
        var shown = screen.Bounds.Offset(-left, -top).Intersection(bounds);
        if (shown.IsEmpty) return window;
        for (var y = (int)shown.MinY; y < (int)shown.MaxY; y++)
        {
            var from = ((y + top) * screen.Width + left) * 4;
            for (var i = y * row + (int)shown.MinX * 4; i < y * row + (int)shown.MaxX * 4; i += 4)
            {
                // Paints over what is there and keeps how see-through each pixel is.
                int alpha = pixels[i + 3], at = from + i - y * row;
                for (var c = 0; c < 3; c++) pixels[i + c] = (byte)((screen.Pixels[at + c] * alpha + 127) / 255);
            }
        }
        foreach (var cover in covers ?? [])
        {
            var kept = cover.Offset(-left, -top).Intersection(bounds);
            if (kept.IsEmpty) continue;
            for (var y = (int)kept.MinY; y < (int)kept.MaxY; y++)
                Buffer.BlockCopy(window.Pixels, y * row + (int)kept.MinX * 4, pixels, y * row + (int)kept.MinX * 4, (int)kept.Width * 4);
        }
        return new PixelImage(window.Width, window.Height, pixels);
    }

    /// <summary>
    /// Whether something else lay over a window at <paramref name="box"/>, such as a notification. This is what
    /// the screen showed there with a little room round it, and <paramref name="window"/> the same part of the
    /// window's own picture. The box is in shares of both. A button lit under the pointer is still the same button.
    /// </summary>
    public static bool IsCovered(this PixelImage screen, PixelImage window, Rect box)
    {
        const int side = 96;
        var seen = screen.RgbaBytes(side, side);
        var own = window.RgbaBytes(side, side);
        int inside = 0, outside = 0, changed = 0, moved = 0;
        var pairs = new List<(double Seen, double Own)>();
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var at = (y * side + x) * 4;
                var apart = Math.Max(Math.Abs(seen[at] - own[at]), Math.Max(Math.Abs(seen[at + 1] - own[at + 1]), Math.Abs(seen[at + 2] - own[at + 2])));
                if (box.Contains(new Point((x + 0.5) / side, (y + 0.5) / side)))
                {
                    inside++;
                    if (apart > 24) changed++;
                    pairs.Add((Light(seen, at), Light(own, at)));
                }
                else
                {
                    outside++;
                    // Its shadow may lie there.
                    if (apart > 60) moved++;
                }
            }
        }
        if (inside == 0 || outside == 0 || changed * 12 <= inside || moved * 8 >= outside) return false;
        // The same thing in other colours goes up and down in the same places.
        double a = pairs.Average(p => p.Seen), b = pairs.Average(p => p.Own);
        double both = pairs.Sum(p => (p.Seen - a) * (p.Own - b)), one = pairs.Sum(p => (p.Seen - a) * (p.Seen - a)), other = pairs.Sum(p => (p.Own - b) * (p.Own - b));
        if (one <= inside && other <= inside) return false;
        return Math.Min(one, other) < inside || both < 0.5 * Math.Sqrt(one * other);

        static double Light(byte[] of, int at) => of[at] * 0.3 + of[at + 1] * 0.59 + of[at + 2] * 0.11;
    }

    /// <summary>
    /// This picture with others laid over it, each with its top left at a pixel of this one. What is see-through
    /// in them, such as a window's corners, stays as it was.
    /// </summary>
    public static PixelImage With(this PixelImage picture, IReadOnlyList<(PixelImage Image, Point At)> parts)
    {
        if (parts.Count == 0) return picture;
        var pixels = (byte[])picture.Pixels.Clone();
        foreach (var (image, at) in parts)
        {
            int left = (int)at.X, top = (int)at.Y;
            var place = image.Bounds.Offset(left, top).Intersection(picture.Bounds);
            if (place.IsEmpty) continue;
            for (var y = (int)place.MinY; y < (int)place.MaxY; y++)
            {
                for (var x = (int)place.MinX; x < (int)place.MaxX; x++)
                {
                    int to = (y * picture.Width + x) * 4, from = ((y - top) * image.Width + x - left) * 4;
                    var rest = 255 - image.Pixels[from + 3];
                    for (var c = 0; c < 4; c++) pixels[to + c] = (byte)Math.Min(255, image.Pixels[from + c] + (pixels[to + c] * rest + 127) / 255);
                }
            }
        }
        return new PixelImage(picture.Width, picture.Height, pixels);
    }
}
