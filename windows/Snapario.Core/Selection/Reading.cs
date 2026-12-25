using System.Globalization;
using System.Text;

namespace Snapario.Core;

/// <summary>
/// Reads the writing on a picture the way a person does: words set close are a line, lines that
/// ran out of room are a paragraph, and lines that had room to spare are a list. The text reader
/// of the system says where the words are, also on photos and colour fades. The pixels say exactly
/// where each one ends.
/// </summary>
public static class Reading
{
    /// <summary>The system's text reader. With none, no words are found and the boxes stay as the gaps made them.</summary>
    public static ITextReader? Reader { get; set; }

    /// <summary>One word, and the line the reader saw it on. Only its place is kept, never what it says.</summary>
    internal record struct Word(Rect Rect, int Line, int Letters, Shape Shape = default);

    /// <summary>How a word is written, which tells a new item from a sentence going on.</summary>
    internal record struct Shape
    {
        /// <summary>Starts with a capital. Null in a script without them.</summary>
        public bool? Capital { get; set; }
        /// <summary>Ends a sentence or a part of one.</summary>
        public bool Ends { get; set; }
        /// <summary>Cut short with dots for want of room.</summary>
        public bool Cut { get; set; }
        /// <summary>One sign that is no letter or number, which is how an icon is read.</summary>
        public bool Symbol { get; set; }
        /// <summary>Starts with a digit.</summary>
        public bool Digit { get; set; }
        /// <summary>Such as "5.2." or "3)".</summary>
        public bool Number { get; set; }

        public Shape(string word) : this()
        {
            var characters = SelectionExtensions.Characters(word);
            foreach (var character in characters)
            {
                if (!IsLetter(character)) continue;
                if (IsUpper(character) || IsLower(character)) Capital = IsUpper(character);
                break;
            }
            Cut = word.EndsWith('…') || word.EndsWith("...", StringComparison.Ordinal);
            Ends = !Cut && characters.Count > 0 && !IsLetter(characters[^1]) && !IsNumber(characters[^1]);
            Symbol = characters.Count == 1 && !IsLetter(characters[0]) && !IsNumber(characters[0])
                && !"\"'“”‘’«»([{$€£#@&-–—/|".Contains(characters[0], StringComparison.Ordinal);
            // A price starts with a figure too, behind the sign of its currency.
            Digit = characters.Count > 0 && (IsNumber(characters[0])
                || characters.Count > 1 && IsCurrency(characters[0]) && IsNumber(characters[1]));
            Number = Digit && (characters[^1] == "." || characters[^1] == ")");
        }

        static Rune First(string character) => Rune.GetRuneAt(character, 0);
        static bool IsLetter(string character) => Rune.IsLetter(First(character));
        static bool IsNumber(string character) => Rune.IsNumber(First(character));
        static bool IsCurrency(string character) => Rune.GetUnicodeCategory(First(character)) == UnicodeCategory.CurrencySymbol;
        static bool IsUpper(string character) => Rune.IsUpper(First(character));
        static bool IsLower(string character) => Rune.IsLower(First(character));
    }

    internal record struct Line(Rect Rect, List<Rect> Words)
    {
        public List<Shape> Shapes { get; set; } = [];
        /// <summary>The colours of its writing, or none where what is behind it is not plain.</summary>
        public List<Rgb> Inks { get; set; } = [];
        /// <summary>How large the letters are, whichever of them reach up or down.</summary>
        public double Size { get; set; } = 0;
        public int Letters { get; set; } = 0;
        /// <summary>The widest blank there can be between two of its words.</summary>
        public double Gap { get; set; } = double.PositiveInfinity;
        /// <summary>Whether a bullet, a number or an icon stands before it.</summary>
        public bool Marked { get; set; } = false;

        /// <summary>How wide its letters are on average, which goes by their size.</summary>
        public readonly double LetterWidth => Words.Sum(w => w.Width) / Math.Max(Letters, 1);

        /// <summary>Whether at least this share of its words has one colour.</summary>
        public readonly bool IsMostly(double share)
        {
            if (!(Inks.Count > 1) || Ink is not Rgb ink) return false;
            return Inks.Count(c => Rgb.Apart(c, ink) <= 12) >= Inks.Count * share;
        }

        /// <summary>The colour most of its words have.</summary>
        public readonly Rgb? Ink
        {
            get
            {
                var inks = Inks;
                return inks.FirstMax((a, b) => inks.Count(c => Rgb.Apart(c, a) <= 30) < inks.Count(c => Rgb.Apart(c, b) <= 30));
            }
        }

        // Lines are equal when everything about them is, as with Swift's arrays.
        public readonly bool Equals(Line other) =>
            Rect == other.Rect && Words.SequenceEqual(other.Words) && Shapes.SequenceEqual(other.Shapes)
            && Inks.SequenceEqual(other.Inks) && Size == other.Size && Letters == other.Letters && Gap == other.Gap
            && Marked == other.Marked;

        public override readonly int GetHashCode() => HashCode.Combine(Rect, Words.Count, Letters, Size);
    }

    // MARK: From the picture

    /// <summary>
    /// Puts what is read in place of what the blank gaps alone suggested. <paramref name="windows"/> are walls no line runs through.
    /// Waits for the text reader, so call it on a thread of its own: <see cref="ScreenBoxes.Read"/> does it.
    /// </summary>
    internal static List<ScreenBox> Refine(IReadOnlyList<ScreenBox> given, PixelImage image, Size size, IReadOnlyList<Rect>? windows = null)
    {
        var words = Words(image, size);
        if (words.Count == 0 || Page.Make(image, size) is not Page page) return given.ToList();
        var boxes = given.Where(b => b.Kind != ScreenBox.Kinds.Surface || !CutsWords(b.Rect, words)).ToList();
        var walls = boxes.Where(b => b.Kind == ScreenBox.Kinds.Surface).Select(b => b.Rect).Concat(windows ?? []).ToList();
        var pictures = boxes.Where(b => b.Kind == ScreenBox.Kinds.Picture).Select(b => b.Rect).ToList();
        var lines = Lines(words, walls, page).Where(line =>
            // What is written on something in a photo belongs to the photo.
            !pictures.Any(p => p.Inset(-2, -2).Contains(line.Rect)) || page.IsSetOnTop(line.Rect)).ToList();
        var icons = page.Icons(size, lines.Select(l => l.Rect).ToList(), walls, pictures)
            .Concat(pictures.SelectMany(page.Badges)).ToList();
        var found = WithoutPatches(Whole(Merge(Paragraphs(lines, walls), lines, icons, boxes)),
            pictures, words.Select(w => w.Rect).ToList());
        var buttons = pictures.SelectMany(page.Buttons)
            .Where(button => !found.Any(f => f.Kind == ScreenBox.Kinds.Surface && f.Rect.IsClose(button, 5))).ToList();
        return found.Concat(buttons.Select(b => new ScreenBox(b, ScreenBox.Kinds.Surface))).Concat(page.Cards(found)).ToList();
    }

