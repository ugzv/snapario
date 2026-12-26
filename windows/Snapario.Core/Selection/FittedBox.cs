using System.Numerics;

namespace Snapario.Core;

/// <summary>
/// A button, a field, a tag, a card or any other box on a calm page, measured to a fraction of a
/// pixel. Where its edges, its border and its corners should be is drawn in thought and compared
/// with the picture, so a guess that is off shows. Null unless it is certain.
///
/// The pick can be too loose, or stop a few pixels short of the thing, or cut it off on one side.
/// </summary>
/// <param name="Rect">In pixels from the top left. Reaches past the picture where the pick stopped short.</param>
/// <param name="Radii">At the top left, top right, bottom left and bottom right. 0 is square.</param>
/// <param name="Wide">How wide the border is, and 0 without one.</param>
/// <param name="Miss">How far the picture is from what was drawn.</param>
/// <param name="Line">The colour of the border.</param>
internal sealed record FittedBox(Rect Rect, double[] Radii, double Wide, float Miss, Vector3? Line)
{
    /// <summary>How far what is drawn may be from the picture, as a share of the step across the edge.</summary>
    const float Limit = 0.035f;
    /// <summary>The same for a corner that others like it speak for.</summary>
    const float Unsure = 0.15f;

    public static FittedBox? Find(PixelGrid grid)
    {
        if (Math.Min(grid.Width, grid.Height) < 14 || Sides.Look(grid) is not { } sides) return null;
        // One that is as good without a border has one: a thin border can look like a soft edge.
        return sides.Boxes().Select(guess => Fit(guess, sides)).OfType<FittedBox>()
            .FirstMin((a, b) => a.Miss + (a.Wide > 0 ? 0 : 0.003f) < b.Miss + (b.Wide > 0 ? 0 : 0.003f)).Item;
    }

    // MARK: Edges

    /// <summary>
    /// A guess at where the box is: how far in each side starts, the left, top, right and bottom
    /// one. <paramref name="Open"/> is the side the pick cut off, and <paramref name="Short"/> the
    /// sides it may have stopped short of, by how much is not known.
    /// </summary>
    sealed record Guess(double[] Inset, Vector3? Line, double Wide, int? Open, int[] Short)
    {
        public bool Equals(Guess? other) => other != null && Inset.SequenceEqual(other.Inset) && Line == other.Line
            && Wide == other.Wide && Open == other.Open && Short.SequenceEqual(other.Short);

        public override int GetHashCode() => HashCode.Combine(Inset[0], Inset[1], Inset[2], Inset[3], Line, Wide, Open, Short.Length);
    }

    /// <summary>How far in the thing starts, and the line along its edge.</summary>
    readonly record struct Start(double Edge, (Vector3 Color, double Wide)? Line);

    /// <summary>What is seen going in from the middle of each side.</summary>
    sealed class Sides
    {
        public PixelGrid Grid { get; }
        // Where each side stops being page, the same as if on a whole pixel, and where it stands out most, past a thin shadow.
        readonly Start[] first = new Start[4], whole = new Start[4], most = new Start[4];
        /// <summary>Whether page is seen before the thing.</summary>
        readonly bool[] hasPage = new bool[4];
        /// <summary>Where the thing is looked at, along the left and right sides and along the others.</summary>
        readonly int[] middle;

        Sides(PixelGrid grid)
        {
            Grid = grid;
            // A loose pick can have the thing far from its middle, so the middle is looked for too.
            middle = [grid.Height / 2, grid.Width / 2];
        }

        public static Sides? Look(PixelGrid grid)
        {
            var sides = new Sides(grid);
            foreach (var side in new[] { 0, 2, 1, 3, 0, 2 })
            {
                if (!sides.Look(side, sides.middle[side % 2])) return null;
                if (side > 1)
                {
                    double length = side == 2 ? grid.Width : grid.Height;
                    sides.middle[side == 2 ? 1 : 0] = Math.Min((int)length - 1, (int)((sides.first[side - 2].Edge + length - sides.first[side].Edge) / 2));
                }
            }
            return sides;
        }

