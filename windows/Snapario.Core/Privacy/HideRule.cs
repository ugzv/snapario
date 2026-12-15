using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>A site or app whose captures are hidden as soon as they are taken.</summary>
public record struct HideRule
{
    /// <summary>
    /// Written as Swift's Codable writes a case with a value: <c>{"app":{"_0":"id"}}</c> or
    /// <c>{"site":{"_0":"host"}}</c>.
    /// </summary>
    [JsonConverter(typeof(SourceConverter))]
    public abstract record Sources
    {
        /// <summary>An app, by its bundle identifier.</summary>
        public sealed record App(string Id) : Sources;
        /// <summary>A site, by its host without "www.".</summary>
        public sealed record Site(string Host) : Sources;
    }

    [JsonRequired]
    public Sources Source { get; set; }
    /// <summary>What the shelf calls it, such as "Slack" or "mail.google.com".</summary>
    [JsonRequired]
    public string Name { get; set; }
    [JsonRequired]
    [JsonConverter(typeof(OptionSetConverter<PrivacyLevel>))]
    public PrivacyLevel Levels { get; set; }

    [JsonIgnore]
    public readonly Sources Id => Source;

    public HideRule(Sources source, string name, PrivacyLevel levels)
    {
        Source = source;
        Name = name;
        Levels = levels;
    }

    /// <summary>
    /// The source a rule made from this item would name: the site when the item shows one,
    /// or else its app. Null when neither is known.
    /// </summary>
    public static (Sources Source, string Name)? SourceOf(ShelfItem item)
    {
        if (item.SourceHost is string host) return (new Sources.Site(host.ToLowerInvariant()), host);
        if (item.SourceBundleID is string app) return (new Sources.App(app), item.SourceApp ?? app);
        return null;
    }

    sealed class SourceConverter : JsonConverter<Sources>
    {
        public override Sources Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException("A source is an object");
            foreach (var property in root.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object || !property.Value.TryGetProperty("_0", out var value)
                    || value.ValueKind != JsonValueKind.String) continue;
                if (property.Name == "app") return new Sources.App(value.GetString()!);
                if (property.Name == "site") return new Sources.Site(value.GetString()!);
            }
            throw new JsonException("Unknown source");
        }

        public override void Write(Utf8JsonWriter writer, Sources value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            switch (value)
            {
                case Sources.App app:
                    writer.WriteStartObject("app");
                    writer.WriteString("_0", app.Id);
                    break;
                case Sources.Site site:
                    writer.WriteStartObject("site");
                    writer.WriteString("_0", site.Host);
                    break;
                default:
                    throw new JsonException("Unknown source");
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
    }
}

public static class HideRules
{
    /// <summary>
    /// What to hide in a capture from this app showing this site, or empty for nothing.
    ///
    /// A browser whose site could not be read may be showing any of the chosen sites, so
    /// it gets what they all ask for: hiding too much is one click to undo, and a picture
    /// already sent is not.
    /// </summary>
    public static PrivacyLevel Levels(this IEnumerable<HideRule> rules, string? app, string? site, bool isBrowser)
    {
        var levels = PrivacyLevel.None;
        foreach (var rule in rules)
        {
            switch (rule.Source)
            {
                case HideRule.Sources.App a when a.Id == app:
                    levels |= rule.Levels;
                    break;
                // Only a browser shows a site, which keeps this in step with `MightCover`.
                case HideRule.Sources.Site s when isBrowser && (site is null || site.ToLowerInvariant() == s.Host.ToLowerInvariant()):
                    levels |= rule.Levels;
                    break;
            }
        }
        return levels;
    }

    /// <summary>
    /// True when a capture from this app could fall under a rule, as far as is known before
    /// the site it shows has been read. Such a capture waits before it is copied.
    /// </summary>
    public static bool MightCover(this IEnumerable<HideRule> rules, string? app, bool isBrowser) =>
        rules.Any(rule => rule.Source switch
        {
            HideRule.Sources.App a => a.Id == app,
            _ => isBrowser,
        });

    /// <summary>
    /// True for a recording from a source set to be hidden. Video cannot be covered, so
    /// such a recording is not given to an agent.
    /// </summary>
    public static bool Withholds(this IEnumerable<HideRule> rules, ShelfItem item, bool isBrowser) =>
        item.Kind == ShelfItem.Kinds.Video && rules.Levels(item.SourceBundleID, item.SourceHost, isBrowser) != PrivacyLevel.None;

    /// <summary>
    /// The rules with one level of a source switched on or off. A rule left with nothing to
    /// hide is dropped.
    /// </summary>
    public static HideRule[] Setting(this IEnumerable<HideRule> rules, PrivacyLevel level, bool on, HideRule.Sources source, string named)
    {
        var list = rules.ToList();
        var found = list.FindIndex(r => r.Source == source);
        var rule = found >= 0 ? list[found] : new HideRule(source, named, PrivacyLevel.None);
        rule.Levels = on ? rule.Levels | level : rule.Levels & ~level;
        return list.Where(r => r.Source != source).Concat(rule.Levels == PrivacyLevel.None ? [] : [rule]).ToArray();
    }
}
