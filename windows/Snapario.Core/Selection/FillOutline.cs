using System.Numerics;

namespace Snapario.Core;

/// <summary>
/// The outline of a thing with a fill of its own, such as a chat bubble with a tail, on a page of
/// any kind. The page can be a wallpaper, so it is not looked for: the fill is, and what can be
/// reached from outside without crossing it is the page.
/// </summary>
internal sealed class FillOutline
{
    /// <summary>The thing, in pixels from the top left.</summary>
    public Rect Rect { get; }
    /// <summary>How much of each pixel belongs to it, 0 to 1. One where nothing is taken off.</summary>
    readonly float[] coverage;
    /// <summary>The colour of the fill beside each pixel of the edge.</summary>
    readonly Dictionary<int, Pixel> fill;

    FillOutline(Rect rect, float[] coverage, Dictionary<int, Pixel> fill) => (Rect, this.coverage, this.fill) = (rect, coverage, fill);

    /// <summary>Neighbours in a fill differ by no more, also in one that blends from a colour to another.</summary>
    const int Smooth = 3;
    /// <summary>The pixels an edge is spread over.</summary>
    const int Edge = 3;

    /// <summary>Larger than this is a page or a window, not a thing on one, and would take too long.</summary>
    const int Largest = 2_500_000;

    /// <summary>The pixels no further than <c>reach</c> from one of them, itself included, kept inside the picture.</summary>
    readonly ref struct Near(int i, int reach, int w, int h)
    {
        public readonly int Left = Math.Max(0, i % w - reach), Right = Math.Min(w - 1, i % w + reach);
        public readonly int Top = Math.Max(0, i / w - reach), Bottom = Math.Min(h - 1, i / w + reach);
    }

    public static FillOutline? Find(PixelGrid grid)
    {
        int w = grid.Width, h = grid.Height;
        if (Math.Min(w, h) < 24 || (long)w * h > Largest) return null;
        var count = w * h;
        // Each pixel waits its turn once at most.
        var pending = new int[count];
        if (Fill(grid, pending) is not var (seen, mark)) return null;
        bool inside(int i) => seen[i] == mark;

        // Outside is 1 at the edge of the fill and more further out. 0 is the thing itself.
        var outside = new byte[count];
        var waiting = 0;
        void reach(int i)
        {
            if (inside(i) || outside[i] != 0) return;
            outside[i] = 255;
            pending[waiting++] = i;
        }
        for (var x = 0; x < w; x++) { reach(x); reach((h - 1) * w + x); }
        for (var y = 0; y < h; y++) { reach(y * w); reach(y * w + w - 1); }
        if (waiting == 0) return null;
        while (waiting > 0)
        {
            var i = pending[--waiting];
            var x = i % w;
            if (x > 0) reach(i - 1);
            if (x < w - 1) reach(i + 1);
            if (i >= w) reach(i - w);
            if (i < count - w) reach(i + w);
        }
        int left = w, right = -1, top = h, bottom = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (outside[y * w + x] != 0) continue;
                left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        }
        if (right - left < 16 || bottom - top < 16) return null;

        // A border is not part of the fill, but it is of the thing. Only a box can be cut round one.
        for (var wide = 0; wide <= 2; wide++)
        {
            var box = new Rect(left - wide, top - wide, right - left + 1 + 2 * wide, bottom - top + 1 + 2 * wide);
            if (!(box.MinX >= 0 && box.MinY >= 0 && box.MaxX <= w && box.MaxY <= h)) break;
            if (wide > 0 && RoundedOutline.Border(box, grid) != null) return null;
        }

        var edge = new List<int>();
        for (var i = 0; i < count; i++)
        {
            if (outside[i] != 255) continue;
            var near = new Near(i, 1, w, h);
            var touches = false;
            for (var v = near.Top; v <= near.Bottom && !touches; v++)
                for (var u = near.Left; u <= near.Right; u++) if (inside(v * w + u)) { touches = true; break; }
            if (touches) edge.Add(i);
        }
        var rim = edge.Count;
        foreach (var i in edge) outside[i] = 1;
        var ring = 0;
        for (var depth = 2; depth <= Edge; depth++)
        {
            var end = edge.Count;
            for (; ring < end; ring++)
            {
                var near = new Near(edge[ring], 1, w, h);
                for (var v = near.Top; v <= near.Bottom; v++)
                {
                    for (var u = near.Left; u <= near.Right; u++)
                    {
                        if (outside[v * w + u] != 255) continue;
                        outside[v * w + u] = (byte)depth;
                        edge.Add(v * w + u);
                    }
                }
            }
        }