        bool Look(int side, int along)
        {
            int length = side % 2 == 0 ? Grid.Width : Grid.Height, last = length * 3 / 4;
            int across = side % 2 == 0 ? Grid.Height : Grid.Width;
            bool jump(int i) => Apart(ColorIn(Grid, side, 0, i), ColorIn(Grid, side, 0, i - 1)) > 3;
            // Page runs on to both corners. The edge of the thing itself bends away before one.
            hasPage[side] = !Enumerable.Range(1, across - 1).Any(jump);
            if (!hasPage[side])
            {
                // What was cut off has its middle elsewhere: between where it starts and ends here.
                var jumps = Enumerable.Range(1, across - 1).Where(jump).ToList();
                var there = jumps[^1] - jumps[0] > across / 4 ? (jumps[0] + jumps[^1]) / 2 : along;
                var start = new Start(0, LineFrom(0, depth => ColorIn(Grid, side, depth, there)));
                (first[side], whole[side], most[side]) = (start, start, start);
                return true;
            }
            Vector3 at(int depth) => ColorIn(Grid, side, depth, along);
            // The page changes little from one pixel to the next, also when it is a blend.
            var depth = 1;
            while (depth < last && !(Apart(at(depth), at(depth - 1)) > 2.5f)) depth++;
            if (depth >= last) return false;
            double edge(int depth)
            {
                Vector3 outside = at(depth - 1), next = at(depth + 1), step = next - outside;
                var size = step.LengthSquared();
                var share = size > 60 ? Vector3.Dot(at(depth) - outside, step) / size : 1;
                return depth + (share > 0.06f && share < 0.94f ? (double)(1 - share) : 0);
            }
            var strongest = depth;
            for (var i = depth + 1; i < Math.Min(depth + 12, last); i++)
                if (Apart(at(strongest), at(strongest - 1)) < Apart(at(i), at(i - 1))) strongest = i;
            first[side] = new Start(edge(depth), LineFrom(edge(depth), at));
            whole[side] = new Start(depth, LineFrom(depth, at));
            most[side] = new Start(edge(strongest), LineFrom(edge(strongest), at));
            return true;
        }

        static (Vector3 Color, double Wide)? LineFrom(double start, Func<int, Vector3> at)
        {
            var from = (int)Math.Ceiling(start);
            var color = at(from);
            var end = 1;
            while (end <= 7 && !(Apart(at(from + end), color) > 6)) end++;
            if (end > 7) return null;
            Vector3 inner = at(from + end + 1), step = inner - color;
            var size = step.LengthSquared();
            if (!(size > 100)) return null;
            var rest = Math.Min(1, Math.Max(0, 1 - Vector3.Dot(at(from + end) - color, step) / size));
            return (color, (double)end + from - start + (rest > 0.1f ? (double)rest : 0));
        }

        public List<Guess> Boxes()
        {
            var all = new List<Guess>();
            foreach (var sides in new[] { whole, first, most })
            {
                var inset = sides.Select(s => s.Edge).ToArray();
                var lines = sides.Select(s => s.Line).ToArray();
                var bordered = false;
                // The border that opposite sides have in common, or none.
                foreach (var pair in new int[][] { [0, 2], [1, 3] })
                {
                    if (lines[pair[0]] is not { } a || lines[pair[1]] is not { } b || !(Apart(a.Color, b.Color) <= 12)) continue;
                    bool like(int side) => lines[side] is { } own && Apart(own.Color, a.Color) <= 12;
                    // Under a border there can be a thin shadow, which comes first there.
                    for (var side = 0; side < 4; side++)
                    {
                        if (!hasPage[side] || like(side)) continue;
                        if (most[side].Line is { } line && Apart(line.Color, a.Color) <= 12) (inset[side], lines[side]) = (most[side].Edge, line);
                    }
                    var has = Enumerable.Range(0, 4).Where(like).ToList();
                    var missing = Enumerable.Range(0, 4).Where(side => !has.Contains(side)).ToArray();
                    // A shadow is faint next to the thing it belongs to.
                    var page = ColorIn(Grid, pair[0], 0, middle[pair[0] % 2]);
                    var inner = ColorIn(Grid, pair[0], (int)(inset[pair[0]] + a.Wide) + 2, middle[pair[0] % 2]);
                    if (has.Count > 2 && Apart(a.Color, page) * 4 > Apart(inner, page)) bordered = true;
                    // A border is whole pixels wide. What is under it can make it look wider.
                    foreach (var wide in has.Select(side => Math.Max(1, lines[side]!.Value.Wide.Rounded())).Distinct().OrderDescending())
                    {
                        // The pick can start on what the border goes round, which may look like the page.
                        foreach (var unseen in new[] { missing.Where(side => !hasPage[side]).ToArray(), missing })
                        {
                            var moved = (double[])inset.Clone();
                            foreach (var side in has) if (!hasPage[side]) moved[side] = Math.Min(0, lines[side]!.Value.Wide.Rounded() - wide);
                            all.AddRange(Guesses(moved, unseen, a.Color, wide));
                        }
                    }
                }
                // Without a border, a side that stops short shows only in the corners.
                var cutOff = Enumerable.Range(0, 4).Where(side => !hasPage[side]).ToArray();
                all.AddRange(Guesses(inset, cutOff.Length > 2 ? [] : cutOff, null, 0));
                foreach (var pair in new int[][] { [0, 2], [1, 3] })
                    if (cutOff.Length > 2 && pair.All(cutOff.Contains)) all.Add(new Guess(inset, null, 0, null, pair));
                // What has a line all round starts there. A shadow is not alike on every side.
                static IEnumerable<double> edges(Start[] starts) => starts.Select(s => s.Edge);
                if (bordered && (!edges(sides).SequenceEqual(edges(whole)) || edges(whole).SequenceEqual(edges(first)))) break;
            }
            return all.Distinct().ToList();
        }

