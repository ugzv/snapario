namespace Snapario.Core;

/// <summary>
/// Finds the things on a picture of a screen from its pixels alone, so it works in any app
/// and sees the screen as it was frozen.
/// </summary>
public static class ScreenBoxes
{
    /// <summary>Two neighbouring pixels belong to one flat part unless a channel differs by more.</summary>
    const int Edge = 4;
    /// <summary>
    /// A straight edge at least this long divides things; it is not part of a letter, even of
    /// a large headline.
    /// </summary>
    const int Rule = 120;

    /// <summary>
    /// A part of a screen to be read by itself: a window, or the screen as a whole. <c>Front</c> are
    /// the windows lying over it; what is found under them is not this part's own.
    /// </summary>
    public readonly record struct Part(Rect Rect, IReadOnlyList<Rect> Front)
    {
        public bool Equals(Part other) => Rect == other.Rect && Front.SequenceEqual(other.Front);

        public override int GetHashCode() => HashCode.Combine(Rect, Front.Count);
    }

    /// <summary>
    /// Each window is read by itself, so nothing in one is run together with its neighbour;
    /// the screen as a whole holds the menu bar and the desktop. <paramref name="windows"/> are front to back,
    /// and one wholly covered by another is not read.
    /// </summary>
    public static List<Part> Parts(Rect screen, IReadOnlyList<Rect> windows)
    {
        var front = new List<Rect>();
        var parts = new List<Part>();
        foreach (var window in windows)
        {
            var rect = window.Intersection(screen).Integral();
            if (rect.IsEmpty) continue;
            if (!front.Any(f => f.Contains(rect))) parts.Add(new Part(rect, front.ToArray()));
            front.Add(rect);
        }
        parts.Add(new Part(screen, front.ToArray()));
        return parts;
    }

    /// <summary>The things in one part of a picture of a screen that is <paramref name="size"/> points large.</summary>
    public static List<ScreenBox> Find(PixelImage image, Size size, Part part)
    {
        var scale = image.Width / size.Width;
        var pixels = part.Rect.Scaled(scale, scale);
        if (image.Cropping(pixels) is not { } cut) return [];
        return Geometry(cut, part.Rect.Size)
            .Select(b => b.Offset(part.Rect.MinX, part.Rect.MinY))
            .Where(box => !part.Front.Any(f => f.Contains(new Point(box.Rect.MidX, box.Rect.MidY))))
            .ToList();
    }

    /// <summary>
    /// The things on a picture of a screen that is <paramref name="size"/> points large, in those points,
    /// counted from its top left. By the pixels alone, which is quick: <see cref="Read"/> then sets right
    /// what is writing.
    /// </summary>
    public static List<ScreenBox> Find(PixelImage image, Size size) => Geometry(image, size);

    /// <summary>
    /// Lines, paragraphs and icons as a person reads them, in place of what the gaps between
    /// pixels suggested. <paramref name="windows"/> keep a line in one from running on into the next.
    /// </summary>
    public static Task<List<ScreenBox>> Read(IReadOnlyList<ScreenBox> boxes, PixelImage image, Size size, IReadOnlyList<Rect>? windows = null)
    {
        // The reader waits for the text reader, so it works on a thread of its own, one at a time.
        return Task.Run(() =>
        {
            lock (ReaderLock) return Reading.Refine(boxes, image, size, windows ?? []);
        });
    }

    /// <summary>Loads the reader ahead of the first capture. After an install that can take half a minute.</summary>
    public static void WarmUp()
    {
        Task.Run(() =>
        {
            lock (ReaderLock)
            {
                var blank = new PixelImage(256, 64, new byte[256 * 64 * 4]);
                Reading.Refine([], blank, new Size(256, 64), []);
            }
        });
    }

    static readonly object ReaderLock = new();

    static List<ScreenBox> Geometry(PixelImage image, Size size)
    {
        // Read at two pixels to a point when the picture has them: halved first, a divider
        // one pixel wide fades into what is beside it.
        var scale = image.Width >= (int)size.Width * 2 ? 2 : 1;
        int width = (int)size.Width * scale, height = (int)size.Height * scale;
        if (!(width > 2 * scale && height > 2 * scale)) return [];
        var rgba = width == image.Width && height == image.Height ? image.Pixels : image.RgbaBytes(width, height, Quality.High);
        return FindIn(rgba, width, height, scale);
    }

