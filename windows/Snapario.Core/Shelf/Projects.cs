using System.Text.RegularExpressions;

namespace Snapario.Core;

/// <summary>
/// A project: a folder in a projects folder, with the repositories cloned into it, or only a
/// name the person made up.
/// </summary>
public readonly record struct Project
{
    public string Name { get; init; }
    /// <summary>Where its folder is. Null for one that is only a name.</summary>
    public string? Folder { get; init; }
    /// <summary>Where its repositories were cloned from, each as "github.com/owner/repo" in lower case.</summary>
    public string[] Repositories { get; init; }
    /// <summary>False when the name is an everyday word, which on its own then says nothing.</summary>
    public bool Distinctive { get; init; }

    public Project(string name, string? folder = null, string[]? repositories = null, bool distinctive = true)
    {
        Name = name;
        Folder = folder;
        Repositories = repositories ?? [];
        Distinctive = distinctive;
    }

    /// <summary>
    /// A git remote's address as <c>Repositories</c> holds it, or null for one with no host, such
    /// as a folder on this PC.
    /// </summary>
    public static string? RepositoryFromRemote(string remote)
    {
        var text = SwiftSupport.TrimBlanks(remote);
        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            text = text[(scheme + 3)..];
        }
        else if (text.Contains('@') && text.IndexOf(':') is var colon and >= 0)
        {
            // The short form, "git@host:owner/repo".
            text = text[..colon] + "/" + text[(colon + 1)..];
        }
        else
        {
            return null;
        }
        var user = text.IndexOf('@');
        if (user >= 0) text = text[(user + 1)..];
        var parts = SwiftSupport.SplitOn(text, '/');
        if (parts.Length < 3) return null;
        var colonAt = parts[0].IndexOf(':');
        if (colonAt >= 0) parts[0] = parts[0][..colonAt];
        if (parts[^1].EndsWith(".git", StringComparison.Ordinal)) parts[^1] = parts[^1][..^4];
        return string.Join("/", parts).ToLowerInvariant();
    }

    /// <summary>
    /// True for a page served by this PC, which says nothing by its address alone: the same
    /// port is one project today and another tomorrow.
    /// </summary>
    public static bool IsLocal(string? host)
    {
        if (host is null) return false;
        var lower = host.ToLowerInvariant();
        return new[] { "localhost", "127.0.0.1", "0.0.0.0", "::1" }.Contains(lower) || lower.EndsWith(".localhost", StringComparison.Ordinal);
    }
}

/// <summary>What an item's project rests on.</summary>
public enum ProjectEvidence
{
    /// <summary>Looked for, and nothing said.</summary>
    Nothing,
    /// <summary>Chosen by the person, which nothing then changes by itself.</summary>
    Hand,
    /// <summary>
    /// The folder that what was captured worked in: the server of a local page, the tab of a
    /// terminal, the session of an agent.
    /// </summary>
    Server,
    /// <summary>The page's address, the site or the window title.</summary>
    Address,
    /// <summary>The text in the picture, by a path or more than once.</summary>
    Text,
    /// <summary>One passing mention in the picture, which speaks for this capture only.</summary>
    Mention,
    /// <summary>Other captures of the same local port.</summary>
    Nearby,
}

/// <summary>
/// Which project a capture is from. A project named wrongly hides the capture where it is
/// looked for, so each rule answers only when it is sure, and null is a fine answer.
/// </summary>
public static class Projects
{
    /// <summary>
    /// By what is known about a capture without reading its picture, from the surest clue
    /// down: the repository its page shows, a site the person has given to a project, a site
    /// named after one, and a window title that names one. <paramref name="sites"/> is keyed by lower-case host.
    /// </summary>
    public static string? FindProject(this IReadOnlyList<Project> projects, Uri? page, string? site, string? title,
        IReadOnlyDictionary<string, string> sites)
    {
        if (page is not null && Showing(projects, page) is string found) return found;
        if (site is not null && !Project.IsLocal(site))
        {
            if (sites.TryGetValue(site.ToLowerInvariant(), out var chosen) && projects.Any(p => p.Name == chosen)) return chosen;
            if (Named(projects, site) is string named) return named;
        }
        return title is null ? null : Titled(projects, title, site is not null);
    }

    /// <summary>The project whose repository a page is inside of: its front page, a pull request, a file.</summary>
    static string? Showing(IReadOnlyList<Project> projects, Uri page)
    {
        if (page.SiteName() is not string host) return null;
        var address = (host + Uri.UnescapeDataString(page.AbsolutePath)).ToLowerInvariant() + "/";
        return Shortest(projects.Where(p => p.Repositories.Any(r => address.StartsWith(r + "/", StringComparison.Ordinal))));
    }