        static List<Guess> Guesses(double[] inset, int[] unseen, Vector3? line, double wide)
        {
            if (unseen.Length > 2) return [];
            double[] outside = (double[])inset.Clone(), open = (double[])inset.Clone();
            foreach (var side in unseen) (outside[side], open[side]) = (-wide, 0);
            List<Guess> all = [new Guess(outside, line, wide, null, unseen)];
            if (unseen.Length == 1) all.Insert(0, new Guess(open, line, wide, unseen[0], []));
            return all;
        }
    }

    // MARK: Fit

    static FittedBox? Fit(Guess guess, Sides sides)
    {
        if (guess.Short.Length == 0) return Measure(guess, sides);
        // How far a side lies outside shows in its corners. They are like those of the other side.
        // A button that was cut off in the middle of its curve can lie far out.
        var least = Math.Min(sides.Grid.Width, sides.Grid.Height);
        var most = guess.Short.Length == 1 && least <= 160 ? Math.Min(60, least / 2) : 5;
        var tried = Enumerable.Range(0, most + 1).Select(more => guess.Short.Select<int, (Guess Guess, FittedBox Box)?>(side =>
        {
            var one = guess with { Short = [], Inset = (double[])guess.Inset.Clone() };
            one.Inset[side] -= more;
            return Measure(one, sides, only: side) is { } box ? (one, box) : null;
        }).ToArray()).ToList();
        (Guess Guess, float Miss)? best = null;
        foreach (var first in tried.Select(t => t[0]).OfType<(Guess Guess, FittedBox Box)>())
        {
            foreach (var second in guess.Short.Length == 2 ? tried.Select(t => t[1]) : [null])
            {
                if (guess.Short.Length == 2 && second == null) continue;
                var both = first.Guess;
                if (second is var (other, _))
                {
                    both = both with { Inset = (double[])both.Inset.Clone() };
                    both.Inset[guess.Short[1]] = other.Inset[guess.Short[1]];
                }
                var radii = new[] { first.Box, second?.Box }.OfType<FittedBox>().SelectMany(box => box.Radii.Where(r => r > 0)).ToList();
                var spread = radii.Count == 0 ? 0 : (float)(radii.Max() - radii.Min());
                var miss = Math.Max(first.Box.Miss, second?.Box.Miss ?? 0) + 0.01f * spread;
                if (miss < (best?.Miss ?? 1)) best = (both, miss);
            }
        }
        return best is { } found ? Measure(found.Guess, sides) : null;
    }

