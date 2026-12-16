using System.Globalization;

namespace Snapario.Core;

/// <summary>
/// What another app is told about an item, and given for it.
///
/// Hiding covers parts of the picture, but a capture is named after its window and says which
/// page it showed. Once anything is covered, none of that goes out with it, since it can
/// repeat what was just covered. The same holds for a capture from a source set to be
/// hidden, whether or not anything was found in it.
/// </summary>
public partial record struct ShelfItem
{
    /// <summary>True when the item's own words, its title and page address, must not go out.</summary>
    public readonly bool KeepsWordsIn => Covered.Length != 0 || Guarded == true || AwaitingCheck == true;

    /// <summary>
    /// Browser window titles can end in an ellipsis even at capture time.
    /// A delayed reply from a different tab must not replace the original title.
    /// </summary>
    public static string? CaptureTitle(string? window, string? tab)
    {
        static string? Line(string? value)
        {
            if (value is null) return null;
            var title = string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (title.Length == 0) return null;
            return WebPage(title)?.AbsoluteUri ?? FirstCharacters(title, 240);
        }
        var windowLine = Line(window);
        if (Line(tab) is not string tabLine) return windowLine;
        if (windowLine is null) return tabLine;
        var prefix = windowLine;
        if (prefix.EndsWith('…')) prefix = prefix[..^1];
        else if (prefix.EndsWith("...", StringComparison.Ordinal)) prefix = prefix[..^3];
        return prefix.Length != 0 && tabLine.StartsWith(prefix, StringComparison.Ordinal) ? tabLine : windowLine;
    }

    /// <summary>The title a capture of this app's window gets, without what only says the app's state.</summary>
    public static string? CaptureTitle(string? window, string? tab, string? app)
    {
        // Edge can append a profile name to the title. Drop it only when the page confirms the prefix.
        if (app == "Microsoft Edge" && !string.IsNullOrWhiteSpace(tab) && window?.StartsWith(tab + " - ", StringComparison.Ordinal) == true)
            window = tab;
        return Naming.Cleaned(CaptureTitle(window, tab), app);
    }

    /// <summary>The first <paramref name="count"/> characters, as Swift's <c>prefix</c> counts them.</summary>
    static string FirstCharacters(string text, int count)
    {
        var info = new StringInfo(text);
        return info.LengthInTextElements <= count ? text : info.SubstringByTextElements(0, count);
    }