    /// <summary>
    /// The project a site is named after: "park.auto" by its whole name, "app.brightpad.com"
    /// or "brightpad.vercel.app" by the name in it.
    /// </summary>
    static string? Named(IReadOnlyList<Project> projects, string host)
    {
        static string Letters(string text) => string.Concat(text.ToLowerInvariant().Where(c => char.IsLetter(c) || char.IsNumber(c)));
        var labels = SwiftSupport.SplitOn(host.ToLowerInvariant(), '.');
        if (labels.Length < 2) return null;
        var shared = new[] { "vercel.app", "netlify.app", "pages.dev", "workers.dev", "fly.dev", "onrender.com", "github.io" };
        var lastTwo = string.Join(".", labels[^2..]);
        var hosted = labels.Length > 2 && shared.Contains(lastTwo);
        // Whole names first, so my.ana.dev is not taken for ana.dev.
        foreach (var whole in hosted ? Array.Empty<string>() : [host, lastTwo])
        {
            if (Shortest(projects.Where(p => Letters(p.Name) == Letters(whole))) is string found) return found;
        }
        var alone = Letters(hosted ? labels[0] : labels[^2]);
        return Shortest(projects.Where(p => p.Distinctive && Letters(p.Name) == alone));
    }

    static readonly Regex TitleParts = new(@"\s+[\-–—|·]\s+", RegexOptions.CultureInvariant);

    /// <summary>
    /// The one project that is a part of a window title, as in "main.swift — snapario". An
    /// everyday word counts only in an app's title, never in a web page's. A terminal may
    /// give the folder's path instead.
    /// </summary>
    static string? Titled(IReadOnlyList<Project> projects, string title, bool onSite)
    {
        var paths = AtPathsIn(projects, title).Select(p => p.Name).ToHashSet();
        if (!onSite && paths.Count == 1) return paths.First();
        var parts = TitleParts.Split(title.ToLowerInvariant()).Where(p => p.Length != 0).Select(SwiftSupport.TrimBlanks).ToHashSet();
        var named = projects.Where(p => (!onSite || p.Distinctive) && parts.Contains(p.Name.ToLowerInvariant())).ToList();
        return named.Count == 1 ? named[0].Name : null;
    }

    /// <summary>
    /// The project the text of a picture is clearly about. A path into its folder
    /// ("~/Dev/snapario") counts for more than the name alone, and one project must have at
    /// least twice what any other has: a list of everything being worked on is about none of
    /// it. The evidence is <c>Mention</c> when it says so only once.
    /// </summary>
    public static (string Name, ProjectEvidence From)? FindProjectIn(this IReadOnlyList<Project> projects, string text)
    {
        var score = new Dictionary<string, int>();
        foreach (var found in AtPathsIn(projects, text)) score[found.Name] = score.GetValueOrDefault(found.Name) + 3;
        var named = ByName(projects);
        foreach (var word in SwiftSupport.SplitWhere(text, c => !(char.IsLetter(c) || char.IsNumber(c) || c == '.' || c == '-' || c == '_')))
        {
            if (named.TryGetValue(Key(word), out var found) && found.Distinctive)
                score[found.Name] = score.GetValueOrDefault(found.Name) + 1;
        }
        var ranked = score.OrderByDescending(p => p.Value).ToList();
        if (ranked.Count == 0) return null;
        var first = ranked[0];
        if (!(first.Value >= 2 * (ranked.Count > 1 ? ranked[1].Value : 0))) return null;
        return (first.Key, first.Value > 1 ? ProjectEvidence.Text : ProjectEvidence.Mention);
    }

    /// <summary>
    /// The project a folder belongs to: the one it is, or is somewhere inside of. Paths are
    /// written with either separator and compared without regard to case, as both kinds of disk are.
    /// </summary>
    public static string? ProjectContaining(this IReadOnlyList<Project> projects, string path)
    {
        foreach (var project in projects)
            if (project.Folder is string folder && PathText.IsInside(path, folder))
                return project.Name;
        return null;
    }