    /// <summary><paramref name="only"/> looks at the corners along one side.</summary>
    static FittedBox? Measure(Guess guess, Sides sides, int? only = null)
    {
        var grid = sides.Grid;
        var rect = new Rect(guess.Inset[0], guess.Inset[1], grid.Width - guess.Inset[0] - guess.Inset[2],
                            grid.Height - guess.Inset[1] - guess.Inset[3]);
        if (!(Math.Min(rect.Width, rect.Height) >= 12)) return null;
        static bool touches(int side, int corner) => side == (corner % 2 == 0 ? 0 : 2) || side == (corner < 2 ? 1 : 3);
        var round = Enumerable.Range(0, 4).Where(corner => !(guess.Open is int cut && touches(cut, corner))
            && (only is not int one || touches(one, corner))).ToList();
        if (guess.Open is int open && !RunsOn(open, guess, grid)) return null;
        var corners = new Dictionary<int, Corner>();
        var own = new List<double>();
        var misses = new List<float>();
        foreach (var corner in round)
        {
            var found = new Corner(corner, rect, guess, grid);
            if (found.Best() is not { } best) return null;
            // Corners that are sure speak for those that a shadow or a dark photo blurs.
            if (!(best.Miss < (only == null ? Unsure : Limit))) return null;
            corners[corner] = found;
            own.Add(best.Radius);
            misses.Add(best.Miss);
        }
        var measured = own.Zip(misses, (radius, miss) => (Radius: radius, Miss: miss)).ToList();
        var sure = measured.Where(m => m.Miss < Limit).ToList();
        var (any, model) = sure.FirstMin((a, b) => a.Miss < b.Miss);
        if (!any || sure.Count * 2 < own.Count
            || !measured.All(m => m.Miss < Limit || Math.Abs(m.Radius - model.Radius) <= Math.Max(1, model.Radius * 0.05))) return null;
        var worst = sure.Max(m => m.Miss) + (sure.Count < own.Count ? 0.01f : 0);
        // Corners that are nearly alike are alike.
        var radii = new double[4];
        if (own.Count > 0 && own.Min() is var least && own.Max() is var most && least > 0 && most - least <= Math.Max(1, most * 0.06))
        {
            float total(double radius) => round.Aggregate(0f, (sum, corner) => sum + corners[corner].Miss(radius));
            var shared = Stride(least, most, 0.125).Select(r => (Radius: r, Miss: total(r))).FirstMin((a, b) => a.Miss < b.Miss).Item.Radius;
            foreach (var corner in round) radii[corner] = shared;
        }
        else
        {
            foreach (var (corner, radius) in round.Zip(own)) radii[corner] = radius;
        }
        // An end that lies outside the picture is only known from curves that begin inside it.
        // Two lines that run straight out are not a box.
        for (var side = 0; side < 4; side++)
        {
            if (!(guess.Inset[side] < 0 && side != guess.Open)) continue;
            var outside = -guess.Inset[side];
            foreach (var corner in round)
            {
                if (!touches(side, corner)) continue;
                var past = radii[corner] - outside;
                if (!(past > 0 && radii[corner] - Math.Sqrt(radii[corner] * radii[corner] - past * past) >= 1)) return null;
            }
        }
        var box = new FittedBox(rect, radii, guess.Wide, worst, guess.Line);
        if (only != null) return box;
        // Page on one side only shows round the corners there too. Else it is a stripe of the thing.
        for (var side = 0; side < 4; side++)
        {
            if (!(guess.Inset[side] > 0)) continue;
            var ends = round.Where(corner => touches(side, corner)).ToList();
            var alone = guess.Inset[(side + 1) % 4] <= 0 && guess.Inset[(side + 3) % 4] <= 0;
            if (alone && ends.Count > 0 && ends.All(corner => radii[corner] == 0)) return null;
        }
        if (!(radii.Any(r => r > 0) || guess.Inset.All(i => i > 0))) return null;
        return box.StandsAlone(grid, guess) ? box : null;
    }

    /// <summary>Whether the thing goes on past this side, so that its edges run straight out of the picture.</summary>
    static bool RunsOn(int open, Guess guess, PixelGrid grid)
    {
        var across = open % 2 == 0 ? (First: 1, Second: 3) : (First: 0, Second: 2);
        var length = open % 2 == 0 ? grid.Height : grid.Width;
        int[] ends = [(int)Math.Ceiling(guess.Inset[across.First]), length - 1 - (int)Math.Ceiling(guess.Inset[across.Second])];
        return ends.All(end =>
        {
            if (!(end >= 0 && end < length)) return false;
            var far = ColorIn(grid, open, 12, end);
            // Where the page is seen there, the corner is round.
            if (!(Apart(far, CornerIn(grid, (open + 2) % 4, end * 2 < length ? 0 : 1)) > 14)) return false;
            return Enumerable.Range(0, 4).All(depth => Apart(ColorIn(grid, open, depth, end), far) <= 14);
        });
    }

