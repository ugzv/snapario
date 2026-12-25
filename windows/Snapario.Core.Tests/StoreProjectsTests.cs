namespace Snapario.Core.Tests;

/// <summary>Which project each capture is from, and the folders projects are found in.</summary>
public class StoreProjectsTests
{
    /// <summary>The made-up places of the Mac's click-through check: two projects and a worktree of one.</summary>
    sealed class Places
    {
        public StoreFixture Fixture { get; }
        public string Marigold { get; }
        public string Harbour { get; }

        public Places(StoreFixture fixture)
        {
            Fixture = fixture;
            var root = Fixture.Projects;
            Marigold = Path.Combine(root, "marigold.test", "web");
            Directory.CreateDirectory(Marigold);
            Directory.CreateDirectory(Path.Combine(root, "harbour.test", ".git", "worktrees", "fix"));
            Harbour = Path.Combine(Fixture.Root, "elsewhere", "fix");
            Directory.CreateDirectory(Harbour);
            File.WriteAllText(Path.Combine(Harbour, ".git"), $"gitdir: {root}/harbour.test/.git/worktrees/fix\n");
        }
    }

    static async Task<string?> Placed(ShelfStore store, StoreFixture f, string title, params string?[] folders)
    {
        var id = store.Items.First(i => i.Title == title).Id;
        store.Update(id, (ref ShelfItem i) => (i.Project, i.ProjectFrom) = (null, null));
        await store.PlaceCaptured(id, "zsh", folders);
        await store.Idle();
        return store.Item(id)!.Value.Project;
    }

    [Fact]
    public Task WhatTheTabsInFrontWorkedInDecidesTheProject() => StoreFixture.Run(async f =>
    {
        var places = new Places(f);
        // The words in a picture of the second capture are what tell which of two tabs it is of.
        f.Text = path => path.Contains("worded") ? "Order list for marigold.test" : null;
        var store = f.Open();
        f.Add(store, "plain");
        f.Add(store, "worded", at: DateTimeOffset.Now.AddSeconds(1));
        await store.Idle();

        Assert.Equal("harbour.test", await Placed(store, f, "plain", places.Harbour));
        Assert.Null(await Placed(store, f, "plain", places.Marigold, places.Harbour));
        Assert.Equal("marigold.test", await Placed(store, f, "worded", places.Marigold, places.Harbour));
        // A tab that is in no project takes nothing from another: the capture may be of it.
        Assert.Null(await Placed(store, f, "worded", f.Home, places.Marigold));
        Assert.Equal("harbour.test", await Placed(store, f, "worded", places.Harbour));
    });

    [Fact]
    public Task ALocalServerSaysWhichFolderItRunsFrom() => StoreFixture.Run(async f =>
    {
        var places = new Places(f);
        f.Servers.Folders_[3000] = [places.Marigold];
        var store = f.Open();
        f.Add(store, "page", tweak: (ref ShelfItem i) => i.PageURL = "http://localhost:3000/orders");
        await store.Idle();
        Assert.Equal("marigold.test", await Placed(store, f, "page"));
        Assert.Equal(ProjectEvidence.Server, store.Items.Single().ProjectFrom);
    });

    [Fact]
    public Task ASiteNamedAfterAProjectPlacesItsCapturesWhenTheyArrive() => StoreFixture.Run(async f =>
    {
        var places = new Places(f);
        var store = f.Open();
        var item = f.Add(store, "site", tweak: (ref ShelfItem i) => i.SourceHost = "marigold.test");
        await store.Idle();
        var placed = store.Item(item.Id)!.Value;
        Assert.Equal(("marigold.test", ProjectEvidence.Address), (placed.Project, placed.ProjectFrom));
    });

    [Fact]
    public Task APlaceMadeByHandIsNeverChangedByTheShelf() => StoreFixture.Run(async f =>
    {
        var places = new Places(f);
        var store = f.Open();
        var item = f.Add(store, "hand", tweak: (ref ShelfItem i) => i.SourceHost = "marigold.test");
        await store.Idle();
        store.Move([item.Id], "Lisbon trip");
        await store.Idle();
        var moved = store.Item(item.Id)!.Value;
        Assert.Equal(("Lisbon trip", ProjectEvidence.Hand), (moved.Project, moved.ProjectFrom));
        // A name only the shelf has is still a project to pick.
        var projects = await store.Projects();
        Assert.Contains(projects, p => p.Name == "Lisbon trip" && p.Folder is null);
        Assert.Contains(projects, p => p.Name == "marigold.test" && p.Folder is not null);
        Assert.Equal(projects.Select(p => p.Name), store.ProjectNames);
        store.Move([item.Id], null);
        Assert.Equal((null, ProjectEvidence.Hand), (store.Item(item.Id)!.Value.Project, store.Item(item.Id)!.Value.ProjectFrom));
    });