        // A thing beside it, a word or a badge, has edges of its own. A page does not, or fainter
        // ones than the step from the page to the fill.
        var coverage = new float[count];
        for (var i = 0; i < count; i++) if (outside[i] == 0) coverage[i] = 1;
        var colors = new Dictionary<int, Pixel>(edge.Count);
        var steps = new List<int>(rim);
        var strange = 0;
        foreach (var i in edge)
        {
            Vector3 own = default, page = default;
            int owned = 0, paged = 0;
            // Where only a sliver of the page shows, its colour is found further along.
            for (var wide = Edge; paged == 0 && wide <= 12 * Edge; wide = wide == Edge ? 4 * Edge : wide * 3)
            {
                (own, owned) = (default, 0);
                byte far = 0;
                var near = new Near(i, wide, w, h);
                for (var v = near.Top; v <= near.Bottom; v++)
                {
                    for (var u = near.Left; u <= near.Right; u++)
                    {
                        var j = v * w + u;
                        if (inside(j)) { own += grid.Pixels[j].Color; owned += 1; continue; }
                        if (outside[j] < 2) continue;
                        if (outside[j] > far) (far, page, paged) = (outside[j], default, 0);
                        if (outside[j] == far) { page += grid.Pixels[j].Color; paged += 1; }
                    }
                }
            }
            if (owned == 0 || paged == 0) continue;
            own /= owned;
            page /= paged;
            var delta = own - page;
            var length = delta.LengthSquared();
            if (!(length > 60)) { strange += 1; continue; }
            var shift = grid.Pixels[i].Color - page;
            var share = Math.Min(1, Math.Max(0, Vector3.Dot(shift, delta) / length));
            if (outside[i] == 1)
            {
                var most = Vector3.Abs(delta);
                steps.Add((int)Math.Max(most.X, Math.Max(most.Y, most.Z)));
                if ((shift - delta * share).LengthSquared() > Math.Max(300, length * 0.06f)) strange += 1;
            }
            if (!(share > 0.05f)) continue;
            // An edge fades once. Further out, a paler spot is a pattern on the page.
            if (outside[i] > 1)
            {
                var solid = false;
                var near = new Near(i, 1, w, h);
                for (var v = near.Top; v <= near.Bottom; v++)
                    for (var u = near.Left; u <= near.Right; u++)
                        if (outside[v * w + u] == outside[i] - 1 && coverage[v * w + u] > 0.85f) solid = true;
                if (!solid) continue;
            }
            coverage[i] = share > 0.97f ? 1 : share;
            colors[i] = Pixel.Rounded(own.X, own.Y, own.Z, 255);
        }
        // A line round the fill is neither, and belongs to the thing.
        if (steps.Count == 0 || strange * 10 > rim) return null;
        var loud = Math.Min(32, Math.Max(24, steps.MiddleOfSorted() / 2));
        var noise = 0;
        for (var y = 0; y < h - 2; y++)
        {
            for (var x = 0; x < w - 2; x++)
            {
                var i = y * w + x;
                if (outside[i] != 255) continue;
                if ((outside[i + 2] == 255 && grid.Apart(x, y, x + 2, y) > loud
                    || outside[i + 2 * w] == 255 && grid.Apart(x, y, x, y + 2) > loud) && ++noise > 2) return null;
            }
        }

        // The edge is part of it where most of a pixel is.
        foreach (var i in edge)
        {
            if (coverage[i] < 0.3f) continue;
            left = Math.Min(left, i % w); right = Math.Max(right, i % w); top = Math.Min(top, i / w); bottom = Math.Max(bottom, i / w);
        }

