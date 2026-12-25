namespace Snapario.Core;

/// <summary>Reads the text in a picture and reports where its private details are.</summary>
public static partial class PrivateDetails
{
    /// <summary>
    /// A found box is made this much taller on each side, as a share of the text's height,
    /// so no edge of a letter shows above or below it.
    /// </summary>
    public const double VerticalGrowth = 0.15;

    /// <summary>The PC user's full name, when the app knows it. Without it the account name stands for both.</summary>
    public static string? FullUserName { get; set; }

    /// <summary>The user's own name, in the forms it takes on screen.</summary>
    static PrivateText.OwnNames OwnNames => PrivateText.OwnNamesOf(FullUserName ?? Environment.UserName, Environment.UserName);

    /// <summary>One line of text as the reader found it: its words, each with its place in the line.</summary>
    internal sealed class Line
    {
        public string String { get; }
        readonly List<(int Start, int End, Rect Box)> words = [];

        public Line(TextLine line)
        {
            var text = new System.Text.StringBuilder();
            foreach (var word in line.Words)
            {
                if (text.Length > 0) text.Append(' ');
                words.Add((text.Length, text.Length + word.Text.Length, word.Box));
                text.Append(word.Text);
            }
            String = text.ToString();
        }

        /// <summary>
        /// The box round part of the line, in shares of the picture from its top left. A word that is
        /// only partly inside gives only that part of its width.
        /// </summary>
        public Rect? BoundingBox(Range range)
        {
            var (from, to) = (range.Start.Value, range.End.Value);
            Rect? box = null;
            foreach (var (start, end, word) in words)
            {
                if (end <= from || start >= to || end == start) continue;
                var length = (double)(end - start);
                var left = Math.Max(from - start, 0) / length;
                var right = Math.Min(to - start, end - start) / length;
                var part = new Rect(word.MinX + word.Width * left, word.MinY, word.Width * (right - left), word.Height);
                box = box is { } known ? known.Union(part) : part;
            }
            return box;
        }

        public Rect? BoundingBox() => BoundingBox(0..String.Length);
    }

    /// <summary>
    /// The lines read from the newest pictures. Looking for private details, naming, placing
    /// and grouping each read the same picture, and reading is the slow part. One is kept as
    /// long as the file and the reader are the same.
    /// </summary>
    sealed record Read(IReadOnlyList<Line> Lines, DateTime? Changed, ITextReader? Reader);

    const int ReadLimit = 40;
    static readonly Dictionary<string, Read> read = [];
    /// <summary>The paths in the cache, oldest first.</summary>
    static readonly List<string> readOrder = [];