    /// <summary>
    /// The project of each path in a text that leads into a project's folder, as a terminal
    /// writes it: from "~" or from the top.
    /// </summary>
    static List<Project> AtPathsIn(IReadOnlyList<Project> projects, string text)
    {
        var parents = projects.Where(p => p.Folder is not null).Select(p => p.Folder!).Select(folder =>
        {
            var parent = PathText.Parent(folder);
            var home = HomeFolder.Match(parent);
            if (!home.Success) return Pattern(parent);
            // "~" as a terminal shows it, or the home folder of anyone: the same projects are under each.
            return "(?:~|" + AnyHome + ")" + Pattern(parent[home.Length..]);
        }).ToHashSet();
        if (parents.Count == 0) return [];
        var path = new Regex($"(?:{string.Join("|", parents.OrderBy(p => p, StringComparer.Ordinal))}){Separator}([A-Za-z0-9._\\-]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var named = ByName(projects.Where(p => p.Folder is not null).ToList());
        var found = new List<Project>();
        foreach (Match match in path.Matches(text))
            if (named.TryGetValue(Key(match.Groups[1].Value), out var project)) found.Add(project);
        return found;
    }

    /// <summary>A Mac home folder, "/Users/ana", or a Windows one, "C:\Users\ana".</summary>
    static readonly Regex HomeFolder = new(@"^(?:/Users/[^/]+|[A-Za-z]:[\\/]Users[\\/][^\\/]+)", RegexOptions.CultureInvariant);

    const string Separator = @"[\\/]";

    const string AnyHome = @"(?:/Users/[^/\s]+|[A-Za-z]:[\\/]Users[\\/][^\\/\s]+)";

    /// <summary>A path as a pattern in which either separator matches either.</summary>
    static string Pattern(string path) => string.Join(@"[\\/]", path.Split('/', '\\').Select(Regex.Escape));

    /// <summary>Each project under its name as <c>Key</c> writes it.</summary>
    static Dictionary<string, Project> ByName(IReadOnlyList<Project> projects)
    {
        var result = new Dictionary<string, Project>();
        foreach (var project in projects) result.TryAdd(project.Name.ToLowerInvariant(), project);
        return result;
    }

    /// <summary>A word from a text as a name to look up, without the stops and dashes around it.</summary>
    static string Key(string word) => word.Trim('.', '-', '_').ToLowerInvariant();

    /// <summary>Two folders can hold clones of one repository; the plainer name is the project.</summary>
    static string? Shortest(IEnumerable<Project> matches)
    {
        string? best = null;
        foreach (var name in matches.Select(p => p.Name))
        {
            if (best is null) { best = name; continue; }
            var shorter = SwiftSupport.Count(name) != SwiftSupport.Count(best)
                ? SwiftSupport.Count(name) < SwiftSupport.Count(best)
                : string.CompareOrdinal(name, best) < 0;
            if (shorter) best = name;
        }
        return best;
    }
}

public partial record struct ShelfItem
{
    /// <summary>The port of the server on this PC that the captured page came from.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public readonly int? LocalPort
    {
        get
        {
            if (PageURL is null || !Uri.TryCreate(PageURL, UriKind.Absolute, out var page)) return null;
            if (!global::Snapario.Core.Project.IsLocal(page.HostName())) return null;
            return page.ExplicitPort();
        }
    }
}

public static class ShelfItems
{
    /// <summary>
    /// For a local page that nothing else names: the project of the other captures of the
    /// same port within the hour, when they all agree. A server does not become another
    /// project's in a few minutes, though by tomorrow it may.
    ///
    /// Only what a capture says for itself counts, so a project is never handed on from one
    /// borrower to the next, and one passing mention is not enough to speak for others.
    /// </summary>
    public static string? ProjectNearby(this IEnumerable<ShelfItem> items, ShelfItem item)
    {
        if (item.LocalPort is not int port) return null;
        var near = items.Where(i =>
            i.Id != item.Id && i.LocalPort == port && i.Project != null && (i.ProjectFrom ?? ProjectEvidence.Nearby) != ProjectEvidence.Nearby
            && Math.Abs((i.CreatedAt - item.CreatedAt).TotalSeconds) <= 3600).ToList();
        var projects = near.Select(i => i.Project!).ToHashSet();
        if (!(projects.Count == 1 && (near.Count > 1 || near[0].ProjectFrom != ProjectEvidence.Mention))) return null;
        return projects.First();
    }

    /// <summary>
    /// The projects on the shelf, the one with the newest item first, each with how many
    /// items it has.
    /// </summary>
    public static List<(string Name, int Count)> ProjectCounts(this IEnumerable<ShelfItem> items)
    {
        var placed = items.OrderByDescending(i => i.CreatedAt).Select(i => i.Project).Where(p => p != null).Select(p => p!).ToList();
        var counts = new Dictionary<string, int>();
        foreach (var name in placed) counts[name] = counts.GetValueOrDefault(name) + 1;
        var seen = new HashSet<string>();
        return placed.Where(seen.Add).Select(name => (name, counts[name])).ToList();
    }
}
