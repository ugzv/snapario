namespace Snapario.Core.Tests;

public class GrouperTests
{
    static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    static ShelfItem Item(
        double offset, ShelfItem.Sources source = ShelfItem.Sources.Clipboard,
        double? usedAt = null, int? size = null, double? markedUpAt = null)
    {
        var item = new ShelfItem(
            $"/tmp/{offset}-{source.RawValue()}.png", ShelfItem.Kinds.Image,
            source, Start.AddSeconds(offset),
            pixelWidth: size, pixelHeight: size,
            usedAt: usedAt is double used ? Start.AddSeconds(used) : null);
        item.MarkedUpAt = markedUpAt is double marked ? Start.AddSeconds(marked) : null;
        return item;
    }

    const double Gap = Grouper.MaxGap;
    const double Burst = Grouper.BurstWindow;

    static ShelfItem Shot(double time, string app = "Dia", string? site = null, string? bundle = null)
    {
        var shot = Item(time, ShelfItem.Sources.Snapario);
        shot.SourceApp = app;
        shot.SourceHost = site;
        shot.SourceBundleID = bundle;
        return shot;
    }

    public record Case(string Name, ShelfItem[] Items, int[] Expected)
    {
        public override string ToString() => Name;
    }

    static readonly Case[] GroupingCases =
    [
        // Prevents: screenshots taken in one burst landing in separate sets.
        new("burst stays together", [Item(0), Item(Gap), Item(Gap * 2)], [3]),
        // Prevents: unrelated captures merging into one set.
        new("long pause splits", [Item(0), Item(Gap + 1)], [1, 1]),
        // Prevents: a download landing inside a set of screenshots.
        new("captures and files stay apart", [Item(0), Item(1, ShelfItem.Sources.Downloads), Item(2)], [1, 1, 1]),
        // Prevents: a clipboard copy and a saved screenshot of one burst splitting.
        new("capture sources mix", [Item(0), Item(1, ShelfItem.Sources.ScreenshotFolder), Item(2, ShelfItem.Sources.Snapario)], [3]),
        // Prevents: a new screenshot joining a set that was already dragged out.
        new("used set stays closed", [Item(0, usedAt: 5), Item(10)], [1, 1]),
        // Prevents: dragging one item out of a growing set from splitting items that were already in it.
        new("use after arrival keeps the set", [Item(0, usedAt: 20), Item(10)], [2]),
        // Prevents: a new screenshot landing beside, and after, a picture that already got notes.
        new("marked-up set stays closed", [Item(0, markedUpAt: 5), Item(10)], [1, 1]),
        new("notes after arrival keep the set", [Item(0, markedUpAt: 20), Item(10)], [2]),
        // Prevents: arrival order, not time, deciding the sets.
        new("unsorted input", [Item(Gap + 50), Item(0), Item(10)], [2, 1]),
        new("three quick shots leave older shots behind", [Shot(0), Shot(45), Shot(45 + Burst / 2), Shot(45 + Burst)], [1, 3]),
        new("the window measures all three shots", [Shot(0), Shot(45), Shot(45 + Burst / 2), Shot(46 + Burst)], [4]),
        new("an older edit cannot close the new burst",
            [Item(0, markedUpAt: 56), Item(45), Item(50), Item(55), Item(60)], [1, 4]),
        new("a fourth quick shot stays in the burst", [Shot(0), Shot(45), Shot(50), Shot(55), Shot(62)], [1, 4]),
        new("a pause ends a burst", [Shot(0), Shot(4), Shot(9), Shot(36)], [3, 1]),
        new("a steady series from one app stays together", [Shot(0), Shot(24), Shot(52)], [3]),
        new("same bundle despite a name change", [Shot(0, "A", bundle: "app.a"), Shot(40, "B", bundle: "app.a")], [2]),
        new("different apps after a pause", [Shot(0), Shot(25, "Preview")], [1, 1]),
        new("different sites after a pause", [Shot(0, site: "reddit.com"), Shot(25, site: "example.com")], [1, 1]),
        new("same site across browsers", [Shot(0, site: "Example.com"), Shot(30, "Safari", site: "example.com")], [2]),
        new("a fast app switch takes only the recent pair", [Shot(0), Shot(25), Shot(31, "Preview")], [1, 2]),
        new("mixed burst stays together across sites and apps",
            [Shot(0, site: "reddit.com"), Shot(4, site: "example.com"), Shot(8, "Preview"), Shot(40, "Preview")], [3, 1]),
        new("a used shot cannot join a burst", [Item(0, usedAt: 2), Item(3), Item(6)], [1, 2]),
        new("downloads keep their own timing",
            [Item(0, ShelfItem.Sources.Downloads), Item(5, ShelfItem.Sources.Downloads), Item(8, ShelfItem.Sources.Downloads), Item(50, ShelfItem.Sources.Downloads)], [4]),
    ];

