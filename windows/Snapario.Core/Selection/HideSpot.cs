namespace Snapario.Core;

/// <summary>
/// What Hide covers. Half a word or half a face is worse than nothing hidden, so it is always
/// something whole.
/// </summary>
public static class HideSpot
{
    /// <summary>
    /// What a click at <paramref name="point"/> hides, in shares of the picture: a word or a line of
    /// writing, or else the whole button, icon or photo. The point and the boxes are measured in
    /// <paramref name="size"/>.
    /// </summary>
    public static Rect? Area(Point point, IReadOnlyList<ScreenBox> boxes, Size size, PixelImage image)
    {
        var levels = SmartSelect.Levels(point, boxes, null);
        var picture = new Rect(Point.Zero, size);
        // The inside of a lens or a ring is part of that icon, not a button in it.
        while (levels.Count > 1 && levels[0].Kind == ScreenBox.Kinds.Surface && levels[1].IsDetail && levels[1].IsWriting != true
            && Math.Max(levels[1].Rect.Width, levels[1].Rect.Height) <= Math.Max(levels[0].Rect.Width, levels[0].Rect.Height) * 1.7)
            levels.RemoveAt(0);
        if (levels.Count == 0) return null;
        var first = levels[0];
        var pixels = new Size(image.Width, image.Height);
        Rect? Part(int index)
        {
            var target = levels[index];
            target.Rect = SmartSelect.Cut(index, levels).Intersection(picture);
            return Marker.IsPart(target, picture) ? target.Rect.SharesOf(size).ScaledTo(pixels) : null;
        }
        Rect? Shape(int index) => Part(index) is { } part ? ThingShape.Find(part, image)?.Rect.SharesOf(pixels) : null;
        // What is not writing in a photo is the photo. A name or a tag on it is hidden alone.
        var photo = levels.FindLastIndex(l => l.Kind == ScreenBox.Kinds.Picture);
        if (first.IsWriting != true && photo >= 0 && Part(photo) is { } all) return Shape(photo) ?? all.SharesOf(pixels);
        var meant = SmartSelect.Likely(levels);
        if (!first.IsDetail) return Shape(meant) ?? Part(meant)?.SharesOf(pixels);
        // The words on a button are hidden together, and it stays a button. In a paragraph a word
        // is alone.
        for (var above = 1; above < levels.Count; above++)
        {
            var level = levels[above];
            if (level.Kind != ScreenBox.Kinds.Surface) continue;
            var small = level.Rect.Height <= first.Rect.Height * 4.5 && level.Rect.Width <= level.Rect.Height * 8;
            if ((small || above == meant) && Shape(above) is { } button) return button;
        }
        var index = 0;
        if (first.IsWriting != true)
        {
            index = levels[meant].IsDetail ? meant : 0;
            // An icon can be in pieces.
            while (index + 1 < levels.Count && levels[index + 1] is var next && next.IsDetail && next.IsWriting != true
                && Math.Max(next.Rect.Width, next.Rect.Height) <= 80 && next.Rect.Width / next.Rect.Height is >= 0.6 and <= 1.7)
                index += 1;
        }
        if (Part(index) is null) return null;
        // Without the air round it, which can reach past the edge of a small button.
        var tight = levels[index].Rect.Inset(-1, -1).Intersection(picture).SharesOf(size).ScaledTo(pixels);
        if (Tag(tight, image) is { } tag) return tag.SharesOf(pixels);
        // An icon can be read as a letter, such as a lens as a "Q", and large letters as a drawing.
        if (levels[index].IsWriting == true) return Strokes(Whole(tight, image), apart: false, image).SharesOf(pixels);
        var icon = Strokes(tight, apart: true, image);
        var isInLine = levels.Skip(index + 1).Any(l => l.IsDetail && l.Rect.Width > l.Rect.Height * 4 && l.Rect.Height < levels[index].Rect.Height * 2);
        return (isInLine ? Whole(icon, image) : icon).SharesOf(pixels);
    }

