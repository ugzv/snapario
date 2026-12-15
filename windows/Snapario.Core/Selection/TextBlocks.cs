namespace Snapario.Core;

/// <summary>
/// Reads the layout of what is written on a picture the way a person does, by its blank
/// gaps: columns, then blocks of lines set close together, then lines, then words.
/// </summary>
internal static class TextBlocks
{
    /// <summary>Lines closer than this share of their height are one block, such as a paragraph.</summary>
    const double LineGap = 0.65;
    /// <summary>Blank this wide, between two parts each this wide, divides columns.</summary>
    const int ColumnGap = 24, ColumnWidth = 60;

    /// <summary>
    /// <paramref name="detail"/> marks the pixels that belong to letters, icons and pictures. Each root, and
    /// the picture itself, is read on its own.
    /// </summary>
    public static (List<ScreenBox> Text, List<Rect> Icons) Find(
        bool[] detail, int width, int height, byte[] rgba, int scale, IReadOnlyList<Rect> roots)
    {
        var page = new Page(detail, width, height, rgba, scale);
        var found = new List<ScreenBox>();
        var icons = new List<Rect>();
        var whole = new Rect(0, 0, width, height);
        foreach (var root in new[] { whole }.Concat(roots))
        {
            if (root != whole && (root.Height < 80 || root.Width < 160))
            {
                var rows = page.PairedRows(root);
                if (rows.Count > 0) found.AddRange(rows);
                else if (page.LeadingIcon(root) is Rect icon) icons.Add(icon);
                continue;
            }
            var inside = root.Inset(3, 3);
            var x0 = Math.Max((int)inside.MinX, 0);
            var y0 = Math.Max((int)inside.MinY, 0);
            page.Read(new Region(
                new(x0, Math.Max(Math.Min((int)inside.MaxX, width), x0)),
                new(y0, Math.Max(Math.Min((int)inside.MaxY, height), y0))),
                found, isRoot: true);
        }
        page.LocalLines(width, height, found);
        return (found, icons);
    }

    sealed class Page
    {
        readonly MarkCounts detail;
        readonly byte[] rgba;
        readonly int width;
        readonly int scale;
        /// <summary>
        /// The least blank that parts two things on a line. In a terminal a single space after a
        /// comma is wider than in a page, and two spaces are a column.
        /// </summary>
        int leastGap;

        public Page(bool[] detail, int width, int height, byte[] rgba, int scale)
        {
            this.rgba = rgba;
            this.width = width;
            this.scale = scale;
            this.detail = new MarkCounts(detail, width, height);
            if (LetterWidth(this, width, height) is double letter) leastGap = (int)(letter * 1.95);
        }

        int Count(IntRange x, IntRange y) => detail.Count(x, y);

        /// <summary>The stretches of <paramref name="range"/> that hold something.</summary>
        static List<IntRange> Runs(IntRange range, Func<int, bool> holds)
        {
            var runs = new List<IntRange>();
            int? start = null;
            foreach (var i in range.Values())
            {
                if (holds(i))
                {
                    start ??= i;
                }
                else if (start is int from)
                {
                    runs.Add(new(from, i));
                    start = null;
                }
            }
            if (start is int open) runs.Add(new(open, range.Upper));
            return runs;
        }

        List<IntRange> Rows(Region region) => Runs(region.Y, i => Count(region.X, new(i, i + 1)) > 0);

        /// <summary>
        /// The rows tall enough to be writing: slivers are what is left of an edge or the line
        /// under a tab.
        /// </summary>
        List<IntRange> Lines(Region region) => Rows(region).Where(r => r.Count >= 6).ToList();

        /// <summary>
        /// The lines of a paragraph nearly all reach its far side. Those of a list end where
        /// their words do, and each is a thing of its own.
        /// </summary>
        static bool IsList(List<double> widths)
        {
            if (widths.Count < 3) return false;
            var widest = widths.Max();
            return widths.Take(widths.Count - 1).Count(w => w < widest * 0.7) * 3 >= widths.Count - 1;
        }

        List<double> Widths(Region region) =>
            Lines(region).Select(l => Trimmed(new Region(region.X, l))).Where(t => t is not null).Select(t => (double)t!.Value.X.Count).ToList();