    public static TheoryData<int> GroupingIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < GroupingCases.Length; i++) data.Add(i);
            return data;
        }
    }

    [Theory(DisplayName = "Grouping splits and joins sets at the right places")]
    [MemberData(nameof(GroupingIndices))]
    public void Grouping(int index)
    {
        var (name, items, expected) = GroupingCases[index];
        var result = Grouper.Sets(items);
        Assert.True(result.Select(s => s.Items.Length).SequenceEqual(expected), name);
        Assert.Equal(items.OrderBy(i => i.CreatedAt).Select(i => i.Id), result.SelectMany(s => s.Items).Select(i => i.Id));
    }

    public static TheoryData<string, ShelfItem, ShelfItem, bool> DuplicateCases => new()
    {
        // Prevents: CleanShot's copy plus saved file showing as two items.
        { "clipboard and file match", Item(0, size: 800), Item(2, ShelfItem.Sources.ScreenshotFolder, size: 800), true },
        // Prevents: two different screenshots in a quick burst collapsing into one.
        { "different size", Item(0, size: 800), Item(2, ShelfItem.Sources.ScreenshotFolder, size: 600), false },
        { "two clipboard copies", Item(0, size: 800), Item(2, size: 800), false },
        { "too far apart", Item(0, size: 800), Item(Grouper.DuplicateWindow + 1, ShelfItem.Sources.ScreenshotFolder, size: 800), false },
        { "unknown size", Item(0), Item(2, ShelfItem.Sources.ScreenshotFolder), false },
    };

    [Theory(DisplayName = "Duplicate detection only matches one capture seen twice")]
    [MemberData(nameof(DuplicateCases))]
    public void Duplicates(string name, ShelfItem a, ShelfItem b, bool expected)
    {
        Assert.True(Grouper.MayBeSameCapture(a, b) == expected, name);
    }

    /// Prevents: the menu bar counting old or used sets as waiting, and "Clear Used" appearing
    /// the moment a set is dropped, when it may be wanted for a second drop.
    [Fact]
    public void SetIsCurrentWhileFreshAndUnusedOrJustUsed()
    {
        var fresh = new ShelfSet([Item(0)]);
        var used = new ShelfSet([Item(0, usedAt: 1)]);
        var usedTwice = new ShelfSet([Item(0, usedAt: 1), Item(2, usedAt: 100)]);
        var halfUsed = new ShelfSet([Item(0, usedAt: 1), Item(2)]);
        Assert.True(Grouper.IsCurrent(fresh, Start.AddSeconds(Grouper.CurrentWindow)));
        Assert.False(Grouper.IsCurrent(fresh, Start.AddSeconds(Grouper.CurrentWindow + 1)));
        Assert.True(Grouper.IsCurrent(used, Start.AddSeconds(1 + Grouper.ReuseWindow)));
        Assert.False(Grouper.IsCurrent(used, Start.AddSeconds(2 + Grouper.ReuseWindow)));
        // The clock runs from the latest use, so using a set again keeps it at hand longer.
        Assert.True(Grouper.IsCurrent(usedTwice, Start.AddSeconds(100 + Grouper.ReuseWindow)));
        Assert.True(Grouper.IsCurrent(halfUsed, Start.AddSeconds(500)));
    }

    /// Prevents: items being cleared too early, or never leaving the shelf.
    [Fact]
    public void ExpiryWaitsForTheRightLifetime()
    {
        var later = Start.AddSeconds(Grouper.UsedLifetime + 10);
        Assert.False(Grouper.IsExpired(Item(0), later));
        Assert.False(Grouper.IsExpired(Item(0), Start.AddSeconds(Grouper.UnusedLifetime)));
        Assert.True(Grouper.IsExpired(Item(0), Start.AddSeconds(Grouper.UnusedLifetime + 1)));
        Assert.False(Grouper.IsExpired(Item(0, usedAt: 100), later));
        Assert.True(Grouper.IsExpired(Item(0, usedAt: 5), later));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(30)]
    [InlineData(90)]
    public void FixedRetentionCountsFromCreationOrLastUseAndSparesPins(int days)
    {
        var deadline = Start.AddDays(days);
        foreach (var capture in new[] { Item(0), Item(-100, usedAt: 0) })
        {
            Assert.False(Grouper.IsExpired(capture, deadline, keepDays: days));
            Assert.True(Grouper.IsExpired(capture, deadline.AddSeconds(1), keepDays: days));
            Assert.False(Grouper.IsExpired(capture with { Pinned = true }, deadline.AddSeconds(1), keepDays: days));
        }
    }

    [Fact]
    public void DisablingExpiryKeepsOldUsedAndUnusedCaptures()
    {
        var later = Start.AddDays(365);
        Assert.False(Grouper.IsExpired(Item(0), later, keepDays: -1));
        Assert.False(Grouper.IsExpired(Item(0, usedAt: 5), later, keepDays: -1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(14)]
    public void SmartAndUnknownSettingsKeepSeparateLifetimes(int days)
    {
        var later = Start.AddSeconds(Grouper.UsedLifetime + 1);
        Assert.True(Grouper.IsExpired(Item(0, usedAt: 0), later, keepDays: days));
        Assert.False(Grouper.IsExpired(Item(0), later, keepDays: days));
        Assert.True(Grouper.IsExpired(Item(0), Start.AddSeconds(Grouper.UnusedLifetime + 1), keepDays: days));
    }

    [Fact]
    public void RelatedAppsStayTogetherButDistinctProjectsSplitAfterAPause()
    {
        ShelfItem a = Shot(0), b = Shot(35, "Xcode"), c = Shot(68, "Xcode");
        a.Project = "North";
        b.Project = a.Project;
        c.Project = "South";
        Assert.Equal([[a, b], [c]], Grouper.Sets([a, b, c]).Select(s => s.Items));
        Assert.False(Grouper.SuggestsMerge([a], [c]));
        var again = Shot(Grouper.MaxGap + 20);
        Assert.True(Grouper.SuggestsMerge([a], [again]));
        Assert.False(Grouper.SuggestsMerge([a], [Item(35, ShelfItem.Sources.Downloads)]));
    }

    [Fact]
    public void ManualGroupsDoNotAbsorbOtherCapturesOrChangeTheNewestSet()
    {
        ShelfItem a = Shot(0), b = Shot(50), c = Shot(100);
        a.SetID = Guid.NewGuid();
        c.SetID = a.SetID;
        Assert.Equal([[b], [a, c]], Grouper.Sets([a, b, c]).Select(s => s.Items));
        b.SetID = Guid.NewGuid();
        Assert.Equal([[b], [a, c]], Grouper.Sets([b, c, a]).Select(s => s.Items));
    }

    [Fact]
    public void BeforeAndAfterNeedsTheSameSourceAndFrame()
    {
        ShelfItem a = Shot(0), b = Shot(35);
        a.CapturedArea = new Area(new Rect(120, 120, 250, 100));
        b.CapturedArea = a.CapturedArea;
        Assert.True(Grouper.SameFrame(a, b));
        b.SourceApp = "Preview";
        Assert.False(Grouper.SameFrame(a, b));
        b.SourceApp = a.SourceApp;
        b.CapturedArea = b.CapturedArea!.Value with { X = b.CapturedArea.Value.X + 40 };
        Assert.False(Grouper.SameFrame(a, b));
    }

    [Fact]
    public void PinKeepsUsedCapturesAndStopsNewShotsJoiningThem()
    {
        var pinned = Shot(0);
        pinned.Pinned = true;
        Assert.Equal(2, Grouper.Sets([pinned, Shot(1)]).Count);
        pinned.UsedAt = Start;
        var later = Start.AddSeconds(Grouper.UnusedLifetime * 2);
        Assert.False(Grouper.IsExpired(pinned, later));
        Assert.True(Grouper.IsCurrent(new ShelfSet([pinned]), later));
    }

    [Fact]
    public void StackingOnlyReadsPicturesThatCanMatchAndReadsEachOnce()
    {
        var first = Item(0, size: 400);
        var second = Item(1, size: 400);
        var third = Item(2, size: 400);
        var other = Item(3, size: 800);
        var privateShot = Item(4, size: 800);
        privateShot.AwaitingCheck = true;
        var reads = new HashSet<Guid>();
        var stacked = Grouper.Stacked([first, second, third, other, privateShot], item =>
        {
            Assert.True(reads.Add(item.Id));
            return [42];
        });
        Assert.True(stacked.SetEquals([first.Id, second.Id]));
        Assert.True(reads.SetEquals([first.Id, second.Id, third.Id]));
    }

    [Fact]
    public void VisualStackKeepsDistinctOrAnnotatedShotsAndTheNewestCopy()
    {
        var first = Item(0, size: 400);
        var second = Item(1, size: 400);
        var third = Item(2, size: 400);
        var samples = new Dictionary<Guid, byte[]>
        {
            [first.Id] = [10, 30, 210], [second.Id] = [11, 30, 210], [third.Id] = [88, 42, 155],
        };
        Assert.Equal([first.Id], Grouper.Stacked([first, second, third], samples));
        first.Markers = [new Marker(0.3, 0.5)];
        Assert.Empty(Grouper.Stacked([first, second, third], samples));
        Assert.Empty(Grouper.Stacked([second, third], new Dictionary<Guid, byte[]>()));
    }

    [Fact]
    public void TaskSuggestionsCanBridgeInterruptionsWithoutCrossingProjectBoundaries()
    {
        ShelfItem a = Shot(0), b = Shot(Gap + 1, "Terminal"), c = Shot(Gap * 2 + 2, "Cursor");
        a.Project = "Shop";
        b.Project = "Mail";
        c.Project = "Shop";
        var sets = Grouper.Sets([a, b, c]);
        var candidates = Grouper.TaskCandidates(sets, c.CreatedAt);
        Assert.Equal([a.Id, c.Id], candidates.Select(s => s.Id));
        Assert.Empty(Grouper.TaskCandidates(sets, c.CreatedAt.AddSeconds(Grouper.CurrentWindow + 1)));
        c.Project = null;
        Assert.Null(Grouper.TaskProposal(Grouper.Sets([a, b, c]), [0, 1]));
        Assert.Null(Grouper.TaskProposal(sets, [2, -1]));
    }

    [Fact]
    public void TaskSuggestionsKeepProtectedUsedAndManuallyGroupedPicturesOutOfModelInput()
    {
        var now = Start.AddSeconds(Gap * 2);
        var item = Shot(0);
        var fresh = Shot(Gap * 2, "Terminal");
        bool Eligible(ShelfItem a) => Grouper.TaskCandidates(Grouper.Sets([a, fresh]), now).Count != 0;
        Assert.True(Eligible(item));
        item.Guarded = true;
        Assert.False(Eligible(item));
        item.Guarded = null;
        item.Pinned = true;
        Assert.False(Eligible(item));
        item.Pinned = null;
        item.SetID = Guid.NewGuid();
        Assert.False(Eligible(item));
        item.SetID = null;
        item.UsedAt = Start;
        Assert.False(Eligible(item));
    }

    /// A quiet shelf must not pop up for imported items or suppress the captures the user chose.
    [Theory]
    [InlineData(ShelfItem.Sources.Snapario)]
    [InlineData(ShelfItem.Sources.Clipboard)]
    [InlineData(ShelfItem.Sources.ScreenshotFolder)]
    [InlineData(ShelfItem.Sources.Downloads)]
    [InlineData(ShelfItem.Sources.Dropped)]
    public void ShelfOpensOnlyForChosenSources(ShelfItem.Sources source)
    {
        Assert.True(ShelfOpening.All.Shows(source));
        Assert.Equal(source is not (ShelfItem.Sources.Downloads or ShelfItem.Sources.Dropped), ShelfOpening.Captures.Shows(source));
        Assert.Equal(source == ShelfItem.Sources.Snapario, ShelfOpening.Snapario.Shows(source));
        Assert.False(ShelfOpening.Manual.Shows(source));
    }

    /// Prevents the dot leaving while a capture still waits, and an old pinned one asking for a
    /// new look at a moment long past, over and over.
    [Fact]
    public void TheDotWaitsForTheLastUnusedSet()
    {
        var now = Start.AddDays(3);
        DateTimeOffset? Until(params ShelfItem[] items) => Grouper.WaitsUntil(Grouper.Sets(items), now);
        var day = TimeSpan.FromDays(3).TotalSeconds;
        var old = Item(0);
        Assert.Null(Until(old));
        old.Pinned = true;
        Assert.Equal(DateTimeOffset.MaxValue, Until(old));
        old.UsedAt = now;
        Assert.Null(Until(old));
        Assert.Equal(now.AddSeconds(Grouper.CurrentWindow), Until(Item(day - 240), Item(day)));
        Assert.Equal(now.AddSeconds(Grouper.CurrentWindow - 240), Until(Item(day - 240), Item(day, usedAt: day)));
    }
}