    /// <summary>
    /// An edge that runs through the middle of words is none. A dialog in front hides the rest
    /// of a word, so what is left of it ends there.
    /// </summary>
    static bool CutsWords(Rect box, List<Word> words)
    {
        return words.Select(w => w.Rect).Any(word =>
        {
            var inner = word.Inset(Math.Max(5, word.Width * 0.15), word.Height * 0.35);
            if (inner.IsNull || !(inner.Width > 0)) return false;
            var upright = new[] { box.MinX, box.MaxX }.Any(v => inner.MinX < v && v < inner.MaxX) && box.MinY < inner.MinY && inner.MaxY < box.MaxY;
            var level = new[] { box.MinY, box.MaxY }.Any(v => inner.MinY < v && v < inner.MaxY) && box.MinX < inner.MinX && inner.MaxX < box.MaxX;
            return upright || level;
        });
    }

    /// <summary>The words the text reader sees, in the points of the screen. None when there is no reader.</summary>
    static List<Word> Words(PixelImage image, Size size)
    {
        var words = new List<Word>();
        if (Reader is not { } reader) return words;
        IReadOnlyList<TextLine> lines;
        try { lines = reader.Read(image); } catch (Exception) { return words; }
        for (var line = 0; line < lines.Count; line++)
        {
            foreach (var word in lines[line].Words)
            {
                if (string.IsNullOrEmpty(word.Text)) continue;
                words.Add(new Word(word.Box.ScaledTo(size), line, SelectionExtensions.Characters(word.Text).Count, new Shape(word.Text)));
            }
        }
        return words;
    }

    /// <summary>The pixels, to see where ink begins and ends.</summary>
    internal sealed class Page
    {
        public int Width { get; }
        public int Height { get; }
        readonly double scale;
        readonly byte[] rgba;

        Page(PixelImage image, Size size)
        {
            (Width, Height) = (image.Width, image.Height);
            scale = (double)image.Width / size.Width;
            rgba = image.Pixels;
        }

        public static Page? Make(PixelImage image, Size size) => new(image, size);

        Rgb Color(int x, int y)
        {
            var at = (y * Width + x) * 4;
            return new Rgb(rgba[at], rgba[at + 1], rgba[at + 2]);
        }

        public static int Apart(Rgb a, Rgb b) => Rgb.Apart(a, b);

        /// <summary>The colour most of <paramref name="xs"/> by <paramref name="ys"/> has, and the share that has it.</summary>
        (Rgb Color, double Share)? Commonest(IntRange xs, IntRange ys, Func<Rgb, bool>? counts = null)
        {
            var tally = new Dictionary<Rgb, (int Count, Rgb Sum)>();
            var all = 0;
            for (var y = ys.Lower; y < ys.Upper; y++)
            {
                for (var x = xs.Lower; x < xs.Upper; x++)
                {
                    var c = Color(x, y);
                    all += 1;
                    if (counts != null && !counts(c)) continue;
                    var key = new Rgb(c.R >> 3, c.G >> 3, c.B >> 3);
                    var old = tally.GetValueOrDefault(key);
                    tally[key] = (old.Count + 1, new Rgb(old.Sum.R + c.R, old.Sum.G + c.G, old.Sum.B + c.B));
                }
            }
            if (tally.Count == 0 || all <= 0) return null;
            var top = tally.First();
            foreach (var entry in tally)
            {
                if ((top.Value.Count, top.Key.R, top.Key.G, top.Key.B).CompareTo((entry.Value.Count, entry.Key.R, entry.Key.G, entry.Key.B)) < 0) top = entry;
            }
            var n = top.Value.Count;
            return (new Rgb(top.Value.Sum.R / n, top.Value.Sum.G / n, top.Value.Sum.B / n), (double)n / all);
        }

        (IntRange X, IntRange Y) Pixels(Rect rect)
        {
            var x0 = (int)(rect.MinX * scale);
            var y0 = (int)(rect.MinY * scale);
            return (new IntRange(x0, Math.Max((int)(rect.MaxX * scale), x0)).Clamped(new(0, Width)),
                    new IntRange(y0, Math.Max((int)(rect.MaxY * scale), y0)).Clamped(new(0, Height)));
        }

        /// <summary>
        /// How to tell writing from what is behind it: by the one colour behind it, or over a
        /// photo or a fade, where there is none, by its own.
        /// </summary>
        internal abstract record Paper
        {
            public sealed record Plain(Rgb Behind) : Paper;
            public sealed record Busy(Rgb Ink) : Paper;
        }

        public Paper? PaperOf(Rect rect)
        {
            var (xs, ys) = Pixels(rect);
            if (!(xs.Count > 2 && ys.Count > 2) || Commonest(xs, ys) is not var (color, share)) return null;
            if (share > 0.35) return new Paper.Plain(color);
            // All round the writing is what lies behind it, so its own colour is far from that.
            var round = new List<Rgb>();
            for (var x = xs.Lower; x < xs.Upper; x += Math.Max(xs.Count / 48, 1))
            {
                round.Add(Color(x, ys.Lower));
                round.Add(Color(x, ys.Upper - 1));
            }
            if (Commonest(xs, ys, c => round.Count(r => Apart(r, c) > 70) * 20 >= round.Count * 19) is not var (ink, part) || !(part > 0.03)) return null;
            return new Paper.Busy(ink);
        }

        /// <summary>The colour of the writing itself.</summary>
        public Rgb? Ink(Rect rect, Paper paper)
        {
            var (xs, ys) = Pixels(rect);
            return paper switch
            {
                Paper.Plain plain => Commonest(xs, ys, c => Apart(c, plain.Behind) > 70)?.Color,
                Paper.Busy busy => busy.Ink,
                _ => null,
            };
        }

        bool IsInk(Rgb c, Paper paper) => paper switch
        {
            Paper.Plain plain => Apart(c, plain.Behind) > 34,
            Paper.Busy busy => Apart(c, busy.Ink) <= 56,
            _ => false,
        };

        public bool HasInkAtX(int x, IntRange ys, Paper paper)
        {
            for (var y = ys.Lower; y < ys.Upper; y++) if (IsInk(Color(x, y), paper)) return true;
            return false;
        }

        public bool HasInkAtY(int y, IntRange xs, Paper paper)
        {
            for (var x = xs.Lower; x < xs.Upper; x++) if (IsInk(Color(x, y), paper)) return true;
            return false;
        }

        /// <summary>
        /// Writing laid over a photo is one even colour. A sign or a label in the photo is lit
        /// and shaded like the rest of it.
        /// </summary>
        public bool IsSetOnTop(Rect rect)
        {
            var (xs, ys) = Pixels(rect);
            int even = 0, all = 0;
            if (!(xs.Count > 4 && ys.Count > 4) || Commonest(xs, ys, c => Math.Min(c.R, Math.Min(c.G, c.B)) >= 232 || Math.Max(c.R, Math.Max(c.G, c.B)) <= 24) is not var (ink, _)) return false;
            for (var y = ys.Lower + 1; y < ys.Upper; y++)
            {
                for (var x = xs.Lower + 1; x < xs.Upper; x++)
                {
                    if (!(Apart(Color(x, y), ink) <= 3)) continue;
                    all += 1;
                    if (Apart(Color(x - 1, y), ink) <= 3 || Apart(Color(x, y - 1), ink) <= 3) even += 1;
                }
            }
            return all * 100 >= xs.Count * ys.Count * 5 && even * 10 >= all * 8;
        }

