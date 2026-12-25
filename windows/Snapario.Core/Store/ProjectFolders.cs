namespace Snapario.Core;

/// <summary>The folders there are to sort captures by.</summary>
public sealed class ProjectFolders
{
    readonly ISettings settings;
    readonly string home;
    readonly ISpelling? spelling;
    readonly string? onlyRoot;
    readonly bool windows;
    readonly Lazy<string[]> found;

    /// <param name="settings">Where the folders the person chose are kept.</param>
    /// <param name="home">The person's home folder. Defaults to the user profile.</param>
    /// <param name="spelling">Tells everyday words from names. Without it only a name with a dot or a dash is taken to be a name.</param>
    /// <param name="roots">Look for projects here and nowhere else, as SNAPARIO_PROJECTS does.</param>
    /// <param name="windows">Whether to look in the places a Windows PC keeps projects. Defaults to the system's own.</param>
    public ProjectFolders(ISettings settings, string? home = null, ISpelling? spelling = null, string? roots = null, bool? windows = null)
    {
        this.settings = settings;
        this.home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        this.spelling = spelling;
        onlyRoot = roots ?? (Environment.GetEnvironmentVariable("SNAPARIO_PROJECTS") is { Length: > 0 } other ? other : null);
        this.windows = windows ?? OperatingSystem.IsWindows();
        found = new Lazy<string[]>(() => Find());
    }

    /// <summary>The folders that hold projects: those the person chose, or else those found.</summary>
    public IReadOnlyList<string> Roots => RootsFor(Chosen);

    IReadOnlyList<string> RootsFor(IReadOnlyList<string> chosen) =>
        onlyRoot is not null ? [onlyRoot] : chosen.Count == 0 ? found.Value : chosen;

    /// <summary>The ones the person chose. Set to none, they are found again.</summary>
    public IReadOnlyList<string> Chosen
    {
        get => settings.GetStrings(SettingKeys.ProjectFolders) ?? [];
        set => settings.SetStrings(SettingKeys.ProjectFolders, value.Count == 0 ? null : value.ToArray());
    }

    static readonly string[] MacGuarded = ["Desktop", "Documents", "Downloads", "Library", "Movies", "Music", "Pictures", "Public"];

    /// <summary>
    /// Folders in a Windows profile that are the system's or a sync service's, not the person's
    /// projects. Documents is not among them: it holds projects, and no prompt asks first.
    /// </summary>
    static readonly string[] WindowsGuarded =
        ["AppData", "Desktop", "Downloads", "Music", "Pictures", "Videos", "Favorites", "Links", "Saved Games", "Searches",
         "Contacts", "3D Objects", "Application Data", "Local Settings", "OneDrive"];

    /// <summary>Where a Windows PC usually keeps its repositories, from the profile folder.</summary>
    static readonly string[][] WindowsPlaces =
        [["source", "repos"], ["Documents", "GitHub"], ["Dev"], ["Projects"], ["code"]];

    /// <summary>
    /// Everyone keeps them somewhere else, so they are told by what is in them: three
    /// repositories side by side. Two can be one project's frontend and backend. On Windows the
    /// places projects usually are count with one, since the place says as much as the repositories.
    /// </summary>
    string[] Find()
    {
        var guarded = windows ? WindowsGuarded : MacGuarded;
        var result = new List<string>();
        string[] Holders(string folder, bool deeper)
        {
            if (IsRepository(folder)) return [];
            var inside = FoldersIn(folder);
            if (inside.Where(IsRepository).Take(3).Count() == 3) return [folder];
            return deeper ? inside.SelectMany(f => Holders(f, false)).ToArray() : [];
        }
        var libraryPrefix = Path.Combine(home, "Library") + Path.DirectorySeparatorChar;
        foreach (var folder in FoldersIn(home))
        {
            var name = Path.GetFileName(folder);
            if (guarded.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)) continue;
            if (!windows && RealPath(folder).StartsWith(libraryPrefix, StringComparison.Ordinal)) continue;
            result.AddRange(Holders(folder, true));
        }
        if (windows)
        {
            foreach (var place in WindowsPlaces)
            {
                var folder = Path.Combine(new[] { home }.Concat(place).ToArray());
                // Not a repository itself, and with at least one inside.
                if (Directory.Exists(folder) && !IsRepository(folder) && FoldersIn(folder).Any(IsRepository)) result.Add(folder);
            }
        }
        return result.Distinct(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
    }

    /// <summary>The projects' folders. Read anew each time, so a folder made a minute ago is already one.</summary>
    static IEnumerable<string> Projects(IReadOnlyList<string> roots) =>
        roots.SelectMany(FoldersIn).Where(folder =>
        {
            var name = PathText.Name(folder);
            // Where old and unfinished things go, which no capture is "from".
            return name != "archive" && !name.StartsWith("untitled", StringComparison.Ordinal);
        });

    public List<string> Names() => Projects(Roots).Select(PathText.Name).ToList();

    public List<Project> All() => All(Roots);

    /// <summary>The same list, read on another thread: there can be many repositories.</summary>
    public Task<List<Project>> Scan()
    {
        // The settings are only for the thread this was called on.
        var chosen = Chosen;
        return Task.Run(() => All(RootsFor(chosen)));
    }