    /// <summary>
    /// <paramref name="rgba"/> is four bytes a pixel, rows from the top, <paramref name="scale"/> pixels to a point. The boxes
    /// are in points, counted from the top left.
    /// </summary>
    static List<ScreenBox> FindIn(byte[] rgba, int pixelsWide, int pixelsHigh, int scale)
    {
        if (rgba.Length < pixelsWide * pixelsHigh * 4) return [];
        int width = pixelsWide / scale, height = pixelsHigh / scale;
        var count = width * height;
        var (photos, grain) = Pictures.Find(rgba, pixelsWide, pixelsHigh, scale);
        // Whether each point differs from the one to its left, and from the one above it:
        // true when any of its pixels differs from the pixel before.
        var left = new bool[count];
        var above = new bool[count];
        bool differ(int a, int b, int edge) =>
            Math.Abs(rgba[a * 4] - rgba[b * 4]) > edge
                || Math.Abs(rgba[a * 4 + 1] - rgba[b * 4 + 1]) > edge
                || Math.Abs(rgba[a * 4 + 2] - rgba[b * 4 + 2]) > edge;
        for (var y = 0; y < height; y++)
        {
            var textured = grain.Where(g => g.MinY <= y && g.MaxY > y).ToList();
            for (var x = 0; x < width; x++)
            {
                var threshold = textured.Any(g => g.MinX <= x && g.MaxX > x) ? 12 : Edge;
                var i = y * width + x;
                left[i] = x == 0;
                above[i] = y == 0;
                for (var row = y * scale; row < (y + 1) * scale; row++)
                {
                    for (var column = x * scale; column < (x + 1) * scale; column++)
                    {
                        var at = row * pixelsWide + column;
                        if (!left[i] && column > 0 && differ(at, at - 1, threshold)) left[i] = true;
                        if (!above[i] && row > 0 && differ(at, at - pixelsWide, threshold)) above[i] = true;
                    }
                }
            }
        }
        var pictures = photos;
        var rings = Outlines(left, above, width, height, pictures, (x, y) =>
        {
            var at = (Math.Min(Math.Max(y, 0), height - 1) * scale * pixelsWide + Math.Min(Math.Max(x, 0), width - 1) * scale) * 4;
            return rgba[at] + rgba[at + 1] + rgba[at + 2];
        });
        var (flats, firm) = Surfaces(left, above, width, height);
        pictures = pictures.SelectMany(p => InFront(p, firm, left, above, width)).ToList();
        foreach (var surface in flats)
        {
            if (Artwork(surface.Rect, left, above, width, height) is Rect art && !pictures.Any(p => p.Intersects(art))) pictures.Add(art);
        }
        // Skip soft margins running partway into a picture and bands inside it.
        var surfaces = flats.Concat(rings)
            .Where(surface => !pictures.Any(picture =>
                (!firm.Contains(surface.Rect) && Straddles(surface.Rect, picture)) || IsBackdrop(surface.Rect, picture)))
            .ToList();
        var (writing, rows) = Detail(left, above, width, height, surfaces.Select(s => s.Rect).ToList(), pictures);
        var (content, icons) = TextBlocks.Find(writing, width, height, rgba, scale, surfaces.Select(s => s.Rect).ToList());
        // Detail that straddles the edge of a pane or a card is two things run together.
        var holders = surfaces.Where(s => s.Rect.Width >= 80 && s.Rect.Height >= 40).ToList();
        var whole = content.Where(piece =>
        {
            if (!holders.Any(h => Straddles(piece.Rect, h.Rect))) return true;
            // A foreground dialog may overlap a pane behind it. Keep the text
            // when its margins agree with the dialog on both sides.
            return holders.Any(h => h.Rect.Contains(piece.Rect) && piece.Rect.Width > h.Rect.Width * 0.8
                && Math.Abs(piece.Rect.MidX - h.Rect.MidX) < 20 && piece.Rect.Height >= 48);
        }).ToList();
        // A frame holding a picture and next to nothing else, such as a photo with a plain
        // backdrop, is seen as one picture.
        Rgb color(int x, int y)
        {
            var at = (y * scale * pixelsWide + x * scale) * 4;
            return new Rgb(rgba[at], rgba[at + 1], rgba[at + 2]);
        }
        var edges = new bool[count];
        for (var i = 0; i < count; i++) edges[i] = left[i] || above[i];
        var frames = surfaces.Select(s => s.Rect).Where(card =>
        {
            // A surface as large as the picture is the page, not a frame.
            if (!(card.Width * card.Height < (double)(width * height) / 2)) return false;
            var inside = card.Inset(2, 2);
            // Cells, or several photos, make it a table or a panel however full it is.
            if (pictures.Count(p => inside.Contains(p)) > 1
                || surfaces.Any(s => inside.Contains(s.Rect) && s.Rect.Width >= 40 && s.Rect.Height >= 16)) return false;
            if (IsFrame(card, pictures, writing, width)) return true;
            var backdrop = color((int)card.MidX, (int)card.MinY + 3);
            return Groups.IsOnePicture(card, edges, width, (x, y) => Rgb.Apart(color(x, y), backdrop) <= 8);
        }).ToList();
        var seen = icons.Concat(frames)
            .Concat(pictures.Where(picture => !frames.Any(f => f.Inset(-3, -3).Contains(picture)))).ToList();
        var apart = whole.Where(piece =>
            !frames.Any(f => f.Contains(piece.Rect)) && !icons.Any(i => i.Intersects(piece.Rect))).ToList();
        var loose = surfaces.Where(surface =>
            !frames.Any(f => IsBackdrop(surface.Rect, f)) && !icons.Any(i => i.Contains(surface.Rect))).ToList();
        var posts = rows.Where(row => !seen.Any(s => s.Intersects(row) && !row.Contains(s))).ToList();
        var captions = seen.SelectMany(s => Pictures.Caption(s, rgba, pixelsWide, scale)).ToList();
        var within = apart.Where(piece =>
            !posts.Any(p => p.MinY == 0 && piece.Rect.MinY < p.MaxY && piece.Rect.MaxY > p.MaxY + 10)).ToList();
        var groups = Groups.Find(writing, loose.Select(l => l.Rect).ToList(), seen, width, height);
        var boxes = Distinct(captions
            .Concat(seen.Select(s => new ScreenBox(s, ScreenBox.Kinds.Picture)))
            .Concat(loose).Concat(within)
            .Concat(posts.Select(p => new ScreenBox(p, ScreenBox.Kinds.Surface)))
            .Concat(groups.Select(g => new ScreenBox(g, ScreenBox.Kinds.Group))).ToList());
        // Whether letters go on right beside a box, so it is cut out of a word.
        bool isMidWord(Rect rect)
        {
            var wholeRows = new IntRange(Math.Max(0, (int)rect.MinY), Math.Min(height, (int)rect.MaxY));
            foreach (var side in new[] { new IntRange((int)rect.MinX - 4, (int)rect.MinX - 1), new IntRange((int)rect.MaxX + 1, (int)rect.MaxX + 4) })
            {
                if (!side.Clamped(new IntRange(0, width)).Values().Any(x => wholeRows.Values().Any(r => writing[r * width + x]))) return false;
            }
            return true;
        }
        var result = new List<ScreenBox>();
        foreach (var box in boxes)
        {
            if (box.IsDetail || box.Kind == ScreenBox.Kinds.Group) { result.Add(box); continue; }
            // Very short strips of solid ink are often the outline of an underlined word.
            if (box.Kind == ScreenBox.Kinds.Surface && box.Rect.Height <= 18 && box.Rect.Width > box.Rect.Height * 2)
            {
                if (!isMidWord(box.Rect)) result.Add(new ScreenBox(box.Rect, ScreenBox.Kinds.Label));
                continue;
            }
            var fitted = box;
            fitted.CornerRadius = CornerRadius(box.Rect, left, above, width);
            result.Add(fitted);
        }
        return result;
    }