    [Fact]
    public Task ALocalPageThatNothingNamesFollowsTheOtherCapturesOfItsPort() => StoreFixture.Run(async f =>
    {
        var places = new Places(f);
        var store = f.Open();
        var now = DateTimeOffset.Now;
        f.Add(store, "one", at: now.AddMinutes(-5), tweak: (ref ShelfItem i) => (i.PageURL, i.Project, i.ProjectFrom) = ("http://localhost:4000/a", "marigold.test", ProjectEvidence.Server));
        f.Add(store, "two", at: now.AddMinutes(-4), tweak: (ref ShelfItem i) => (i.PageURL, i.Project, i.ProjectFrom) = ("http://localhost:4000/b", "marigold.test", ProjectEvidence.Server));
        var third = f.Add(store, "three", at: now.AddMinutes(-3), tweak: (ref ShelfItem i) => i.PageURL = "http://localhost:4000/c");
        await store.Idle();
        var placed = store.Item(third.Id)!.Value;
        Assert.Equal(("marigold.test", ProjectEvidence.Nearby), (placed.Project, placed.ProjectFrom));
    });

    // MARK: Where projects live

    static string Repo(params string[] parts)
    {
        var folder = Path.Combine(parts);
        Directory.CreateDirectory(Path.Combine(folder, ".git"));
        return folder;
    }

    [Fact]
    public Task ProjectsFoldersAreToldByThreeRepositoriesSideBySide() => StoreFixture.Run(f =>
    {
        foreach (var name in new[] { "a", "b", "c" }) Repo(f.Home, "Dev", name);
        // Two are no folder of projects; one level deeper counts, a third level does not; a repository itself never.
        foreach (var name in new[] { "x", "y" }) Repo(f.Home, "pair", name);
        foreach (var name in new[] { "p", "q", "r" }) Repo(f.Home, "work", "clients", name);
        foreach (var name in new[] { "k", "l", "m" }) Repo(f.Home, "deep", "er", "still", name);
        foreach (var name in new[] { "s", "t", "u" }) Repo(f.Home, "Library", "Caches", name);
        foreach (var name in new[] { "d", "e", "g" }) Repo(f.Home, "Documents", "Code", name);
        foreach (var name in new[] { "v", "w", "z" }) Repo(f.Home, "AppData", "Local", name);
        Repo(f.Home, "alone");

        var mac = new ProjectFolders(f.Settings, f.Home, windows: false);
        Assert.Equal(
            new[] { Path.Combine(f.Home, "AppData", "Local"), Path.Combine(f.Home, "Dev"), Path.Combine(f.Home, "work", "clients") }.Order(),
            mac.Roots.Order());

        // On Windows Documents holds projects too, and no prompt asks first.
        var windows = new ProjectFolders(f.Settings, f.Home, windows: true);
        Assert.Contains(Path.Combine(f.Home, "Documents", "Code"), windows.Roots);
        Assert.DoesNotContain(Path.Combine(f.Home, "AppData", "Local"), windows.Roots);
        Assert.DoesNotContain(Path.Combine(f.Home, "Documents", "Code"), mac.Roots);
    });

    [Fact]
    public Task TheUsualPlacesOnAWindowsPcCountWithOneRepository() => StoreFixture.Run(f =>
    {
        Repo(f.Home, "source", "repos", "api");
        Repo(f.Home, "Documents", "GitHub", "site");
        Repo(f.Home, "code", "tool");
        Directory.CreateDirectory(Path.Combine(f.Home, "Projects", "notes"));
        // A folder of that name with no repository in it says nothing.
        var roots = new ProjectFolders(f.Settings, f.Home, windows: true).Roots;
        Assert.Equal(
            new[] { Path.Combine(f.Home, "Documents", "GitHub"), Path.Combine(f.Home, "code"), Path.Combine(f.Home, "source", "repos") }.Order(),
            roots.Order());
        Assert.Empty(new ProjectFolders(f.Settings, f.Home, windows: false).Roots);
    });

