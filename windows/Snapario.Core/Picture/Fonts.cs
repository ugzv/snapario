using System.Globalization;
using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// The system font the pictures are written in, and the measuring of text that goes with it.
/// The Mac draws with SF Pro; Windows has Segoe UI Variable, which comes in a Display cut for
/// large type and a Text cut for small. Anywhere else, the default font stands in.
/// </summary>
public static class Fonts
{
    /// <summary>The size from which the Display cut is used.</summary>
    const double DisplayFrom = 20;

    static readonly Dictionary<(string Family, int Weight), SKTypeface?> cache = [];

    static SKTypeface? Find(string family, SKFontStyleWeight weight)
    {
        lock (cache)
        {
            if (cache.TryGetValue((family, (int)weight), out var known)) return known;
            var found = SKFontManager.Default.MatchFamily(family, new SKFontStyle(weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
            // A manager that does not know the family answers with some other font.
            if (found is not null && !string.Equals(found.FamilyName, family, StringComparison.OrdinalIgnoreCase)) found = null;
            cache[(family, (int)weight)] = found;
            return found;
        }
    }

    /// <summary>The typeface for a type size and weight.</summary>
    public static SKTypeface Typeface(double size, SKFontStyleWeight weight = SKFontStyleWeight.Normal)
    {
        var families = OperatingSystem.IsWindows()
            ? new[] { size >= DisplayFrom ? "Segoe UI Variable Display" : "Segoe UI Variable Text", "Segoe UI" }
            : [".AppleSystemUIFont"];
        foreach (var family in families)
            if (Find(family, weight) is { } face) return face;
        return SKTypeface.FromFamilyName(null, new SKFontStyle(weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)) ?? SKTypeface.Default;
    }

    /// <summary>NSFont.systemFont(ofSize:weight:).</summary>
    public static SKFont System(double size, SKFontStyleWeight weight = SKFontStyleWeight.Normal) =>
        new(Typeface(size, weight), (float)size)
        {
            Edging = SKFontEdging.SubpixelAntialias,
            Subpixel = true,
            Hinting = SKFontHinting.None,
        };

    public static SKFont Semibold(double size) => System(size, SKFontStyleWeight.SemiBold);
    public static SKFont Bold(double size) => System(size, SKFontStyleWeight.Bold);
}

/// <summary>What NSAttributedString and NSString did for sizing and drawing text, on a font.</summary>
public static class TextBox
{
    /// <summary>The height of one line: ascender, descender and leading, as NSFont gives them.</summary>
    public static double LineHeight(SKFont font)
    {
        var m = font.Metrics;
        return -m.Ascent + m.Descent + m.Leading;
    }

    /// <summary>NSFont.ascender, positive above the baseline.</summary>
    public static double Ascender(SKFont font) => -font.Metrics.Ascent;

    /// <summary>NSFont.descender, negative below the baseline.</summary>
    public static double Descender(SKFont font) => font.Metrics.Descent * -1;

    /// <summary>The width of the text on one line.</summary>
    public static double Width(string text, SKFont font)
    {
        if (text.Length == 0) return 0;
        if (Runs(text, font) is not { } runs) return font.MeasureText(text);
        double width = 0;
        foreach (var (piece, face) in runs)
        {
            using var other = Like(font, face);
            width += (other ?? font).MeasureText(piece);
        }
        return width;
    }

    /// <summary>One line of text from <paramref name="x"/> on, standing on the baseline.</summary>
    public static void Draw(SKCanvas canvas, string text, double x, double baseline, SKFont font, SKPaint paint)
    {
        if (text.Length == 0) return;
        if (Runs(text, font) is not { } runs)
        {
            canvas.DrawText(text, (float)x, (float)baseline, font, paint);
            return;
        }
        foreach (var (piece, face) in runs)
        {
            using var other = Like(font, face);
            canvas.DrawText(piece, (float)x, (float)baseline, other ?? font, paint);
            x += (other ?? font).MeasureText(piece);
        }
    }

    static SKFont? Like(SKFont font, SKTypeface? face) => face is null ? null
        : new SKFont(face, font.Size) { Edging = font.Edging, Subpixel = font.Subpixel, Hinting = font.Hinting };

    static readonly Dictionary<(int Letter, int Weight), SKTypeface?> others = [];

    /// <summary>
    /// The text in pieces with the typeface each needs, null for the font's own. Skia draws an empty box
    /// for an emoji or a Chinese word that a font lacks, where the Mac looks for another font by itself.
    /// Null when the font has every letter.
    /// </summary>
    static List<(string Text, SKTypeface? Face)>? Runs(string text, SKFont font)
    {
        // Latin letters are in every font.
        if (text.All(c => c < 0x180) || font.ContainsGlyphs(text)) return null;
        var runs = new List<(string Text, SKTypeface? Face)>();
        var letters = StringInfo.GetTextElementEnumerator(text);
        while (letters.MoveNext())
        {
            var letter = letters.GetTextElement();
            var face = font.ContainsGlyphs(letter) ? null : Other(letter.EnumerateRunes().First().Value, font.Typeface);
            // What only joins or varies a letter is not drawn, so a font without it must not show a box.
            if (face is not null)
                letter = string.Concat(letter.EnumerateRunes().Where(r =>
                    face.ContainsGlyph(r.Value) || r.Value is not (0x200D or >= 0xFE00 and <= 0xFE0F)));
            if (runs.Count > 0 && runs[^1].Face == face) runs[^1] = (runs[^1].Text + letter, face);
            else runs.Add((letter, face));
        }
        return runs;
    }

    static SKTypeface? Other(int letter, SKTypeface? like)
    {
        var weight = like?.FontWeight ?? (int)SKFontStyleWeight.Normal;
        lock (others)
        {
            if (others.TryGetValue((letter, weight), out var known)) return known;
            // The language settles whose shapes shared Chinese and Japanese signs get.
            return others[(letter, weight)] = SKFontManager.Default.MatchCharacter(null,
                new SKFontStyle((SKFontStyleWeight)weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright),
                CultureInfo.CurrentUICulture.Name is { Length: > 0 } language ? [language] : null, letter);
        }
    }

    /// <summary>
    /// The lines the text breaks into within <paramref name="width"/>: at the spaces, and inside a word
    /// that is wider than a line by itself. Line breaks in the text stay.
    /// </summary>
    public static List<string> Wrap(string text, SKFont font, double width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = "";
            foreach (var word in Words(paragraph))
            {
                var candidate = line + word;
                if (line.Length == 0 || Width(candidate.TrimEnd(), font) <= width)
                {
                    line = candidate;
                    continue;
                }
                lines.Add(line.TrimEnd());
                line = word;
            }
            // A word wider than the line is cut where it runs out.
            while (Width(line.TrimEnd(), font) > width && line.TrimEnd().Length > 1)
            {
                var take = Fit(line, font, width);
                lines.Add(line[..take]);
                line = line[take..];
            }
            lines.Add(line.TrimEnd());
        }
        return lines;
    }

    /// <summary>Pieces of a line that each end in their spaces, so a break falls after a space.</summary>
    static IEnumerable<string> Words(string line)
    {
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] != ' ' || (i + 1 < line.Length && line[i + 1] == ' ')) continue;
            yield return line[start..(i + 1)];
            start = i + 1;
        }
        if (start < line.Length) yield return line[start..];
    }

    /// <summary>How many characters of the text fit in the width, at least one.</summary>
    static int Fit(string text, SKFont font, double width)
    {
        var count = 0;
        var elements = StringInfo.ParseCombiningCharacters(text);
        for (var i = 0; i < elements.Length; i++)
        {
            var end = i + 1 < elements.Length ? elements[i + 1] : text.Length;
            if (Width(text[..end], font) > width && count > 0) break;
            count = end;
        }
        return Math.Max(count, 1);
    }

    /// <summary>
    /// The room the text takes when wrapped to <paramref name="width"/>, as
    /// <c>boundingRect(with:options: usesLineFragmentOrigin)</c> gives it before it is rounded up.
    /// </summary>
    public static Size Measure(string text, SKFont font, double width)
    {
        var lines = Wrap(text, font, width);
        var widest = lines.Count == 0 ? 0 : lines.Max(l => Width(l, font));
        return new Size(widest, lines.Count * LineHeight(font));
    }

    /// <summary>Text on one line that is cut short, ending in an ellipsis, to fit the width.</summary>
    public static string Truncated(string text, SKFont font, double width)
    {
        if (Width(text, font) <= width) return text;
        var elements = StringInfo.ParseCombiningCharacters(text);
        for (var i = elements.Length - 1; i > 0; i--)
        {
            var shorter = text[..elements[i]].TrimEnd() + "…";
            if (Width(shorter, font) <= width) return shorter;
        }
        return "…";
    }

    /// <summary>One line with its top at <paramref name="top"/>, counted from the top left.</summary>
    public static void DrawLine(SKCanvas canvas, string text, SKFont font, double x, double top, SKColor color)
    {
        if (text.Length == 0) return;
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        Draw(canvas, text, x, top + Ascender(font), font, paint);
    }

    /// <summary>Wrapped lines, each below the one before, from the top left of the box.</summary>
    public static void DrawLines(SKCanvas canvas, IEnumerable<string> lines, SKFont font, double x, double top, SKColor color)
    {
        var step = LineHeight(font);
        var y = top;
        foreach (var line in lines)
        {
            DrawLine(canvas, line, font, x, y, color);
            y += step;
        }
    }
}