    /// <summary>
    /// A logo or illustration can sit across the top of a card. Trace the break
    /// in the border in both directions before clearing that edge from the text.
    /// </summary>
    static Rect? Artwork(Rect frame, bool[] left, bool[] above, int width, int height)
    {
        int y = (int)frame.MinY, x = (int)frame.MinX, end = (int)frame.MaxX;
        if (!(y > 32 && frame.Width >= 120 && frame.Height >= 48)) return null;
        var edge = new List<int>();
        for (var i = x; i < end; i++) if (above[y * width + i]) edge.Add(i);
        if (edge.Count == 0) return null;
        int first = edge[0], last = edge[^1];
        if (!(first - x < 12 && end - last < 12)) return null;
        // Detail inside the illustration can cross the same scan line.
        var gaps = new List<(int From, int To)>();
        for (var i = 0; i + 1 < edge.Count; i++) if (edge[i + 1] - edge[i] > 2) gaps.Add((edge[i], edge[i + 1]));
        if (gaps.Count == 0) return null;
        int start = gaps[0].From, stop = gaps[^1].To;
        if (!(stop - start >= 48 && start > x + 8 && stop < end - 8)) return null;
        var reach = stop - start;
        var span = new IntRange(Math.Max(x + 2, start - reach / 5), Math.Min(end - 2, stop + reach / 5));
        bool ink(int row) => span.Values().Any(c => left[row * width + c] || above[row * width + c]);
        int top = y, bottom = y;
        while (top > 1 && y - top < reach && ink(top - 1)) top -= 1;
        while (bottom + 1 < height && bottom - y < reach && ink(bottom + 1)) bottom += 1;
        if (!(Math.Min(y - top, bottom - y) > reach / 4 && Math.Max(y - top, bottom - y) < reach)) return null;
        // The illustration can be wider than its intersection with the card.
        // Follow connected ink out to the first clear column, ignoring the border.
        bool crosses(int column)
        {
            for (var row = top; row <= bottom; row++)
            {
                if (Math.Abs(row - y) > 2 && (left[row * width + column] || above[row * width + column])) return true;
            }
            return false;
        }
        int lo = start, hi = stop;
        while (lo > x + 1 && crosses(lo - 1)) lo -= 1;
        while (hi + 1 < end && crosses(hi + 1)) hi += 1;
        if (!(hi - lo <= reach * 2)) return null;
        return new Rect(lo, top, hi - lo, bottom - top);
    }