        List<IntRange> Columns(Region region) => Runs(region.X, i => Count(new(i, i + 1), region.Y) > 0);

        /// <summary>Stretches joined where the blank between them is under <paramref name="gap"/>.</summary>
        static List<IntRange> Joined(List<IntRange> runs, Func<IntRange, IntRange, int> gap)
        {
            var groups = new List<IntRange>();
            foreach (var run in runs)
            {
                if (groups.Count > 0 && run.Lower - groups[^1].Upper < gap(groups[^1], run))
                {
                    groups[^1] = new(groups[^1].Lower, run.Upper);
                }
                else
                {
                    groups.Add(run);
                }
            }
            return groups;
        }

        /// <summary>The region shrunk to what it holds.</summary>
        Region? Trimmed(Region region)
        {
            if (region.X.IsEmpty || region.Y.IsEmpty) return null;
            var rows = Rows(region);
            var columns = Columns(region);
            if (rows.Count == 0 || columns.Count == 0) return null;
            return new Region(new(columns[0].Lower, columns[^1].Upper), new(rows[0].Lower, rows[^1].Upper));
        }

        static void Add(Region region, List<ScreenBox> found, ScreenBox.Kinds kind = ScreenBox.Kinds.Content)
        {
            // An edge is marked on the later of two points, so it reaches one past the thing.
            int width = region.X.Count - 1, height = region.Y.Count - 1;
            if (!(Math.Min(width, height) >= 5 && Math.Max(width, height) >= 9)) return;
            found.Add(new ScreenBox(new Rect(region.X.Lower, region.Y.Lower, width, height), kind));
        }

        /// <summary>
        /// A short panel may hold two centred rows with independent actions.
        /// Keep the panel as a scroll level and split at the whitespace between rows.
        /// </summary>
        public List<ScreenBox> PairedRows(Rect panel)
        {
            if (!(panel.Height >= 48 && panel.Height <= 78 && panel.Width >= 76 && panel.Width <= 340)) return [];
            var inside = panel.Inset(6, 5);
            var x = new IntRange((int)inside.MinX, (int)inside.MaxX);
            var region = new Region(x, new((int)inside.MinY, (int)inside.MaxY));
            var rows = Lines(region);
            if (rows.Count != 2 || rows[1].Lower - rows[0].Upper < 4) return [];
            foreach (var row in rows)
            {
                if (Trimmed(new Region(x, row))?.X is not IntRange span
                    || !(span.Count >= 20 && Math.Abs((double)(span.Lower + span.Upper) / 2 - panel.MidX) < 8)) return [];
            }
            var y = (double)((rows[0].Upper + rows[1].Lower) / 2);
            // The panel divided at that distance from its top edge.
            var distance = Math.Min(Math.Max(y - panel.MinY, 0), panel.Height);
            var top = new Rect(panel.MinX, panel.MinY, panel.Width, distance);
            var bottom = new Rect(panel.MinX, panel.MinY + distance, panel.Width, panel.Height - distance);
            return [new ScreenBox(top, ScreenBox.Kinds.Surface), new ScreenBox(bottom, ScreenBox.Kinds.Surface)];
        }

        /// <summary>
        /// A large icon beside a label, with space separating the two. Look inside
        /// the rounded ends of the control and include the icon's transparent padding.
        /// </summary>
        public Rect? LeadingIcon(Rect control)
        {
            if (!(control.Height >= 36 && control.Height <= 64 && control.Width >= control.Height * 2)) return null;
            var inside = control.Inset(control.Height / 4, 4);
            var region = new Region(new((int)inside.MinX, (int)inside.MaxX), new((int)inside.MinY, (int)inside.MaxY));
            var groups = Joined(Columns(region), (_, _) => (int)(control.Height / 6));
            if (groups.Count < 2 || Trimmed(new Region(groups[0], region.Y)) is not Region mark) return null;
            var side = inside.Height;
            if (!(Math.Max(mark.X.Count, mark.Y.Count) >= (int)(side * 0.75) && mark.X.Count <= (int)side + 2
                && mark.X.Count >= (int)(side / 2) && mark.Y.Count >= (int)(side / 4)
                && mark.X.Lower <= control.MinX + control.Height / 2)) return null;
            var centre = (double)(mark.X.Lower + mark.X.Upper - 1) / 2;
            var icon = new Rect((centre - side / 2).Rounded(), inside.MinY, side, side);
            return icon.MaxX < groups[1].Lower ? icon : null;
        }