        /// <summary>Words as high as their own ink goes.</summary>
        public List<Rect> Snug(List<Rect> words, Paper paper)
        {
            var (xs, ys) = Pixels(words.Skip(1).Aggregate(words[0], (all, w) => all.Union(w)));
            int? top = null, bottom = null;
            for (var y = ys.Lower; y < ys.Upper; y++) if (HasInkAtY(y, xs, paper)) { top = y; break; }
            for (var y = ys.Upper - 1; y >= ys.Lower; y--) if (HasInkAtY(y, xs, paper)) { bottom = y; break; }
            if (top is not int t || bottom is not int b) return words;
            return words.Select(w => new Rect(w.MinX, t / scale, w.Width, (b + 1 - t) / scale)).ToList();
        }

        /// <summary>Whether something small stands alone just before a line, as a bullet does.</summary>
        public bool IsMarked(Rect line)
        {
            if (PaperOf(line) is not { } paper) return false;
            var (_, ys) = Pixels(line);
            int tall = ys.Count, end = (int)(line.MinX * scale);
            var reach = Math.Max(end - tall * 5 / 2, 0);
            if (!(end - reach > tall / 2)) return false;
            var inked = new IntRange(reach, end).Values().Where(x => HasInkAtX(x, ys, paper)).ToList();
            if (inked.Count == 0) return false;
            int first = inked[0], last = inked[^1];
            // A divider goes on above and below the line.
            foreach (var y in new[] { ys.Lower - tall / 2, ys.Upper + tall / 2 })
            {
                if (y >= 0 && y < Height && HasInkAtY(y, new IntRange(first, last + 1), paper)) return false;
            }
            return first > reach + tall / 4 && end - last > Math.Max(tall / 4, 3) && last - first <= tall * 7 / 4;
        }

        /// <summary>The small drawings left once writing, frames and photos are taken away.</summary>
        public List<Rect> Icons(Size size, List<Rect> besides, List<Rect> frames, List<Rect> pictures)
        {
            int w = (int)size.Width, h = (int)size.Height, step = Math.Max((int)scale, 1);
            if (!(w > 8 && h > 8)) return [];
            var marks = new bool[w * h];
            for (var y = 1; y < h - 1; y++)
            {
                for (var x = 1; x < w - 1; x++)
                {
                    int px = x * step, py = y * step;
                    if (!(px + step < Width && py + step < Height)) continue;
                    var here = Color(px, py);
                    marks[y * w + x] = Apart(here, Color(px + step, py)) > 22 || Apart(here, Color(px, py + step)) > 22
                        || Apart(here, Color(px + step / 2, py + step / 2)) > 22;
                }
            }
            void clear(Rect rect)
            {
                var xs = new IntRange((int)rect.MinX, Math.Max((int)Math.Ceiling(rect.MaxX), (int)rect.MinX)).Clamped(new(0, w));
                foreach (var y in new IntRange((int)rect.MinY, Math.Max((int)Math.Ceiling(rect.MaxY), (int)rect.MinY)).Clamped(new(0, h)).Values())
                {
                    foreach (var x in xs.Values()) marks[y * w + x] = false;
                }
            }
            // A straight line this long is an edge of something larger.
            for (var y = 0; y < h; y++)
            {
                var start = 0;
                for (var x = 0; x <= w; x++)
                {
                    if (!(x == w || !marks[y * w + x])) continue;
                    if (x - start >= 64) clear(new Rect(start, y, x - start, 1));
                    start = x + 1;
                }
            }
            for (var x = 0; x < w; x++)
            {
                var start = 0;
                for (var y = 0; y <= h; y++)
                {
                    if (!(y == h || !marks[y * w + x])) continue;
                    if (y - start >= 64) clear(new Rect(x, start, 1, y - start));
                    start = y + 1;
                }
            }
            foreach (var frame in frames)
            {
                var corner = Math.Min(11, Math.Min(frame.Width / 4, frame.Height / 4));
                var f = frame.Inset(-2, -2);
                foreach (var side in new[]
                {
                    new Rect(f.MinX, f.MinY, f.Width, 4), new Rect(f.MinX, f.MaxY - 4, f.Width, 4),
                    new Rect(f.MinX, f.MinY, 4, f.Height), new Rect(f.MaxX - 4, f.MinY, 4, f.Height),
                }) clear(side);
                foreach (var x in new[] { frame.MinX, frame.MaxX - corner })
                {
                    foreach (var y in new[] { frame.MinY, frame.MaxY - corner }) clear(new Rect(x, y, corner, corner));
                }
            }
            foreach (var line in besides) clear(line.Inset(-1.5, -2));
            foreach (var picture in pictures) clear(picture.Inset(-2, -2));

            var found = new List<Rect>();
            for (var first = 0; first < marks.Length; first++)
            {
                if (!marks[first]) continue;
                marks[first] = false;
                var queue = new List<int> { first };
                int x0 = first % w, y0 = first / w, x1 = x0, y1 = y0, next = 0;
                while (next < queue.Count)
                {
                    int x = queue[next] % w, y = queue[next] / w;
                    next += 1;
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                    for (var v = Math.Max(y - 3, 0); v <= Math.Min(y + 3, h - 1); v++)
                    {
                        for (var u = Math.Max(x - 3, 0); u <= Math.Min(x + 3, w - 1); u++)
                        {
                            if (!marks[v * w + u]) continue;
                            marks[v * w + u] = false;
                            queue.Add(v * w + u);
                        }
                    }
                }
                var box = new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
                if (Math.Max(box.Width, box.Height) >= 7 && Math.Min(box.Width, box.Height) >= 4 && box.Width <= 64 && box.Height <= 64
                    && queue.Count * 14 >= (int)(box.Width * box.Height)) found.Add(box);
            }
            return found;
        }

