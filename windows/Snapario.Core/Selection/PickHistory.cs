using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// Only explicitly corrected and accepted picks count. The caller supplies an
/// opaque app/site identifier. No text, screen coordinates or pictures are saved.
/// </summary>
public record struct PickHistory
{
    /// <summary>Thirty days, in seconds.</summary>
    public const double Lifetime = 30 * 24 * 60 * 60;

    public record struct Entry(int Offset, bool Confirmed, DateTimeOffset Date);

    /// <summary>Replaced on every change, never edited, so a copy of the history stays a copy.</summary>
    [JsonInclude, JsonPropertyName("entries")]
    internal Dictionary<string, Entry>? Entries { get; set; }

    public PickHistory() { }

    [JsonIgnore]
    public readonly bool IsEmpty => Entries is null || Entries.Count == 0;

    public readonly bool HasSource(string startingWith) =>
        Entries is not null && Entries.Keys.Any(k => k.StartsWith(startingWith, StringComparison.Ordinal));

    public readonly record struct Choice
    {
        internal string Shape { get; }
        internal int Offset { get; }

        Choice(string shape, int offset) { (Shape, Offset) = (shape, offset); }

        /// <summary>The last candidate is the window. It always needs an explicit choice.</summary>
        public static Choice? Make(IReadOnlyList<ScreenBox> levels, int selected)
        {
            if (!(levels.Count > 2 && selected >= 0 && selected < levels.Count - 1)) return null;
            var baseLevel = SmartSelect.Likely(levels);
            if (!(baseLevel < levels.Count - 1)) return null;
            var shapes = levels.Take(levels.Count - 1).Select(box =>
            {
                var h = box.Rect.Height;
                var size = h <= 26 ? "line" : h <= 68 ? "row" : h <= 230 ? "block" : "panel";
                var aspect = box.Rect.Width > h * 3 ? "wide" : box.Rect.Width < h ? "tall" : "square";
                return $"{box.Kind.ToString().ToLowerInvariant()}.{size}.{aspect}";
            });
            return new Choice($"{baseLevel}/" + string.Join("/", shapes), selected - baseLevel);
        }
    }

    public void Learn(Choice choice, string source, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var entries = (Entries ?? []).Where(e => (at - e.Value.Date).TotalSeconds < Lifetime).ToDictionary(e => e.Key, e => e.Value);
        var key = source + "/" + choice.Shape;
        if (choice.Offset == 0)
        {
            entries.Remove(key);
        }
        else
        {
            var confirmed = entries.TryGetValue(key, out var old) && old.Offset == choice.Offset;
            entries[key] = new Entry(choice.Offset, confirmed, at);
            if (entries.Count > 200)
            {
                var oldest = entries.OrderBy(e => e.Value.Date).First();
                entries.Remove(oldest.Key);
            }
        }
        Entries = entries;
    }

    public readonly int? Preferred(IReadOnlyList<ScreenBox> levels, string source, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        if (IsEmpty || levels.Count <= 2) return null;
        var baseLevel = SmartSelect.Likely(levels);
        if (Choice.Make(levels, baseLevel) is not Choice own || !Entries!.TryGetValue(source + "/" + own.Shape, out var entry)) return null;
        if (!entry.Confirmed || !((at - entry.Date).TotalSeconds < Lifetime)
            || !(entry.Offset >= -baseLevel && entry.Offset < levels.Count - 1 - baseLevel)) return null;
        return baseLevel + entry.Offset;
    }
}
