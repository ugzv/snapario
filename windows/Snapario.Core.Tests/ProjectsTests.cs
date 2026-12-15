namespace Snapario.Core.Tests;

public class ProjectsTests
{
    static readonly Project[] Projects =
    [
        new("snapario", "/Users/ana/Dev/snapario", ["github.com/ugzv/snapario"]),
        new("brightpad", "/Users/ana/Dev/brightpad", ["github.com/acme/brightpad.com-v2"]),
        new("park.auto", "/Users/ana/Dev/park.auto"),
        new("ana.dev"),
        new("my.ana.dev"),
        // Two folders cloned from one repository, and a name that is an everyday word.
        new("loop-growth", repositories: ["github.com/ugzv/game"]),
        new("loop", "/Users/ana/Dev/loop", ["github.com/ugzv/game"], distinctive: false),
        // In another projects folder, and one the person made up.
        new("harbour", "/Users/ana/Work/clients/harbour"),
        new("Lisbon trip"),
    ];

    public record Capture(string Description, string? Page = null, string? Site = null, string? Title = null,
        Dictionary<string, string>? Sites = null, string? Expected = null)
    {
        public override string ToString() => Description;
    }

    static readonly Capture[] Captures =
    [
        new("a pull request", Page: "https://github.com/ugzv/snapario/pull/7", Site: "github.com", Expected: "snapario"),
        new("a repository with a longer name", Page: "https://github.com/ugzv/snapario-extra", Site: "github.com"),
        new("someone else's repository", Page: "https://github.com/other/thing", Site: "github.com"),
        new("one repository, two folders", Page: "https://github.com/ugzv/game", Site: "github.com", Expected: "loop"),
        new("a site named for its folder", Site: "park.auto", Expected: "park.auto"),
        new("a subdomain", Site: "app.brightpad.com", Expected: "brightpad"),
        new("the whole name before the domain", Site: "my.ana.dev", Expected: "my.ana.dev"),
        new("a hosted preview", Site: "brightpad.vercel.app", Expected: "brightpad"),
        new("an everyday word is not a site's", Site: "loop.so"),
        new("a site the person gave", Site: "Docs.Example", Sites: new() { ["docs.example"] = "snapario" }, Expected: "snapario"),
        new("a given project that is gone", Site: "docs.example", Sites: new() { ["docs.example"] = "gone" }),
        new("a local page says nothing by its address", Site: "localhost", Sites: new() { ["localhost"] = "snapario" }),
        new("an editor's title", Title: "AppDelegate.swift — snapario", Expected: "snapario"),
        new("an everyday word as an app's folder", Title: "main.py — loop", Expected: "loop"),
        new("an everyday word in a page's title", Site: "example.org", Title: "Loop - Help"),
        new("a title naming two projects", Title: "snapario — brightpad"),
        new("a title that only mentions one", Title: "Why snapario is great"),
        new("a terminal's title with a path", Title: "ana@mac: ~/Dev/loop/api", Expected: "loop"),
        new("a path in a page's title", Site: "example.org", Title: "cd ~/Dev/loop"),
        new("a site given to a made-up project", Site: "stays.example", Sites: new() { ["stays.example"] = "Lisbon trip" }, Expected: "Lisbon trip"),
    ];

