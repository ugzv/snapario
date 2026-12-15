namespace Snapario.Core;

/// <summary>
/// Finds things that belong together with no edge of their own, such as a photo with its
/// caption, a row of a list or a section of a page. People see these by the space around them:
/// what is inside a group sits closer together than the group does to its neighbours.
/// </summary>
internal static class Groups
{
    /// <summary>Blank narrower than this is between the words or the lines of one piece of writing.</summary>
    const int SmallestGap = 6;
    /// <summary>Gaps at least this share of the widest one part the same kind of thing.</summary>
    const double Alike = 0.62;

    /// <summary>
    /// <paramref name="writing"/> marks the points that belong to letters and icons. Cards, controls
    /// and pictures are each taken whole. The page and every card are read on their own.
    /// </summary>
    public static List<Rect> Find(bool[] writing, IReadOnlyList<Rect> cards, IReadOnlyList<Rect> pictures, int width, int height)
    {
        var page = new Rect(0, 0, width, height);
        var solids = cards.Concat(pictures).ToList();
        var holders = cards.Where(c => c.Width >= 120 && c.Height >= 60 && c.Width * c.Height < page.Width * page.Height * 0.92).ToList();
        var found = new Found();
        foreach (var holder in new[] { page }.Concat(holders))
        {
            // The frame itself is not in the group.
            var room = holder == page ? page : holder.Inset(3, 3);
            var inside = solids.Where(s => room.Contains(s) && s.Width * s.Height < holder.Width * holder.Height * 0.85).ToList();
            var map = new Map(writing, width, room, inside);
            map.Read(new Region(new(0, map.ContentEnd), new(0, map.Height)), found);
        }
        return found.InOrder.Select(r => r.Rect).ToList();
    }

    /// <summary>
    /// Whether a card holds one solid thing and nothing set apart from it, like a product shown
    /// on a plain tile. <paramref name="plain"/> is true where a point has the colour at the card's corner.
    /// </summary>
    public static bool IsOnePicture(Rect card, bool[] edges, int width, Func<int, int, bool> plain)
    {
        var room = card.Inset(4, 4);
        if (!(room.Width >= 56 && room.Height >= 56)) return false;
        if (new Map(edges, width, room, []).OnlyThing is not Rect thing
            || !(thing.Width >= 48 && thing.Height >= 48 && thing.Width * thing.Height * 8 >= card.Width * card.Height)) return false;
        // Writing and line drawings let most of the card show between their strokes.
        int shown = 0, seen = 0;
        for (var y = (int)thing.MinY; y < (int)thing.MaxY; y += 2)
        {
            for (var x = (int)thing.MinX; x < (int)thing.MaxX; x += 2)
            {
                seen += 1;
                if (plain(x, y)) shown += 1;
            }
        }
        return shown * 2 < seen;
    }

    /// <summary>Each group once, in the order they were found, so the same picture always reads the same.</summary>
    sealed class Found
    {
        readonly HashSet<Region> known = [];
        public List<Region> InOrder { get; } = [];

        /// <summary>False when it was found before.</summary>
        public bool Add(Region region)
        {
            if (!known.Add(region)) return false;
            InOrder.Add(region);
            return true;
        }
    }

    /// <summary>What is marked on one card.</summary>
    sealed class Map
    {
        public int Width { get; }
        public int Height { get; }
        readonly int left, top;
        readonly MarkCounts marks;