    /// <summary>One corner of a guess, compared with the picture.</summary>
    sealed class Corner
    {
        readonly PixelGrid grid;
        readonly double x, y, dx, dy, half, wide;
        readonly Vector3? line;
        readonly Vector3 page;

        public Corner(int corner, Rect rect, Guess guess, PixelGrid grid)
        {
            this.grid = grid;
            bool right = corner % 2 == 1, low = corner > 1;
            (x, y, dx, dy) = (right ? rect.MaxX : rect.MinX, low ? rect.MaxY : rect.MinY, right ? -1 : 1, low ? -1 : 1);
            half = Math.Min(rect.Width, rect.Height) / 2;
            (wide, line) = (guess.Wide, guess.Line);
            page = ColorAt(grid, right ? grid.Width - 1 : 0, low ? grid.Height - 1 : 0);
        }

        /// <summary>The colour so far in from the corner, or null outside the picture.</summary>
        Vector3? At(double a, double b)
        {
            int u = (int)Math.Floor(x + dx * a), v = (int)Math.Floor(y + dy * b);
            return grid.Contains(u, v) ? ColorAt(grid, u, v) : null;
        }

        public (double Radius, float Miss)? Best()
        {
            // Going in along the diagonal, the thing starts where the circle is crossed.
            var edge = line is { } border ? Math.Min(14, Apart(border, page) * 0.3f) : 14;
            var guess = half;
            for (var step = 0; step < (int)(half * 1.5); step++)
            {
                var d = step + 0.5;
                if (At(d, d) is not { } here) continue;
                if (Apart(here, page) > edge) { guess = Math.Min(half, d / (1 - 1 / Math.Sqrt(2))); break; }
            }
            var reach = 3 + guess * 0.08;
            var by = Math.Max(0.25, guess / 80);
            var tried = Stride(Math.Max(2, guess - reach), Math.Min(half, guess + reach), by).ToList();
            if (guess + reach > half) tried.Add(half);
            if (guess < 6) tried.Add(0);
            var best = Least(tried);
            // What is nowhere near is not worth a closer look.
            if (by > 0.25 && best is { } near && near.Miss < 0.5f)
                best = Least(Stride(near.Radius - by, Math.Min(half, near.Radius + by), 0.25).Append(near.Radius));
            // Where the diagonal says little, as on a thin border, every radius is tried.
            if (best is not { } found || !(found.Miss >= Limit && half <= 60)) return best;
            var rough = Least(Stride(2, half, 1)) ?? found;
            var beside = new[] { -0.75, -0.5, -0.25, 0.25, 0.5, 0.75 }.Select(more => rough.Radius + more).Where(r => r <= half)
                .Select(r => (Radius: r, Miss: Miss(r)));
            return new[] { found, rough }.Concat(beside).FirstMin((a, b) => a.Miss < b.Miss).Item;
        }

        (double Radius, float Miss)? Least(IEnumerable<double> radii)
        {
            var (any, best) = radii.Select(r => (Radius: r, Miss: Miss(r))).FirstMin((a, b) => a.Miss < b.Miss);
            return any ? best : null;
        }