        /// <summary>
        /// A diagonal edge or an icon in another column can bridge all the blank
        /// rows on a page. Find baselines locally, then read across their full width.
        /// </summary>
        public void LocalLines(int width, int height, List<ScreenBox> found)
        {
            if (!(width >= 48 && height >= 12)) return;
            var bands = new HashSet<IntRange>();
            var unique = new HashSet<Rect>();
            for (var x = 2; x < width - 32; x += 32)
            {
                var strip = new Region(new(x, x + 32), new(1, height));
                foreach (var y in Lines(strip))
                {
                    if (!(y.Count >= 9 && y.Count <= 72) || !bands.Add(y)) continue;
                    var band = new Region(new(1, width), y);
                    var gap = Math.Max(Math.Max(10, y.Count * 3 / 4), leastGap);
                    foreach (var span in Joined(Columns(band), (_, _) => gap))
                    {
                        if (span.Count < 40) continue;
                        // Only accept a line with clear space immediately above and below it.
                        // The strip might cut off ascenders or descenders.
                        int? top = null, end = null;
                        for (var k = 1; k <= 5; k++)
                        {
                            var candidate = y.Lower - k;
                            if (candidate >= 0 && Count(span, new(candidate, candidate + 1)) == 0) { top = candidate; break; }
                        }
                        for (var k = 0; k <= 4; k++)
                        {
                            var candidate = y.Upper + k;
                            if (candidate < height && Count(span, new(candidate, candidate + 1)) == 0) { end = candidate; break; }
                        }
                        if (top is not int above || end is not int below
                            || Trimmed(new Region(span, new(above + 1, below))) is not Region line
                            || !(line.Y.Count >= 55 || !IsRowOfThings(line))) continue;
                        unique.Add(new Rect(line.X.Lower, line.Y.Lower, line.X.Count - 1, line.Y.Count - 1));
                    }
                }
            }

            // Evenly spaced lines with a common margin include the short last line.
            var rows = unique.OrderBy(r => r.MinY).ThenBy(r => r.MinX).ThenBy(r => r.Width).ThenBy(r => r.Height).ToList();
            found.AddRange(rows.Select(r => new ScreenBox(r, ScreenBox.Kinds.Content)));
            // Repeated ticks or bullets at the same margin make this a list.
            // Keep each marker with its line and leave the list a scroll away.
            var marked = new List<Rect>();
            foreach (var row in rows)
            {
                int h = (int)row.Height, x = (int)row.MinX;
                if (!(h >= 10 && h <= 24 && row.Width >= 70 && x >= h)) continue;
                var left = new Region(new(Math.Max(0, x - h * 2 - 4), x), new((int)row.MinY, (int)row.MaxY + 1));
                if (Trimmed(left) is not Region dot) continue;
                if (!(dot.X.Lower > left.X.Lower && x - dot.X.Upper >= h / 2 && dot.X.Count <= h && dot.Y.Count <= h
                    && Math.Min(dot.X.Count, dot.Y.Count) >= h / 3)) continue;
                marked.Add(new Rect(dot.X.Lower, row.MinY, row.MaxX - dot.X.Lower, row.Height));
            }
            foreach (var line in marked)
            {
                if (!marked.Any(m => Math.Abs(m.MinX - line.MinX) <= 2 && Math.Abs(m.Height - line.Height) <= 3
                    && Math.Abs(m.MidY - line.MidY) > line.Height && Math.Abs(m.MidY - line.MidY) <= line.Height * 2.5)) continue;
                found.RemoveAll(b => b.Kind == ScreenBox.Kinds.Label && line.Contains(b.Rect));
                found.Add(new ScreenBox(line, ScreenBox.Kinds.Label));
            }
            var used = new HashSet<int>();
            for (var i = 0; i < rows.Count; i++)
            {
                if (used.Contains(i)) continue;
                var first = rows[i];
                if (!(first.Width >= 140 && first.Height <= 36)) continue;
                Rect block = first, last = first;
                double? spacing = null;
                var widths = new List<double> { first.Width };
                for (var j = i + 1; j < rows.Count; j++)
                {
                    var row = rows[j];
                    var gap = row.MidY - last.MidY;
                    if (gap > first.Height * 2.45 + 3) break;
                    if (!(row.MinY > last.MaxY && Math.Abs(row.Height - first.Height) <= Math.Max(4, first.Height / 3)
                        && (Math.Abs(row.MinX - first.MinX) <= 8 || Math.Abs(row.MidX - first.MidX) <= 8))) continue;
                    if (spacing is double s && Math.Abs(s - gap) > 4) break;
                    if (row.MaxY - first.MinY > 240) break;
                    spacing ??= gap;
                    block = block.Union(row);
                    last = row;
                    widths.Add(row.Width);
                    used.Add(j);
                }
                if (IsList(widths))
                {
                    found.Add(new ScreenBox(block, ScreenBox.Kinds.Group));
                }
                else if (widths.Count >= 3 && block.Width >= 200)
                {
                    // A shorter, overlapping run of the same lines is a partial paragraph.
                    var inner = block.Inset(-3, -3);
                    found.RemoveAll(b => b.Kind == ScreenBox.Kinds.Content && b.Rect.Height > first.Height * 2.3
                        && inner.Contains(b.Rect) && b.Rect.Width > block.Width * 0.8);
                    found.Add(new ScreenBox(block, ScreenBox.Kinds.Content));
                }
            }
        }