    /// <summary>
    /// Scan diagonally in from each corner until the first edge. On a circular
    /// arc, the smallest x + y is (2 - √2) times the radius. A stray shadow or
    /// overlapping badge can spoil one corner without changing the other three.
    /// </summary>
    static double? CornerRadius(Rect rect, bool[] left, bool[] above, int width)
    {
        var half = Math.Min(rect.Width, rect.Height) / 2;
        var diagonal = 2 - Math.Sqrt(2);
        var reach = (int)Math.Ceiling(Math.Min(half, 128) * diagonal) + 2;
        var height = left.Length / width;
        double? first(int x, int y, int dx, int dy)
        {
            for (var distance = 0; distance <= reach; distance++)
            {
                for (var step = 0; step <= distance; step++)
                {
                    int u = x + step * dx, v = y + (distance - step) * dy;
                    if (!(u > 0 && u < width && v > 0 && v < height)) continue;
                    var i = v * width + u;
                    if (left[i] || above[i]) return distance / diagonal;
                }
            }
            return null;
        }
        int x = (int)rect.MinX, y = (int)rect.MinY, right = (int)rect.MaxX, bottom = (int)rect.MaxY;
        var samples = new[] { first(x, y, 1, 1), first(right, y, -1, 1), first(x, bottom, 1, -1), first(right, bottom, -1, -1) }
            .OfType<double>().OrderBy(s => s).ToList();
        if (samples.Count < 3) return null;
        var middle = samples[samples.Count / 2];
        var close = samples.Where(s => Math.Abs(s - middle) <= Math.Max(3.5, middle * 0.15)).ToList();
        if (!(close.Count >= 3 && middle <= half + 4)) return null;
        var radius = (close.Sum() / close.Count).Rounded();
        if (radius <= 2) return 0;
        var fitted = radius >= half - 2 ? half : radius;
        // A tilted frame can have similar diagonal insets but misses the arcs.
        if (!(fitted <= 5 || FollowsCorners(rect, fitted, left, above, width))) return null;
        return fitted;
    }

    /// <summary>
    /// Sample the four arcs of a rounded rectangle. A border needs a consistent
    /// edge with clear space just outside it, or it may be a ring inside a logo.
    /// </summary>
    static bool FollowsCorners(Rect rect, double radius, bool[] left, bool[] above, int width)
    {
        var height = left.Length / width;
        bool edge(int x, int y) => x > 0 && x < width && y > 0 && y < height && (left[y * width + x] || above[y * width + x]);
        int matched = 0, outside = 0;
        foreach (var dx in new[] { -1.0, 1.0 })
        {
            foreach (var dy in new[] { -1.0, 1.0 })
            {
                var centreX = rect.MidX + dx * (rect.Width / 2 - radius);
                var centreY = rect.MidY + dy * (rect.Height / 2 - radius);
                for (var step = 0; step < 6; step++)
                {
                    var angle = (step + 0.5) * Math.PI / 12;
                    double u = Math.Cos(angle) * dx, v = Math.Sin(angle) * dy;
                    int x = (int)(centreX + u * radius).Rounded(), y = (int)(centreY + v * radius).Rounded();
                    var matches = false;
                    for (var row = y - 1; row <= y + 1 && !matches; row++)
                    {
                        for (var column = x - 1; column <= x + 1; column++) if (edge(column, row)) { matches = true; break; }
                    }
                    if (matches) matched += 1;
                    for (var distance = 3; distance <= 6; distance++)
                    {
                        var r = radius + distance;
                        if (edge((int)(centreX + u * r).Rounded(), (int)(centreY + v * r).Rounded())) { outside += 1; break; }
                    }
                }
            }
        }
        return matched >= (radius < 12 ? 21 : 23) && outside <= 6;
    }

    /// <summary>
    /// Smooth bands in a thumbnail can be smaller than a button. A control on a picture
    /// leaves room around it and covers only a small part of the picture.
    /// </summary>
    static bool IsBackdrop(Rect box, Rect picture)
    {
        if (!picture.Inset(-3, -3).Contains(box)) return false;
        var button = box.Height >= 24 && box.Height <= 56 && box.Width <= picture.Width * 0.45
            && picture.Height >= box.Height * 6 && box.Width <= box.Height * 7;
        return (!button && box.Width > 220) || box.Height > 90
            || box.Width >= picture.Width * 0.85 || box.Height >= picture.Height * 0.85
            || box.Width * box.Height > picture.Width * picture.Height / 4;
    }

    static bool IsFrame(Rect surface, List<Rect> pictures, bool[] writing, int width)
    {
        var room = surface.Inset(-3, -3);
        var held = pictures.Where(p => room.Contains(p)).Aggregate(0.0, (sum, p) => sum + p.Width * p.Height);
        var area = surface.Width * surface.Height;
        if (!(held > 0 && area <= held * 6)) return false;
        var marks = 0;
        for (var y = (int)surface.MinY; y < (int)surface.MaxY; y++)
        {
            for (var x = (int)surface.MinX; x < (int)surface.MaxX; x++) if (writing[y * width + x]) marks += 1;
        }
        return marks < area * 0.007;
    }