        /// <summary>How unlike the picture is to a corner of this radius.</summary>
        public float Miss(double radius)
        {
            float off = 0, all = 0;
            int count = 0, plain = 0;
            var size = (int)(Math.Max(radius, wide) + 3);
            // Whole pixels of the picture, wherever the box starts between them.
            double shiftX = dx > 0 ? x - Math.Floor(x) : Math.Ceiling(x) - x, shiftY = dy > 0 ? y - Math.Floor(y) : Math.Ceiling(y) - y;
            for (var j = 0; j < size; j++)
            {
                var b = j + 0.5 - shiftY;
                // Only the pixels near the edge say anything.
                double beside = radius - b, past = radius - wide - 4;
                int from = 0, to = size;
                if (beside > 0)
                {
                    var outer = radius + 7;
                    from = Math.Max(0, (int)(radius - Math.Sqrt(outer * outer - beside * beside)) - 1);
                    if (past > beside) to = Math.Min(size, (int)(radius - Math.Sqrt(past * past - beside * beside)) + 3);
                }
                for (var i = from; i < to; i++)
                {
                    var a = i + 0.5 - shiftX;
                    // How far outside the edge this is.
                    double p = radius - a, q = radius - b;
                    var curved = p > 0 && q > 0;
                    var far = curved ? double.Hypot(p, q) - radius : Math.Max(-a, -b);
                    if (!(far > -wide - 3 && far < 6) || At(a, b) is not { } here) continue;
                    var (nx, ny) = curved ? (p / Math.Max(0.01, far + radius), q / Math.Max(0.01, far + radius)) : a < b ? (1.0, 0.0) : (0.0, 1.0);
                    var inside = At(a + nx * (far + wide + 2), b + ny * (far + wide + 2)) ?? here;
                    var beyond = far < 1 ? At(a - nx * (1.6 - far), b - ny * (1.6 - far)) ?? page : page;
                    var outside = Apart(beyond, page) <= 40 ? beyond : page;
                    var step = (line ?? inside) - outside;
                    var most = Math.Max(step.LengthSquared(), 1);
                    float share = (float)Math.Min(1, Math.Max(0, 0.5 - far)), inner = (float)Math.Min(1, Math.Max(0, 0.5 - far - wide));
                    float rest;
                    if (far >= 1)
                    {
                        // Nothing but page here. A blend differs a little and a shadow more, but
                        // neither has an edge.
                        var further = At(a - nx * 1.5, b - ny * 1.5) ?? page;
                        rest = Math.Max(0, Math.Min(Apart(here, page), 1.5f * Apart(here, further)) - 8);
                        rest = Math.Min(most, rest * rest);
                    }
                    else if (far > -1 - wide)
                    {
                        var edge = line is { } border ? border + (inside - border) * inner : inside;
                        var delta = here - (outside + (edge - outside) * share);
                        rest = Math.Min(most, delta.LengthSquared());
                    }
                    else
                    {
                        continue;
                    }
                    off += rest;
                    if (Math.Abs(far) < 1) { all += most; count += 1; if (most > 60) plain += 1; }
                }
            }
            // Without a step in colour along it there is no edge.
            return count > 3 && plain * 10 >= count * 7 ? off / all : 1;
        }
    }

    /// <summary>Whether its sides are whole, as those of a word are not, and nothing but page is round it.</summary>
    bool StandsAlone(PixelGrid grid, Guess guess)
    {
        for (var side = 0; side < 4; side++)
        {
            if (!(guess.Inset[side] > 0 && side != guess.Open)) continue;
            var length = side % 2 == 0 ? grid.Height : grid.Width;
            int[] ends = side == 0 ? [0, 2] : side == 1 ? [0, 1] : side == 2 ? [1, 3] : [2, 3];
            int[] across = side % 2 == 0 ? [1, 3] : [0, 2];
            int from = (int)(Math.Max(0, guess.Inset[across[0]]) + Radii[ends[0]]) + 1;
            var to = length - (int)(Math.Max(0, guess.Inset[across[1]]) + Radii[ends[1]]) - 1;
            if (from >= to) continue;
            int outer = (int)Math.Floor(guess.Inset[side]) - 1, inner = (int)Math.Ceiling(guess.Inset[side]);
            var whole = Enumerable.Range(from, to - from).Count(i => Apart(ColorIn(grid, side, Math.Max(0, outer), i), ColorIn(grid, side, inner, i)) > 5);
            if (!(whole * 100 >= (to - from) * 96)) return false;
        }
        // Outside it no pixel differs much from the next.
        var box = Rect.Inset(-1, -1);
        IntRange[] columns(int y)
        {
            if (!(y + 0.5 > box.MinY && y + 0.5 < box.MaxY)) return [new(0, grid.Width)];
            var left = Math.Min(Math.Max(0, (int)Math.Ceiling(box.MinX)), grid.Width);
            return [new(0, left), new(Math.Min(Math.Max(left, (int)box.MaxX), grid.Width), grid.Width)];
        }
        for (var y = 0; y < grid.Height; y++)
        {
            foreach (var range in columns(y))
            {
                for (var x = range.Lower; x < range.Upper; x++)
                {
                    if (x + 1 < range.Upper && grid.Apart(x, y, x + 1, y) > 24) return false;
                    if (y > 0 && !box.Contains(new Point(x + 0.5, y - 0.5)) && grid.Apart(x, y, x, y - 1) > 24) return false;
                }
            }
        }
        return true;
    }

    // MARK: Cut