        // A tail takes one corner. With fewer than three round ones it can be a part of a page with a
        // bar beside it, or a card whose other half has the page's colour. And a strip that goes ends
        // in a round one: a bar along square corners is part of the card.
        bool round(int x, int y, int dx, int dy)
        {
            var limit = Math.Min(right - left, bottom - top) / 2;
            bool clear(int i, int j) => coverage[(y + j * dy) * w + x + i * dx] < 0.5f;
            var diagonal = 0;
            while (diagonal < limit && clear(diagonal, diagonal)) diagonal += 1;
            if (diagonal == limit || diagonal < 2) return false;
            // It turns: the page reaches less far in on every line, and bends round the thing. A pill
            // next to it bends the other way.
            int first = 0, middle = 0, last = limit;
            for (var j = 0; j <= diagonal; j++)
            {
                var along = 0;
                while (along < limit && clear(along, j)) along += 1;
                if (along > last) return false;
                if (j == 0) first = along;
                if (j == diagonal / 2) middle = along;
                last = along;
            }
            return first > diagonal && middle * 2 <= first + last + 2;
        }
        bool topLeft = round(left, top, 1, 1), topRight = round(right, top, -1, 1);
        bool bottomLeft = round(left, bottom, 1, -1), bottomRight = round(right, bottom, -1, -1);
        if (!(new[] { topLeft, topRight, bottomLeft, bottomRight }.Count(r => r) >= 3
            && (left < 2 || topLeft || bottomLeft) && (top < 2 || topLeft || topRight)
            && (w - 1 - right < 2 || topRight || bottomRight) && (h - 1 - bottom < 2 || bottomLeft || bottomRight))) return null;
        return new FillOutline(new Rect(left, top, right - left + 1, bottom - top + 1), coverage, colors);
    }

    /// <summary>The largest even area that spans most of the picture and is not the page round it, as the mark its pixels have.</summary>
    static (byte[] Seen, byte Mark)? Fill(PixelGrid grid, int[] pending)
    {
        int w = grid.Width, h = grid.Height, count = w * h;
        var pixels = grid.Pixels;
        var seen = new byte[count];
        int best = 0, bestMark = 0;
        byte mark = 0;
        for (var row = 0; row < 7; row++)
        {
            for (var column = 0; column < 9; column++)
            {
                var start = h * (2 * row + 1) / 14 * w + w * (2 * column + 1) / 18;
                if (seen[start] != 0) continue;
                mark += 1;
                seen[start] = mark;
                pending[0] = start;
                int waiting = 1, size = 0, left = w, right = 0, top = h, bottom = 0;
                while (waiting > 0)
                {
                    var i = pending[--waiting];
                    int x = i % w, y = i / w;
                    var here = pixels[i];
                    size += 1;
                    left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    void grow(int j)
                    {
                        if (seen[j] != 0 || Hairline.Apart(pixels[j], here) > Smooth) return;
                        seen[j] = mark;
                        pending[waiting++] = j;
                    }
                    if (x > 0) grow(i - 1);
                    if (x < w - 1) grow(i + 1);
                    if (y > 0) grow(i - w);
                    if (y < h - 1) grow(i + w);
                }
                var corners = new[] { 0, w - 1, count - w, count - 1 }.Count(i => seen[i] == mark);
                if (corners <= 2 && (right - left + 1) * 4 >= w * 3 && (bottom - top + 1) * 5 >= h * 3
                    && size * 3 >= count && size > best) (best, bestMark) = (size, mark);
            }
        }
        return best > 0 ? (seen, (byte)bestMark) : null;
    }

    /// <summary>
    /// Clears the page. A pixel of the edge keeps its share, in the colour of the fill, so none of
    /// the page's colour stays behind.
    /// </summary>
    public void Apply(Pixel[] pixels)
    {
        for (var i = 0; i < coverage.Length; i++)
        {
            if (coverage[i] >= 1) continue;
            pixels[i] = coverage[i] > 0 && fill.TryGetValue(i, out var color) ? color.Times(coverage[i]) : Pixel.Zero;
        }
    }
}
