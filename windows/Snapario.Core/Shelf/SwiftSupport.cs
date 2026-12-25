using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// Small helpers for things Swift's library does that .NET does a little differently, so the
/// ported rules give the same answers.
/// </summary>
internal static class SwiftSupport
{
    /// <summary>Swift's <c>String.count</c>: what a reader sees as characters, not UTF-16 units.</summary>
    public static int Count(string text) => new StringInfo(text).LengthInTextElements;

    /// <summary>
    /// Swift's <c>max(by:)</c>: the first of the greatest. Only an element that is strictly
    /// greater takes over, so ties keep the earlier one.
    /// </summary>
    public static int? FirstMax<T>(IReadOnlyList<T> items, Func<T, T, bool> areInIncreasingOrder)
    {
        int? best = null;
        for (var i = 0; i < items.Count; i++)
            if (best is null || areInIncreasingOrder(items[best.Value], items[i])) best = i;
        return best;
    }

    /// <summary>Swift's <c>min(by:)</c>: the first of the least.</summary>
    public static int? FirstMin<T>(IReadOnlyList<T> items, Func<T, T, bool> areInIncreasingOrder)
    {
        int? best = null;
        for (var i = 0; i < items.Count; i++)
            if (best is null || areInIncreasingOrder(items[i], items[best.Value])) best = i;
        return best;
    }

    /// <summary>Swift's <c>CharacterSet.whitespaces</c> trim: spaces and tabs, but not line breaks.</summary>
    public static string TrimBlanks(string text)
    {
        static bool Blank(char c) => c == '\t' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;
        int start = 0, end = text.Length;
        while (start < end && Blank(text[start])) start++;
        while (end > start && Blank(text[end - 1])) end--;
        return text[start..end];
    }

    /// <summary>Swift's <c>split(separator:)</c> for one character: empty pieces are left out.</summary>
    public static string[] SplitOn(string text, char separator) =>
        text.Split(separator, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Swift's <c>split(whereSeparator:)</c>: empty pieces are left out.</summary>
    public static List<string> SplitWhere(string text, Func<char, bool> isSeparator)
    {
        var pieces = new List<string>();
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !isSeparator(text[i])) continue;
            if (i > start) pieces.Add(text[start..i]);
            start = i + 1;
        }
        return pieces;
    }

    /// <summary>Swift's <c>localizedStandardContains</c>: a find that ignores case, accents and width.</summary>
    public static bool ContainsStandard(string text, string part) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, part,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType) >= 0;

    /// <summary>Foundation's <c>caseInsensitiveCompare</c> being equal.</summary>
    public static bool EqualsIgnoringCase(string a, string b) =>
        string.Equals(a, b, StringComparison.InvariantCultureIgnoreCase);

    /// <summary>The file name of a path as Swift's <c>lastPathComponent</c> has it, with either slash.</summary>
    public static string LastPathComponent(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        if (trimmed.Length == 0) return path.Length > 0 ? "/" : "";
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        return cut < 0 ? trimmed : trimmed[(cut + 1)..];
    }

    /// <summary>Swift's <c>deletingPathExtension().lastPathComponent</c>: a leading dot is not an extension.</summary>
    public static string NameWithoutExtension(string path)
    {
        var name = LastPathComponent(path);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    /// <summary>NSString's <c>deletingLastPathComponent</c>, with "/" as the only separator.</summary>
    public static string DeletingLastPathComponent(string path)
    {
        var trimmed = path.Length > 1 ? path.TrimEnd('/') : path;
        var cut = trimmed.LastIndexOf('/');
        if (cut < 0) return "";
        return cut == 0 ? "/" : trimmed[..cut];
    }
}

/// <summary>
/// An option set the way Swift's Codable writes it: as its raw number. The serializer's
/// own enum rule would write names, so a property that holds one asks for this.
/// </summary>
internal sealed class OptionSetConverter<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        (T)Enum.ToObject(typeof(T), reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(Convert.ToInt64(value));
}

/// <summary>A point the way Swift's Codable writes a CGPoint: <c>[x, y]</c>.</summary>
internal sealed class PointArrayConverter : JsonConverter<Point>
{
    public override Point Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("A point is [x, y]");
        reader.Read();
        var x = reader.GetDouble();
        reader.Read();
        var y = reader.GetDouble();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("A point is [x, y]");
        return new Point(x, y);
    }

    public override void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteEndArray();
    }
}

/// <summary>Points that are equal when they are the same ones, saved as a list of <c>[x, y]</c>.</summary>
[JsonConverter(typeof(PointListConverter))]
internal readonly struct PointList(Point[] points) : IEquatable<PointList>
{
    public Point[] Points { get; } = points;

    public bool Equals(PointList other) => Points.AsSpan().SequenceEqual(other.Points);
    public override bool Equals(object? obj) => obj is PointList other && Equals(other);
    public override int GetHashCode() => Points.Length == 0 ? 0 : HashCode.Combine(Points.Length, Points[0], Points[^1]);
}

internal sealed class PointListConverter : JsonConverter<PointList>
{
    static readonly PointArrayConverter Each = new();

    public override PointList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("A line is a list of points");
        var points = new List<Point>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) points.Add(Each.Read(ref reader, typeof(Point), options));
        return new PointList([.. points]);
    }

    public override void Write(Utf8JsonWriter writer, PointList value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var point in value.Points) Each.Write(writer, point, options);
        writer.WriteEndArray();
    }
}
