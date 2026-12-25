namespace Snapario.Core;

/// <summary>
/// Finds photos and other pictures. Neighbouring pixels in them differ a little, across and
/// down: more than the one step at a time of an interface's gradient, and far less than the
/// edges of writing.
/// </summary>
internal static class Pictures
{
    /// <summary>
    /// White lettering over a darkened photo footer. Require two aligned lines
    /// with a clear gutter to avoid turning bright patches into targets.
    /// </summary>
    public static List<ScreenBox> Caption(Rect photo, byte[] rgba, int width, int scale)
    {
        if (!(photo.Width >= 180 && photo.Height >= 160)) return [];
        var x = new IntRange((int)photo.MinX + 6, (int)photo.MaxX - 6);
        var end = (int)photo.MaxY;
        var lines = new List<Rect>();
        var line = Rect.Null;
        for (var y = end - Math.Min((int)(photo.Height * 0.45), 150); y < end; y++)
        {
            int? start = null;
            int last = 0, count = 0;
            foreach (var column in x.Values())
            {
                var at = (y * width + column) * scale * 4;
                if (!(Math.Min(rgba[at], Math.Min(rgba[at + 1], rgba[at + 2])) >= 239)) continue;
                start ??= column;
                last = column;
                count += 1;
            }
            if (start is int begin && count >= 5 && count < x.Count / 2)
            {
                line = line.Union(new Rect(begin, y, last - begin + 1, 1));
            }
            else if (!line.IsNull)
            {
                if (line.Height >= 10) lines.Add(line);
                line = Rect.Null;
            }
        }
        if (lines.Count < 2) return [];
        Rect first = lines[^2], second = lines[^1];
        var words = first.Union(second);
        var margin = words.MinX - photo.MinX;
        if (!(margin >= 8 && margin <= 44 && Math.Abs(first.MinX - second.MinX) <= 6
            && first.Width > 48 && second.Width > 32 && words.Width < photo.Width * 0.93
            && second.MinY - first.MaxY <= 16 && Math.Abs(first.Height - second.Height) <= 8
            && photo.MaxY - second.MaxY <= 40 && words.Height <= 82)) return [];
        var top = words.MinY - margin / 2;
        var footer = new Rect(photo.MinX, top, photo.Width, photo.MaxY - top);
        return [new ScreenBox(words, ScreenBox.Kinds.Label), new ScreenBox(footer, ScreenBox.Kinds.Surface)];
    }

    /// <summary>The picture is judged in squares of this many points.</summary>
    const int Block = 8;
    /// <summary>The differences between neighbours that a picture's grain and shading make.</summary>
    const int SoftLow = 3, SoftHigh = 24;
    /// <summary>The share of a square's pixels that differ softly, each way, when it is of a picture.</summary>
    const double Share = 0.15;

    static bool Soft(int value) => value >= SoftLow && value <= SoftHigh;