        /// <summary>Splits a region along its widest kind of gap, adding each part and reading into it.</summary>
        public void Read(Region region, List<ScreenBox> found, int depth = 0, bool isRoot = false)
        {
            if (!(depth < 12) || Trimmed(region) is not Region trimmed) return;
            region = trimmed;
            // A root that is one line is no part of anything that would add it.
            if (isRoot && Lines(region).Count == 1 && !IsRowOfThings(region)) Add(region, found);
            void take(IEnumerable<Region> parts, bool adding = true)
            {
                foreach (var each in parts)
                {
                    if (Trimmed(each) is not Region part) continue;
                    // A row of things set well apart is not one thing.
                    if (adding && !IsRowOfThings(part)) Add(part, found, IsList(Widths(part)) ? ScreenBox.Kinds.Group : ScreenBox.Kinds.Content);
                    Read(part, found, depth + 1);
                }
            }

            var cols = Joined(Columns(region), (_, _) => ColumnGap);
            if (cols.Count > 1 && cols.All(c => c.Count >= ColumnWidth))
            {
                take(cols.Select(c => new Region(c, region.Y)).ToList());
                return;
            }

            var lines = Lines(region);
            if (lines.Count > 1)
            {
                // Evenly spaced lines of a list would otherwise pair up by chance, where one
                // has no descenders and the next no capitals.
                var steps = lines.Zip(lines.Skip(1), (a, b) => b.Lower + b.Upper - a.Lower - a.Upper).ToList();
                if (steps.Max() - steps.Min() <= 8 && IsList(Widths(region)))
                {
                    Add(region, found, ScreenBox.Kinds.Group);
                    take(lines.Select(l => new Region(region.X, l)).ToList());
                    return;
                }
                var blocks = Joined(lines, (last, next) =>
                {
                    // By the height of one line, which a block already joined has many of.
                    var match = lines.FindLast(l => l.Upper == last.Upper);
                    var line = lines.Any(l => l.Upper == last.Upper) ? match.Count : next.Count;
                    if (Math.Min(line, next.Count) < 18 && Math.Max(line, next.Count) * 4 > Math.Min(line, next.Count) * 5) return 3;
                    return Math.Max((int)(Math.Min(line, next.Count) * LineGap), 3);
                });
                // Restore a short final line where only the descenders change the gap.
                if (lines.Count >= 3 && blocks.Count > 1 && region.X.Count >= 200)
                {
                    var step = lines[1].Lower - lines[0].Lower;
                    if (step <= lines[0].Count * 2 && lines.Zip(lines.Skip(1), (a, b) => Math.Abs(b.Lower - a.Lower - step) <= 3).All(ok => ok))
                    {
                        Add(region, found);
                        take(lines.Select(l => new Region(region.X, l)).ToList());
                        return;
                    }
                }
                // One block of close lines goes on to its lines.
                take((blocks.Count > 1 ? blocks : lines).Select(l => new Region(region.X, l)).ToList());
                return;
            }

            // One real line among slivers of edge is that line on its own.
            if (lines.Count == 1 && lines[0] != region.Y)
            {
                take([new Region(region.X, lines[0])]);
                return;
            }
            if (lines.Count == 0) return;

            // One line: things set apart first, then the words of each.
            var glyphs = Columns(region);
            var things = Things(region);
            if (things.Count > 1)
            {
                take(things.Select(t => new Region(t, region.Y)).ToList());
                return;
            }
            Labels(region, glyphs, found);
            var words = Joined(glyphs, (_, _) => Math.Max(region.Y.Count * 3 / 10, 4));
            if (words.Count <= 1) return;
            foreach (var word in words)
            {
                if (Trimmed(new Region(word, region.Y)) is Region part) Add(part, found);
            }
        }