    /// <summary>
    /// The thing alone, with what the pick left out of its border, and where it was in the picture.
    /// <paramref name="whole"/> keeps the size of the picture instead.
    /// </summary>
    public (PixelImage Image, Rect Rect)? Cut(PixelGrid grid, bool whole)
    {
        var bounds = new Rect(0, 0, grid.Width, grid.Height);
        // Without a border there is nothing to add to what the pick left out.
        Rect all = Rect.Integral(), room = bounds.Inset(-Wide - 5, -Wide - 5);
        var area = whole ? bounds : Wide > 0 && room.Contains(all) ? all : all.Intersection(bounds);
        int width = (int)area.Width, height = (int)area.Height;
        if (width <= 0 || height <= 0) return null;
        var pixels = new Pixel[width * height];
        for (var j = 0; j < height; j++)
        {
            for (var i = 0; i < width; i++)
            {
                int x = i + (int)area.MinX, y = j + (int)area.MinY;
                var known = grid.Contains(x, y);
                var (depth, toX, toY) = Depth(x + 0.5, y + 0.5);
                var share = (float)Math.Min(1, Math.Max(0, 0.5 + depth));
                if (known && share >= 1) { pixels[j * width + i] = grid.Pixels[y * grid.Width + x]; continue; }
                if (!(share > 0)) continue;
                // On the edge, the colour of the border or of what is just inside.
                Vector3 near(double more)
                {
                    int u = (int)(x + 0.5 + toX * more), v = (int)(y + 0.5 + toY * more);
                    return ColorAt(grid, Math.Min(Math.Max(u, 0), grid.Width - 1), Math.Min(Math.Max(v, 0), grid.Height - 1));
                }
                var inner = (float)Math.Min(1, Math.Max(0, 0.5 + depth - Wide));
                var color = Line is { } line ? line + (near(Math.Max(0, 1 + Wide - depth)) - line) * inner : near(Math.Max(0, 1 - depth));
                pixels[j * width + i] = Pixel.Rounded(color.X * share, color.Y * share, color.Z * share, share * 255);
            }
        }
        return (Pixel.Pack(pixels, width, height), area.Intersection(bounds));
    }

    /// <summary>How far inside the box a point is, and which way is in.</summary>
    (double Depth, double X, double Y) Depth(double x, double y)
    {
        bool right = x > Rect.MidX, low = y > Rect.MidY;
        var r = Radii[(right ? 1 : 0) + (low ? 2 : 0)];
        double a = right ? Rect.MaxX - x : x - Rect.MinX, b = low ? Rect.MaxY - y : y - Rect.MinY;
        double dx = right ? -1 : 1, dy = low ? -1 : 1;
        if (!(a < r && b < r)) return a < b ? (a, dx, 0) : (b, 0, dy);
        var far = Math.Max(0.01, double.Hypot(r - a, r - b));
        return (r - far, dx * (r - a) / far, dy * (r - b) / far);
    }

    static float Apart(Vector3 a, Vector3 b)
    {
        var d = a - b;
        return Math.Max(Math.Max(d.X, Math.Max(d.Y, d.Z)), -Math.Min(d.X, Math.Min(d.Y, d.Z)));
    }

    static IEnumerable<double> Stride(double from, double through, double by)
    {
        for (var i = 0; from + i * by <= through; i++) yield return from + i * by;
    }

    static Vector3 ColorAt(PixelGrid grid, int x, int y) => grid.Pixels[y * grid.Width + x].Color;

    /// <summary>The pixel so deep in from a side, the left, top, right or bottom one, and so far along it.</summary>
    static Vector3 ColorIn(PixelGrid grid, int side, int depth, int along)
    {
        depth = Math.Min(Math.Max(depth, 0), (side % 2 == 0 ? grid.Width : grid.Height) - 1);
        return side switch
        {
            0 => ColorAt(grid, depth, along),
            1 => ColorAt(grid, along, depth),
            2 => ColorAt(grid, grid.Width - 1 - depth, along),
            _ => ColorAt(grid, along, grid.Height - 1 - depth),
        };
    }

    /// <summary>The pixel at one end of a side.</summary>
    static Vector3 CornerIn(PixelGrid grid, int side, int end) =>
        ColorIn(grid, side, 0, end == 0 ? 0 : (side % 2 == 0 ? grid.Height : grid.Width) - 1);
}