    /// <summary>The small tag or chip some writing is on, found by going out from it over its own colour.</summary>
    static Rect? Tag(Rect writing, PixelImage image)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var high = Math.Max(writing.Height, 24);
        var area = writing.Inset(-high * 2, -high * 1.6).Integral().Intersection(bounds);
        if (!(area.Width <= 900) || image.Cropping(area) is not { } crop) return null;
        var rgba = crop.Pixels;
        int width = crop.Width, height = crop.Height;
        var inner = writing.Offset(-area.MinX, -area.MinY).Integral().Intersection(new Rect(0, 0, width, height));
        if (inner.IsNull) return null;
        var counts = new Dictionary<int, int>();
        var start = new Dictionary<int, int>();
        for (var y = (int)inner.MinY; y < (int)inner.MaxY; y++)
        {
            for (var x = (int)inner.MinX; x < (int)inner.MaxX; x++)
            {
                var at = (y * width + x) * 4;
                var key = rgba[at] >> 3 << 10 | rgba[at + 1] >> 3 << 5 | rgba[at + 2] >> 3;
                counts[key] = counts.GetValueOrDefault(key) + 1;
                start.TryAdd(key, y * width + x);
            }
        }
        if (counts.Count == 0) return null;
        var first = start[counts.MaxBy(c => (c.Value, c.Key)).Key];
        var seen = new bool[width * height];
        var todo = new Stack<int>([first]);
        int left = width, right = 0, top = height, bottom = 0;
        seen[first] = true;
        while (todo.TryPop(out var here))
        {
            int x = here % width, y = here / width;
            // It runs on past what was looked at: this is the page.
            if (!(x > 0 && y > 0 && x < width - 1 && y < height - 1)) return null;
            (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            foreach (var next in (ReadOnlySpan<int>)[here - 1, here + 1, here - width, here + width])
            {
                if (seen[next]) continue;
                var alike = true;
                for (var c = 0; c < 3; c++) alike &= Math.Abs(rgba[next * 4 + c] - rgba[first * 4 + c]) <= 6;
                if (!alike) continue;
                seen[next] = true;
                todo.Push(next);
            }
        }
        var found = new Rect(left, top, right - left + 1, bottom - top + 1).Offset(area.MinX, area.MinY);
        if (!(found.Width >= found.Height && found.Contains(new Point(writing.MidX, writing.MidY)))) return null;
        return ThingShape.Find(found, image, within: 5)?.Rect;
    }

    /// <summary>
    /// What a box drawn by hand hides, in shares of the picture. It reaches at least as far as it
    /// was drawn, unless there is only page between it and the button or card inside it.
    /// </summary>
    public static Rect Area(Rect drawn, PixelImage image)
    {
        var pixels = new Size(image.Width, image.Height);
        var box = drawn.ScaledTo(pixels);
        if (ThingShape.Find(box, image)?.Rect is { } shape && IsPage(box, shape, image)) return shape.SharesOf(pixels);
        return Whole(box, image).SharesOf(pixels);
    }