    static bool Straddles(Rect piece, Rect surface)
    {
        var shared = piece.Intersection(surface);
        return !shared.IsNull && shared.Width > 8 && shared.Height > 8
            && !surface.Inset(-3, -3).Contains(piece) && !piece.Inset(-3, -3).Contains(surface);
    }

    // MARK: Surfaces

    struct Bounds
    {
        public int MinX, MinY, MaxX, MaxY, Size;
    }

    /// <summary>
    /// The flat parts whose outline is mostly their own, which makes them a rectangle and not
    /// the gap between other things.
    /// <c>firm</c> are those with nearly all of their outline, so they are whole and in front.
    /// </summary>
    static (List<ScreenBox> All, List<Rect> Firm) Surfaces(bool[] left, bool[] above, int width, int height)
    {
        var count = width * height;
        var parent = new int[count];
        int root(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }
        for (var i = 0; i < count; i++)
        {
            var x = i % width;
            parent[i] = i;
            if (x > 0 && !left[i]) parent[i] = root(i - 1);
            if (i >= width && !above[i])
            {
                int up = root(i - width), here = root(i);
                if (up != here) parent[Math.Max(up, here)] = Math.Min(up, here);
            }
        }

        var bounds = new Dictionary<int, Bounds>();
        // Runs of one root are common, so the last one looked up is kept at hand.
        var lastRoot = -1;
        var lastBox = new Bounds();
        for (var i = 0; i < count; i++)
        {
            int r = root(i), x = i % width, y = i / width;
            if (r != lastRoot)
            {
                if (lastRoot >= 0) bounds[lastRoot] = lastBox;
                lastRoot = r;
                lastBox = bounds.TryGetValue(r, out var known) ? known : new Bounds { MinX = x, MinY = y, MaxX = x, MaxY = y, Size = 0 };
            }
            lastBox = new Bounds
            {
                MinX = Math.Min(lastBox.MinX, x), MinY = Math.Min(lastBox.MinY, y),
                MaxX = Math.Max(lastBox.MaxX, x), MaxY = Math.Max(lastBox.MaxY, y), Size = lastBox.Size + 1,
            };
        }
        bounds[lastRoot] = lastBox;

        var firm = new List<Rect>();
        var all = new List<ScreenBox>();
        foreach (var (r, box) in bounds.OrderBy(b => b.Key).Select(b => (b.Key, b.Value)).ToList())
        {
            int w = box.MaxX - box.MinX + 1, h = box.MaxY - box.MinY + 1;
            // A small shape that fills little of its own box is a letter, not a button.
            if (!(w >= 22 && h >= 14 && box.Size >= 120 && (Math.Max(w, h) >= 90 || box.Size * 2 >= w * h))) continue;
            // The outline one pixel in, so a corner's soft edge does not count against it.
            int own = 0, seen = 0;
            for (var x = box.MinX; x <= box.MaxX; x += 2)
            {
                seen += 2;
                if (root((box.MinY + 1) * width + x) == r) own += 1;
                if (root((box.MaxY - 1) * width + x) == r) own += 1;
            }
            for (var y = box.MinY; y <= box.MaxY; y += 2)
            {
                seen += 2;
                if (root(y * width + box.MinX + 1) == r) own += 1;
                if (root(y * width + box.MaxX - 1) == r) own += 1;
            }
            // A small one with much writing on it needs a clear outline, or it is a letter.
            if (!(own * 2 >= seen && (Math.Max(w, h) >= 90 || box.Size * 4 >= w * h * 3 || own * 8 >= seen * 7))) continue;
            var rect = new Rect(box.MinX, box.MinY, w, h);
            if (w >= 160 && h >= 80 && own * 10 >= seen * 9) firm.Add(rect);
            all.Add(new ScreenBox(rect, ScreenBox.Kinds.Surface));
        }
        return (all, firm);
    }

    /// <summary>
    /// The parts of a photo that show beside a dialog lying over it. With part of the gap
    /// between two photos covered, the two would be taken for one.
    /// </summary>
    static List<Rect> InFront(Rect picture, List<Rect> firm, bool[] left, bool[] above, int width)
    {
        var front = firm.Where(f => Straddles(f, picture) && !picture.Contains(f)).Select(f => (Rect?)f).FirstOrDefault();
        if (front is not Rect over0) return [picture];
        var over = picture.Intersection(over0);
        var beside = new[]
        {
            new Rect(picture.MinX, picture.MinY, picture.Width, over.MinY - picture.MinY),
            new Rect(picture.MinX, over.MaxY, picture.Width, picture.MaxY - over.MaxY),
            new Rect(picture.MinX, picture.MinY, over.MinX - picture.MinX, picture.Height),
            new Rect(over.MaxX, picture.MinY, picture.MaxX - over.MaxX, picture.Height),
        }.Where(r => r.Width >= 24 && r.Height >= 24).ToList();
        if (beside.FirstMax((a, b) => a.Width * a.Height < b.Width * b.Height) is not Rect clear) return [];
        // Columns with no edge at all for a few points part it, as between two photos.
        var parts = new List<IntRange>();
        int? start = null;
        var blank = 0;
        var rows = new IntRange((int)clear.MinY + 2, (int)clear.MaxY - 2);
        for (var x = (int)clear.MinX; x < (int)clear.MaxX; x++)
        {
            var plain = !rows.Values().Any(r => left[r * width + x] || above[r * width + x]);
            blank = plain ? blank + 1 : 0;
            if (!plain && start == null) start = x;
            if (blank == 3 && start is int from) { parts.Add(new(from, x - 2)); start = null; }
        }
        if (start is int rest) parts.Add(new(rest, (int)clear.MaxX));
        parts.RemoveAll(p => p.Count < 24);
        if (parts.Count <= 1) return [clear];
        return parts.Select(x =>
        {
            // Each runs on as far as nothing covers it.
            var covered = over.MinX < x.Upper && over.MaxX > x.Lower;
            return new Rect(x.Lower, covered ? clear.MinY : picture.MinY, x.Count, covered ? clear.Height : picture.Height);
        }).ToList();
    }

