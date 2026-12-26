namespace Snapario.Core;

/// <summary>A card or a photo with round corners, in the pixels of the picture it is on.</summary>
internal readonly record struct Card(Rect Rect, double Radius)
{
    /// <summary>
    /// The card in a picture, found by its sharp outline against the page round it. A copy about to
    /// be shared is measured more strictly, and can hold a whole grid of cards.
    /// </summary>
    public static List<Card>? Find(PixelImage image, bool exporting = false)
    {
        int w = image.Width, h = image.Height;
        if (Math.Min(w, h) < 16) return null;
        var data = Pixel.Unpack(image);
        // Compare all channels alike, regardless of their order.
        Pixel pixel(int x, int y)
        {
            var i = y * w + x;
            return i >= 0 && i < data.Length ? data[i] : Pixel.Zero;
        }
        // A loose drag can catch a thin divider at the edge of the page.
        // Only ignore a long, faint rule separated by a clear gutter.
        int divider(int length, Func<int, int, Pixel> at)
        {
            if (!exporting || Math.Min(w, h) < 64) return 0;
            Pixel paper = at(0, 4), ink = at(length / 2, 0);
            if (ink == paper) return 0;
            bool nearPaper(Pixel color)
            {
                // The least and the most of the four differences, as a vector of them has.
                int[] delta = [color.R - paper.R, color.G - paper.G, color.B - paper.B, color.A - paper.A];
                return delta.Min() >= -32 && delta.Max() <= 32;
            }
            if (!nearPaper(ink)) return 0;
            for (var d = 0; d <= 4; d++)
            {
                var solid = 0;
                for (var i = 0; i < length; i++)
                {
                    var p = at(i, d);
                    if (p == ink) solid += 1;
                    else if (p != paper && !nearPaper(p)) return 0;
                }
                if (solid == 0)
                {
                    for (var i = 0; i < length; i++)
                    {
                        if (!(at(i, d) == paper && at(i, d + 1) == paper)) return 0;
                    }
                    return d;
                }
                if (solid < length * 3 / 4) return 0;
            }
            return 0;
        }
        int y0 = divider(w, pixel), y1 = h - divider(w, (a, b) => pixel(a, h - 1 - b));
        int x0 = divider(h, (a, b) => pixel(b, a)), x1 = w - divider(h, (a, b) => pixel(w - 1 - b, a));
        var page = pixel(x0, y0);
        if (pixel(x1 - 1, y0) != page || pixel(x0, y1 - 1) != page || pixel(x1 - 1, y1 - 1) != page) return null;

        // Only skip entirely blank margins. Keep any mark outside the card.
        bool column(int x)
        {
            for (var y = y0; y < y1; y++) if (pixel(x, y) != page) return true;
            return false;
        }
        bool row(int y)
        {
            for (var x = x0; x < x1; x++) if (pixel(x, y) != page) return true;
            return false;
        }
        // A saved selection already has its matte. Trim only empty pixels,
        // even when a soft shadow originally needed a wider margin.
        var masked = exporting && page == Pixel.Zero;
        // What is shared is the card, however loosely it was picked. On the way there the margin
        // is still someone's choice, unless it is only a slip.
        var limit = masked ? 2 : exporting ? 3 : 16;
        if (First(x0, w / limit, column) is not int l || First(w - x1, w / limit, i => column(w - 1 - i)) is not int r
            || First(y0, h / limit, row) is not int t || First(h - y1, h / limit, i => row(h - 1 - i)) is not int b) return null;
        var trimmed = new Rect(l, t, w - l - r, h - t - b);
        if (masked && Math.Min(Math.Min(l, t), Math.Min(r, b)) > 0) return [new Card(trimmed, 0)];
        // Split a mosaic along uninterrupted page gutters. Every piece
        // must have its own outline, so a mark between cards stops cleanup.
        var cards = new List<Card>();
        bool split(IntRange xs, IntRange ys)
        {
            bool occupied(int x) => ys.Values().Any(y => pixel(x, y) != page);
            bool filled(int y) => xs.Values().Any(x => pixel(x, y) != page);
            int? firstOf(IntRange range, Func<int, bool> test) { foreach (var i in range.Values()) if (test(i)) return i; return null; }
            int? lastOf(IntRange range, Func<int, bool> test) { for (var i = range.Upper - 1; i >= range.Lower; i--) if (test(i)) return i; return null; }
            if (firstOf(xs, occupied) is not int sx0 || lastOf(xs, occupied) is not int sx1
                || firstOf(ys, filled) is not int sy0 || lastOf(ys, filled) is not int sy1
                || sx1 - sx0 < 39 || sy1 - sy0 < 39 || cards.Count >= 16) return false;
            var wide = new IntRange(sx0, sx1 + 1);
            var tall = new IntRange(sy0, sy1 + 1);
            if (firstOf(wide, i => !occupied(i)) is int gapX)
            {
                return split(new(sx0, gapX), tall) && split(new(gapX + 1, wide.Upper), tall);
            }
            if (firstOf(tall, i => !filled(i)) is int gapY)
            {
                return split(wide, new(sy0, gapY)) && split(wide, new(gapY + 1, tall.Upper));
            }
            var piece = new Rect(sx0, sy0, wide.Count, tall.Count);
            if (measure(piece) is not Card card || !(card.Radius > 0)) return false;
            cards.Add(card);
            return true;
        }
        if (exporting && split(new(l, w - r), new(t, h - b)) && cards.Count > 1) return cards;
        return measure(trimmed) is Card single ? [single] : null;

        Card? measure(Rect box)
        {
            var left = (int)box.MinX;
            var top = (int)box.MinY;
            var right = w - (int)box.MaxX;
            var bottom = h - (int)box.MaxY;
            (int X, int Y, int Dx, int Dy)[] corners =
            [
                (left, top, 1, 1), (w - right - 1, top, -1, 1),
                (left, h - bottom - 1, 1, -1), (w - right - 1, h - bottom - 1, -1, -1),
            ];
            // The diagonal meets a circle at (1 - 1/√2) times its radius.
            var half = (int)Math.Min(box.Width, box.Height) / 2;
            // A square photo must have an unbroken outline inside the page.
            if (exporting && Math.Min(Math.Min(left, right), Math.Min(top, bottom)) > 0)
            {
                var whole = true;
                for (var x = left; x < w - right && whole; x++)
                    whole = pixel(x, top) != page && pixel(x, h - bottom - 1) != page;
                for (var y = top; y < h - bottom && whole; y++)
                    whole = pixel(left, y) != page && pixel(w - right - 1, y) != page;
                if (whole) return new Card(box, 0);
            }
            // A tight capture can shave a pixel or two off one side.
            var samples = corners.Take(exporting ? 4 : 1).ToArray();
            var diagonals = new List<int>();
            foreach (var (x, y, dx, dy) in samples)
            {
                for (var i = 0; i < half; i++)
                {
                    if (pixel(x + i * dx, y + i * dy) != page) { diagonals.Add(i); break; }
                }
            }
            if (diagonals.Count != samples.Length) return null;
            var d = diagonals.Min();
            if (d < 2) return null;
            var mean = (double)diagonals.Sum() / diagonals.Count;
            var radius = (mean + 0.5) / (1 - 1 / Math.Sqrt(2));
            if (!(radius <= half + 2)) return null;
            // Between the arcs the sides are unbroken. A word has gaps there, and a round logo can.
            var bend = (int)Math.Ceiling(radius) + 1;
            if (exporting)
            {
                int midX = (int)box.MidX, midY = (int)box.MidY;
                for (var x = Math.Min(midX - 1, left + bend); x < Math.Max(midX + 1, w - right - bend); x++)
                    if (pixel(x, top) == page || pixel(x, h - bottom - 1) == page) return null;
                for (var y = Math.Min(midY - 1, top + bend); y < Math.Max(midY + 1, h - bottom - bend); y++)
                    if (pixel(left, y) == page || pixel(w - right - 1, y) == page) return null;
            }
            // Trace both halves of each arc. The first non-page pixel on every scan line must be
            // near the same circle. What is cleared follows the outline itself.
            var slack = Math.Max(2, radius * 0.1);
            foreach (var (x, y, dx, dy) in corners)
            {
                for (var i = 0; i <= d; i++)
                {
                    bool follows(Func<int, Pixel> at)
                    {
                        int? j = null;
                        for (var k = 0; k <= (int)radius; k++) if (at(k) != page) { j = k; break; }
                        if (j is not int found) return false;
                        return Math.Abs(Hypot(radius - i - 0.5, radius - found - 0.5) - radius) <= slack;
                    }
                    if (!follows(k => pixel(x + k * dx, y + i * dy)) || !follows(k => pixel(x + i * dx, y + k * dy))) return null;
                }
            }
            return new Card(box, Math.Min(half, radius));
        }
    }

    /// <summary>The first number from <paramref name="from"/> up to and including <paramref name="through"/> that passes.</summary>
    static int? First(int from, int through, Func<int, bool> test)
    {
        for (var i = from; i <= through; i++) if (test(i)) return i;
        return null;
    }

    static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