    /// <summary>Whether the part of <paramref name="box"/> that is outside <paramref name="shape"/> holds nothing, not even faint writing.</summary>
    static bool IsPage(Rect box, Rect shape, PixelImage image)
    {
        var area = box.Integral().Intersection(new Rect(0, 0, image.Width, image.Height));
        if (image.Cropping(area) is not { } crop) return false;
        var rgba = crop.Pixels;
        var inside = shape.Inset(-1, -1).Offset(-area.MinX, -area.MinY);
        bool IsOut(int x, int y) => !inside.Contains(new Point(x + 0.5, y + 0.5));
        bool IsStep(int a, int b)
        {
            for (var c = 0; c < 3; c++) if (Math.Abs(rgba[a * 4 + c] - rgba[b * 4 + c]) > 4) return true;
            return false;
        }
        for (var y = 0; y < crop.Height; y++)
        {
            for (var x = 0; x < crop.Width; x++)
            {
                if (!IsOut(x, y)) continue;
                var at = y * crop.Width + x;
                if (x > 0 && IsOut(x - 1, y) && IsStep(at, at - 1)) return false;
                if (y > 0 && IsOut(x, y - 1) && IsStep(at, at - crop.Width)) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// <paramref name="rect"/> with the rest of every stroke it cuts through, and with
    /// <paramref name="apart"/> also the pieces of an icon that lie beside each other.
    /// </summary>
    internal static Rect Strokes(Rect rect, bool apart, PixelImage image)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var side = Math.Max(Math.Max(apart ? rect.Width : 0, rect.Height), 24);
        var area = rect.Inset(-side, -side).Integral().Intersection(bounds);
        if (!(side <= 400) || image.Cropping(area) is not { } crop) return rect;
        var rgba = crop.Pixels;
        int width = crop.Width, height = crop.Height;
        var start = rect.Integral().Intersection(bounds).Offset(-area.MinX, -area.MinY);
        if (start.IsNull) return rect;
        // The page is what is round it. In a photo that is no one colour.
        var reach = Math.Max(3, side / 4);
        var ring = start.Inset(-reach, -reach).Integral().Intersection(new Rect(0, 0, width, height));
        var counts = new Dictionary<int, (int Count, int At)>();
        var total = 0;
        for (var y = (int)ring.MinY; y < (int)ring.MaxY; y++)
        {
            for (var x = (int)ring.MinX; x < (int)ring.MaxX; x++)
            {
                if (start.Contains(new Point(x, y))) continue;
                var at = (y * width + x) * 4;
                var key = rgba[at] >> 3 << 10 | rgba[at + 1] >> 3 << 5 | rgba[at + 2] >> 3;
                counts[key] = (counts.GetValueOrDefault(key).Count + 1, at);
                total += 1;
            }
        }
        if (counts.Count == 0) return rect;
        var page = counts.MaxBy(c => (c.Value.Count, c.Key)).Value;
        if (!(page.Count * 2 > total)) return rect;
        var seen = new bool[width * height];
        var pieces = new List<Rect>();
        var todo = new Stack<int>();
        for (var from = 0; from < width * height; from++)
        {
            if (seen[from]) continue;
            todo.Push(from);
            int left = width, right = -1, top = height, bottom = -1;
            seen[from] = true;
            while (todo.TryPop(out var here))
            {
                var ink = false;
                for (var c = 0; c < 3; c++) ink |= Math.Abs(rgba[here * 4 + c] - rgba[page.At + c]) > 24;
                if (!ink) continue;
                int x = here % width, y = here / width;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
                foreach (var (u, v) in (ReadOnlySpan<(int, int)>)[(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)])
                {
                    if (u < 0 || v < 0 || u >= width || v >= height || seen[v * width + u]) continue;
                    seen[v * width + u] = true;
                    todo.Push(v * width + u);
                }
            }
            // What goes on past what was looked at is a line or a photo, not a piece of an icon.
            if (!(right >= left && left > 0 && top > 0 && right < width - 1 && bottom < height - 1)) continue;
            pieces.Add(new Rect(left - 1, top - 1, right - left + 3, bottom - top + 3));
        }
        // Its label is further off than its pieces are from each other.
        var gap = apart ? Math.Max(Math.Max(2, start.Width * 0.12), start.Height * 0.12) : -1;
        var found = start;
        while (pieces.FindIndex(p => p.Inset(-gap, -gap).Intersects(found)) is var next and >= 0)
        {
            found = found.Union(pieces[next]);
            pieces.RemoveAt(next);
        }
        return found.Width <= start.Width + side && found.Height <= start.Height + side ? found.Offset(area.MinX, area.MinY).Union(rect) : rect;
    }

    /// <summary>
    /// <paramref name="rect"/> with the rest of every letter it cuts through. It never gets smaller.
    /// In pixels from the top left.
    /// </summary>
    internal static Rect Whole(Rect rect, PixelImage image)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var start = rect.Integral().Intersection(bounds);
        if (!(start.Width >= 4 && start.Height >= 4)) return rect;
        var wide = Math.Min(Math.Max(start.Height * 6, 60), 600);
        var tall = Math.Min(Math.Max(start.Height, 40), 200);
        var area = start.Inset(-wide, -tall).Intersection(bounds);
        if (image.Cropping(area) is not { } crop) return rect;
        var rgba = crop.Pixels;
        int width = crop.Width, height = crop.Height;
        var box = (Left: (int)(start.MinX - area.MinX), Top: (int)(start.MinY - area.MinY),
            Right: (int)(start.MaxX - area.MinX), Bottom: (int)(start.MaxY - area.MinY));
        // Behind letters there is one colour. In a photo there is nothing to go by.
        int Key(int at) => rgba[at] >> 3 << 10 | rgba[at + 1] >> 3 << 5 | rgba[at + 2] >> 3;
        var counts = new Dictionary<int, int>();
        var sample = new Dictionary<int, int>();
        // Half way up bold letters there is more ink than page, so it looks a little above and below.
        var reach = Math.Min(12, (box.Bottom - box.Top) / 2);
        int from = Math.Max(0, box.Top - reach), to = Math.Min(height, box.Bottom + reach);
        for (var y = from; y < to; y++)
        {
            for (var x = box.Left; x < box.Right; x++)
            {
                var at = (y * width + x) * 4;
                var k = Key(at);
                counts[k] = counts.GetValueOrDefault(k) + 1;
                sample[k] = at;
            }
        }
        if (counts.Count == 0) return rect;
        var common = counts.MaxBy(c => (c.Value, c.Key));
        if (!(common.Value * 100 >= (box.Right - box.Left) * (to - from) * 45)) return rect;
        var page = sample[common.Key];
        bool Ink(int x, int y)
        {
            var at = (y * width + x) * 4;
            for (var c = 0; c < 3; c++) if (Math.Abs(rgba[at + c] - rgba[page + c]) > 40) return true;
            return false;
        }
        // How many pixels of a column or row are not page.
        int Count(int at, bool column)
        {
            var sum = 0;
            if (column) for (var y = box.Top; y < box.Bottom; y++) sum += Ink(at, y) ? 1 : 0;
            else for (var x = box.Left; x < box.Right; x++) sum += Ink(x, at) ? 1 : 0;
            return sum;
        }
        for (var round = 0; round < 3; round++)
        {
            var before = box;
            var inked = 0;
            for (var y = box.Top; y < box.Bottom; y++) if (Count(y, column: false) > 0) inked++;
            // Letters of a word are this near each other. Words are further apart.
            var gap = Math.Max(1, inked * 26 / 100);
            for (var side = 0; side < 4; side++)
            {
                bool column = side < 2, forward = side % 2 == 1;
                var edge = side switch { 0 => box.Left, 1 => box.Right, 2 => box.Top, _ => box.Bottom };
                int length = column ? box.Bottom - box.Top : box.Right - box.Left, end = column ? width : height;
                int near = column ? gap : 1, step = forward ? 1 : -1;
                // The first line with ink on it from here on. A line full of it is the edge of
                // something else.
                int? Next(int first, int by)
                {
                    for (var i = 0; i < near; i++)
                    {
                        var at = first + i * by;
                        if (at < 0 || at >= end) return null;
                        var found = Count(at, column);
                        // A letter such as "I" is as tall as its word, and no taller.
                        var isLetter = column && (box.Top - 3 < 0 || box.Top - 3 >= height || !Ink(at, box.Top - 3))
                            && (box.Bottom + 2 < 0 || box.Bottom + 2 >= height || !Ink(at, box.Bottom + 2));
                        if (found * 10 > length * 9 && !isLetter) return null;
                        if (found > 0) return at;
                    }
                    return null;
                }
                int inside = forward ? edge - 1 : edge, outside = forward ? edge : edge - 1;
                if (Next(inside, -step) is null || Next(outside, step) is not { } last) continue;
                while (Next(last + step, step) is { } more) last = more;
                // What goes on to the end of what was looked at is a line, not a letter.
                if (!(last > 0 && last < end - 1)) continue;
                switch (side)
                {
                    case 0: box.Left = Math.Max(0, last - 1); break;
                    case 1: box.Right = Math.Min(width, last + 2); break;
                    case 2: box.Top = Math.Max(0, last - 1); break;
                    default: box.Bottom = Math.Min(height, last + 2); break;
                }
            }
            if (box == before) break;
        }
        return new Rect(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top).Offset(area.MinX, area.MinY).Union(rect);
    }
}