        enum Ink { Accent, Strong, Quiet, Divider }

        /// <summary>
        /// Find a change of ink within one line. Measure the strongest ink of each
        /// letter so that its faded edges do not look like a different colour.
        /// </summary>
        void Labels(Region line, List<IntRange> glyphs, List<ScreenBox> found)
        {
            if (!(glyphs.Count > 1 && line.Y.Count <= 30)) return;
            var row = width * scale;
            var sample = ((line.Y.Lower - 1) * row + line.X.Lower) * scale * 4;
            var background = rgba[sample] + rgba[sample + 1] + rgba[sample + 2];
            var tinted = Math.Max(rgba[sample], Math.Max(rgba[sample + 1], rgba[sample + 2]))
                - Math.Min(rgba[sample], Math.Min(rgba[sample + 1], rgba[sample + 2])) > 45;
            Ink ink(IntRange glyph)
            {
                int contrast = 0, colour = 0;
                for (var y = line.Y.Lower * scale; y < line.Y.Upper * scale; y++)
                {
                    for (var x = glyph.Lower * scale; x < glyph.Upper * scale; x++)
                    {
                        var at = (y * row + x) * 4;
                        int r = rgba[at], g = rgba[at + 1], b = rgba[at + 2];
                        var delta = Math.Abs(r + g + b - background);
                        contrast = Math.Max(contrast, delta);
                        if (!tinted && delta > 120) colour = Math.Max(colour, Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)));
                    }
                }
                if (colour > 65) return Ink.Accent;
                return contrast > 480 ? Ink.Strong : Ink.Quiet;
            }