/// <summary>Colours as CoreGraphics gives them to a picture drawn in sRGB.</summary>
static class Ink
{
    static byte Channel(double value) => (byte)Math.Min(255, Math.Max(0, Math.Floor(value * 255 + 0.5)));

    static double Encode(double linear) => linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;

    /// <summary>
    /// <c>CGColor(gray:alpha:)</c> as it lands in an sRGB picture: its gray is not sRGB's, so it comes out
    /// lighter. (<c>NSColor(white:)</c> is not like that: its number goes in as it stands.)
    /// </summary>
    public static SKColor Gray(double gray, double alpha = 1)
    {
        var value = Channel(Encode(Math.Pow(gray, 1.8)));
        return new SKColor(value, value, value, Channel(alpha));
    }

    /// <summary><c>NSColor(srgbRed:...)</c> and <c>CGColor(srgbRed:...)</c>: the numbers go in as they are.</summary>
    public static SKColor Srgb(double red, double green, double blue, double alpha = 1) =>
        new(Channel(red), Channel(green), Channel(blue), Channel(alpha));

    /// <summary>A colour as 0xRRGGBB.</summary>
    public static SKColor Hex(uint hex) => new((byte)(hex >> 16 & 255), (byte)(hex >> 8 & 255), (byte)(hex & 255));

    /// <summary>The colour with its alpha set to a share of 1.</summary>
    public static SKColor Faded(this SKColor color, double alpha) => color.WithAlpha(Channel(alpha));

    public static SKRect Box(Rect rect) => new((float)rect.MinX, (float)rect.MinY, (float)rect.MaxX, (float)rect.MaxY);
}