    // MARK: Outlines

    /// <summary>
    /// Closed rings of edge, such as a faint capsule button whose soft corners let its fill
    /// run into the page.
    /// </summary>
    static List<ScreenBox> Outlines(bool[] left, bool[] above, int width, int height, List<Rect> pictures, Func<int, int, int> light)
    {
        var seen = new bool[width * height];
        var found = new List<ScreenBox>();
        // The picture's own border counts as an edge, so the first row and column are skipped.
        bool isEdge(int x, int y) => x > 0 && y > 0 && (left[y * width + x] || above[y * width + x]);
        for (var first = 0; first < width * height; first++)
        {
            if (seen[first] || !isEdge(first % width, first / width)) continue;
            seen[first] = true;
            var pixels = new List<int> { first };
            int minX = first % width, minY = first / width, maxX = minX, maxY = minY;
            var next = 0;
            while (next < pixels.Count)
            {
                int x = pixels[next] % width, y = pixels[next] / width;
                next += 1;
                (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                for (var ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, height - 1); ny++)
                {
                    for (var nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, width - 1); nx++)
                    {
                        if (!seen[ny * width + nx] && isEdge(nx, ny))
                        {
                            seen[ny * width + nx] = true;
                            pixels.Add(ny * width + nx);
                        }
                    }
                }
            }
            // An edge lies between two pixels and is marked on the later one.
            int w = maxX - minX, h = maxY - minY;
            if (!(w >= 20 && h >= 16 && pixels.Count >= w + h)) continue;
            // A continuous edge around a photo can be tilted or round. Take its
            // outside bounds even when few pixels run along the sides of that box.
            var bounds = new Rect(minX, minY, w, h);
            var i = pictures.FindIndex(photo =>
                bounds.Inset(2, 2).Contains(photo)
                    && Math.Abs(bounds.MidX - photo.MidX) <= bounds.Width / 10
                    && Math.Abs(bounds.MidY - photo.MidY) <= bounds.Height / 10
                    && bounds.Width <= photo.Width * 1.6 && bounds.Height <= photo.Height * 1.6);
            if (i >= 0)
            {
                pictures[i] = bounds;
                continue;
            }
            // Round buttons and short pills have too little straight border.
            if (h >= 16 && h <= 256 && w >= h - 2 && w <= (h < 30 ? 12 : 3) * h && pixels.Count <= 8 * (w + h)
                && FollowsCorners(bounds, Math.Min(bounds.Width, bounds.Height) / 2, left, above, width))
            {
                found.Add(new ScreenBox(bounds, ScreenBox.Kinds.Surface));
                continue;
            }
            if (w < 28) continue;
            // A border is thin: a few points inside it is as light as outside. A letter is
            // solid ink, which is not.
            int midX = (minX + maxX) / 2, midY = (minY + maxY) / 2;
            var thin = new[]
            {
                (light(minX + 4, midY), light(minX - 3, midY)), (light(maxX - 4, midY), light(maxX + 3, midY)),
                (light(midX, minY + 4), light(midX, minY - 3)), (light(midX, maxY - 4), light(midX, maxY + 3)),
            }.Count(p => Math.Abs(p.Item1 - p.Item2) <= 120);
            // Upright strokes can leave two opposite gaps, as in a capital H.
            if (thin < (w < h ? 3 : 2)) continue;
            // How much of its own box it runs along.
            var top = new HashSet<int>();
            var bottom = new HashSet<int>();
            var leading = new HashSet<int>();
            var trailing = new HashSet<int>();
            foreach (var pixel in pixels)
            {
                int x = pixel % width, y = pixel / width;
                if (y <= minY + 1) top.Add(x);
                if (y >= maxY - 1) bottom.Add(x);
                if (x <= minX + 1) leading.Add(y);
                if (x >= maxX - 1) trailing.Add(y);
            }
            if (!((top.Count + bottom.Count + leading.Count + trailing.Count) * 20 >= (w + h) * 2 * 11)) continue;
            found.Add(new ScreenBox(bounds, ScreenBox.Kinds.Surface));
        }
        return found;
    }

    // MARK: Detail

    /// <summary>
    /// The edges that belong to letters, icons and pictures: those of rules and of the
    /// frames of surfaces are left out, or they would join everything inside a frame.
    /// </summary>
    static (bool[] Writing, List<Rect> Rows) Detail(
        bool[] left, bool[] above, int width, int height, List<Rect> frames, List<Rect> pictures)
    {
        var detail = new bool[width * height];
        var rules = new Dictionary<IntRange, List<int>>();
        void keepShortRuns(bool[] edges, bool horizontal, int lines, int length, Func<int, int, int> index)
        {
            for (var line = 0; line < lines; line++)
            {
                var start = 0;
                for (var position = 0; position <= length; position++)
                {
                    if (position < length && edges[index(line, position)]) continue;
                    if (position - start < Rule)
                    {
                        for (var p = start; p < position; p++) detail[index(line, p)] = true;
                    }
                    else if (horizontal)
                    {
                        var key = new IntRange(start, position);
                        if (!rules.TryGetValue(key, out var heights)) rules[key] = heights = [];
                        heights.Add(line + 1);
                    }
                    start = position + 1;
                }
            }
        }
        // The picture's own border counts as an edge, so the first row and column are skipped.
        keepShortRuns(above, true, height - 1, width, (line, position) => (line + 1) * width + position);
        keepShortRuns(left, false, width - 1, height, (line, position) => position * width + line + 1);

        void clear(int x, int y, int w, int h)
        {
            for (var row = Math.Max(y, 0); row < Math.Max(Math.Min(y + h, height), Math.Max(y, 0)); row++)
            {
                for (var column = Math.Max(x, 0); column < Math.Max(Math.Min(x + w, width), Math.Max(x, 0)); column++) detail[row * width + column] = false;
            }
        }
        // What is in a picture is the picture's own, not writing to be read.
        foreach (var picture in pictures)
        {
            clear((int)picture.MinX - 1, (int)picture.MinY - 1, (int)picture.Width + 3, (int)picture.Height + 3);
        }
        foreach (var frame in frames)
        {
            int x = (int)frame.MinX, y = (int)frame.MinY, w = (int)frame.Width, h = (int)frame.Height;
            // The sides, and the corners, where a rounded frame is no straight line.
            clear(x - 1, y - 1, w + 3, 3);
            clear(x - 1, y + h - 1, w + 3, 3);
            clear(x - 1, y - 1, 3, h + 3);
            clear(x + w - 1, y - 1, 3, h + 3);
            var corner = Math.Min(11, Math.Min(w / 4, h / 4));
            foreach (var cornerX in new[] { x, x + w - corner })
            {
                foreach (var cornerY in new[] { y, y + h - corner }) clear(cornerX, cornerY, corner, corner);
            }
        }
        var dividers = rules.Select(r => new Divider(r.Key, r.Value))
            .OrderBy(d => d.Span.Lower).ThenBy(d => d.Span.Upper).ToList();
        var panels = RowsBetween(dividers, width);
        panels.AddRange(OpenPanels(dividers, left, width, height));
        if (!panels.Any(p => p.MinY == 0) && Header(detail, width, height) is Rect header)
        {
            panels.Add(header);
        }
        return (detail, panels);
    }

    /// <summary>Rules with the same two ends, and how far down each one is, from the top.</summary>
    sealed record Divider(IntRange Span, List<int> Heights);

    /// <summary>
    /// A borderless toolbar has an isolated first row of controls across the screen.
    /// Use the top padding again below the row, stopping before any page content.
    /// </summary>
    static Rect? Header(bool[] detail, int width, int height)
    {
        if (!(width >= 480 && height >= 120)) return null;
        bool blank(int y)
        {
            for (var x = y * width; x < (y + 1) * width; x++) if (detail[x]) return false;
            return true;
        }
        int? start = null;
        for (var y = 0; y < 26; y++) if (!blank(y)) { start = y; break; }
        if (start is not int s || s < 6) return null;
        int? found = null;
        for (var y = s + 12; y < 90; y++)
        {
            var allBlank = true;
            for (var k = y; k < y + 12; k++) if (!blank(k)) { allBlank = false; break; }
            if (allBlank) { found = y; break; }
        }
        if (found is not int bottom || !(s + bottom >= 36 && s + bottom <= 96)) return null;
        var fifth = width / 5;
        var occupied = new List<int>();
        for (var section = 0; section < 5; section++)
        {
            for (var y = s; y < bottom; y++)
            {
                var x = y * width + section * fifth;
                var any = false;
                for (var k = x; k < x + fifth; k++) if (detail[k]) { any = true; break; }
                if (any) { occupied.Add(section); break; }
            }
        }
        if (!(occupied.Count > 0 && occupied[0] == 0 && occupied[^1] == 4 && occupied.Count >= 3)) return null;
        int? firstInk = null;
        for (var y = bottom; y < bottom + s; y++) if (!blank(y)) { firstInk = y; break; }
        var end = firstInk ?? bottom + s;
        return new Rect(0, 0, width, end);
    }

    /// <summary>
    /// A card can run into a toolbar above it, or be cut off by a footer.
    /// Follow both sides from the intact edge. Never extend under the footer.
    /// </summary>
    static List<Rect> OpenPanels(List<Divider> dividers, bool[] left, int width, int height)
    {
        var bars = dividers.Where(d => d.Span.Count >= width * 4 / 5).SelectMany(d => d.Heights).ToList();
        var headers = new List<(int X, int Y)>();
        foreach (var divider in dividers)
        {
            if (!(divider.Span.Count >= width / 3)) continue;
            var y = divider.Heights.Where(h => h >= 28 && h <= 96).Select(h => (int?)h).FirstOrDefault();
            if (y is int found) headers.Add((divider.Span.Lower, found));
        }
        var result = new List<Rect>();
        bool sides(int x, int right, int top, int bottom)
        {
            if (!(bottom - top >= 48 && bottom - top <= 360)) return false;
            bool edge(int px, int y)
            {
                var i = y * width + px;
                for (var k = i - 6; k <= i + 6; k++) if (left[k]) return true;
                return false;
            }
            for (var y = top + 7; y < bottom - 7; y++)
            {
                if (!(edge(x, y) && edge(right, y))) return false;
            }
            return true;
        }
        foreach (var divider in dividers)
        {
            var span = divider.Span;
            var x = span.Lower;
            if (!(span.Count <= width / 2 && x > 6 && span.Upper < width - 6)) continue;
            foreach (var edge in divider.Heights)
            {
                var below = bars.Where(b => b > edge).ToList();
                if (below.Count > 0 && sides(x, span.Upper, edge, below.Min()))
                {
                    result.Add(new Rect(x, edge, span.Count, below.Min() - edge));
                }
                // Follow the header's break even if an ornament continues the bottom edge.
                foreach (var corner in headers)
                {
                    if (Math.Abs(corner.X - span.Upper) <= span.Count / 4 && corner.X < width - 6 && sides(x, corner.X, corner.Y, edge))
                    {
                        result.Add(new Rect(x, corner.Y, corner.X - x, edge - corner.Y));
                        result.Add(new Rect(0, 0, width, corner.Y));
                    }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// A feed with no card backgrounds still has repeated dividers with the same ends.
    /// A page-wide header can close the first row. Skip the two sides of a single rule.
    /// </summary>
    static List<Rect> RowsBetween(List<Divider> dividers, int width)
    {
        var headers = dividers.Where(d => d.Span.Count >= width * 4 / 5).ToList();
        var rows = new List<Rect>();
        var tops = headers.SelectMany(h => h.Heights).Where(h => h >= 32 && h <= 84).ToList();
        if (tops.Count > 0) rows.Add(new Rect(0, 0, width, tops.Min()));
        foreach (var divider in dividers)
        {
            var span = divider.Span;
            var edges = divider.Heights;
            if (edges.Count == 0) continue;
            var wide = false;
            for (var i = 0; i + 1 < edges.Count; i++) if (edges[i + 1] - edges[i] >= 80) { wide = true; break; }
            if (!wide) continue;
            var first = edges[0];
            var above = headers.Where(h => h.Span.Contains(span))
                .Select(h => h.Heights.Where(v => v < first).Select(v => (int?)v).LastOrDefault())
                .OfType<int>().ToList();
            int? top = above.Count > 0 ? above.Max() : null;
            foreach (var bottom in edges)
            {
                if (top is int t && bottom - t >= 80) rows.Add(new Rect(span.Lower, t, span.Count, bottom - t));
                top = bottom;
            }
        }
        return rows;
    }

    // MARK: Tidying

    /// <summary>
    /// One box for each spot: where two have every side within a few points, the surface
    /// stays, or else the larger.
    /// </summary>
    static List<ScreenBox> Distinct(List<ScreenBox> boxes)
    {
        static int rank(ScreenBox.Kinds kind) => kind switch
        {
            ScreenBox.Kinds.Picture => 0, ScreenBox.Kinds.Surface => 1, ScreenBox.Kinds.Label => 2, ScreenBox.Kinds.Content => 3, _ => 4,
        };
        var ordered = boxes.OrderBy(b => rank(b.Kind)).ThenByDescending(b => b.Rect.Width * b.Rect.Height).ToList();
        var kept = new List<ScreenBox>();
        var byTop = new Dictionary<int, List<Rect>>();
        foreach (var box in ordered)
        {
            var top = (int)box.Rect.MinY / 8;
            var twin = false;
            for (var key = top - 1; key <= top + 1 && !twin; key++)
            {
                twin = byTop.TryGetValue(key, out var rects) && rects.Any(r => r.IsClose(box.Rect, 4));
            }
            if (twin) continue;
            kept.Add(box);
            if (!byTop.TryGetValue(top, out var list)) byTop[top] = list = [];
            list.Add(box.Rect);
        }
        return kept;
    }
}