        /// <summary>
        /// White marks laid over the corners of a photo, such as a heart to save it: one even
        /// colour, and as far from the one side as from the other.
        /// </summary>
        public List<Rect> Badges(Rect picture)
        {
            var result = new List<Rect>();
            if (!(picture.Width >= 90 && picture.Height >= 90)) return result;
            foreach (var x in new[] { picture.MinX, picture.MaxX - 60 })
            {
                foreach (var y in new[] { picture.MinY, picture.MaxY - 60 })
                {
                    var (xs, ys) = Pixels(new Rect(x, y, 60, 60));
                    int w = xs.Count, h = ys.Count;
                    if (!(w > 40 && h > 40)) continue;
                    var white = new bool[w * h];
                    for (var v = 0; v < h; v++)
                    {
                        for (var u = 0; u < w; u++) white[v * w + u] = Color(xs.Lower + u, ys.Lower + v).Min >= 250;
                    }
                    for (var first = 0; first < white.Length; first++)
                    {
                        if (!white[first]) continue;
                        white[first] = false;
                        var queue = new List<int> { first };
                        int x0 = w, y0 = h, x1 = 0, y1 = 0, next = 0;
                        while (next < queue.Count)
                        {
                            int u = queue[next] % w, v = queue[next] / w;
                            next += 1;
                            (x0, y0, x1, y1) = (Math.Min(x0, u), Math.Min(y0, v), Math.Max(x1, u), Math.Max(y1, v));
                            for (var b = Math.Max(v - 1, 0); b <= Math.Min(v + 1, h - 1); b++)
                            {
                                for (var a = Math.Max(u - 1, 0); a <= Math.Min(u + 1, w - 1); a++)
                                {
                                    if (!white[b * w + a]) continue;
                                    white[b * w + a] = false;
                                    queue.Add(b * w + a);
                                }
                            }
                        }
                        var box = Points(new(xs.Lower + x0, xs.Lower + x1 + 1), new(ys.Lower + y0, ys.Lower + y1 + 1));
                        var side = Math.Min(box.MinX - picture.MinX, picture.MaxX - box.MaxX);
                        var edge = Math.Min(box.MinY - picture.MinY, picture.MaxY - box.MaxY);
                        if (Math.Min(box.Width, box.Height) >= 11 && Math.Max(box.Width, box.Height) <= 34 && IsAlike(box.Width, box.Height, 0.7)
                            && side >= 3 && side <= 24 && Math.Abs(side - edge) <= 5 && queue.Count * 12 >= (x1 - x0) * (y1 - y0))
                        {
                            result.Add(box);
                            break;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>Round buttons laid over the corners of a photo: a disc of one pale or dark colour.</summary>
        public List<Rect> Buttons(Rect picture)
        {
            var result = new List<Rect>();
            if (!(picture.Width >= 120 && picture.Height >= 80)) return result;
            foreach (var x in new[] { picture.MinX, picture.MaxX - 72 })
            {
                foreach (var y in new[] { picture.MinY, picture.MaxY - 72 })
                {
                    var (xs, ys) = Pixels(new Rect(x, y, 72, 72));
                    int w = xs.Count, h = ys.Count;
                    if (!(w > 60 && h > 60) || Commonest(xs, ys, c => c.Min >= 205 || c.Max <= 95) is not var (fill, share) || !(share > 0.04)) continue;
                    var even = new bool[w * h];
                    for (var v = 0; v < h; v++)
                    {
                        for (var u = 0; u < w; u++) even[v * w + u] = Apart(Color(xs.Lower + u, ys.Lower + v), fill) <= 24;
                    }
                    for (var first = 0; first < even.Length; first++)
                    {
                        if (!even[first]) continue;
                        even[first] = false;
                        var queue = new List<int> { first };
                        int x0 = w, y0 = h, x1 = 0, y1 = 0, next = 0;
                        while (next < queue.Count)
                        {
                            int at = queue[next], u = at % w, v = at / w;
                            next += 1;
                            (x0, y0, x1, y1) = (Math.Min(x0, u), Math.Min(y0, v), Math.Max(x1, u), Math.Max(y1, v));
                            foreach (var to in new[] { u > 0 ? at - 1 : -1, u < w - 1 ? at + 1 : -1, at - w, at + w })
                            {
                                if (!(to >= 0 && to < w * h && even[to])) continue;
                                even[to] = false;
                                queue.Add(to);
                            }
                        }
                        var box = Points(new(xs.Lower + x0, xs.Lower + x1 + 1), new(ys.Lower + y0, ys.Lower + y1 + 1));
                        if (!(box.Width >= 22 && box.Width <= 56 && IsAlike(box.Width, box.Height, 0.9))) continue;
                        // All of it lies in the circle, and it fills most of that, but for the icon.
                        double r = (x1 - x0 + 1) / 2.0, cx = x0 + r, cy = y0 + (y1 - y0 + 1) / 2.0;
                        var inside = queue.Count(q => Math.Sqrt(Math.Pow(q % w + 0.5 - cx, 2) + Math.Pow(q / w + 0.5 - cy, 2)) <= r + 1.5);
                        if (inside * 100 >= queue.Count * 97 && queue.Count >= Math.PI * r * r * 0.6)
                        {
                            result.Add(box);
                            break;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Whole cards of which only the top is known, such as the photo in it: its two sides
        /// go on below that, down to where the card closes.
        /// </summary>
        public List<ScreenBox> Cards(List<ScreenBox> boxes)
        {
            var tops = boxes.Where(b => (b.Kind == ScreenBox.Kinds.Picture || b.Kind == ScreenBox.Kinds.Surface) && b.Rect.Width >= 120 && b.Rect.Height >= 40
                && b.Rect.Width <= Width / scale * 0.6).Select(b => b.Rect).ToList();
            int step = Math.Max((int)scale, 1), near = 2 * step;
            bool isEdge(int x, int y)
            {
                for (var k = Math.Max(x - near, 1); k <= Math.Min(x + near, Width - 1); k++)
                {
                    if (Apart(Color(k, y), Color(k - 1, y)) >= 5) return true;
                }
                return false;
            }
            var found = new List<ScreenBox>();
            foreach (var top in tops)
            {
                int x0 = (int)(top.MinX * scale), x1 = (int)(top.MaxX * scale);
                var y = (int)(top.MaxY * scale) + 3 * step;
                var blank = 0;
                var start = y;
                // The blank above a card has no sides of its own.
                var own = new List<int>();
                for (var v = (int)((top.MinY + Math.Min(top.Height / 4, 24)) * scale); v < (int)(top.MaxY * scale) - near; v += step) own.Add(v);
                if (!new[] { x0, x1 }.All(x => own.Count(v => isEdge(x, v)) * 10 >= own.Count * 7)) continue;
                while (y < Height && blank <= 3)
                {
                    if (isEdge(x0, y) && isEdge(x1, y)) blank = 0; else blank += 1;
                    y += step;
                }
                y -= blank * step;
                // Round corners leave the sides before the bottom is reached.
                if (!(y - start >= 20 * scale && y < Height - 2 * step)) continue;
                var middle = new List<int>();
                for (var m = x0 + (x1 - x0) / 4; m < x1 - (x1 - x0) / 4; m += step) middle.Add(m);
                var count = middle.Count;
                int? bottom = null;
                for (var v = y - near; v < Math.Min(y + (int)(36 * scale), Height - 1); v++)
                {
                    if (middle.Count(m => Apart(Color(m, v), Color(m, v + 1)) >= 3) * 10 >= count * 8) { bottom = v; break; }
                }
                if (bottom is not int last) continue;
                var card = new Rect(top.MinX, top.MinY, top.Width, (last + 1) / scale - top.MinY);
                if (!(card.Height <= Height / scale * 0.95)
                    || boxes.Concat(found).Any(b => b.Kind == ScreenBox.Kinds.Surface && b.Rect.IsClose(card, 5))) continue;
                found.Add(new ScreenBox(card, ScreenBox.Kinds.Surface));
            }
            return found;
        }

        /// <summary>
        /// Whether there is something between two words all the way, such as the stars of a
        /// rating, which the reader skips.
        /// </summary>
        public bool IsFilled(Rect a, Rect b, double widest)
        {
            if (PaperOf(a) is not Paper.Plain paper) return false;
            var (_, ys) = Pixels(a.Intersection(new Rect(a.MinX, b.MinY, a.Width, b.Height)));
            if (ys.IsEmpty || Gap((int)(a.MaxX * scale), (int)(b.MinX * scale), ys, paper) is not IntRange blank) return false;
            return blank.Count / scale <= widest;
        }

        /// <summary>The widest blank between two places on a line, in pixels.</summary>
        public IntRange? Gap(int a, int b, IntRange ys, Paper paper)
        {
            IntRange? best = null;
            int? start = null;
            for (var x = a; x <= Math.Max(a, b); x++)
            {
                if (!(x < Width)) continue;
                if (x < b && !HasInkAtX(x, ys, paper)) { start ??= x; continue; }
                if (start is int from && x - from > (best?.Count ?? 0)) best = new IntRange(from, x);
                start = null;
            }
            return best;
        }

        public Rect Points(IntRange x, IntRange y) =>
            new(x.Lower / scale, y.Lower / scale, x.Count / scale, y.Count / scale);

        /// <summary>The words of one line moved to exactly where their ink is.</summary>
        public (List<Rect> Words, Paper Paper)? Fitted(List<Rect> words)
        {
            if (words.Count == 0) return null;
            var first = words[0];
            var whole = words.Skip(1).Aggregate(first, (all, w) => all.Union(w));
            if (PaperOf(whole) is not { } paper) return null;
            var (_, band) = Pixels(whole);
            if (!(band.Count > 6)) return null;
            // The middle of the band, so a line above or an underline does not count as a letter.
            var core = new IntRange(band.Lower + band.Count / 9, band.Upper - band.Count / 8);
            var slack = Math.Max((int)(scale * 1.5), band.Count / 7);
            int startOf(Rect rect) => Math.Min(Math.Max((int)(rect.MinX * scale), 0), Width - 1);
            int endOf(Rect rect) => Math.Min(Math.Max((int)(rect.MaxX * scale), 0), Width - 1);
            var edges = new List<IntRange>();
            var from = startOf(first);
            // Out to the last ink, or in to the first.
            int settle(int at, int by, int reach)
            {
                int last = at, x = at, blank = 0;
                if (HasInkAtX(at, core, paper) || HasInkAtX(Math.Min(Math.Max(at - by * slack, 0), Width - 1), core, paper))
                {
                    while (blank <= slack && Math.Abs(x - at) <= reach && x >= 0 && x < Width)
                    {
                        if (HasInkAtX(x, core, paper)) { last = x; blank = 0; } else { blank += 1; }
                        x += by;
                    }
                    // In a logo there is no blank to end at, and the reader's own guess has to do.
                    return Math.Abs(x - at) > reach ? at : last;
                }
                while (x > 0 && x < Width - 1 && Math.Abs(x - at) < band.Count * 3 && !HasInkAtX(x, core, paper)) x -= by;
                return x;
            }
            from = settle(from, -1, band.Count);
            for (var i = 0; i + 1 < words.Count; i++)
            {
                Rect word = words[i], next = words[i + 1];
                // With no blank between them the reader's own guess has to do.
                var gap = Gap((int)(word.MidX * scale), Math.Min((int)(next.MidX * scale), Width - 1), core, paper)
                    ?? new IntRange(endOf(word), Math.Max(endOf(word), startOf(next)));
                edges.Add(new IntRange(from, Math.Max(gap.Lower, from + 1)));
                from = Math.Max(gap.Upper, from + 1);
            }
            var to = settle(endOf(words[^1]), 1, band.Count);
            edges.Add(new IntRange(from, Math.Max(to, from) + 1));
            var span = new IntRange(edges[0].Lower, edges[^1].Upper);
            // Up and down from the middle while there is ink, over the gap of an i or an accent.
            int reachBy(int by)
            {
                var middle = (band.Lower + band.Upper) / 2;
                int last = middle, y = middle, blank = 0;
                int most = band.Count * 13 / 20, gap = Math.Max(2, band.Count / 12);
                while (blank <= gap && Math.Abs(y - middle) <= most && y >= 0 && y < Height)
                {
                    if (HasInkAtY(y, span, paper)) { last = y; blank = 0; } else { blank += 1; }
                    y += by;
                }
                return last;
            }
            int topEdge = reachBy(-1), bottomEdge = reachBy(1) + 1;
            // Over a photo a bright patch can look like more of the letters.
            if (paper is Paper.Busy)
            {
                topEdge = Math.Max(topEdge, (int)(words.Select(w => w.MinY).MiddleOfSorted() * scale));
                bottomEdge = Math.Min(bottomEdge, (int)(words.Select(w => w.MaxY).MiddleOfSorted() * scale));
            }
            if (!(bottomEdge - topEdge >= band.Count / 4)) return null;
            // The bar of a T reaches further out than its stem.
            int begin = span.Lower, finish = span.Upper;
            var bar = band.Count / 2;
            var rows = new IntRange(topEdge, bottomEdge);
            while (begin > 0 && span.Lower - begin < bar && HasInkAtX(begin - 1, rows, paper)) begin -= 1;
            while (finish < Width && finish - span.Upper < bar && HasInkAtX(finish, rows, paper)) finish += 1;
            if (span.Lower - begin == bar) begin = span.Lower;
            if (finish - span.Upper == bar) finish = span.Upper;
            edges[0] = new IntRange(begin, edges[0].Upper);
            edges[^1] = new IntRange(edges[^1].Lower, finish);
            return (edges.Select(e => Points(e, rows)).ToList(), paper);
        }
    }

    // MARK: Lines

    static List<Line> Lines(List<Word> words, List<Rect> walls, Page page)
    {
        var lines = new List<Line>();
        var rows = new List<(List<Word> Part, List<Rect> Rects, Page.Paper? Paper, double Size)>();
        foreach (var group in words.GroupBy(w => w.Line).OrderBy(g => g.Key))
        {
            var sorted = group.OrderBy(w => w.Rect.MinX).ToList();
            // A chip or a button holds its own words and no others.
            var parts = new List<List<Word>>();
            foreach (var word in sorted)
            {
                if (parts.Count > 0 && parts[^1][^1] is var last
                    && !(parts[^1].Count == 1 && last.Shape.Number && word.Rect.MinX - last.Rect.MaxX > 3)
                    && Home(last.Rect, word.Rect, walls) == Home(word.Rect, last.Rect, walls))
                {
                    parts[^1].Add(word);
                }
                else
                {
                    parts.Add([word]);
                }
            }
            foreach (var part in parts)
            {
                var size = part.Select(w => w.Rect.Height).MiddleOfSorted();
                // A long line can lie a little aslant in the reader's eyes.
                var tops = part.Select(w => w.Rect.MinY).OrderBy(v => v).ToList();
                var ends = part.Select(w => w.Rect.MaxY).OrderBy(v => v).ToList();
                var top = tops[part.Count / 2];
                var tall = ends[part.Count / 2] - top;
                var seen = part.Select(w => new Rect(w.Rect.MinX, top, w.Rect.Width, tall)).ToList();
                var fit = page.Fitted(seen);
                rows.Add((part, fit?.Words ?? seen, fit?.Paper, size));
            }
        }
        var cells = rows.Select(row => EvenStep(row.Rects.Zip(row.Part, (r, w) => (r, w.Letters)).ToList()))
            .OfType<double>().OrderBy(c => c).ToList();
        double? cell = cells.Count >= 3 ? cells[cells.Count / 2] : null;
        foreach (var (part, rects, paper, rowSize) in rows)
        {
            var at = 0;
            var widest = WidestGap(rects.Zip(part, (r, w) => (r, w.Letters)).ToList(), rowSize, cell);
            foreach (var piece in Split(rects, widest))
            {
                var shapes = part.GetRange(at, piece.Count).Select(w => w.Shape).ToList();
                var letters = part.GetRange(at, piece.Count).Sum(w => w.Letters);
                at += piece.Count;
                var inks = paper is null ? [] : piece.Select(r => page.Ink(r, paper)).OfType<Rgb>().ToList();
                // The height of these words alone: a logo on the same line is taller.
                var snug = paper is null ? piece : page.Snug(piece, paper);
                var height = Union(snug).Height;
                var size = paper is null ? rowSize : Math.Min(rowSize, height * 1.65);
                lines.Add(new Line(Union(snug), snug) { Shapes = shapes, Inks = inks, Size = size, Letters = letters, Gap = widest });
            }
        }
        lines = Joined(lines, walls, page);
        // A bullet or a number is a line of its own to the reader, and marks the one after it.
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Rect;
            var current = lines[i];
            current.Marked = lines.Any(mark => mark.Words.Count == 1 && mark.Rect.Width <= line.Height * 2 && Math.Abs(mark.Rect.MidY - line.MidY) <= line.Height * 0.4
                    && line.MinX - mark.Rect.MaxX >= line.Height * 0.3 && line.MinX - mark.Rect.MaxX <= line.Height * 2.5)
                || current.Letters == 1 && lines.Any(next =>
                    // An icon read as a letter, before the line it belongs to.
                    next.Letters > 2 && Math.Abs(next.Rect.MidY - line.MidY) <= line.Height * 0.4
                        && next.Rect.MinX - line.MaxX >= 0 && next.Rect.MinX - line.MaxX <= line.Height * 1.5)
                || (current.Shapes.Count > 0 && current.Shapes[0].Number)
                || current.Words.Count > 1 && current.Shapes.Count > 0 && current.Shapes[0].Symbol
                || page.IsMarked(line);
            lines[i] = current;
        }
        return lines;
    }

    /// <summary>
    /// The reader can break one line where the writing changes. Set no further apart than words,
    /// and on the same card, the pieces are one.
    /// </summary>
    static List<Line> Joined(List<Line> lines, List<Rect> walls, Page page)
    {
        var homes = lines.Select(l => Home(l.Rect, null, walls)).ToList();
        var rest = Enumerable.Range(0, lines.Count).OrderBy(i => lines[i].Rect.MinX).ThenBy(i => i).ToList();
        var whole = new List<Line>();
        while (rest.Count > 0)
        {
            var first = rest[0];
            rest.RemoveAt(0);
            var line = lines[first];
            while (true)
            {
                var at = rest.FindIndex(i =>
                {
                    var next = lines[i];
                    var gap = next.Rect.MinX - line.Rect.MaxX;
                    var size = Math.Max(line.Size, next.Size);
                    var widest = Math.Min(size * 0.45, Math.Max(line.Gap, next.Gap));
                    return homes[i] == homes[first] && Math.Abs(next.Rect.MidY - line.Rect.MidY) <= size * 0.25 && gap > -size * 1.5
                        && (IsAlike(line.Size, next.Size, 0.75) || next.Rect.Width < size)
                        && (gap <= widest || gap <= size * 8 && page.IsFilled(line.Rect, next.Rect, widest));
                });
                if (at < 0) break;
                var joinedLine = lines[rest[at]];
                rest.RemoveAt(at);
                line = line with
                {
                    Rect = line.Rect.Union(joinedLine.Rect),
                    Words = [.. line.Words, .. joinedLine.Words],
                    Shapes = [.. line.Shapes, .. joinedLine.Shapes],
                    Inks = [.. line.Inks, .. joinedLine.Inks],
                    Letters = line.Letters + joinedLine.Letters,
                };
            }
            whole.Add(line);
        }
        return whole;
    }

    /// <summary>
    /// The smallest card, chip or button a word is on.
    /// The tint behind a word of code in a sentence is not one: the next word follows right on.
    /// </summary>
    static Rect? Home(Rect word, Rect? beside, List<Rect> walls)
    {
        var core = word.Inset(Math.Min(word.Width * 0.2, 6), word.Height * 0.2);
        var homes = walls.Where(wall =>
        {
            if (!(wall.Height >= word.Height * 0.8 && wall.Contains(core))) return false;
            if (beside is not Rect next || !(wall.Height <= word.Height * 1.45) || wall.Contains(next.Inset(next.Width * 0.3, next.Height * 0.3))) return true;
            return Math.Max(next.MinX - wall.MaxX, wall.MinX - next.MaxX) > 5;
        });
        var (found, best) = homes.FirstMin((a, b) => a.Width * a.Height < b.Width * b.Height);
        return found ? best : null;
    }

    /// <summary>From the start of each word to the start of the next, by how many letters and spaces that is.</summary>
    static List<double> Steps(IReadOnlyList<(Rect Rect, int Letters)> words)
    {
        var steps = new List<double>();
        for (var i = 0; i + 1 < words.Count; i++) steps.Add((words[i + 1].Rect.MinX - words[i].Rect.MinX) / (words[i].Letters + 1));
        return steps;
    }

    /// <summary>
    /// The room each letter and each space has in a line of a terminal or of code, where it is
    /// the same for all. A few words can come out even by chance.
    /// </summary>
    internal static double? EvenStep(IReadOnlyList<(Rect Rect, int Letters)> words)
    {
        var steps = Steps(words).OrderBy(s => s).ToList();
        if (steps.Count < 4) return null;
        var middle = steps[steps.Count / 2];
        return middle > 3 && steps.Count(s => Math.Abs(s - middle) <= middle * 0.05) * 10 >= steps.Count * 7 ? middle : null;
    }

    /// <summary>
    /// The widest blank there can be between two words of one line, by how wide the letters are
    /// and how close the closest two words stand. Fitted to 7000 blanks on 29 web pages: the
    /// links of a menu can stand only a little further apart than words do.
    /// <paramref name="cell"/> is the room of one letter in the lines round it, where those are of a terminal.
    /// </summary>
    internal static double WidestGap(IReadOnlyList<(Rect Rect, int Letters)> words, double size, double? cell = null)
    {
        var loose = size * 0.75;
        var letters = words.Sum(w => w.Letters);
        var longWords = words.Where(w => w.Letters >= 3).Select(w => w.Rect.Width / w.Letters).ToList();
        // One space of them leaves a blank of up to one and a half letters, two leave over two.
        var steps = Steps(words);
        var even = EvenStep(words);
        if (even is null && cell is double room && steps.Count(s => Math.Abs(s - room) <= room * 0.07) * 2 > steps.Count) even = room;
        if (even is double step) return step * 1.85;
        if (longWords.Count >= 2)
        {
            double least = longWords.Min(), most = longWords.Max();
            if (most <= least * (longWords.Count > 2 ? 1.1 : 1.06)) return Math.Max(Math.Min(size * 0.8, least * 1.9), 5.5);
        }
        if (!(letters >= 8)) return Math.Max(loose, 5.5);
        var letter = words.Sum(w => w.Rect.Width) / letters;
        var blanks = new List<double>();
        for (var i = 0; i + 1 < words.Count; i++)
        {
            var blank = words[i + 1].Rect.MinX - words[i].Rect.MaxX;
            if (blank > 2) blanks.Add(blank);
        }
        var closest = blanks.Count > 0 ? blanks.Min() : 0;
        return Math.Max(Math.Min(Math.Min(loose, letter * 1.3), Math.Max(closest * 1.5, letter * 1.2)), 5.5);
    }

    /// <summary>A line is parted where the blank is wider than between words.</summary>
    internal static List<List<Rect>> Split(IReadOnlyList<Rect> words, double widest)
    {
        if (words.Count == 0) return [];
        var parts = new List<List<Rect>> { new() { words[0] } };
        foreach (var word in words.Skip(1))
        {
            if (word.MinX - parts[^1][^1].MaxX > widest) parts.Add([word]); else parts[^1].Add(word);
        }
        return parts;
    }

    // MARK: Paragraphs

    /// <summary>
    /// Lines that go on into one another. A line of a paragraph ends where the next word no
    /// longer fits, so when it would have fitted the two are separate things.
    /// </summary>
    internal static List<List<Line>> Paragraphs(List<Line> lines, List<Rect> walls)
    {
        var sorted = lines.OrderBy(l => l.Rect.MinY).ThenBy(l => l.Rect.MinX).ToList();
        var taken = new HashSet<int>();
        var found = new List<List<Line>>();
        for (var i = 0; i < sorted.Count; i++)
        {
            if (taken.Contains(i)) continue;
            var block = new List<Line> { sorted[i] };
            var home = Home(sorted[i].Rect, null, walls);
            double? pitch = null;
            while (true)
            {
                var last = block[^1];
                var next = -1;
                for (var j = 0; j < sorted.Count; j++)
                {
                    if (taken.Contains(j) || j == i) continue;
                    var line = sorted[j];
                    var step = line.Rect.MidY - last.Rect.MidY;
                    if (step > Math.Min(last.Rect.Height, line.Rect.Height) * 0.6 && Follows(line, last, step, pitch, block)
                        && Home(line.Rect, null, walls) == home) { next = j; break; }
                }
                if (next < 0) break;
                pitch ??= sorted[next].Rect.MidY - last.Rect.MidY;
                block.Add(sorted[next]);
                taken.Add(next);
            }
            taken.Add(i);
            // Judged again with all of it known: the widest line shows how much room there was.
            found.AddRange(Wrapped(block));
        }
        return found;
    }

    static bool Follows(Line line, Line last, double step, double? pitch, List<Line> block)
    {
        Rect a = last.Rect, b = line.Rect;
        var height = Math.Max(a.Height, b.Height);
        // Letters that reach up or down make a line of the same size up to a third taller.
        if (!(Math.Min(a.Height, b.Height) >= height * 0.6 && IsAlike(last.Size, line.Size, 0.74)
            && (IsAlike(last.Size, line.Size, 0.87) || IsAlike(last.LetterWidth, line.LetterWidth, 0.9) || (pitch is double p && Math.Abs(p - step) <= 1.5))
            && !line.Marked && !(last.Shapes.Count > 0 && last.Shapes[^1].Cut) && step <= Math.Max(last.Size, line.Size) * 1.75)) return false;
        if (pitch is double known && Math.Abs(step - known) > Math.Max(3.5, height * 0.22)) return false;
        var edge = block.Count == 1 ? a.MinX : block[1].Rect.MinX;
        var centred = Math.Abs(a.MidX - b.MidX) <= 3 && block.All(l => Math.Abs(l.Rect.MidX - b.MidX) <= 3);
        if (!(Math.Abs(b.MinX - edge) <= 4 || centred || Math.Abs(a.MaxX - b.MaxX) <= 2 && block.Count > 1 && Math.Abs(b.MinX - a.MinX) > 8)) return false;
        // A sentence goes on in the colour it broke off in, or in the one most of it has.
        if (last.Inks.Count == 0 || line.Inks.Count == 0 || last.Ink is not Rgb most || line.Ink is not Rgb next) return true;
        Rgb end = last.Inks[^1], start = line.Inks[0];
        // Two lines of one colour each, and not the same one, are a title and what is below it.
        // A line that is all one link can still go on from the one before.
        var greys = new[] { most, next }.All(c => c.Max - c.Min <= 24);
        if (last.IsMostly(greys ? 0.8 : 1) && line.IsMostly(greys ? 0.8 : 1) && Page.Apart(most, next) > 26) return false;
        return Page.Apart(end, start) <= 60 || Page.Apart(most, next) <= 60;
    }

    static bool IsAlike(double a, double b, double share) => Math.Min(a, b) >= Math.Max(a, b) * share;

    /// <summary>
    /// Whether a line starts something of its own: with a capital, after a line that neither
    /// ended a sentence nor is a title with capitals all through.
    /// </summary>
    static bool StartsAnew(Line line, Line last)
    {
        var step = line.Rect.MidY - last.Rect.MidY;
        var size = Math.Max(line.Size, last.Size);
        // A short line that starts with a figure, set well apart from another, is a fact of its own.
        if (line.Shapes.Count > 0 && line.Shapes[0].Digit && step > size * 1.42 && Math.Max(line.Words.Count, last.Words.Count) <= 5) return true;
        // Lines of a title are set close, the items of a list are not.
        if (!(line.Shapes.Count > 0 && line.Shapes[0].Capital == true && last.Shapes.Count > 0 && !last.Shapes[^1].Ends && step > size * 1.12)) return false;
        var inner = last.Shapes.Skip(1).Concat(line.Shapes.Skip(1)).Select(s => s.Capital).OfType<bool>().ToList();
        return inner.Count(c => !c) * 2 > inner.Count || last.Words.Count <= 2 || step > size * 1.42;
    }

    static List<List<Line>> Wrapped(List<Line> block)
    {
        if (!(block.Count > 1)) return [block];
        var pairs = block.Zip(block.Skip(1), (a, b) => (Last: a, Line: b)).ToList();
        if (pairs.Count(p => StartsAnew(p.Line, p.Last)) * 2 >= block.Count - 1 + (block.Count > 2 ? 1 : 0)) return block.Select(l => new List<Line> { l }).ToList();
        // Prose has more than a word or two to a line. What has not is a list, unless it is set
        // as close as a title.
        var step = (block[^1].Rect.MidY - block[0].Rect.MidY) / (block.Count - 1);
        if (block.Count > 2 && block.Sum(l => l.Words.Count) * 10 <= block.Count * 22 && step > block.Max(l => l.Size) * 1.12)
            return block.Select(l => new List<Line> { l }).ToList();
        var room = block.Max(l => l.Rect.Width);
        var parts = new List<List<Line>> { new() { block[0] } };
        foreach (var (last, line) in pairs)
        {
            var first = line.Words.Count > 0 ? line.Words[0].Width : 0;
            var space = last.Rect.Height * 0.3;
            if (last.Rect.Width + space + first <= room - 2) parts.Add([line]); else parts[^1].Add(line);
        }
        // With most of them short it is a list, and the few that seem to run on do so by chance.
        if (parts.Count * 2 > block.Count + 1) return block.Select(l => new List<Line> { l }).ToList();
        return parts;
    }

    // MARK: Into the boxes

    static Rect Union(List<Rect> rects) => rects.Skip(1).Aggregate(rects[0], (all, r) => all.Union(r));

    static List<ScreenBox> Merge(List<List<Line>> paragraphs, List<Line> lines, List<Rect> icons, List<ScreenBox> boxes)
    {
        var blocks = paragraphs.Select(p => Union(p.Select(l => l.Rect).ToList())).ToList();
        var words = lines.SelectMany(l => l.Words).ToList();
        // What the gaps alone took for writing gives way, unless it holds no words, like an icon,
        // or one whole line with the icon before it.
        var kept = boxes.Where(box =>
        {
            if (!box.IsDetail) return true;
            // Half in and half out of a button is no thing.
            if (boxes.Any(b => b.Kind == ScreenBox.Kinds.Surface && b.Rect.Height <= 60 && b.Rect.Intersects(box.Rect)
                && !b.Rect.Inset(-2, -2).Contains(box.Rect) && !box.Rect.Inset(-2, -2).Contains(b.Rect))) return false;
            var held = words.Where(w => w.Intersects(box.Rect)).ToList();
            if (held.Count == 0) return true;
            var inside = lines.Where(l => l.Rect.Intersects(box.Rect)).ToList();
            if (inside.Count != 1) return false;
            var line = inside[0];
            if (!paragraphs.Any(p => p.Count == 1 && p[0].Equals(line))) return false;
            var more = box.Rect.Width - line.Rect.Width;
            return box.Rect.Inset(-2, -3).Contains(line.Rect) && more > line.Rect.Height * 0.7
                && more <= line.Rect.Height * 4 && box.Rect.Height <= line.Rect.Height * 2.2;
        }).ToList();
        // What holds no words is drawn: an icon, a logo, the picture of a product.
        kept = kept.Select(box => box.IsDetail && !words.Any(w => w.Intersects(box.Rect)) ? box with { IsWriting = false } : box).ToList();
        // Several whole things it held, such as a title and the line below it, are a step out.
        foreach (var box in boxes.Where(b => b.IsDetail && b.Kind != ScreenBox.Kinds.Picture).ToList())
        {
            var held = blocks.Where(b => b.Intersects(box.Rect.Inset(2, 2))).ToList();
            var room = box.Rect.Inset(-4, -4);
            if (held.Count > 1 && held.All(h => room.Contains(h))) kept.Add(new ScreenBox(box.Rect, ScreenBox.Kinds.Group));
        }
        // The blanks alone can part a paragraph, or take half a list for a thing.
        kept.RemoveAll(box => box.Kind == ScreenBox.Kinds.Group && blocks.Any(block =>
        {
            var shared = block.Intersection(box.Rect);
            return !shared.IsNull && shared.Width * shared.Height > 60 && !box.Rect.Inset(-4, -4).Contains(block);
        }));
        // The flat inside of a letter, or a strip that ends in the middle of a word, is no control.
        kept.RemoveAll(box => box.Kind == ScreenBox.Kinds.Surface && box.Rect.Height <= 90 && words.Any(word =>
            word.Inset(-1, -1).Contains(box.Rect) && box.Rect.Width < word.Width * 0.9));
        var all = blocks.Concat(icons).Concat(kept.Where(b => b.IsDetail && b.Rect.Height < 60).Select(b => b.Rect)).ToList();
        foreach (var icon in icons)
        {
            if (kept.Any(b => b.Kind == ScreenBox.Kinds.Surface && b.Rect.IsClose(icon, 4))) continue;
            kept.RemoveAll(b => b.IsDetail && b.Rect.IsClose(icon, 5));
            var unit = new ScreenBox(icon, ScreenBox.Kinds.Content);
            unit.Room = Room(icon, all);
            unit.IsWriting = false;
            kept.Add(unit);
        }
        static ScreenBox Written(Rect rect) => new(rect, ScreenBox.Kinds.Content) { IsWriting = true };
        for (var i = 0; i < blocks.Count; i++)
        {
            var (block, part) = (blocks[i], paragraphs[i]);
            if (part.Count > 1) kept.AddRange(part.Select(l => Written(l.Rect)));
            if (part.Count > 1 || part[0].Words.Count > 1) kept.AddRange(part.SelectMany(l => l.Words).Select(Written));
            var unit = Written(block);
            unit.Room = Room(block, all);
            // One sign alone is how an icon is read, and a letter or two can be one misread:
            // those go by their shape.
            if (part.Count == 1 && part[0].Words.Count == 1)
                unit.IsWriting = part[0].Shapes is [{ Symbol: true }, ..] ? false : part[0].Letters > 2 ? true : null;
            kept.Add(unit);
        }
        return kept;
    }

    /// <summary>
    /// A flat patch of a photo, such as a wall or a window, has straight edges and is still no
    /// button. A button has round corners or a word on it.
    /// </summary>
    internal static List<ScreenBox> WithoutPatches(List<ScreenBox> boxes, List<Rect> pictures, List<Rect> words) =>
        boxes.Where(box =>
        {
            if (box.Kind != ScreenBox.Kinds.Surface || (box.CornerRadius ?? 0) > 2) return true;
            var inPhoto = pictures.FindIndex(p => p.Inset(-3, -3).Contains(box.Rect));
            if (inPhoto < 0 || box.Rect.Width * box.Rect.Height * 4 >= pictures[inPhoto].Width * pictures[inPhoto].Height) return true;
            return words.Any(w => box.Rect.Contains(new Point(w.MidX, w.MidY)));
        }).ToList();

    /// <summary>
    /// A picture with what is drawn right against it: the screen of a computer has the grain of
    /// a photo and its stand has none, and they are one thing. Only what adds to one side counts,
    /// and nothing that holds words.
    /// </summary>
    internal static List<ScreenBox> Whole(List<ScreenBox> boxes)
    {
        for (var index = 0; index < boxes.Count; index++)
        {
            if (boxes[index].Kind != ScreenBox.Kinds.Picture) continue;
            var picture = boxes[index].Rect;
            var parts = new HashSet<int>();
            // The neck of a stand first, and then its foot.
            for (var turn = 0; turn < 2; turn++)
            {
                for (var other = 0; other < boxes.Count; other++)
                {
                    var box = boxes[other];
                    if (!box.IsDetail || box.IsWriting != false || parts.Contains(other)) continue;
                    var part = box.Rect;
                    var joined = picture.Union(part);
                    if (!part.Inset(-3, -3).Intersects(picture) || picture.Inset(-2, -2).Contains(part)
                        || part.Width * part.Height > picture.Width * picture.Height * 0.6
                        || joined.Width > picture.Width + 8 && joined.Height > picture.Height + 8
                        || boxes.Any(b => b.IsWriting == true && b.Rect.Intersects(joined) && !b.Rect.Intersects(picture))) continue;
                    picture = joined;
                    parts.Add(other);
                }
            }
            if (parts.Count == 0) continue;
            var rest = boxes.ToList();
            rest[index] = rest[index] with { Rect = picture, CornerRadius = null };
            return Whole(rest.Where((_, i) => !parts.Contains(i)).ToList());
        }
        return boxes;
    }

    /// <summary>Blank there is on every side of some writing, up to what it would get with nothing near.</summary>
    internal static double Room(Rect block, IEnumerable<Rect> among)
    {
        var room = SmartSelect.Air;
        foreach (var other in among)
        {
            if (block.Inset(-2, -2).Contains(other) || other.Inset(-2, -2).Contains(block)) continue;
            double x = Math.Max(other.MinX - block.MaxX, block.MinX - other.MaxX), y = Math.Max(other.MinY - block.MaxY, block.MinY - other.MaxY);
            room = Math.Min(room, Math.Max(Math.Max(x, y), 1) - 1 < room ? Math.Max(1, Math.Max(x, y) - 1) : room);
        }
        return room;
    }
}