            var parts = new List<(Ink Ink, IntRange Span)>();
            for (var i = 0; i < glyphs.Count; i++)
            {
                var glyph = glyphs[i];
                // A vertical bar has clear space on both sides, unlike a letter stem.
                var bar = glyph.Count <= 4 && i > 0 && i + 1 < glyphs.Count
                    && glyph.Lower - glyphs[i - 1].Upper >= 2
                    && glyphs[i + 1].Lower - glyph.Upper >= 2
                    && Count(glyph, line.Y) >= line.Y.Count * 3 / 2;
                var colour = bar ? Ink.Divider : ink(glyph);
                var separate = i > 0 && glyph.Lower - glyphs[i - 1].Upper >= Math.Max(Math.Max(6, line.Y.Count / 2), leastGap);
                if (parts.Count > 0 && parts[^1].Ink == colour && !separate)
                {
                    parts[^1] = (parts[^1].Ink, new(parts[^1].Span.Lower, glyph.Upper));
                }
                else
                {
                    parts.Add((colour, glyph));
                }
            }
            var accented = parts.Any(p => p.Ink == Ink.Accent);
            if (!(accented || parts.Any(p => p.Ink != parts[0].Ink))) return;
            // Compact metadata split by bars often contains several independent
            // values, with a much shorter connector in between. Keep those stops.
            if (line.Y.Count <= 13 && parts.Any(p => p.Ink == Ink.Divider))
            {
                foreach (var part in parts)
                {
                    if (!(part.Ink == Ink.Quiet && part.Span.Count >= line.Y.Count * 10)) continue;
                    var words = Joined(glyphs.Where(g => part.Span.Contains(g.Lower)).ToList(), (_, _) => 2);
                    if (words.Count < 4) continue;
                    var start = part.Span.Lower;
                    for (var i = 1; i < words.Count - 1; i++)
                    {
                        if (!(words[i].Count <= line.Y.Count * 5 / 4)) continue;
                        if (!(words[i].Lower - start >= line.Y.Count * 2 && words[i - 1].Count >= line.Y.Count * 2)) continue;
                        Add(new Region(new(start, words[i - 1].Upper), line.Y), found, ScreenBox.Kinds.Label);
                        // A narrow separate value belongs with the words that follow.
                        start = start == part.Span.Lower ? words[i].Upper : words[i].Lower;
                    }
                    if (start != part.Span.Lower && Trimmed(new Region(new(start, part.Span.Upper), line.Y)) is Region last)
                    {
                        Add(last, found, ScreenBox.Kinds.Label);
                    }
                }
            }
            foreach (var part in parts)
            {
                if (!(part.Ink != Ink.Divider && (!accented || part.Ink == Ink.Accent))) continue;
                if (part.Span.Count < 16 || Trimmed(new Region(part.Span, line.Y)) is not Region label) continue;
                Add(label, found, ScreenBox.Kinds.Label);
            }
        }

        /// <summary>
        /// The parts of a line set further apart than its words are. How far that is goes by
        /// the height of the writing, not of the tallest thing on the line.
        /// </summary>
        List<IntRange> Things(Region region)
        {
            var glyphs = Columns(region);
            var heights = Joined(glyphs, (_, _) => 4)
                .Select(g => Trimmed(new Region(g, region.Y))?.Y.Count)
                .OfType<int>().OrderBy(h => h).ToList();
            if (heights.Count == 0) return [];
            var height = heights[heights.Count / 2];
            // Large writing has wide spaces, yet less of them for its size.
            var apart = height > 28 ? Math.Max(height / 2, 22) : Math.Max(height * 4 / 5, 10);
            return Joined(glyphs, (_, _) => Math.Max(apart, leastGap));
        }

        /// <summary>
        /// How wide one letter is in a terminal, where each has the same room, or null on a page.
        /// Words all over the window then start on one grid, which in other fonts they never do.
        /// </summary>
        static double? LetterWidth(Page page, int width, int height)
        {
            var starts = new HashSet<int>();
            for (var x = 32; x < width - 32; x += Math.Max(32, width / 12))
            {
                foreach (var y in page.Lines(new Region(new(x, x + 32), new(1, height))))
                {
                    if (!(y.Count >= 7 && y.Count <= 30)) continue;
                    var glyphs = page.Columns(new Region(new(1, width), y));
                    for (var g = 0; g + 1 < glyphs.Count; g++)
                    {
                        if (glyphs[g + 1].Lower - glyphs[g].Upper >= 4) starts.Add(glyphs[g + 1].Lower);
                    }
                }
            }
            if (starts.Count < 20) return null;
            (double Letter, double Fit) best = (0.0, 0.0);
            // Counted from the start, so the steps do not drift as they add up.
            for (var n = 0; ; n++)
            {
                var letter = 6.0 + n * 0.01;
                if (letter > 12) break;
                var turns = starts.Select(s => 2 * Math.PI * s / letter).ToList();
                var fit = Math.Sqrt(Math.Pow(turns.Sum(Math.Cos), 2) + Math.Pow(turns.Sum(Math.Sin), 2)) / turns.Count;
                if (fit > best.Fit) best = (letter, fit);
                if (letter >= 12) break;
            }
            // Terminals measured 0.62 and up, web pages and other apps 0.31 and down. Few words
            // can line up by chance, so they have to fit better.
            return best.Fit > 0.45 && best.Fit * best.Fit * starts.Count > 12 ? best.Letter : null;
        }

        bool IsRowOfThings(Region region) => Lines(region).Count == 1 && Things(region).Count > 1;
    }
}