    public static TheoryData<int> CaptureIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < Captures.Length; i++) data.Add(i);
            return data;
        }
    }

    /// Prevents a capture being filed under the wrong project, where it would be missed.
    [Theory(DisplayName = "A page, a site or a title names its project, or nothing does")]
    [MemberData(nameof(CaptureIndices))]
    public void ProjectByClues(int index)
    {
        var capture = Captures[index];
        var page = capture.Page is { } text ? new Uri(text) : null;
        var found = Projects.FindProject(page, capture.Site, capture.Title, capture.Sites ?? []);
        Assert.True(found == capture.Expected, capture.Description);
    }

    /// Prevents a screen that lists several projects being filed under one of them.
    [Theory(DisplayName = "A picture's text names a project only when one clearly leads")]
    [InlineData("~/Dev/snapario % swift test", "snapario", ProjectEvidence.Text)]
    [InlineData("cd /Users/ana/dev/Snapario", "snapario", ProjectEvidence.Text)]
    [InlineData("Snapario build. snapario, snapario and brightpad", "snapario", ProjectEvidence.Text)]
    [InlineData("Welcome to brightpad", "brightpad", ProjectEvidence.Mention)]
    [InlineData("snapario snapario snapario brightpad brightpad", null, null)]
    [InlineData("~/Dev/snapario ~/Dev/brightpad ~/Dev/park.auto", null, null)]
    [InlineData("for loop in the loop", null, null)]
    [InlineData("~/Dev/loop/main.py", "loop", ProjectEvidence.Text)]
    [InlineData("~/work/clients/harbour $ make", "harbour", ProjectEvidence.Text)]
    [InlineData("~/Other/loop/main.py", null, null)]
    [InlineData("Pricing, Docs and a Sign in button", null, null)]
    public void ProjectByText(string text, string? expected, ProjectEvidence? from)
    {
        var found = Projects.FindProjectIn(text);
        Assert.Equal(expected, found?.Name);
        Assert.Equal(from, found?.From);
    }

    /// Prevents a repository page going unmatched because of how the clone was made.
    [Theory(DisplayName = "Every way of writing a remote reads the same")]
    [InlineData("git@github.com:ugzv/Snapario.git", "github.com/ugzv/snapario")]
    [InlineData("https://github.com/ugzv/snapario", "github.com/ugzv/snapario")]
    [InlineData("ssh://git@github.com:22/ugzv/snapario.git", "github.com/ugzv/snapario")]
    [InlineData("https://token@gitlab.example/group/sub/app.git", "gitlab.example/group/sub/app")]
    [InlineData("/Users/ana/mirror/snapario.git", null)]
    public void RemoteForms(string remote, string? expected)
    {
        Assert.Equal(expected, Project.RepositoryFromRemote(remote));
    }

    /// Prevents a server in a subfolder or worktree going unmatched, or one outside matching.
    [Theory(DisplayName = "A folder belongs to the project it lies in")]
    [InlineData("/Users/ana/Dev/park.auto/frontend", "park.auto")]
    [InlineData("/Users/ana/dev/snapario/.claude/worktrees/x", "snapario")]
    [InlineData("/Users/ana/Dev/snapario", "snapario")]
    [InlineData("/Users/ana/Dev/unknown", null)]
    [InlineData("/private/tmp/preview", null)]
    [InlineData("/Users/ana/Developer/snapario", null)]
    [InlineData("/Users/ana/Dev/snapario-extra", null)]
    [InlineData("/Users/ana/Work/clients/harbour/web", "harbour")]
    public void ProjectOfFolder(string path, string? expected)
    {
        Assert.Equal(expected, Projects.ProjectContaining(path));
    }

    /// Prevents the shelf's project buttons being out of order or counting wrongly.
    [Fact]
    public void ProjectsOnTheShelfAreNewestFirst()
    {
        static ShelfItem Item(string? project, double seconds)
        {
            var item = new ShelfItem($"/tmp/{seconds}.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.FromUnixTimeSeconds((long)seconds));
            item.Project = project;
            return item;
        }
        var counts = new[] { Item("a", 1), Item("b", 2), Item(null, 4), Item("a", 3) }.ProjectCounts();
        Assert.Equal(["a", "b"], counts.Select(c => c.Name));
        Assert.Equal([2, 1], counts.Select(c => c.Count));
    }

    public record Neighbour(double Minutes = 10, string Page = "http://localhost:3000/", string Project = "a", ProjectEvidence? From = ProjectEvidence.Server);

    public record Neighbourhood(string Description, Neighbour[] Neighbours, string Page = "http://localhost:3000/x", string? Expected = null)
    {
        public override string ToString() => Description;
    }

    static readonly Neighbourhood[] Neighbourhoods =
    [
        new("one that knows", [new Neighbour(Page: "http://127.0.0.1:3000/")], Expected: "a"),
        new("too long ago", [new Neighbour(Minutes: 90)]),
        new("another port", [new Neighbour(Page: "http://localhost:8787/")]),
        new("they disagree", [new Neighbour(), new Neighbour(Project: "b")]),
        new("one that only borrowed it", [new Neighbour(From: ProjectEvidence.Nearby)]),
        new("one with no record of how it knows", [new Neighbour(From: null)]),
        new("one passing mention", [new Neighbour(From: ProjectEvidence.Mention)]),
        new("two that mention it", [new Neighbour(From: ProjectEvidence.Mention), new Neighbour(From: ProjectEvidence.Mention)], Expected: "a"),
        new("not a local page", [new Neighbour(Page: "https://example.org/")], Page: "https://example.org/x"),
    ];

    public static TheoryData<int> NeighbourhoodIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < Neighbourhoods.Length; i++) data.Add(i);
            return data;
        }
    }

    /// Prevents a local page taking the project of another day's server or another port's, and
    /// one passing mention being handed from capture to capture until it fills the shelf.
    [Theory(DisplayName = "A local page takes after its neighbours only when they know and agree")]
    [MemberData(nameof(NeighbourhoodIndices))]
    public void ProjectFromNeighbours(int index)
    {
        var example = Neighbourhoods[index];
        static ShelfItem Item(string page, double minutes)
        {
            var item = new ShelfItem($"/tmp/{Guid.NewGuid()}.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario,
                DateTimeOffset.FromUnixTimeSeconds((long)(minutes * 60)));
            item.PageURL = page;
            return item;
        }
        var wanted = Item(example.Page, 0);
        var others = example.Neighbours.Select(neighbour =>
        {
            var other = Item(neighbour.Page, neighbour.Minutes);
            (other.Project, other.ProjectFrom) = (neighbour.Project, neighbour.From);
            return other;
        }).ToList();
        Assert.True(others.Append(wanted).ProjectNearby(wanted) == example.Expected, example.Description);
    }
}