    List<Project> All(IReadOnlyList<string> roots) =>
        Projects(roots).Select(folder =>
        {
            var name = PathText.Name(folder);
            // A project's repositories may sit one level down, as a frontend and a backend do.
            var repositories = new[] { folder }.Concat(FoldersIn(folder)).SelectMany(Remotes).ToArray();
            return new Project(name, folder, repositories, IsDistinctive(name));
        }).ToList();

    /// <summary>
    /// The project something in <paramref name="folder"/> is from: the one it lies in, or else the
    /// repository it is part of, wherever that is kept.
    /// </summary>
    public string? ProjectAt(string folder, IReadOnlyList<Project> among) => ProjectAt(folder, among, Chosen);

    /// <summary>The same for several, read on another thread. Null stands for a place that is in no folder.</summary>
    public Task<string?[]> ProjectsAt(IReadOnlyList<string?> folders, IReadOnlyList<Project> among)
    {
        // The settings are only for the thread this was called on.
        var chosen = Chosen;
        return Task.Run(() => folders.Select(f => f is null ? null : ProjectAt(f, among, chosen)).ToArray());
    }

    string? ProjectAt(string folder, IReadOnlyList<Project> among, IReadOnlyList<string> chosen)
    {
        // The system gives real paths, and a projects folder may be a link to another disk.
        var projects = among.Select(p => p with { Folder = p.Folder is null ? null : RealPath(p.Folder) }).ToList();
        if (projects.ProjectContaining(RealPath(folder)) is string inside) return inside;
        if (RepositoryHolding(folder) is not string repo) return null;
        repo = RealPath(repo);
        // A worktree can be anywhere, with its repository among the projects.
        if (projects.ProjectContaining(repo) is string known) return known;
        var homePath = RealPath(home);
        // What is in a projects folder and yet no project was left out on purpose, and what is
        // hidden is a tool's own.
        if (!PathText.IsInside(repo, homePath) || PathText.Same(repo, homePath)) return null;
        if (RootsFor(chosen).Any(root => PathText.IsInside(repo, RealPath(root)))) return null;
        var below = PathText.Parts(repo).Skip(PathText.Parts(homePath).Length);
        if (below.Any(part => part.StartsWith('.') || (windows && part.Equals("AppData", StringComparison.OrdinalIgnoreCase)))) return null;
        return PathText.Name(repo);
    }

    /// <summary>A path with every link in it followed. A path of the other kind than this system's has none.</summary>
    static string RealPath(string path)
    {
        if (PathText.IsWindowsStyle(path) != OperatingSystem.IsWindows()) return PathText.Normalize(path);
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full) ?? "";
            var current = root;
            foreach (var part in full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (info.Exists && info.LinkTarget is not null && info.ResolveLinkTarget(true) is { } target) current = target.FullName;
            }
            return PathText.Normalize(current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return PathText.Normalize(path);
        }
    }

    /// <summary>The repository a folder is in. For one in a worktree, the repository that belongs to.</summary>
    string? RepositoryHolding(string folder)
    {
        var place = PathText.Normalize(folder);
        while (!PathText.Same(place, home) && PathText.Parent(place) != place)
        {
            var git = PathText.Combine(place, ".git");
            if (Directory.Exists(git)) return place;
            if (File.Exists(git))
            {
                // A worktree has a file there instead: "gitdir: <repository>/.git/worktrees/<name>".
                string link;
                try { link = File.ReadAllText(git); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return place; }
                return WorktreeRepository(link) ?? place;
            }
            place = PathText.Parent(place);
        }
        return null;
    }

    /// <summary>The repository a worktree's ".git" file points to, or null for any other file.</summary>
    internal static string? WorktreeRepository(string link)
    {
        if (!link.StartsWith("gitdir: ", StringComparison.Ordinal)) return null;
        var target = link["gitdir: ".Length..].Trim('\r', '\n', ' ');
        // Git writes forward slashes on Windows too.
        var slashed = target.Replace('\\', '/');
        var absolute = slashed.StartsWith('/') || (slashed.Length >= 3 && char.IsAsciiLetter(slashed[0]) && slashed[1] == ':' && slashed[2] == '/');
        var end = slashed.IndexOf("/.git/worktrees/", StringComparison.Ordinal);
        if (!absolute || end < 0) return null;
        var repository = target[..end];
        return PathText.IsWindowsStyle(repository) ? repository.Replace('/', '\\') : repository;
    }

    static bool IsRepository(string folder) => Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git"));

    static string[] FoldersIn(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder)
                .Where(f =>
                {
                    var name = Path.GetFileName(f);
                    if (name.StartsWith('.')) return false;
                    try { return !new DirectoryInfo(f).Attributes.HasFlag(FileAttributes.Hidden); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
                })
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Where the repository in this folder was cloned from.</summary>
    static IEnumerable<string> Remotes(string folder)
    {
        string config;
        try { config = File.ReadAllText(Path.Combine(folder, ".git", "config")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var raw in config.Split('\n'))
        {
            var line = SwiftSupport.TrimBlanks(raw.TrimEnd('\r'));
            if (!line.StartsWith("url = ", StringComparison.Ordinal)) continue;
            if (Project.RepositoryFromRemote(line["url = ".Length..]) is string repository) yield return repository;
        }
    }

    /// <summary>False for a name the dictionary knows, such as "loop": seeing the word proves nothing.</summary>
    public bool IsDistinctive(string name)
    {
        if (name.Contains('.') || name.Contains('-')) return true;
        return spelling?.IsMisspelled(name) ?? false;
    }
}