        public Map(bool[] writing, int pageWidth, Rect room, IReadOnlyList<Rect> solids)
        {
            (left, top) = ((int)room.MinX, (int)room.MinY);
            (Width, Height) = ((int)room.Width, (int)room.Height);
            var cells = new bool[Width * Height];
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++) cells[y * Width + x] = writing[(y + top) * pageWidth + x + left];
            }
            foreach (var solid in solids)
            {
                for (var y = (int)solid.MinY - top; y < (int)solid.MaxY - top; y++)
                {
                    for (var x = (int)solid.MinX - left; x < (int)solid.MaxX - left; x++) cells[y * Width + x] = true;
                }
            }
            marks = new MarkCounts(cells, Width, Height);
        }

        /// <summary>Where the content stops short of a scroll bar, which would stretch every group to it.</summary>
        public int ContentEnd
        {
            get
            {
                // Clear of the window's round corners.
                if (!(Height > 80)) return Width;
                var middle = new IntRange(20, Height - 20);
                var columns = Runs(new(0, Width), i => IsBlank(new(i, i + 1), middle));
                if (columns.Count <= 1) return Width;
                var bar = columns[^1];
                if (!(bar.Count <= 12 && Width - bar.Upper <= 12
                    && Runs(middle, i => IsBlank(bar, new(i, i + 1))).Count == 1)) return Width;
                return bar.Lower;
            }
        }

        /// <summary>What is in the card when nothing in it is set apart from the rest.</summary>
        public Rect? OnlyThing
        {
            get
            {
                // The card's own round corners reach a little way in.
                static List<IntRange> inner(List<IntRange> runs, int length) =>
                    runs.Where(r => r.Count > 16 || (r.Lower > 0 && r.Upper < length)).ToList();
                var columns = inner(Runs(new(0, Width), i => IsBlank(new(i, i + 1), new(0, Height))), Width);
                var rows = inner(Runs(new(0, Height), i => IsBlank(new(0, Width), new(i, i + 1))), Height);
                if (columns.Count != 1 || rows.Count != 1) return null;
                return new Region(columns[0], rows[0]).Rect.Offset(left, top);
            }
        }

        bool IsBlank(IntRange x, IntRange y) => marks.Count(x, y) == 0;

        /// <summary>The stretches that hold something, parted by at least <see cref="SmallestGap"/> of blank.</summary>
        static List<IntRange> Runs(IntRange range, Func<int, bool> isBlank)
        {
            var runs = new List<IntRange>();
            foreach (var i in range.Values())
            {
                if (isBlank(i)) continue;
                if (runs.Count > 0 && i - runs[^1].Upper < SmallestGap)
                {
                    runs[^1] = new(runs[^1].Lower, i + 1);
                }
                else
                {
                    runs.Add(new(i, i + 1));
                }
            }
            return runs;
        }

        /// <summary>The runs joined wherever the gap is small beside the widest one.</summary>
        static List<IntRange> Parts(List<IntRange> runs)
        {
            if (runs.Count < 2) return runs;
            var widest = 0;
            var first = true;
            for (var i = 0; i + 1 < runs.Count; i++)
            {
                var gap = runs[i + 1].Lower - runs[i].Upper;
                if (first || gap > widest) widest = gap;
                first = false;
            }
            var parts = new List<IntRange>();
            foreach (var run in runs)
            {
                if (parts.Count > 0 && (double)(run.Lower - parts[^1].Upper) < widest * Alike)
                {
                    parts[^1] = new(parts[^1].Lower, run.Upper);
                }
                else
                {
                    parts.Add(run);
                }
            }
            return parts;
        }

        /// <summary>A line before the first thing or after the last parts them from what is next to them.</summary>
        static List<IntRange> WithoutEndLines(List<IntRange> runs)
        {
            var first = runs.FindIndex(r => r.Count > 2);
            var last = runs.FindLastIndex(r => r.Count > 2);
            if (first < 0 || last < 0) return [];
            return runs.GetRange(first, last - first + 1);
        }

        /// <summary>
        /// Adds a part that holds several things, then looks into it. A grid reads both ways,
        /// as rows and as columns, so both are kept.
        /// </summary>
        public void Read(Region area, Found found)
        {
            var columns = WithoutEndLines(Runs(area.X, i => IsBlank(new(i, i + 1), area.Y)));
            var rows = WithoutEndLines(Runs(area.Y, i => IsBlank(area.X, new(i, i + 1))));
            if (columns.Count == 0 || rows.Count == 0 || !(columns.Count > 1 || rows.Count > 1)) return;
            var trimmed = new Region(new(columns[0].Lower, columns[^1].Upper), new(rows[0].Lower, rows[^1].Upper));
            if (!(trimmed.X.Count >= 40 && trimmed.Y.Count >= 22)) return;
            // An edge is marked on the later of two points, so it reaches one past the thing.
            var placed = new Region(new(trimmed.X.Lower + left, trimmed.X.Upper + left), new(trimmed.Y.Lower + top, trimmed.Y.Upper + top));
            if (!found.Add(placed)) return;
            if (rows.Count > 1)
            {
                foreach (var part in Parts(rows)) Read(new Region(trimmed.X, part), found);
            }
            if (columns.Count > 1)
            {
                foreach (var part in Parts(columns)) Read(new Region(part, trimmed.Y), found);
            }
        }
    }
}
