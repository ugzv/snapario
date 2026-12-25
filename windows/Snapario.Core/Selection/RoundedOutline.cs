using System.Numerics;

namespace Snapario.Core;

/// <summary>The pixels of a picture, for a search that asks how unlike two of them are.</summary>
internal readonly record struct PixelGrid(int Width, int Height, Pixel[] Pixels)
{
    public int Apart(int x, int y, int u, int v) => Hairline.Apart(Pixels[y * Width + x], Pixels[v * Width + u]);

    public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;
}

/// <summary>
/// A box with round corners on a page of any kind: a wallpaper, a photo, a blend. <see cref="Card"/> needs a
/// page of one colour. This looks for the outline itself, a thin step along a quarter circle, and
/// asks nothing of what is on either side of it.
/// </summary>
/// <param name="Rect">The box, in pixels from the top left.</param>
/// <param name="Radii">Of the corners at the top left, top right, bottom left and bottom right. 0 is square.</param>
/// <param name="Miss">
/// How far its corners are from a circle's, as a share of the step across the edge. A rounder
/// curve, as on an app's icon, is a little off, and so is an edge between two busy photos.
/// </param>
internal readonly record struct RoundedOutline(Rect Rect, double[] Radii, double Miss)
{
    /// <summary>A step in colour smaller than this is not an outline.</summary>
    const int Step = 10;
    /// <summary>How far from a circle's the shading of the edge can be, as a share of the step across it.</summary>
    const double Limit = 0.12;

    /// <summary>The colour of a thin border, the same along three sides or more of <paramref name="rect"/>.</summary>
    public static Pixel? Border(Rect rect, PixelGrid grid)
    {
        int x0 = (int)rect.MinX, x1 = (int)rect.MaxX - 1, y0 = (int)rect.MinY, y1 = (int)rect.MaxY - 1, w = grid.Width;
        var pixels = grid.Pixels;
        if (Math.Min(x1 - x0, y1 - y0) < 16) return null;
        ReadOnlySpan<PixelSide> sides =
        [
            new(x1 - x0 + 1, y0 * w + x0, 1, w), new(x1 - x0 + 1, y1 * w + x0, 1, -w),
            new(y1 - y0 + 1, y0 * w + x0, w, 1), new(y1 - y0 + 1, y0 * w + x1, w, -1),
        ];
        var colors = new List<Pixel>(4);
        foreach (var side in sides)
        {
            var color = pixels[side.At((side.Length - 1) / 2, 0)];
            var even = Hairline.Apart(color, pixels[side.At((side.Length - 1) / 2, 5)]) > 8;
            for (var i = side.Length / 3; even && i <= side.Length - 1 - side.Length / 3; i++) even = Hairline.Apart(pixels[side.At(i, 0)], color) <= 3;
            if (even) colors.Add(color);
        }
        // Round corners show the page. A line of its colour is more of the page.
        Pixel[] page = [pixels[y0 * w + x0], pixels[y0 * w + x1], pixels[y1 * w + x0], pixels[y1 * w + x1]];
        foreach (var color in colors)
        {
            if (colors.Count(c => Hairline.Apart(c, color) <= 3) >= 3 && page.Count(p => Hairline.Apart(p, color) <= 8) <= 1) return color;
        }
        return null;
    }

    public static RoundedOutline? Find(PixelGrid grid) =>
        Search(grid) is RoundedOutline found && !found.LeavesThings(grid) ? found : null;

    /// <summary>
    /// Whether what would be cleared holds something of its own, as a badge in a corner. That has
    /// a sharp edge, which a plain page or a wallpaper does not.
    /// </summary>
    bool LeavesThings(PixelGrid grid)
    {
        double minX = Rect.MinX, maxX = Rect.MaxX, minY = Rect.MinY, maxY = Rect.MaxY, midX = Rect.MidX, midY = Rect.MidY;
        var radii = Radii;
        bool far(int x, int y)
        {
            double px = x + 0.5, py = y + 0.5;
            if (!(px >= minX && px < maxX && py >= minY && py < maxY))
                return !(px >= minX - 2 && px < maxX + 2 && py >= minY - 2 && py < maxY + 2);
            var r = radii[(px > midX ? 1 : 0) + (py > midY ? 2 : 0)];
            double dx = r - Math.Min(px - minX, maxX - px), dy = r - Math.Min(py - minY, maxY - py);
            // Only near a corner are both more than nothing, and along a side neither is more than `r`.
            return dx > 0 && dy > 0 && Math.Sqrt(dx * dx + dy * dy) > r + 1.5;
        }
        int sharp = 0, calm = 0, all = 0;
        for (var y = 0; y < grid.Height - 2; y++)
        {
            for (var x = 0; x < grid.Width - 2; x++)
            {
                if (!far(x, y)) continue;
                for (var turn = 0; turn < 2; turn++)
                {
                    int u = turn == 0 ? x + 2 : x, v = turn == 0 ? y : y + 2;
                    if (!far(u, v)) continue;
                    var step = grid.Apart(x, y, u, v);
                    all += 1;
                    if (step > 60) sharp += 1;
                    if (step <= 3) calm += 1;
                }
            }
        }
        // A photo has sharp edges all over.
        return sharp > 2 && calm * 4 > all * 3;
    }

    static RoundedOutline? Search(PixelGrid grid)
    {
        if (Math.Min(grid.Width, grid.Height) < 24) return null;
        // Most picks end on the thing itself. A drag leaves a margin.
        var whole = new Rect(0, 0, grid.Width, grid.Height);
        if (Corners(whole, grid) is var (radii, miss)) return new RoundedOutline(whole, radii, miss);
        // A border seen on the very edge is not the page.
        if (Border(whole, grid) != null) return null;
        var margins = Margins(grid);
        int least = margins.Min(), most = margins.Max();
        // A badge, a name or a tail that sticks out makes one margin wider than the others.
        if (!(most > 0 && most - least <= 3)) return null;
        var rect = new Rect(margins[0], margins[1], grid.Width - margins[0] - margins[2], grid.Height - margins[1] - margins[3]);
        return Corners(rect, grid) is var (inner, off) ? new RoundedOutline(rect, inner, off) : null;
    }

    /// <summary>Clears the page round the box.</summary>
    public void Clear(PixelGrid grid)
    {
        int left = (int)Rect.MinX, right = (int)Rect.MaxX;
        for (var y = 0; y < grid.Height; y++)
        {
            var row = grid.Pixels.AsSpan(y * grid.Width, grid.Width);
            if (y < Rect.MinY || y >= Rect.MaxY) { row.Clear(); continue; }
            row[..left].Clear();
            row[right..].Clear();
        }
        Hairline.Round(grid.Pixels, grid.Width, Rect, Radii, Border(Rect, grid));
    }

    /// <summary>How far in the first straight edge runs along the left, top, right and bottom.</summary>
    static int[] Margins(PixelGrid grid)
    {
        int w = grid.Width, h = grid.Height;
        var pixels = grid.Pixels;
        // A side with no edge near it ends on the thing.
        int margin(PixelSide side)
        {
            int from = side.Length / 4, to = side.Length * 3 / 4, by = Math.Max(1, side.Length / 160);
            int total(int depth)
            {
                var sum = 0;
                for (var i = from; i < to; i += by) sum += Hairline.Apart(pixels[side.At(i, depth - 1)], pixels[side.At(i, depth)]);
                return sum;
            }
            for (var depth = 1; depth <= Math.Max(2, Math.Min(w, h) / 5); depth++)
            {
                // Half a pixel of the edge can be in the next line.
                int wide = 0, all = 0;
                for (var i = from; i < to; i += by)
                {
                    all += 1;
                    if (Hairline.Apart(pixels[side.At(i, depth - 1)], pixels[side.At(i, depth + 1)]) >= Step) wide += 1;
                }
                if (wide * 100 < all * 85) continue;
                // A line that is mostly page goes with it. One that is not may be a border, and stays.
                return total(depth + 1) * 2 > total(depth) ? depth + 1 : depth;
            }
            return 0;
        }
        return [margin(new(h, 0, w, 1)), margin(new(w, 0, 1, w)), margin(new(h, w - 1, w, -1)), margin(new(w, (h - 1) * w, 1, -w))];
    }

    /// <summary>The radius of each corner. Null unless three corners or more are round, and alike.</summary>
    static (double[] Radii, double Miss)? Corners(Rect rect, PixelGrid grid)
    {
        var half = Math.Min(rect.Width, rect.Height) / 2;
        // The radii to try: 4, 4.5 and so on.
        var tried = (int)Math.Floor((half - 4) * 2) + 1;
        if (tried <= 8) return null;
        static double radiusAt(int i) => 4 + i * 0.5;
        var edge = Border(rect, grid);
        (double X, double Y, double Dx, double Dy)[] places =
            [(rect.MinX, rect.MinY, 1, 1), (rect.MaxX, rect.MinY, -1, 1), (rect.MinX, rect.MaxY, 1, -1), (rect.MaxX, rect.MaxY, -1, -1)];

        // How clearly the picture changes across each curve, and along how much of it. Nothing for
        // a curve that is mostly off the box.
        double[][] strengths = [new double[tried], new double[tried], new double[tried], new double[tried]];
        double[][] shares = [new double[tried], new double[tried], new double[tried], new double[tried]];
        var turns = new (double Sin, double Cos)[Math.Max(8, (int)(radiusAt(tried - 1) * 1.2))];
        for (var index = 0; index < tried; index++)
        {
            var radius = radiusAt(index);
            var count = Math.Max(8, (int)(radius * 1.2));
            for (var i = 0; i < count; i++) turns[i] = Math.SinCos(Math.PI / 2 * (i + 0.5) / count);
            for (var corner = 0; corner < 4; corner++)
            {
                var (x, y, dx, dy) = places[corner];
                int sum = 0, hits = 0, seen = 0;
                for (var i = 0; i < count; i++)
                {
                    var (sin, cos) = turns[i];
                    (int X, int Y) at(double r) => ((int)Math.Floor(x + dx * (radius - r * cos)), (int)Math.Floor(y + dy * (radius - r * sin)));
                    var outside = at(radius + 1.2);
                    var inside = at(radius - 1.2);
                    if (!rect.Contains(new Point(outside.X + 0.5, outside.Y + 0.5)) || !grid.Contains(inside.X, inside.Y)) continue;
                    var change = grid.Apart(outside.X, outside.Y, inside.X, inside.Y);
                    if (edge != null)
                    {
                        // A border can have the same colour on both sides.
                        var line = at(radius - 0.5);
                        change = Math.Max(change, grid.Apart(outside.X, outside.Y, line.X, line.Y));
                    }
                    seen += 1;
                    sum += Math.Min(change, 60);
                    if (change >= Step) hits += 1;
                }
                if (seen >= 3) (strengths[corner][index], shares[corner][index]) = ((double)sum / seen, (double)hits / seen);
            }
        }

        // The radius to a fraction of a pixel. A pixel on the outline is part page and part box, and
        // how much of each says where the curve crosses it. Null when the shape is not a circle's.
        (double Radius, double Miss)? fit(List<int> corners, double guess)
        {
            double off(double radius)
            {
                double rests = 0, all = 0;
                foreach (var corner in corners)
                {
                    var (x, y, dx, dy) = places[corner];
                    for (var j = 0; j < (int)radius; j++)
                    {
                        var b = radius - j - 0.5;
                        // Only the pixels near the curve on this line, which is a few of them.
                        var widest = Math.Sqrt(Math.Max(0, (radius + 1.5) * (radius + 1.5) - b * b));
                        var narrowest = Math.Sqrt(Math.Max(0, (radius - 1.5) * (radius - 1.5) - b * b));
                        var last = Math.Min((int)radius - 1, (int)Math.Ceiling(radius - narrowest));
                        for (var i = Math.Max(0, (int)Math.Floor(radius - widest) - 1); i <= last; i++)
                        {
                            double a = radius - i - 0.5, far = Math.Sqrt(a * a + b * b);
                            if (!(Math.Abs(far - radius) < 1.5)) continue;
                            bool at(double move, out Vector3 color)
                            {
                                double u = x + dx * (radius - a * (far + move) / far), v = y + dy * (radius - b * (far + move) / far);
                                var held = rect.Contains(new Point(u, v));
                                color = held ? grid.Pixels[(int)v * grid.Width + (int)u].Color : default;
                                return held;
                            }
                            if (!at(2.2, out var page) || !at(-2.2, out var box) || !at(0, out var here)) continue;
                            var share = (float)Math.Min(1, Math.Max(0, 0.5 - (far - radius)));
                            var rest = (here - (page + (box - page) * share)).LengthSquared();
                            // The box can have a thin border of another colour.
                            if (edge is Pixel line) rest = Math.Min(rest, (here - (page + (line.Color - page) * share)).LengthSquared());
                            rests += rest;
                            all += (box - page).LengthSquared();
                        }
                    }
                }
                return all > 0 ? rests / all : 1;
            }
            (double Radius, double Miss) best = (0, double.PositiveInfinity);
            var start = Math.Max(3, guess - 4);
            for (var i = 0; start + i * 0.25 <= Math.Min(half, guess + 4); i++)
            {
                var miss = off(start + i * 0.25);
                if (miss < best.Miss) best = (start + i * 0.25, miss);
            }
            return best.Miss < Limit ? best : null;
        }

        // The outline stands out from the curves beside it. In a photo they are all alike. It is the
        // clearest one, or with a border the `first` from the corner in: what the border goes round
        // can have a clearer curve.
        double? clearest(int corner, bool first)
        {
            var strength = strengths[corner];
            var most = strength.Max();
            for (var i = 0; i < tried; i++)
            {
                if (!(shares[corner][i] >= 0.85 && strength[i] >= Step)) continue;
                var top = most;
                if (first)
                {
                    top = 0;
                    for (var j = Math.Max(0, i - 6); j <= Math.Min(tried - 1, i + 6); j++) top = Math.Max(top, strength[j]);
                }
                if (strength[i] != top) continue;
                if (first) return radiusAt(i);
                var others = strength.Where((_, j) => Math.Abs(j - i) > 5).Order().ToArray();
                if (strength[i] >= (others.Length == 0 ? 0 : others[others.Length / 2]) * 1.8) return radiusAt(i);
            }
            return null;
        }
        // A border that runs on into the corner makes it a square one.
        var square = places.Select(p => edge is Pixel line
            && Hairline.Apart(grid.Pixels[(int)(p.Y + Math.Min(0, p.Dy)) * grid.Width + (int)(p.X + Math.Min(0, p.Dx))], line) <= 4).ToArray();
        (double[] Radii, double Miss)? read(bool first)
        {
            var found = Enumerable.Range(0, 4).Select(corner => square[corner] ? null : clearest(corner, first)).ToArray();
            var round = found.OfType<double>().Order().ToArray();
            if (round.Length < 3) return null;
            double common = round[round.Length / 2], slack = Math.Max(1.5, common * 0.15);
            var near = Enumerable.Range(0, 4).Where(corner => found[corner] is double own && Math.Abs(own - common) <= slack).ToList();
            if (near.Count < 3 || fit(near, common) is not var (shared, miss)) return null;
            var radii = Enumerable.Range(0, 4).Select(corner =>
            {
                if (found[corner] is double own) return Math.Abs(own - common) <= slack ? shared : fit([corner], own)?.Radius ?? 0;
                // Where the page and the box look alike, the other three say how round it is.
                var i = Enumerable.Range(0, tried).MinBy(t => Math.Abs(radiusAt(t) - shared));
                return shares[corner][i] >= 0.4 ? shared : 0;
            }).ToArray();
            return (radii, miss);
        }
        var clear = read(first: false);
        var outer = edge is null ? null : read(first: true);
        return clear is null || outer is { } other && other.Miss < clear.Value.Miss ? outer : clear;
    }
}
