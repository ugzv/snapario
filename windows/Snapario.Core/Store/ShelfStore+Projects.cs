namespace Snapario.Core;

/// <summary>Which project each item is from (see <see cref="Projects"/>), found on this PC.</summary>
public sealed partial class ShelfStore
{
    /// <summary>Names that only the shelf or a site has.</summary>
    List<string> ExtraNames(IEnumerable<string> folders)
    {
        var taken = folders.Select(n => n.ToLowerInvariant()).ToHashSet();
        return items.Where(i => i.Project is not null).Select(i => i.Project!).Concat(sites.Values)
            .Where(n => !taken.Contains(n.ToLowerInvariant())).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>What every project there is goes by, for a menu: no repository is read for it.</summary>
    public List<string> ProjectNames
    {
        get
        {
            var folders = ProjectFolders.Names();
            return [.. folders, .. ExtraNames(folders)];
        }
    }

    /// <summary>Every project there is. The folders and their repositories are read off the store's thread.</summary>
    internal async Task<List<Project>> Projects()
    {
        var folders = await ProjectFolders.Scan().ConfigureAwait(false);
        await ui.Switch();
        var names = ExtraNames(folders.Select(f => f.Name));
        return [.. folders, .. names.Select(n => new Project(n, distinctive: ProjectFolders.IsDistinctive(n)))];
    }

    /// <summary>The project a capture just joined, for the moment its place on the shelf stays lit.</summary>
    public string? Joined { get; private set; }

    static readonly TimeSpan Lit = TimeSpan.FromMilliseconds(1400);

    /// <summary>Lights the project's place on the shelf, so a capture is seen to go where it belongs.</summary>
    async Task Light(string project)
    {
        Joined = project;
        Touch();
        await Task.Delay(Lit).ConfigureAwait(false);
        await ui.Switch();
        if (Joined != project) return;
        Joined = null;
        Touch();
    }

    /// <summary>
    /// Places a fresh capture or recording, once its page has been read. A local server is asked
    /// which folder it runs from, which only now is sure to be the one captured.
    /// <paramref name="folders"/> are those the captured app may have been working in, with null
    /// for a place that is in no folder.
    /// </summary>
    public async Task PlaceCaptured(Guid id, string? windowTitle, IReadOnlyList<string?> folders)
    {
        try
        {
            var projects = await Projects().ConfigureAwait(false);
            await ui.Switch();
            if (Item(id) is not ShelfItem item || item.ProjectFrom is not null) return;
            string? server = null;
            if (item.LocalPort is int port)
            {
                var running = await platform.LocalServers.Folders(port).ConfigureAwait(false);
                await ui.Switch();
                server = (await ProjectFolders.ProjectsAt(running, projects).ConfigureAwait(false)).FirstOrDefault(p => p is not null);
                await ui.Switch();
            }
            var open = (await ProjectFolders.ProjectsAt(folders, projects).ConfigureAwait(false)).ToHashSet();
            await ui.Switch();
            await Place(id, projects, windowTitle, server, open).ConfigureAwait(false);
            await ui.Switch();
            if (Item(id)?.Project is string project) _ = Light(project);
        }
        finally
        {
            unread.Remove(id);
            if (unread.Count == 0) SuggestTask();
            // With its page read, the capture's title is as good as it gets without the model.
            if (Item(id) is ShelfItem placed) Name(placed);
        }
    }

    /// <summary>Places every item not placed yet, newest first, one at a time and out of the way.</summary>
    public void PlaceItems()
    {
        if (placing) return;
        placing = true;
        ui.Track(PlaceAll());
    }

    async Task PlaceAll()
    {
        try
        {
            await ui.Yield();
            var projects = await Projects().ConfigureAwait(false);
            await ui.Switch();
            while (projects.Count != 0 && items.LastOrDefault(i => i.ProjectFrom is null && !unread.Contains(i.Id)) is { Url: not null } item)
            {
                await Place(item.Id, projects).ConfigureAwait(false);
                await ui.Switch();
            }
            // With the others placed, a local page that nothing names can take after them.
            foreach (var item in items.Where(i => i.ProjectFrom == ProjectEvidence.Nothing).ToArray())
            {
                if (items.ProjectNearby(item) is string found)
                {
                    Record(item.Id, (ref ShelfItem i) => (i.Project, i.ProjectFrom) = (found, ProjectEvidence.Nearby));
                    RedrawStrip(item.Id);
                }
            }
        }
        finally
        {
            placing = false;
        }
    }

    /// <summary>
    /// The picture is read only when nothing else says where it is from. <paramref name="open"/>
    /// holds the projects the captured app had open, with null for a place that is in none.
    /// </summary>
    async Task Place(
        Guid id, IReadOnlyList<Project> projects, string? windowTitle = null, string? server = null, HashSet<string?>? open = null)
    {
        open ??= [];
        // With no projects there is nothing to look for, and reading a picture takes work.
        if (Item(id) is not ShelfItem item || !(projects.Count != 0 || open.Any(o => o is not null))) return;
        (string Name, ProjectEvidence From)? found = server is null ? null : (server, ProjectEvidence.Server);
        if (found is null)
        {
            var page = item.PageURL is not null && Uri.TryCreate(item.PageURL, UriKind.Absolute, out var uri) ? uri : null;
            if (projects.FindProject(page, item.SourceHost, windowTitle ?? item.Title, sites) is string named)
                found = (named, ProjectEvidence.Address);
        }
        if (found is null && open.Count == 1 && open.First() is string only) found = (only, ProjectEvidence.Server);
        // Text cannot tell that a picture is of no project. With such a place open, the only
        // name in it may be that of a tab behind.
        if (found is null && item.Kind == ShelfItem.Kinds.Image && !open.Contains(null))
        {
            var url = item.Url;
            var text = await Task.Run(() => ReadText(url)).ConfigureAwait(false);
            await ui.Switch();
            // Of several that were open, the picture can only be of one of them.
            List<Project> choices = open.Count == 0
                ? [.. projects]
                : open.Where(n => n is not null).Select(n => n!).Select(name =>
                    projects.Any(p => p.Name == name) ? projects.First(p => p.Name == name) : new Project(name, distinctive: ProjectFolders.IsDistinctive(name))).ToList();
            if (text is not null && choices.FindProjectIn(text) is { } inText) found = (inText.Name, inText.From);
        }
        if (found is null && items.ProjectNearby(item) is string nearby) found = (nearby, ProjectEvidence.Nearby);
        var result = found;
        Record(id, (ref ShelfItem i) =>
        {
            // It may have been placed, by hand or otherwise, while the picture was being read.
            if (i.ProjectFrom is not null) return;
            i.Project = result?.Name;
            i.ProjectFrom = result?.From ?? ProjectEvidence.Nothing;
        });
        if (result is not null) RedrawStrip(id);
    }

    /// <summary>Puts items in a project by hand, or in none. The choice is kept.</summary>
    public void Move(IEnumerable<Guid> ids, string? project)
    {
        foreach (var id in ids.ToArray())
        {
            Record(id, (ref ShelfItem i) => (i.Project, i.ProjectFrom) = (project, ProjectEvidence.Hand));
            RedrawStrip(id);
        }
    }

    /// <summary>The strip under a picture names its project, so one already drawn is drawn again.</summary>
    void RedrawStrip(Guid id)
    {
        if (Item(id) is ShelfItem item && !Exports.Lacks(item)) RefreshExport(id);
    }
}
