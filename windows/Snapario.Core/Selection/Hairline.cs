using System.Numerics;

namespace Snapario.Core;

/// <summary>
/// The thin line a page draws round a photo to set it off from the page. On a background of its
/// own it only looks like a bad cut, so it goes with the page. A line round a pale card, and a
/// coloured or wide one, is part of the design and stays.
/// </summary>
/// <param name="Top">How many lines of it each side has, in pixels. A side the drag cut through has fewer.</param>
/// <param name="Radius">The radius of the photo's own corners.</param>
internal readonly record struct Hairline(Pixel Color, int Top, int Left, int Bottom, int Right, double Radius)
{
    /// <summary>Wider than this is a frame.</summary>
    const int Widest = 4;
    /// <summary>How far from the page's colour the line can be. A light grey on white, a dark grey on black.</summary>
    const int NearPage = 48;

    /// <summary>The sides of <paramref name="rect"/> at the edge of the picture, where a drag can cut through the line.</summary>
    public static bool[] Cut(Rect rect, Rect bounds) =>
        [rect.MinY <= bounds.MinY, rect.MinX <= bounds.MinX, rect.MaxY >= bounds.MaxY, rect.MaxX >= bounds.MaxX];

    public Rect Inner(Rect rect) => new(rect.MinX + Left, rect.MinY + Top, rect.Width - (Left + Right), rect.Height - (Top + Bottom));

    /// <summary>
    /// Rounds the photo's corners by its shape, which shares its centre with the line's outside:
    /// a corner pixel mixes the page, the line and the photo, too many to take apart by colour.
    /// An edge pixel keeps as much as the curve covers, in the colour of the photo inside it.
    /// </summary>
    public void ClearCorners(Pixel[] pixels, int w, Rect photo) => Round(pixels, w, photo, [Radius, Radius, Radius, Radius]);

    /// <summary>
    /// The same for corners that are not alike: top left, top right, bottom left, bottom right.
    /// A thin <paramref name="border"/> has no whole pixel on the curve, so its colour is given.
    /// </summary>
    public static void Round(Pixel[] pixels, int w, Rect rect, double[] radii, Pixel? border = null)
    {
        for (var corner = 0; corner < radii.Length; corner++)
        {
            var r = Math.Min(radii[corner], Math.Min(rect.Width, rect.Height) / 2);
            if (!(r > 0)) continue;
            var reach = (int)Math.Ceiling(r);
            bool right = corner % 2 == 1, low = corner >= 2;
            int x0 = right ? (int)rect.MaxX - reach : (int)rect.MinX, y0 = low ? (int)rect.MaxY - reach : (int)rect.MinY;
            double cx = right ? rect.MaxX - r : rect.MinX + r, cy = low ? rect.MaxY - r : rect.MinY + r;
            double cover(double x, double y)
            {
                double dx = right ? x - cx : cx - x, dy = low ? y - cy : cy - y;
                return dx > 0 && dy > 0 ? Math.Min(1, Math.Max(0, 0.5 - (Math.Sqrt(dx * dx + dy * dy) - r))) : 1;
            }
            for (var y = y0; y < y0 + reach; y++)
            {
                for (var x = x0; x < x0 + reach; x++)
                {
                    double px = x + 0.5, py = y + 0.5, share = cover(px, py);
                    if (!(share < 1)) continue;
                    var i = y * w + x;
                    if (!(share > 0)) { pixels[i] = Pixel.Zero; continue; }
                    if (border is Pixel edge) { pixels[i] = edge.Times((float)share); continue; }
                    // The nearest whole pixel toward the centre has the photo's own colour.
                    var length = Math.Sqrt((cx - px) * (cx - px) + (cy - py) * (cy - py));
                    var color = pixels[i];
                    for (var step = 1; step <= 4; step++)
                    {
                        double qx = Math.Floor(px + (cx - px) / length * step), qy = Math.Floor(py + (cy - py) / length * step);
                        if (cover(qx + 0.5, qy + 0.5) >= 1) { color = pixels[(int)qy * w + (int)qx]; break; }
                    }
                    pixels[i] = color.Times((float)share);
                }
            }
        }
    }

    /// <summary>The largest difference in any channel.</summary>
    public static int Apart(Pixel a, Pixel b) =>
        Math.Max(Math.Max(Math.Abs(a.R - b.R), Math.Abs(a.G - b.G)), Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)));

    /// <summary>
    /// <paramref name="rect"/> is the card with its round corners, <paramref name="cut"/> says per side (top, left, bottom,
    /// right) whether it reaches the edge of the picture.
    /// </summary>
    public static Hairline? Find(Pixel[] pixels, int w, Rect rect, double radius, bool[] cut)
    {
        int x0 = (int)rect.MinX, x1 = (int)rect.MaxX, y0 = (int)rect.MinY, y1 = (int)rect.MaxY;
        var page = pixels[y0 * w + x0];
        // Away from the corners, where the line bends.
        var skip = (int)Math.Ceiling(radius) + 2;
        if (!(page.A == 255 && radius > 0 && Math.Min(x1 - x0, y1 - y0) > 4 * skip)) return null;
        PixelSide[] sides =
        [
            new(x1 - x0, y0 * w + x0, 1, w), new(y1 - y0, y0 * w + x0, w, 1),
            new(x1 - x0, (y1 - 1) * w + x0, 1, -w), new(y1 - y0, y0 * w + x1 - 1, w, -1),
        ];
        bool even(int side, int depth, Pixel line)
        {
            var at = sides[side];
            for (var i = skip; i < at.Length - skip; i++) if (Apart(pixels[at.At(i, depth)], line) > 3) return false;
            return true;
        }
        // The line's colour is the one the outermost row has on two sides or more.
        var outer = new List<Pixel>();
        for (var side = 0; side < 4; side++)
        {
            var middle = pixels[sides[side].At(sides[side].Length / 2, 0)];
            if (even(side, 0, middle)) outer.Add(middle);
        }
        var shared = outer.FindIndex(c => outer.Count(o => Apart(o, c) <= 3) >= 2);
        if (shared < 0) return null;
        var color = outer[shared];
        if (Apart(color, page) is < 4 or > NearPage) return null;

        // A side as deep as the others, or less where the drag cut through it. One that goes on
        // deeper is a pale photo touching the line, as a white sky: only the line comes off.
        var depths = new int[4];
        for (var side = 0; side < 4; side++)
        {
            while (depths[side] <= Widest && even(side, depths[side], color)) depths[side] += 1;
        }
        var full = depths.Where(d => d > 0).GroupBy(d => d).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault()?.Key ?? 0;
        if (full == 0 || full > Widest || depths.Count(d => d == full) < 2) return null;
        for (var side = 0; side < 4; side++) if (depths[side] < full && !cut[side]) return null;
        var inset = depths.Select(d => Math.Min(d, full)).ToArray();
        bool whole(int a, int b) => depths[a] >= full && depths[b] >= full;
        var edge = OuterRadius(pixels, w, rect, page, color, radius, [whole(0, 1), whole(0, 3), whole(2, 1), whole(2, 3)]);

        // Inside, a photo: unlike the page on three sides at least. A pale card with its line is
        // a thing of its own, and the line is its edge.
        var pale = 0;
        for (var side = 0; side < 4; side++)
        {
            var at = sides[side];
            var alike = 0;
            for (var i = skip; i < at.Length - skip; i++) if (Apart(pixels[at.At(i, inset[side] + 1)], page) <= 24) alike += 1;
            if (alike * 2 >= at.Length - 2 * skip) pale += 1;
        }
        if (pale > 1) return null;
        return new Hairline(color, inset[0], inset[1], inset[2], inset[3], Math.Max(0, edge - full));
    }

    /// <summary>
    /// The radius of the line's outside, to a fraction of a pixel: page and line are both flat, so
    /// how far an edge pixel has turned from one to the other says where the curve crosses it.
    /// Only corners the drag left <paramref name="whole"/> count (top left, top right, bottom left, bottom right).
    /// <paramref name="guess"/> is the card's, measured in whole pixels along the diagonal.
    /// </summary>
    static double OuterRadius(Pixel[] pixels, int w, Rect rect, Pixel page, Pixel line, double guess, bool[] whole)
    {
        int x0 = (int)rect.MinX, x1 = (int)rect.MaxX, y0 = (int)rect.MinY, y1 = (int)rect.MaxY;
        var reach = Math.Min((int)Math.Ceiling(guess) + 4, Math.Min(x1 - x0, y1 - y0) / 2);
        var from = page.Color;
        var toward = line.Color - from;
        double share(Pixel p) => Math.Min(1, Math.Max(0, Vector3.Dot(p.Color - from, toward) / Vector3.Dot(toward, toward)));
        // Points on the curve, as distances in from the corner along each side.
        var points = new List<(double X, double Y)>();
        (int X, int Y, int Dx, int Dy)[] corners = [(x0, y0, 1, 1), (x1 - 1, y0, -1, 1), (x0, y1 - 1, 1, -1), (x1 - 1, y1 - 1, -1, -1)];
        for (var corner = 0; corner < 4; corner++)
        {
            if (!whole[corner]) continue;
            var (x, y, dx, dy) = corners[corner];
            for (var turn = 0; turn < 2; turn++)
            {
                var across = turn == 1;
                var side = across ? new PixelSide(reach, y * w + x, dy * w, dx) : new PixelSide(reach, y * w + x, dx, dy * w);
                for (var row = 0; row < reach; row++)
                {
                    var first = 0;
                    while (first < reach && Apart(pixels[side.At(first, row)], page) <= 2) first += 1;
                    if (first == reach) continue;
                    var covered = share(pixels[side.At(first, row)]);
                    if (first == 0 && covered > 0.98) break;
                    var point = (X: first + 1 - covered, Y: row + 0.5);
                    points.Add(across ? (point.Y, point.X) : point);
                }
            }
        }
        if (points.Count < 6) return guess;
        // The radius whose quarter circle, with straight sides after it, runs closest to them all.
        double miss(double r)
        {
            double sum = 0;
            foreach (var (a, b) in points)
            {
                var d = a < r && b < r ? Math.Sqrt((r - a) * (r - a) + (r - b) * (r - b)) - r : Math.Min(a, b);
                sum += d * d;
            }
            return sum;
        }
        double best = guess, least = double.PositiveInfinity, start = Math.Max(1, guess - 4);
        for (var i = 0; start + i * 0.05 <= guess + 4; i++)
        {
            var off = miss(start + i * 0.05);
            if (off < least) (best, least) = (start + i * 0.05, off);
        }
        return least / points.Count < 0.25 ? best : guess;
    }
}

/// <summary>One side of a box in a picture's pixels: <c>At(i, depth)</c> is the pixel this far along it and this far in.</summary>
internal readonly record struct PixelSide(int Length, int Start, int Along, int Inward)
{
    public int At(int i, int depth) => Start + i * Along + depth * Inward;
}