    [Fact]
    public Task FoldersTheyChoseReplaceTheOnesFound() => StoreFixture.Run(f =>
    {
        foreach (var name in new[] { "a", "b", "c" }) Repo(f.Home, "Dev", name);
        var folders = new ProjectFolders(f.Settings, f.Home, windows: false);
        Assert.Equal([Path.Combine(f.Home, "Dev")], folders.Roots);
        var chosen = Path.Combine(f.Home, "mine");
        folders.Chosen = [chosen];
        Assert.Equal([chosen], folders.Roots);
        Assert.Equal([chosen], f.Settings.GetStrings(SettingKeys.ProjectFolders)!);
        folders.Chosen = [];
        Assert.Equal([Path.Combine(f.Home, "Dev")], folders.Roots);
        Assert.Null(f.Settings.GetStrings(SettingKeys.ProjectFolders));
    });

    [Fact]
    public Task AProjectIsAFolderWithTheRepositoriesCloneIntoIt() => StoreFixture.Run(f =>
    {
        var web = Repo(f.Projects, "brightpad", "web");
        File.WriteAllText(Path.Combine(web, ".git", "config"), "[remote \"origin\"]\n\turl = git@github.com:acme/BrightPad-web.git\n\turl = C:\\local\\copy\n");
        Directory.CreateDirectory(Path.Combine(f.Projects, "archive"));
        Directory.CreateDirectory(Path.Combine(f.Projects, "untitled folder"));
        Directory.CreateDirectory(Path.Combine(f.Projects, ".hidden"));
        Directory.CreateDirectory(Path.Combine(f.Projects, "loop"));
        var all = f.Folders(new Words(["loop"])).All();
        Assert.Equal(["brightpad", "loop"], all.Select(p => p.Name).Order());
        var project = all.Single(p => p.Name == "brightpad");
        Assert.Equal(["github.com/acme/brightpad-web"], project.Repositories);
        Assert.Equal(Path.Combine(f.Projects, "brightpad"), project.Folder);
        // Seeing an everyday word proves nothing; a dotted or dashed name does.
        Assert.False(all.Single(p => p.Name == "loop").Distinctive);
        Assert.True(f.Folders().IsDistinctive("park.auto"));
        Assert.True(f.Folders().IsDistinctive("loop-growth"));
        Assert.False(f.Folders().IsDistinctive("loop"));
    });

    sealed class Words(string[] everyday) : ISpelling
    {
        public bool IsMisspelled(string word) => !everyday.Contains(word);
    }

    [Fact]
    public Task ARepositoryOutsideTheProjectsFoldersIsAProjectOnlyUnderTheHomeAndNotHidden() => StoreFixture.Run(f =>
    {
        var folders = f.Folders();
        var among = new List<Project>();
        var side = Repo(f.Home, "side", "tool");
        Directory.CreateDirectory(Path.Combine(side, "src", "deep"));
        Assert.Equal("tool", folders.ProjectAt(Path.Combine(side, "src", "deep"), among));
        // A tool's own checkout is in no project, and neither is a repository elsewhere.
        var hidden = Repo(f.Home, ".cache", "pkg");
        Assert.Null(folders.ProjectAt(hidden, among));
        var elsewhere = Repo(f.Root, "elsewhere", "thing");
        Assert.Null(folders.ProjectAt(elsewhere, among));
        // What is in the projects folder and yet no project was left out on purpose.
        var inProjects = Repo(f.Projects, "left-out");
        Assert.Null(folders.ProjectAt(inProjects, among));
        Assert.Null(folders.ProjectAt(f.Home, among));
    });

    [Fact]
    public void AWorktreesLinkNamesItsRepositoryOnAnyPc()
    {
        Assert.Equal("/Users/ana/Dev/harbour", ProjectFolders.WorktreeRepository("gitdir: /Users/ana/Dev/harbour/.git/worktrees/fix\n"));
        // Git writes forward slashes on Windows, and the path comes back with its own.
        Assert.Equal(@"C:\Users\ana\Dev\harbour", ProjectFolders.WorktreeRepository("gitdir: C:/Users/ana/Dev/harbour/.git/worktrees/fix\r\n"));
        Assert.Null(ProjectFolders.WorktreeRepository("gitdir: ../relative/.git/worktrees/fix"));
        Assert.Null(ProjectFolders.WorktreeRepository("not a link"));
        Assert.Null(ProjectFolders.WorktreeRepository("gitdir: /Users/ana/Dev/harbour/.git/modules/sub"));
    }
}