    /// <summary>
    /// <paramref name="rgba"/> is four bytes a pixel, rows from the top, <paramref name="scale"/> pixels to a point. The
    /// pictures are in points.
    /// </summary>
    public static (List<Rect> Pictures, List<Rect> Grain) Find(byte[] rgba, int width, int height, int scale)
    {
        var side = Block * scale;
        int columns = width / side, rows = height / side;
        if (!(columns > 0 && rows > 0)) return ([], []);
        int difference(int a, int b) =>
            Math.Max(Math.Max(Math.Abs(rgba[a * 4] - rgba[b * 4]), Math.Abs(rgba[a * 4 + 1] - rgba[b * 4 + 1])),
                Math.Abs(rgba[a * 4 + 2] - rgba[b * 4 + 2]));
        var textured = new bool[columns * rows];
        var enough = (int)(side * side * Share);
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                int across = 0, down = 0;
                for (var y = Math.Max(row * side, 1); y < (row + 1) * side; y++)
                {
                    for (var x = Math.Max(column * side, 1); x < (column + 1) * side; x++)
                    {
                        var at = y * width + x;
                        if (Soft(difference(at, at - 1))) across += 1;
                        if (Soft(difference(at, at - width))) down += 1;
                    }
                }
                textured[row * columns + column] = across > enough && down > enough;
            }
        }
        // A paper texture changes pixel by pixel but stays nearly the same colour
        // a block away. Keep the text and controls drawn over such backgrounds.
        bool isPaper(Rect rect)
        {
            int similar = 0, total = 0;
            for (var y = (int)rect.MinY; y < (int)rect.MaxY - side; y += side)
            {
                for (var x = (int)rect.MinX; x < (int)rect.MaxX - side; x += side)
                {
                    var at = y * width + x;
                    total += 1;
                    if (difference(at, at + side) < 12 && difference(at, at + side * width) < 12) similar += 1;
                }
            }
            return total >= 100 && similar * 5 >= total * 4;
        }
        var grain = new List<Rect>();
        var pictures = new List<Rect>();
        double inverse = 1.0 / scale;
        foreach (var cells in Regions(textured, columns, rows))
        {
            var rough = new Rect(cells.MinX * side, cells.MinY * side, cells.Width * side, cells.Height * side);
            if (isPaper(rough))
            {
                grain.Add(rough.Scaled(inverse, inverse));
                continue;
            }
            var exact = Sharpened(rough, side * 3 / 2, width, height, (a, b) => difference(a, b) > 4);
            var whole = Fitted(exact, 2 * scale, width, height, (a, b) => difference(a, b) > 4);
            // A gap of two points or more with nothing in it parts two pictures.
            pictures.AddRange(Parted(whole, 2 * scale, width, height, (a, b) => difference(a, b) <= 2));
        }
        var found = pictures
            .Where(r => r.Width >= 32 * scale && r.Height >= 32 * scale)
            .Select(r => r.Scaled(inverse, inverse).Integral())
            .ToList();
        return (found, grain);
    }

    /// <summary>
    /// Textured squares near one another, as boxes in squares, when they fill enough of one
    /// to be a picture and not scattered detail.
    /// </summary>
    static List<(int MinX, int MinY, int Width, int Height)> Regions(bool[] textured, int columns, int rows)
    {
        var seen = new bool[textured.Length];
        var found = new List<(int MinX, int MinY, int Width, int Height)>();
        for (var first = 0; first < textured.Length; first++)
        {
            if (!textured[first] || seen[first]) continue;
            seen[first] = true;
            var queue = new List<int> { first };
            int minX = columns, minY = rows, maxX = 0, maxY = 0;
            var next = 0;
            while (next < queue.Count)
            {
                int column = queue[next] % columns, row = queue[next] / columns;
                next += 1;
                (minX, minY, maxX, maxY) = (Math.Min(minX, column), Math.Min(minY, row), Math.Max(maxX, column), Math.Max(maxY, row));
                // A smooth patch one square wide does not part a picture.
                for (var y = Math.Max(row - 2, 0); y <= Math.Min(row + 2, rows - 1); y++)
                {
                    for (var x = Math.Max(column - 2, 0); x <= Math.Min(column + 2, columns - 1); x++)
                    {
                        if (textured[y * columns + x] && !seen[y * columns + x])
                        {
                            seen[y * columns + x] = true;
                            queue.Add(y * columns + x);
                        }
                    }
                }
            }
            int width = maxX - minX + 1, height = maxY - minY + 1;
            if (Math.Min(width, height) >= 5 && queue.Count * 100 >= width * height * 35)
            {
                found.Add((minX, minY, width, height));
            }
        }
        return found;
    }

    /// <summary>
    /// A box of pixels split along every line of the page's own colour that crosses it, as the
    /// gaps in a row or a grid of pictures do. A plain stretch of one picture, such as a black
    /// backdrop, is not the page's colour and parts nothing.
    /// </summary>
    static List<Rect> Parted(Rect box, int gap, int width, int height, Func<int, int, bool> same)
    {
        var xs = new IntRange((int)box.MinX, (int)box.MaxX);
        var ys = new IntRange((int)box.MinY, (int)box.MaxY);
        if (!(xs.Count > 2 && ys.Count > 2)) return [box];
        // The page, as seen just outside each side.
        var page = new[]
        {
            (xs.Lower - 3, ys.Lower + ys.Count / 2), (xs.Upper + 2, ys.Lower + ys.Count / 2),
            (xs.Lower + xs.Count / 2, ys.Lower - 3), (xs.Lower + xs.Count / 2, ys.Upper + 2),
        }.Where(p => p.Item1 >= 0 && p.Item1 < width && p.Item2 >= 0 && p.Item2 < height).Select(p => p.Item2 * width + p.Item1).ToArray();
        // The stretches of `along` between runs of plain lines.
        List<IntRange> pieces(IntRange along, IntRange across, Func<int, int, int> at)
        {
            var result = new List<IntRange>();
            var start = along.Lower;
            var plain = 0;
            foreach (var line in along.Values())
            {
                var first = at(line, across.Lower);
                if (page.Any(p => same(first, p)) && across.Values().All(a => same(first, at(line, a))))
                {
                    plain += 1;
                    continue;
                }
                if (plain >= gap)
                {
                    if (line - plain > start) result.Add(new(start, line - plain));
                    start = line;
                }
                plain = 0;
            }
            var end = plain >= gap ? along.Upper - plain : along.Upper;
            if (end > start) result.Add(new(start, end));
            return result;
        }
        var acrossPieces = pieces(xs, ys, (x, y) => y * width + x);
        var downPieces = pieces(ys, xs, (y, x) => y * width + x);
        var parts = acrossPieces.SelectMany(x => downPieces.Select(y => new Rect(x.Lower, y.Lower, x.Count, y.Count))).ToList();
        // Each part may be crossed by gaps that did not reach across the whole.
        return parts.Count == 1 && parts[0] == box ? parts : parts.SelectMany(part => Parted(part, gap, width, height, same)).ToList();
    }

    /// <summary>
    /// Each side of a box moved to the line near it where the most changes, which is where the
    /// picture really ends. In pixels.
    /// </summary>
    static Rect Sharpened(Rect box, int reach, int width, int height, Func<int, int, bool> changes)
    {
        int left = (int)box.MinX, top = (int)box.MinY, right = (int)box.MaxX, bottom = (int)box.MaxY;
        // The best line within reach of `rough`, along the middle of the other side.
        int best(int rough, int limit, IntRange span, Func<int, int, (int, int)> pair)
        {
            var middle = new IntRange(span.Lower + span.Count / 8, span.Upper - span.Count / 8);
            var found = (line: Math.Min(Math.Max(rough, 0), limit), count: middle.Count * 2 / 5);
            for (var line = Math.Max(rough - reach, 1); line < Math.Max(Math.Min(rough + reach, limit), Math.Max(rough - reach, 1)); line++)
            {
                var count = middle.Values().Count(position =>
                {
                    var (a, b) = pair(line, position);
                    return changes(a, b);
                });
                if (count > found.count) found = (line, count);
            }
            return found.line;
        }
        (int, int) across(int x, int y) => (y * width + x, y * width + x - 1);
        (int, int) down(int y, int x) => (y * width + x, (y - 1) * width + x);
        var x0 = best(left, width, new(top, Math.Min(bottom, height)), across);
        var x1 = best(right, width, new(top, Math.Min(bottom, height)), across);
        var y0 = best(top, height, new(left, Math.Min(right, width)), down);
        var y1 = best(bottom, height, new(left, Math.Min(right, width)), down);
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>
    /// Grain is only where a photo has detail, so a side found by it can lie in the middle of a
    /// photo with a smooth half. Such a side has more of the photo right outside it, and is
    /// moved out to the photo's own edge: a straight one with nothing beyond it. In pixels.
    /// </summary>
    static Rect Fitted(Rect box, int near, int width, int height, Func<int, int, bool> changes)
    {
        int x0 = Math.Max((int)box.MinX, 0), y0 = Math.Max((int)box.MinY, 0);
        int x1 = Math.Min((int)box.MaxX, width), y1 = Math.Min((int)box.MaxY, height);
        if (!(x1 - x0 > 2 * near && y1 - y0 > 2 * near)) return box;
        // Two flat colours side by side, as where a card ends, are still nothing.
        bool blankColumn(int x)
        {
            var count = 0;
            for (var y = Math.Max(y0, 1); y < y1; y++) if (changes(y * width + x, (y - 1) * width + x) && ++count > 1) return false;
            return true;
        }
        bool blankRow(int y)
        {
            var count = 0;
            for (var x = Math.Max(x0, 1); x < x1; x++) if (changes(y * width + x, y * width + x - 1) && ++count > 1) return false;
            return true;
        }
        // How much of a side is an edge: the line differs from the one before it.
        int edgeColumn(int x)
        {
            var count = 0;
            for (var y = y0; y < y1; y++) if (changes(y * width + x, y * width + x - 1)) count += 1;
            return count;
        }
        int edgeRow(int y)
        {
            var count = 0;
            for (var x = x0; x < x1; x++) if (changes(y * width + x, (y - 1) * width + x)) count += 1;
            return count;
        }
        // `step` is -1 for the left and the top. `side` is the first line of the picture there,
        // or the first one past it for the right and the bottom.
        int moved(int side, int step, int limit, int span, int most, Func<int, bool> isBlank, Func<int, int> edge)
        {
            int outside(int at) => step < 0 ? at - 1 : at;
            bool inPicture(int at) => at > 0 && at < limit;
            for (var i = 0; i < near; i++)
            {
                var beside = outside(side + step * i);
                if (!inPicture(beside) || isBlank(beside)) return side;
            }
            var line = side + step;
            while (Math.Abs(line - side) <= most && inPicture(outside(line)))
            {
                // What ends without an edge of its own is something else beside the photo.
                if (isBlank(outside(line))) return edge(line) * 5 >= span * 3 ? line : side;
                line += step;
            }
            return side;
        }
        int wide = x1 - x0, tall = y1 - y0;
        x0 = moved(x0, -1, width, tall, wide, blankColumn, edgeColumn);
        x1 = moved(x1, 1, width, tall, wide, blankColumn, edgeColumn);
        y0 = moved(y0, -1, height, x1 - x0, tall, blankRow, edgeRow);
        y1 = moved(y1, 1, height, x1 - x0, tall, blankRow, edgeRow);
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }
}
