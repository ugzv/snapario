namespace Snapario.Core;

/// <summary>
/// The true edges of a photo that was cut out a little loose: strips of the page or of a border
/// along its sides, and corners of which only some are round, as on top of a card. <see cref="Card"/> finds
/// the things whose four corners are alike.
/// </summary>
internal readonly record struct PhotoEdges(
    /// <summary>The photo itself, in pixels from the top left.</summary>
    Rect Rect,
    /// <summary>0 where nothing is round.</summary>
    double Radius)
{
    public static PhotoEdges? Find(PixelImage image)
    {
        // Round corners show it is a photo, also where half a side of it is as white as the page.
        // Without them it can be a drawing with its margin, so its sides have to be full.
        if (Find(image, 0.5) is PhotoEdges round && round.Radius > 0) return round;
        return Find(image, 0.25);
    }

    /// <summary><paramref name="blank"/> is how much of a side may look like the page where the photo starts.</summary>
    static PhotoEdges? Find(PixelImage image, double blank)
    {
        int w = image.Width, h = image.Height;
        if (Math.Min(w, h) < 64) return null;
        var rgba = image.RgbaBytes(w, h);
        Rgb color(int x, int y)
        {
            var at = (y * w + x) * 4;
            return new Rgb(rgba[at], rgba[at + 1], rgba[at + 2]);
        }
        int apart(Rgb a, Rgb b) => Rgb.Apart(a, b);
        foreach (var (cx, cy) in new[] { (0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1) })
        {
            if (rgba[(cy * w + cx) * 4 + 3] != 255) return null;
        }

        // The lines of one colour along a side, up to where the photo starts. None when what
        // starts there is mostly more of the same, as with writing on paper.
        List<Rgb> strip(int length, int depth, Func<int, int, Rgb> at)
        {
            var along = new IntRange(length / 5, length * 4 / 5);
            Rgb middle(int d)
            {
                var tally = new Dictionary<Rgb, int>();
                foreach (var i in along.Values())
                {
                    var c = at(i, d);
                    tally[c] = tally.GetValueOrDefault(c) + 1;
                }
                var best = tally.First();
                foreach (var entry in tally)
                {
                    if (Key(best).CompareTo(Key(entry)) < 0) best = entry;
                }
                return best.Key;
                static (int, int, int, int) Key(KeyValuePair<Rgb, int> e) => (e.Value, e.Key.R, e.Key.G, e.Key.B);
            }
            var lines = new List<Rgb>();
            for (var d = 0; d <= Math.Min(8, depth / 12); d++)
            {
                var most = middle(d);
                var same = along.Values().Count(i => apart(at(i, d), most) <= 6);
                if (same * 100 < along.Count * 97)
                {
                    if (lines.Count == 0) return [];
                    var last = lines[^1];
                    // Between letters there is paper again. A photo goes on.
                    var side = new IntRange(length / 20, length * 19 / 20);
                    for (var e = d + 1; e <= d + 16; e++)
                    {
                        var likeLast = side.Values().Count(i => apart(at(i, e), last) <= 2);
                        if (!(likeLast <= side.Count * blank)) return [];
                    }
                    return lines;
                }
                lines.Add(most);
            }
            return [];
        }
        var top = strip(w, h, (a, b) => color(a, b));
        var bottom = strip(w, h, (a, b) => color(a, h - 1 - b));
        var left = strip(h, w, (a, b) => color(b, a));
        var right = strip(h, w, (a, b) => color(w - 1 - b, a));
        int x0 = left.Count, x1 = w - right.Count, y0 = top.Count, y1 = h - bottom.Count;
        var half = Math.Min(x1 - x0, y1 - y0) / 2;

        // The radius of one corner, or null when it is square. It is traced along the outside of
        // the border, which is as wide as on the sides next to it.
        double? round(int x, int y, int dx, int dy, List<Rgb>[] sides, int shade)
        {
            var page = color(x, y);
            bool isPage(int i, int j) => apart(color(x + i * dx, y + j * dy), page) <= shade;
            int? found = null;
            for (var k = 0; k < half; k++) if (!isPage(k, k)) { found = k; break; }
            if (found is not int d || d < 3) return null;
            var widest = sides.Select(s => s.Count(c => apart(c, page) > shade)).DefaultIfEmpty(0).Max();
            for (var border = widest; border >= 0; border--)
            {
                var root = Math.Sqrt(2);
                var measured = (root * (d + 0.5) + border) / (root - 1);
                if (!(measured <= half + 3)) continue;
                var radius = Math.Min(measured, half);
                // The first thing on every line in from the side lies on the same circle.
                var ok = true;
                for (var i = 0; i <= d && ok; i++)
                {
                    foreach (var across in new[] { true, false })
                    {
                        Rgb at(int k) => across ? color(x + k * dx, y + i * dy) : color(x + i * dx, y + k * dy);
                        int? j = null;
                        for (var k = 0; k <= (int)radius; k++)
                        {
                            if (apart(at(k), page) > shade) { j = k; break; }
                        }
                        // Shade changes little from one pixel to the next. A photo's own grain does not.
                        // The last pixel before the edge can hold some of what is there.
                        var calm = true;
                        for (var k = 1; k < j - 1 && calm; k++) calm = apart(at(k), at(k - 1)) <= 8;
                        if (!calm || j is not int jj || !(Math.Abs(Math.Sqrt((radius - i - 0.5) * (radius - i - 0.5) + (radius - jj - 0.5) * (radius - jj - 0.5)) - radius - border) <= 2))
                        {
                            ok = false;
                            break;
                        }
                    }
                }
                if (ok) return radius;
            }
            return null;
        }
        double? radiusAt(int shade)
        {
            var radii = new[]
            {
                round(x0, y0, 1, 1, [left, top], shade), round(x1 - 1, y0, -1, 1, [right, top], shade),
                round(x0, y1 - 1, 1, -1, [left, bottom], shade), round(x1 - 1, y1 - 1, -1, -1, [right, bottom], shade),
            }.OfType<double>().ToList();
            return radii.Count < 2 || radii.Max() - radii.Min() > Math.Max(4, radii.Max() * 0.2) ? null : radii.Max();
        }
        // Whether what starts at the end of these corners is the photo, not more of a soft shade.
        bool isEdge(double radius)
        {
            var d = (int)(radius * (1 - 1 / Math.Sqrt(2))) + 1;
            return new[] { (x0, y0, 1, 1), (x1 - 1, y0, -1, 1), (x0, y1 - 1, 1, -1), (x1 - 1, y1 - 1, -1, -1) }
                .Any(c => apart(color(c.Item1 + d * c.Item3, c.Item2 + d * c.Item4), color(c.Item1, c.Item2)) > 24);
        }
        // The page is of one colour, or the photo's own shadow or a window's edge shades it.
        var fine = radiusAt(4);
        var radiusOfAll = (fine is double f && isEdge(f) ? fine : radiusAt(24) ?? fine) ?? 0;
        var rect = new Rect(x0, y0, x1 - x0, y1 - y0);
        return radiusOfAll > 0 || rect.Width < w || rect.Height < h ? new PhotoEdges(rect, radiusOfAll) : null;
    }

    /// <summary>
    /// The photo alone. With some of its corners round, the others become so too: a shape cut
    /// off on one side looks like a mistake on a background of its own.
    /// </summary>
    public PixelImage? Cut(PixelImage image)
    {
        // Along the half circle of a pill there is no more to take off, so its blend with the
        // page goes with the outermost pixels.
        var cutRect = Radius >= Math.Min(Rect.Width, Rect.Height) / 2 - 1 ? Rect.Inset(1, 1) : Rect;
        var crop = image.Cropping(cutRect);
        if (crop is null) return null;
        if (!(Radius > 0)) return crop;
        var all = new Rect(Point.Zero, cutRect.Size);
        // A little more than measured, so no blend with the page is left along the curve.
        var radius = Math.Min(Radius + 1.5, Math.Min(all.Width, all.Height) / 2);
        // Kept in proportion to how much of each pixel lies inside the rounded box.
        var kept = CaptureFrame.KeepInside(Pixel.Unpack(crop), crop.Width, crop.Height, new Rect(0, 0, all.Width, all.Height), radius);
        return Pixel.Pack(kept, crop.Width, crop.Height);
    }
}
