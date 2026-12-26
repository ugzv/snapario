using Color = System.Numerics.Vector3;

namespace Snapario.Core;

/// <summary>
/// Takes a thing out of a picture and closes the background over it. What is put there is made
/// only from what is round it, so nothing of what was there is left to find.
/// </summary>
public sealed class Fill
{
    readonly int width, height;
    readonly Color[] pixels;
    /// <summary>What may not be used: the part to fill, and other parts that are still to be erased.</summary>
    readonly bool[] hole;
    readonly int x0, y0, x1, y1;

    /// <summary>
    /// The part to draw over the picture, and where it goes in pixels from the top left. Null where
    /// there is nothing round it to go by. Nothing is taken from the parts to be <paramref name="avoiding"/>.
    /// In a photo it is painted by <paramref name="painter"/>, or put together from pieces without one.
    /// </summary>
    public static (PixelImage Image, Rect Rect)? Patch(Rect over, PixelImage image, IReadOnlyList<Rect>? avoiding = null, PhotoFill.Painter? painter = null)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var cut = over.Integral().Intersection(bounds);
        if (cut.IsEmpty) return null;
        var hole = Grown(cut, image);
        if (hole.IsEmpty || !(hole.Width < bounds.Width || hole.Height < bounds.Height)) return null;
        // As much round it as there is of it, so a photo has enough to copy from.
        var reach = Math.Min(Math.Max(48, Math.Max(hole.Width, hole.Height)), 400);
        var area = hole.Inset(-reach, -reach).Intersection(bounds);
        if (image.Cropping(area) is not { } crop) return null;
        var box = hole.Offset(-area.MinX, -area.MinY);
        int x0 = (int)box.MinX, y0 = (int)box.MinY, x1 = (int)box.MaxX, y1 = (int)box.MaxY;
        if (!(x1 > x0 && y1 > y0 && (x0 > 0 || y0 > 0 || x1 < crop.Width || y1 < crop.Height))) return null;
        var fill = new Fill(crop, box, (avoiding ?? []).Select(o => o.Offset(-area.MinX, -area.MinY)));
        if (!fill.Straight())
        {
            // Without its shadow: the network needs all of the photo there is round it.
            if (painter is not null && PhotoFill.Patch(cut, avoiding ?? [], image, painter) is { } painted) return painted;
            if (!fill.FromPatches()) return null;
        }
        return (fill.Made(), hole);
    }

    Fill(PixelImage crop, Rect box, IEnumerable<Rect> others)
    {
        (width, height) = (crop.Width, crop.Height);
        (x0, y0, x1, y1) = ((int)box.MinX, (int)box.MinY, (int)box.MaxX, (int)box.MaxY);
        var rgba = crop.Pixels;
        pixels = new Color[width * height];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = new Color(rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]);
        hole = new bool[width * height];
        var all = new Rect(0, 0, width, height);
        // The others with the soft edge of their letters.
        foreach (var part in others.Select(o => o.Inset(-2, -2).Integral().Intersection(all)).Prepend(box))
        {
            if (part.IsEmpty) continue;
            for (var y = (int)part.MinY; y < (int)part.MaxY; y++)
            {
                for (var x = (int)part.MinX; x < (int)part.MaxX; x++)
                {
                    hole[y * width + x] = true;
                    pixels[y * width + x] = default;
                }
            }
        }
    }

    static float Apart(Color a, Color b)
    {
        var d = a - b;
        return Math.Max(Math.Max(Math.Abs(d.X), Math.Abs(d.Y)), Math.Abs(d.Z));
    }

    /// <summary>
    /// The box with the soft edge or shadow of what is in it: as long as each line out differs
    /// from the next.
    /// </summary>
    static Rect Grown(Rect box, PixelImage image)
    {
        const int most = 24;
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var area = box.Inset(-most - 2, -most - 2).Intersection(bounds);
        if (image.Cropping(area) is not { } crop) return box;
        var rgba = crop.Pixels;
        int width = crop.Width, height = crop.Height;
        var inner = box.Offset(-area.MinX, -area.MinY);
        int[] outer = [(int)inner.MinX, (int)inner.MinY, width - (int)inner.MaxX, height - (int)inner.MaxY];
        // How much a line so far from one side differs from the one outside it, for most of it.
        int Change(int side, int at)
        {
            var from = (int)(side % 2 == 0 ? inner.MinY : inner.MinX);
            var to = (int)(side % 2 == 0 ? inner.MaxY : inner.MaxX);
            int Pixel(int depth, int i) => 4 * side switch
            {
                0 => i * width + depth,
                1 => depth * width + i,
                2 => i * width + width - 1 - depth,
                _ => (height - 1 - depth) * width + i,
            };
            var steps = new int[to - from];
            for (var i = from; i < to; i++)
            {
                int now = Pixel(at, i), before = Pixel(at - 1, i), most = 0;
                for (var c = 0; c < 3; c++) most = Math.Max(most, Math.Abs(rgba[now + c] - rgba[before + c]));
                steps[i - from] = most;
            }
            Array.Sort(steps);
            return steps[steps.Length * 3 / 10];
        }
        for (var side = 0; side < 4; side++)
        {
            var start = outer[side];
            // One more line is always taken, for the blend along an edge.
            var at = Math.Max(0, start - 1);
            // Between a card and its outline there can be a few lines that are alike.
            while (at > 1 && start - at < most)
            {
                var next = 0;
                while (next < 4 && !(at - next >= 1 && Change(side, at - next) > 0)) next++;
                if (next == 4) break;
                at -= next + 1;
            }
            // A slope that does not end is the page's own.
            outer[side] = at <= 1 || start - at >= most ? Math.Max(0, start - 2) : Math.Max(0, at - 1);
        }
        return new Rect(outer[0], outer[1], width - outer[0] - outer[2], height - outer[1] - outer[3]).Offset(area.MinX, area.MinY);
    }

    // MARK: Calm backgrounds

    sealed record Sides(Color[] From, Color[] To, float Off, float Rough);

    /// <summary>
    /// Fills across or down where the two sides go together, as with one colour, a blend, the
    /// rows of a table or a line that runs behind. False where they do not, as in a photo.
    /// </summary>
    bool Straight()
    {
        // The colours along two opposite sides, and how much they differ from each other.
        Sides? Look(bool across)
        {
            int low = across ? x0 : y0, high = across ? x1 : y1, end = across ? width : height;
            if (!(low > 0 || high < end)) return null;
            int start = across ? y0 : x0, stop = across ? y1 : x1;
            Color At(int depth, int i) => across ? pixels[i * width + depth] : pixels[depth * width + i];
            bool Known(int depth, int i) => depth >= 0 && depth < end && !(across ? hole[i * width + depth] : hole[depth * width + i]);
            // Where one side has nothing to go by the other stands in for it, and where neither has, what is beside it.
            var there = Enumerable.Range(start, stop - start).Where(i => Known(low - 1, i) || Known(high, i)).ToList();
            if (!(there.Count * 2 > stop - start)) return null;
            var from = new Color[stop - start];
            var to = new Color[stop - start];
            var off = new float[stop - start];
            for (var index = start; index < stop; index++)
            {
                var i = Known(low - 1, index) || Known(high, index) ? index : there.MinBy(t => Math.Abs(t - index));
                from[index - start] = At(Known(low - 1, i) ? low - 1 : high, i);
                to[index - start] = At(Known(high, i) ? high : low - 1, i);
                off[index - start] = Apart(from[index - start], to[index - start]);
            }
            Array.Sort(off);
            // The grain of a photo: how much a pixel differs from the one further out.
            float Step(int a, int b, int i) => Known(a, i) && Known(b, i) ? Apart(At(a, i), At(b, i)) : 0;
            var grain = new List<float>();
            for (var i = start; i < stop; i++)
            {
                for (var d = 1; d <= 3; d++)
                {
                    grain.Add(Step(low - d, low - 1 - d, i));
                    grain.Add(Step(high + d - 1, high + d, i));
                }
            }
            grain.Sort();
            return new Sides(from, to, off[off.Length * 97 / 100], grain[grain.Count * 9 / 10]);
        }
        Sides? across = Look(true), down = Look(false);
        var calm = new[] { across, down }.OfType<Sides>().Where(s => s.Rough <= 4).Select(s => s.Off).ToList();
        if (calm.Count == 0 || !(calm.Min() <= 24)) return false;
        var best = calm.Min();
        bool takeAcross = across is not null && across.Rough <= 4 && across.Off <= best + 0.5f;
        bool takeDown = down is not null && down.Rough <= 4 && down.Off <= best + 0.5f;
        // What a line that runs through stands out from.
        var round = new[] { takeAcross ? across : null, takeDown ? down : null }.OfType<Sides>().SelectMany(s => s.From.Concat(s.To)).ToList();
        float Middle(Func<Color, float> channel) => round.Select(channel).Order().ElementAt(round.Count / 2);
        var page = new Color(Middle(c => c.X), Middle(c => c.Y), Middle(c => c.Z));
        Span<(Color Color, float Weight)> made = stackalloc (Color, float)[2];
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var count = 0;
                if (takeAcross)
                {
                    var t = ((float)(x - x0) + 1) / (x1 - x0 + 1);
                    made[count++] = (across!.From[y - y0] * (1 - t) + across.To[y - y0] * t, 1 / Math.Min(t, 1 - t));
                }
                if (takeDown)
                {
                    var t = ((float)(y - y0) + 1) / (y1 - y0 + 1);
                    made[count++] = (down!.From[x - x0] * (1 - t) + down.To[x - x0] * t, 1 / Math.Min(t, 1 - t));
                }
                // A line goes on in its own direction. The other one knows nothing of it.
                if (count == 2 && Apart(made[0].Color, made[1].Color) > 8)
                {
                    if (!(Apart(made[0].Color, page) > Apart(made[1].Color, page))) made[0] = made[1];
                    count = 1;
                }
                // Nearer sides say more.
                float total = 0;
                for (var i = 0; i < count; i++) total += made[i].Weight;
                Color sum = default;
                for (var i = 0; i < count; i++) sum += made[i].Color * (made[i].Weight / total);
                pixels[y * width + x] = sum;
            }
        }
        return true;
    }

    // MARK: Photos

    sealed record Level(int Width, int Height, Color[] Pixels, bool[] Hole);

    /// <summary>
    /// Fills with pieces of what is round it that go together, first coarsely and then finer.
    /// False when there is no whole piece to copy.
    /// </summary>
    bool FromPatches()
    {
        var levels = new List<Level> { new(width, height, pixels, hole) };
        while (levels[^1] is var last && Math.Min(last.Width, last.Height) > 40 && Math.Max(x1 - x0, y1 - y0) >> (levels.Count - 1) > 6)
        {
            int wide = last.Width / 2, tall = last.Height / 2;
            var next = new Level(wide, tall, new Color[wide * tall], new bool[wide * tall]);
            for (var y = 0; y < tall; y++)
            {
                for (var x = 0; x < wide; x++)
                {
                    Color sum = default;
                    var known = 0;
                    foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(0, 0), (1, 0), (0, 1), (1, 1)])
                    {
                        var at = (y * 2 + dy) * last.Width + x * 2 + dx;
                        if (last.Hole[at]) continue;
                        sum += last.Pixels[at];
                        known++;
                    }
                    // A blend with what is missing is missing too.
                    next.Hole[y * wide + x] = known < 4;
                    next.Pixels[y * wide + x] = known == 0 ? default : sum / known;
                }
            }
            if (!next.Hole.Contains(false)) break;
            levels.Add(next);
        }
        ulong random = 7;
        int Pick(int count)
        {
            random = unchecked(random * 6_364_136_223_846_793_005UL + 1_442_695_040_888_963_407UL);
            return (int)(random >> 33) % Math.Max(1, count);
        }
        const int r = 3;
        // Where each missing pixel is copied from, as a step away from it.
        (int X, int Y)[] steps = [];
        var before = (Width: 0, Height: 0);
        for (var depth = levels.Count - 1; depth >= 0; depth--)
        {
            var level = levels[depth];
            int w = level.Width, h = level.Height;
            var now = (Color[])level.Pixels.Clone();
            var missing = Enumerable.Range(0, w * h).Where(at => level.Hole[at]).ToArray();
            // What can be copied from: pieces with nothing missing in them.
            var sum = new int[(w + 1) * (h + 1)];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    sum[(y + 1) * (w + 1) + x + 1] = (level.Hole[y * w + x] ? 1 : 0) + sum[y * (w + 1) + x + 1] + sum[(y + 1) * (w + 1) + x] - sum[y * (w + 1) + x];
            bool Whole(int x, int y) =>
                x >= r && y >= r && x < w - r && y < h - r
                && sum[(y + r + 1) * (w + 1) + x + r + 1] - sum[(y - r) * (w + 1) + x + r + 1]
                    - sum[(y + r + 1) * (w + 1) + x - r] + sum[(y - r) * (w + 1) + x - r] == 0;
            var sources = Enumerable.Range(0, w * h).Where(at => Whole(at % w, at / w)).ToArray();
            if (sources.Length == 0)
            {
                if (depth == 0) return false;
                continue;
            }
            var field = new (int X, int Y)[w * h];
            foreach (var at in missing)
            {
                int x = at % w, y = at / w;
                var step = (X: 0, Y: 0);
                if (before.Width > 0)
                {
                    var coarse = steps[Math.Min(y / 2, before.Height - 1) * before.Width + Math.Min(x / 2, before.Width - 1)];
                    step = (coarse.X * 2, coarse.Y * 2);
                }
                if (step == (0, 0) || !Whole(x + step.X, y + step.Y))
                {
                    var from = sources[Pick(sources.Length)];
                    step = (from % w - x, from / w - y);
                }
                field[at] = step;
                now[at] = level.Pixels[(y + step.Y) * w + x + step.X];
            }
            // The coarsest one starts from a smooth blend of what is round it.
            if (before.Width == 0)
            {
                foreach (var at in missing) now[at] = default;
                var left = missing.ToList();
                var done = level.Hole.Select(missed => !missed).ToArray();
                var ready = new List<(int At, Color Color)>();
                while (left.Count > 0)
                {
                    ready.Clear();
                    foreach (var at in left)
                    {
                        int x = at % w, y = at / w, count = 0;
                        Color near = default;
                        foreach (var (u, v) in (ReadOnlySpan<(int, int)>)[(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)])
                        {
                            if (u < 0 || v < 0 || u >= w || v >= h || !done[v * w + u]) continue;
                            near += now[v * w + u];
                            count++;
                        }
                        if (count > 0) ready.Add((at, near / count));
                    }
                    if (ready.Count == 0) break;
                    foreach (var (at, color) in ready) (now[at], done[at]) = (color, true);
                    left.RemoveAll(at => done[at]);
                }
            }
            // How sure each pixel is: what is known most, and what was filled less the further in it is.
            var sure = level.Hole.Select(missed => missed ? 0f : 3f).ToArray();
            var ring = missing.ToList();
            var deep = 1f;
            while (ring.Count > 0)
            {
                var edge = ring.Where(at =>
                {
                    int x = at % w, y = at / w;
                    return x > 0 && sure[at - 1] > 0 || x < w - 1 && sure[at + 1] > 0 || y > 0 && sure[at - w] > 0 || y < h - 1 && sure[at + w] > 0;
                }).ToList();
                if (edge.Count == 0) break;
                foreach (var at in edge) sure[at] = deep;
                ring.RemoveAll(at => sure[at] > 0);
                deep = Math.Max(0.1f, deep * 0.75f);
            }
            float Cost(int x, int y, (int X, int Y) step, float best)
            {
                int u = x + step.X, v = y + step.Y;
                if (!Whole(u, v)) return float.PositiveInfinity;
                float total = 0, weight = 0;
                for (var dy = -r; dy <= r; dy++)
                {
                    if (y + dy < 0 || y + dy >= h) continue;
                    for (var dx = -r; dx <= r; dx++)
                    {
                        if (x + dx < 0 || x + dx >= w) continue;
                        var at = (y + dy) * w + x + dx;
                        var d = now[at] - now[(v + dy) * w + u + dx];
                        total += Color.Dot(d, d) * sure[at];
                        weight += sure[at];
                    }
                    if (total > best * 147) return float.PositiveInfinity;
                }
                // Near pieces are in the same light.
                return total / weight + 0.02f * (Math.Abs(step.X) + Math.Abs(step.Y));
            }
            // In a large part the finest pieces go where the coarser ones went, or it takes seconds.
            var rounds = missing.Length > 200_000 ? 0 : depth == 0 ? 2 : depth == 1 ? 4 : 10;
            for (var round = 0; round < rounds; round++)
            {
                var back = round % 2 == 0 ? -1 : 1;
                for (var n = 0; n < missing.Length; n++)
                {
                    var at = missing[round % 2 == 0 ? n : missing.Length - 1 - n];
                    int x = at % w, y = at / w;
                    var best = field[at];
                    var least = Cost(x, y, best, float.PositiveInfinity);
                    void Attempt((int X, int Y) step)
                    {
                        if (step == best) return;
                        var cost = Cost(x, y, step, least);
                        if (cost < least) (best, least) = (step, cost);
                    }
                    if (x + back >= 0 && x + back < w && level.Hole[y * w + x + back]) Attempt(field[y * w + x + back]);
                    if (y + back >= 0 && y + back < h && level.Hole[(y + back) * w + x]) Attempt(field[(y + back) * w + x]);
                    for (var reach = Math.Max(w, h); reach >= 1; reach /= 2)
                    {
                        var dx = Pick(reach * 2 + 1) - reach;
                        var dy = Pick(reach * 2 + 1) - reach;
                        Attempt((best.X + dx, best.Y + dy));
                    }
                    field[at] = best;
                }
                // Each pixel is agreed on by the pieces that reach over it.
                var old = (Color[])now.Clone();
                var close = depth == 0 && round == 1 ? 1 : 2;
                foreach (var at in missing)
                {
                    int x = at % w, y = at / w;
                    Color color = default;
                    float weight = 0;
                    for (var dy = -close; dy <= close; dy++)
                    {
                        if (y + dy < 0 || y + dy >= h) continue;
                        for (var dx = -close; dx <= close; dx++)
                        {
                            if (x + dx < 0 || x + dx >= w || !level.Hole[(y + dy) * w + x + dx]) continue;
                            var step = field[(y + dy) * w + x + dx];
                            int u = x + step.X, v = y + step.Y;
                            if (u < 0 || v < 0 || u >= w || v >= h || level.Hole[v * w + u]) continue;
                            var share = dx == 0 && dy == 0 ? 4f : 1f;
                            color += old[v * w + u] * share;
                            weight += share;
                        }
                    }
                    if (weight > 0) now[at] = color / weight;
                }
            }
            (steps, before) = (field, (w, h));
            if (depth == 0) now.CopyTo(pixels, 0);
        }
        return true;
    }

    PixelImage Made()
    {
        int wide = x1 - x0, tall = y1 - y0;
        var bytes = new byte[wide * tall * 4];
        static byte Channel(float value) => (byte)Math.Clamp(MathF.Round(value, MidpointRounding.AwayFromZero), 0, 255);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var c = pixels[y * width + x];
                var at = ((y - y0) * wide + x - x0) * 4;
                (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]) = (Channel(c.X), Channel(c.Y), Channel(c.Z), 255);
            }
        }
        return new PixelImage(wide, tall, bytes);
    }
}