    /// <summary>The lines of text in a picture file, or null when it cannot be read.</summary>
    static IReadOnlyList<Line>? Lines(string path, Pixels pixels)
    {
        DateTime? changed;
        try { changed = File.GetLastWriteTimeUtc(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { changed = null; }
        var reader = Reading.Reader;
        lock (read)
        {
            if (read.TryGetValue(path, out var known) && known.Changed == changed && ReferenceEquals(known.Reader, reader)) return known.Lines;
        }
        if (pixels.Image is not { } image || Lines(image) is not { } lines) return null;
        lock (read)
        {
            if (read.ContainsKey(path)) readOrder.Remove(path);
            read[path] = new Read(lines, changed, reader);
            readOrder.Add(path);
            while (readOrder.Count > ReadLimit)
            {
                read.Remove(readOrder[0]);
                readOrder.RemoveAt(0);
            }
        }
        return lines;
    }

    /// <summary>The lines of text in a picture, or null when it cannot be read.</summary>
    static IReadOnlyList<Line>? Lines(PixelImage image)
    {
        if (Reading.Reader is not { } reader) return null;
        try
        {
            var found = image.Height > Tallest && image.Height > image.Width ? LinesOfTall(reader, image) : reader.Read(image);
            return found?.Select(line => new Line(line)).Where(line => line.String.Length > 0).ToList();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Text recognition overlooks most of what a tall picture says, so one taller than this is read
    /// in stretches, which overlap by more than a line.
    /// </summary>
    const int Tallest = 2400, Stretch = 1500, Overlap = 150;

    static List<TextLine>? LinesOfTall(ITextReader reader, PixelImage image)
    {
        double height = image.Height;
        var lines = new List<(TextLine Line, Rect Box, string Text)>();
        foreach (var (from, to) in TallPicture.Stretches(image.Height, Stretch, Overlap))
        {
            if (image.Cropping(new Rect(0, from, image.Width, to - from)) is not { } part) return null;
            var share = (to - from) / height;
            var top = from / height;
            var edge = 4 / height;
            foreach (var read in reader.Read(part))
            {
                if (read.Words.Count == 0) continue;
                // Its place in the whole picture, not in the stretch it was read in.
                var words = read.Words.Select(w => w with { Box = new Rect(w.Box.MinX, top + w.Box.MinY * share, w.Box.Width, w.Box.Height * share) }).ToList();
                var box = words.Skip(1).Aggregate(words[0].Box, (all, w) => all.Union(w.Box));
                // One cut by the edge is whole in the next stretch, and one in both counts once.
                if (to < image.Height && box.MaxY > top + share - edge) continue;
                if (from > 0 && box.MinY < top + edge) continue;
                var text = string.Join(' ', words.Select(w => w.Text));
                if (lines.TakeLast(40).Any(l => l.Text == text && l.Box.Contains(new Point(box.MidX, box.MidY)))) continue;
                lines.Add((new TextLine(words), box, text));
            }
        }
        return lines.Select(l => l.Line).ToList();
    }

    /// <summary>
    /// The lines of a picture still in memory, and where its private details are, as shares of its
    /// size from the top left. For the flight, which shows them before the picture is saved; the
    /// saved picture is searched as every picture is.
    /// </summary>
    public static (IReadOnlyList<Rect> Lines, IReadOnlyList<Rect> Details)? Glance(PixelImage image)
    {
        if (Lines(image) is not { } lines) return null;
        var own = OwnNames;
        return (lines.Select(l => l.BoundingBox()).OfType<Rect>().ToList(),
            lines.SelectMany(l => PrivateText.Matches(l.String, own).Select(m => l.BoundingBox(m.Range))).OfType<Rect>().ToList());
    }

    /// <summary>
    /// The text in a picture, line by line, for telling which project it shows. Null when it
    /// cannot be read.
    /// </summary>
    public static string? Text(string path) =>
        Lines(path, new Pixels(path)) is { } lines ? string.Join("\n", lines.Select(l => l.String)) : null;

    /// <summary>
    /// How much of a font's size its letters take: tall ones such as capitals above the
    /// line, low ones such as "o", and the part of "g" that hangs below.
    /// </summary>
    public const double TallShare = 0.72;
    const double LowShare = 0.52;
    public const double HangShare = 0.22;
    static readonly HashSet<char> LowLetters = ['a', 'c', 'e', 'g', 'm', 'n', 'o', 'p', 'q', 'r', 's', 'u', 'v', 'w', 'x', 'y', 'z', '.', ',', '-', '_', ':', ' '];
    static readonly HashSet<char> HangingLetters = ['g', 'j', 'p', 'q', 'y', ',', ';', '@', '(', ')'];

    /// <summary>A picture's pixels, read at most once and only when something asks for them.</summary>
    public sealed class Pixels(string path)
    {
        bool tried;
        PixelImage? read;

        /// <summary>A picture that is already in hand.</summary>
        public Pixels(string path, PixelImage image) : this(path) => (tried, read) = (true, image);

        public PixelImage? Image
        {
            get
            {
                if (!tried)
                {
                    tried = true;
                    read = Upright.Image(path);
                }
                return read;
            }
        }
    }

    /// <summary>The box around one piece of a line, to be shown as <paramref name="standIn"/>.</summary>
    static HiddenArea? Area(Range range, Line text, Pixels pixels, string standIn, bool? person = null)
    {
        if (text.BoundingBox(range) is not { } found) return null;
        var box = found;
        // Text recognition gives the same word a box 29 pixels high in one place and 42 in
        // another, and the stand-in is sized from the box. So the height is measured from
        // the letters themselves, and set to what a full line takes: from the bottom of a
        // hanging "g" to the top of a capital, whichever of those the word has.
        if (pixels.Image is { } image)
        {
            double height = image.Height;
            var near = new Rect(box.MinX, box.MinY - box.Height * 0.3, box.Width, box.Height * 1.6)
                .ScaledTo(new Size(image.Width, image.Height));
            if (PictureMeasure.InkRows(near, image) is { } letters)
            {
                var word = text.String[range];
                var above = word.Any(c => !LowLetters.Contains(c)) ? TallShare : LowShare;
                var below = word.Any(HangingLetters.Contains) ? HangShare : 0;
                var size = (letters.Upper - letters.Lower) / (above + below);
                var top = letters.Lower - (TallShare - above) * size;
                box = new Rect(box.MinX, top / height, box.Width, (TallShare + HangShare) * size / height);
            }
        }
        // Taller only: the sides are set exactly when the stand-in is drawn.
        var grown = box.Inset(0, -box.Height * VerticalGrowth);
        return new HiddenArea(grown, standIn, person: person);
    }

    /// <summary>
    /// False when this PC has nothing to find other people with: their names come from a language
    /// model, or from the profile pictures beside them.
    /// </summary>
    public static bool CanFind(PrivacyLevel levels) =>
        !levels.Contains(PrivacyLevel.People) || Faces is not null || Namer.IsReady;

    /// <summary>
    /// Boxes around everything these levels hide in the picture, or null when it cannot be read or
    /// searched for all of them, which is not the same as finding nothing.
    /// </summary>
    public static async Task<List<HiddenArea>?> Find(PrivacyLevel levels, string path)
    {
        if (!CanFind(levels)) return null;
        var pixels = new Pixels(path);
        if (Lines(path, pixels) is not { } lines) return null;
        var areas = new List<HiddenArea>();
        if (levels.Contains(PrivacyLevel.Details)) areas.AddRange(Details(lines, pixels));
        if (levels.Contains(PrivacyLevel.People)) areas.AddRange(await People(lines, pixels));
        return areas;
    }

    static List<HiddenArea> Details(IReadOnlyList<Line> lines, Pixels pixels)
    {
        var areas = new List<HiddenArea>();
        var names = new List<HiddenArea>();
        var own = OwnNames;
        foreach (var text in lines)
        {
            foreach (var match in PrivateText.Matches(text.String, own))
            {
                var standIn = PrivateText.StandInFor(text.String[match.Range], match.Kind);
                if (Area(match.Range, text, pixels, standIn) is not { } area) continue;
                areas.Add(area);
                if (match.Kind == PrivateText.Kinds.Name) names.Add(area);
            }
        }
        areas.AddRange(Avatars(names, pixels));
        return areas;
    }

    /// <summary>
    /// Other people's names, each to be shown as "Person 1", "Person 2" and so on, the same
    /// person always with the same number.
    ///
    /// Who is a person comes from two places. The line beside a profile photo is nearly
    /// always that person's name, and needs nothing but the picture. Names in running text
    /// take a model that reads the words, which is used when the PC has it ready.
    /// </summary>
    static async Task<List<HiddenArea>> People(IReadOnlyList<Line> lines, Pixels pixels)
    {
        var own = OwnNames;
        // What the first level already hides, the user's own name included, is not a person.
        var found = NamesBesidePhotos(lines, pixels)
            .Concat((await Namer.People(lines.Select(l => l.String)) ?? []).Select(n => new List<string> { n }))
            .Select(names => names.Where(n => PrivateText.Matches(n, own).Count == 0).ToList())
            .ToList();
        var areas = new List<HiddenArea>();
        foreach (var text in lines)
        {
            var known = PrivateText.Matches(text.String, own);
            foreach (var mention in PrivateText.Mentions(found, text.String))
            {
                if (known.Any(k => Overlaps(k.Range, mention.Range))) continue;
                var standIn = PrivateText.StandInForPerson(mention.Person, text.String[mention.Range]);
                if (Area(mention.Range, text, pixels, standIn, person: true) is { } area) areas.Add(area);
            }
        }
        areas.AddRange(Avatars(areas.ToList(), pixels, person: true));
        return areas;
    }

    static bool Overlaps(Range a, Range b) =>
        a.Start.Value < a.End.Value && b.Start.Value < b.End.Value && a.Start.Value < b.End.Value && b.Start.Value < a.End.Value;
}