    /// <summary>
    /// Only a web origin and path may travel with a capture. Apply the same
    /// rule to the footer, copied text and structured agent context.
    /// </summary>
    static Uri? WebPage(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var page)) return null;
        var scheme = page.Scheme.ToLowerInvariant();
        if (!(scheme == "https" || scheme == "http") || string.IsNullOrEmpty(page.Host)) return null;
        // Leave out the user, password, query and fragment.
        var port = page.IsDefaultPort ? "" : $":{page.Port}";
        return new Uri($"{scheme}://{page.Host}{port}{page.AbsolutePath}");
    }

    readonly Uri? SharedPage => KeepsWordsIn || PageURL is null ? null : WebPage(PageURL);

    readonly string? Location
    {
        get
        {
            if (SharedPage is not Uri page || page.SiteName() is not string host) return SourceHost;
            var path = page.AbsolutePath;
            return host + (page.ExplicitPort() is int port ? $":{port}" : "") + (path == "/" ? "" : path);
        }
    }

    /// <summary>
    /// Some browser titles consist of the address itself. Honor the same
    /// privacy boundary even when that address arrives through the title.
    /// </summary>
    readonly string? SharedTitle => KeepsWordsIn || Title is null ? null : CaptureTitle(Title, null);

    readonly string? Heading
    {
        get
        {
            if (SharedTitle is not string name) return null;
            if (SourceHost is string site)
            {
                foreach (var separator in new[] { " | ", " - ", " – ", " — " })
                {
                    var suffix = separator + site;
                    if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    {
                        name = name[..^suffix.Length];
                        break;
                    }
                }
            }
            if (name.Length == 0) return null;
            if (SharedPage is Uri page && WebPage(name)?.AbsoluteUri == page.AbsoluteUri) return null;
            return name;
        }
    }

    /// <summary>Two visual rows. Keep full, distinct context in copied details.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly string[]? Strip
    {
        get
        {
            if (Source != Sources.Snapario) return null;
            var page = Location;
            if ((Heading ?? page ?? SourceApp) is not string first) return null;
            var seen = new HashSet<string> { first.ToLowerInvariant() };
            var about = new List<string>();
            void Add(string? part)
            {
                if (!string.IsNullOrEmpty(part) && seen.Add(part.ToLowerInvariant())) about.Add(part);
            }
            if (Covered.Length != 0) Add("Private details hidden");
            Add(page);
            Add(SourceApp);
            if (!KeepsWordsIn && Project is string project && project.ToLowerInvariant() != SourceHost?.ToLowerInvariant()) Add(project);
            Add(CreatedAt.ToLocalTime().ToString("t", CultureInfo.CurrentCulture));
            return [first, string.Join("  ·  ", about)];
        }
    }

    /// <summary>Context for Copy Details and the notes window.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly string? Caption
    {
        get
        {
            if (Source != Sources.Snapario) return null;
            var parts = new List<string>();
            foreach (var part in new[] { Heading, Location, SourceApp })
                if (part is not null && !parts.Contains(part)) parts.Add(part);
            if (parts.Count == 0) return null;
            if (Duration is double duration) parts.Add($"{(long)duration.Rounded()} s recording");
            if (PixelWidth is int w && PixelHeight is int h) parts.Add($"{w} × {h} px");
            var local = CreatedAt.ToLocalTime();
            parts.Add(local.ToString("MMM d, yyyy", CultureInfo.CurrentCulture) + ", " + local.ToString("t", CultureInfo.CurrentCulture));
            return string.Join("  ·  ", parts);
        }
    }

    /// <summary>
    /// A protected picture may identify its app and site, but never its page,
    /// project or window title.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly Dictionary<string, string> AgentSource
    {
        get
        {
            var fields = new Dictionary<string, string>();
            if (SourceApp is not null) fields["app"] = SourceApp;
            if (SourceHost is not null) fields["site"] = SourceHost;
            if (!KeepsWordsIn)
            {
                if (Project is not null) fields["project"] = Project;
                if (SharedTitle is not null) fields["title"] = SharedTitle;
                if (SharedPage is not null) fields["page"] = SharedPage.AbsoluteUri;
            }
            return fields;
        }
    }

    /// <summary>The line that introduces the item in copied text.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly string OutgoingTitle
    {
        get
        {
            if (Caption is string caption) return caption;
            if (KeepsWordsIn) return OutgoingName;
            var name = Title ?? SwiftSupport.LastPathComponent(Url);
            // A download or another tool's screenshot has no caption: say at least where from.
            if ((SourceHost ?? SourceApp) is not string origin) return name;
            return $"{name}  ·  from {origin}";
        }
    }

    /// <summary>The file name, without its extension, that a finished picture goes out under.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly string OutgoingName
    {
        get
        {
            if (!KeepsWordsIn) return FileStem;
            return TimeName(Source.IsCapture() ? "Screenshot" : "Picture", CreatedAt);
        }
    }

    /// <summary>A name that says only what kind of thing it is and when it arrived.</summary>
    public static string TimeName(string kind, DateTimeOffset date) =>
        $"{kind} {date.ToLocalTime().ToString("yyyy-MM-dd 'at' HH.mm.ss", CultureInfo.InvariantCulture)}";

    /// <summary>
    /// True when every word of <paramref name="query"/> is in what could go out anyway. An agent searches
    /// with this, so it must not answer by words that are kept in.
    /// </summary>
    public readonly bool Matches(string query)
    {
        var always = new string?[] { OutgoingTitle, SourceApp, SourceHost };
        var named = KeepsWordsIn ? Array.Empty<string?>() : new string?[] { Title, SwiftSupport.LastPathComponent(Url), Project };
        var text = string.Join(" ", always.Concat(named).Where(t => t is not null));
        return SwiftSupport.SplitWhere(query, char.IsWhiteSpace).All(word => SwiftSupport.ContainsStandard(text, word));
    }

    /// <summary>
    /// The file to give another app: the finished picture, or else the original, but never
    /// the original of a picture whose words are kept in, and nothing at all while it is
    /// still being checked. Null means give nothing.
    /// </summary>
    public readonly string? Handout(string? finished)
    {
        if (AwaitingCheck == true) return null;
        return finished ?? (KeepsWordsIn ? null : Url);
    }
}

public static class ShelfSets
{
    /// <summary>Each set cut down to the items <paramref name="include"/> takes, leaving out sets with none.</summary>
    public static List<ShelfSet> Keeping(this IEnumerable<ShelfSet> sets, Func<ShelfItem, bool> include)
    {
        var result = new List<ShelfSet>();
        foreach (var set in sets)
        {
            var items = set.Items.Where(include).ToArray();
            if (items.Length != 0) result.Add(set with { Items = items });
        }
        return result;
    }

    public static List<ShelfSet> Matching(this IEnumerable<ShelfSet> sets, string query) => sets.Keeping(i => i.Matches(query));
}
