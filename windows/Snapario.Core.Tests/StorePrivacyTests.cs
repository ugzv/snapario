namespace Snapario.Core.Tests;

/// <summary>Finding and covering private details, and holding a capture until it has been checked.</summary>
public class StorePrivacyTests
{
    static HiddenArea Found(double x = 0.1, double y = 0.1) => new(new Rect(x, y, 0.2, 0.1), standIn: "name@example.com");

    [Fact]
    public Task EveryPictureIsSearchedOnArrivalAndTheBoxesAreKeptSwitchedOff() => StoreFixture.Run(async f =>
    {
        var found = Found();
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([found]);
        var store = f.Open();
        var item = f.Add(store, "shot");
        await store.Idle();
        var searched = store.Item(item.Id)!.Value;
        Assert.Equal(PrivacyLevel.Details, searched.Searched);
        Assert.Equal(found.Id, Assert.Single(searched.Hidden!).Id);
        // Found, and not covered until asked: showing it and hiding it are one click each.
        Assert.Equal(ShelfItem.PrivacySteps.Hide, searched.PrivacyStep());
    });

    [Fact]
    public Task SearchingAgainNeverTakesOffACoverDrawnByHand() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "cover");
        await store.Idle();
        var drawn = new HiddenArea(new Rect(0.4, 0.4, 0.2, 0.2));
        store.SetMarkup([], [drawn], item.Id);
        // As after an update that finds more than before.
        store.Record(item.Id, (ref ShelfItem i) => i.Searched = PrivacyLevel.None);
        store.SearchForPrivate(item.Id, thenHide: true);
        await store.Idle();
        Assert.Equal([drawn], store.Item(item.Id)!.Value.Covered);
        Assert.Equal(PrivacyLevel.Details, store.Item(item.Id)!.Value.Searched);
    });

    [Fact]
    public Task HidingLeavesAHandDrawnCoverAloneAndRevealingBringsThemAllBack() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "editor");
        await store.Idle();
        var drawn = new HiddenArea(new Rect(0.4, 0.4, 0.2, 0.2));
        var found = Found();
        store.SetMarkup([], [found, drawn], item.Id);
        // The editor's button: only what Snapario found goes back to being shown.
        store.TogglePrivateDetails(item.Id, onlyFound: true);
        Assert.Equal([drawn], store.Item(item.Id)!.Value.Covered);
        Assert.Equal("Private details are showing.", store.Toast);
        store.TogglePrivateDetails(item.Id, onlyFound: true);
        Assert.Equal(2, store.Item(item.Id)!.Value.Covered.Length);
        Assert.Equal("1 private detail swapped for a made-up one.", store.Toast);
        await store.Idle();
    });

    [Fact]
    public Task AskingForHidingOfAPictureNeverSearchedSearchesThenHides() => StoreFixture.Run(async f =>
    {
        var found = Found();
        var searches = 0;
        f.Find = (_, _) => { searches++; return Task.FromResult<List<HiddenArea>?>(searches == 1 ? [] : [found]); };
        var store = f.Open();
        var item = f.Add(store, "late");
        await store.Idle();
        // Searched, and nothing was in it. The rules learn more: it is searched again.
        store.Record(item.Id, (ref ShelfItem i) => i.Searched = PrivacyLevel.None);
        store.TogglePrivateDetails(item.Id);
        await store.Idle();
        Assert.Equal([found], store.Item(item.Id)!.Value.Covered);
        Assert.Equal("1 private detail swapped for a made-up one.", store.Toast);
    });

    [Fact]
    public Task ASearchThatFailsSaysSoOnlyWhenSomeoneWaitsForIt() => StoreFixture.Run(async f =>
    {
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>(null);
        var store = f.Open();
        var item = f.Add(store, "unreadable");
        await store.Idle();
        Assert.Null(store.Toast);
        Assert.Equal(PrivacyLevel.None, store.Item(item.Id)!.Value.Searched);
        store.TogglePrivateDetails(item.Id);
        await store.Idle();
        Assert.Equal("Couldn’t check the picture. Hide private details yourself in Edit.", store.Toast);
    });

    [Fact]
    public Task APictureSearchedUnderOlderRulesIsSearchedAgainAndStaysHiddenIfItWas() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var old = Found(0.3, 0.3);
        var item = f.Add(store, "old rules", tweak: (ref ShelfItem i) =>
        {
            i.Hidden = [old];
            i.Searched = PrivacyLevel.Details;
        });
        await store.Idle();
        // A fresh launch under rules that have not seen this picture yet.
        f.Settings.SetInt(SettingKeys.PrivateSearchRules, 0);
        var better = Found(0.5, 0.5);
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([better]);
        var reopened = f.Open();
        await reopened.Idle();
        var now = reopened.Item(item.Id)!.Value;
        Assert.Equal([better], now.Covered);
        Assert.DoesNotContain(old, now.Hidden!);
        Assert.True(f.Settings.GetInt(SettingKeys.PrivateSearchRules) >= 9);
    });

    /// Prevents: an update taking the covers off pictures it then fails to search.
    [Fact]
    public Task CoversStayUntilANewSearchHasSucceeded() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var old = Found(0.3, 0.3);
        var item = f.Add(store, "old rules", tweak: (ref ShelfItem i) => (i.Hidden, i.Searched) = ([old], PrivacyLevel.Details));
        await store.Idle();
        f.Settings.SetInt(SettingKeys.PrivateSearchRules, 0);
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>(null);
        var failing = f.Open();
        // An agent reads the saved list, also while the search is under way.
        Assert.Equal([old], f.Disk.Items()!.Single().Covered);
        await failing.Idle();
        Assert.Equal([old], failing.Item(item.Id)!.Value.Covered);
        Assert.Equal([old], f.Disk.Items()!.Single().Covered);

        // The next launch makes up for it.
        var better = Found(0.5, 0.5);
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([better]);
        var reopened = f.Open();
        await reopened.Idle();
        Assert.Equal([better], reopened.Item(item.Id)!.Value.Hidden!);
    });

    /// Prevents: details the person had revealed being covered again by an update.
    [Fact]
    public Task ANewSearchLeavesRevealedDetailsRevealed() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "revealed", tweak: (ref ShelfItem i) =>
            (i.Hidden, i.Searched) = ([new HiddenArea(new Rect(0.3, 0.3, 0.2, 0.1), "name@example.com", off: true)], PrivacyLevel.Details));
        await store.Idle();
        f.Settings.SetInt(SettingKeys.PrivateSearchRules, 0);
        var better = Found(0.31, 0.3);
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([better]);
        var reopened = f.Open();
        await reopened.Idle();
        var now = reopened.Item(item.Id)!.Value;
        Assert.Equal(better.Id, Assert.Single(now.Hidden!).Id);
        Assert.Empty(now.Covered);
    });

    [Fact]
    public Task ACaptureFromARuleSourceIsHeldCheckedAndOnlyThenCopied() => StoreFixture.Run(async f =>
    {
        var found = Found();
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([found]);
        var store = f.Open();
        store.SetRule(PrivacyLevel.Details, on: true, new HideRule.Sources.App("slack.exe"), "Slack");
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), new ShelfWindow("Slack", "slack.exe", "general"), hold: true))!.Value;
        Assert.True(store.Item(id)!.Value.AwaitingCheck);
        // Nothing of it is on the clipboard while it waits, and what was there is gone.
        Assert.Null(f.Board.PictureFile);
        await store.Idle();
        store.Release(id);
        await store.Idle();
        var released = store.Item(id)!.Value;
        Assert.Null(released.AwaitingCheck);
        Assert.True(released.Guarded);
        Assert.Equal([found], released.Covered);
        // Copied once checked, and what was copied is the covered picture, under a plain name.
        await store.Idle();
        Assert.NotNull(f.Board.PictureFile);
        Assert.StartsWith("Screenshot ", Path.GetFileName(f.Board.PictureFile));
        Assert.NotEqual(released.Url, f.Board.PictureFile);
    });

    /// Prevents: a held capture pasted bare when its rule is gone by the time it is let go.
    [Fact]
    public Task AHeldCaptureWithAHiddenPartIsNeverCopiedBare() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var shot = StoreFixture.Shot() with { Hidden = [new HiddenArea(new Rect(0.1, 0.1, 0.5, 0.5))] };
        var id = (await store.AddCaptureAsync(shot, null, hold: true))!.Value;
        await store.Idle();
        store.Release(id);
        Assert.Null(f.Board.PictureFile);
        await store.Idle();
        Assert.NotNull(f.Board.PictureFile);
        Assert.NotEqual(store.Item(id)!.Value.Url, f.Board.PictureFile);
    });

    /// Prevents: a capture staying locked for good because its rule asks for names this PC cannot find.
    [Fact]
    public Task TakingBackARuleThatCannotBeMetFreesWhatItHeld() => StoreFixture.Run(async f =>
    {
        f.Find = (levels, _) => Task.FromResult<List<HiddenArea>?>(levels.Contains(PrivacyLevel.People) ? null : [Found()]);
        var store = f.Open();
        var slack = new HideRule.Sources.App("slack.exe");
        store.SetRule(PrivacyLevel.Details | PrivacyLevel.People, on: true, slack, "Slack");
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), new ShelfWindow("Slack", "slack.exe", "general"), hold: true))!.Value;
        await store.Idle();
        store.Release(id);
        await store.Idle();
        Assert.True(store.Item(id)!.Value.AwaitingCheck);
        Assert.Null(f.Board.PictureFile);
        // What is left of the rule is still kept.
        store.SetRule(PrivacyLevel.People, on: false, slack, "Slack");
        await store.Idle();
        var released = store.Item(id)!.Value;
        Assert.Null(released.AwaitingCheck);
        Assert.Single(released.Covered);
    });

    [Fact]
    public Task TheScreenshotFolderGetsOnlyTheMarkedPictureAtReleaseEvenWithoutCopying() => StoreFixture.Run(async f =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(f.Root, "Screenshots")).FullName;
        var store = f.Open();
        var shot = StoreFixture.Shot(300, 180, batch: Guid.NewGuid(), marks: [new Marker(0.5, 0.5, "check this")]);
        var id = (await store.AddCaptureAsync(shot, null, hold: true, screenshotFolder: folder))!.Value;
        await store.Idle();
        Assert.Empty(Directory.GetFileSystemEntries(folder));

        store.Release(id, copy: false);
        await store.Idle();
        Assert.Null(f.Board.PictureFile);
        var item = store.Item(id)!.Value;
        var saved = Assert.Single(Directory.GetFileSystemEntries(folder));
        Assert.Equal(".png", Path.GetExtension(saved));
        var bytes = File.ReadAllBytes(saved);
        Assert.NotEqual(PixelImage.Decode(File.ReadAllBytes(item.Url))!.Pixels, PixelImage.Decode(bytes)!.Pixels);
        StoreFixture.AssertSamePicture(File.ReadAllBytes(store.FileFor(item)!), bytes);

        store.SetMarkup([new Marker(0.2, 0.3, "later")], [], id);
        await store.Idle();
        Assert.Equal(saved, Assert.Single(Directory.GetFileSystemEntries(folder)));
        Assert.Equal(bytes, File.ReadAllBytes(saved));
    });

    [Theory]
    [InlineData(ShelfItem.Sources.ScreenshotFolder)]
    [InlineData(ShelfItem.Sources.Downloads)]
    public Task ANameCollisionKeepsBothFilesAndTheWatcherSkipsOurCopy(ShelfItem.Sources source) => StoreFixture.Run(async f =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(f.Root, "Screenshots")).FullName;
        var existing = Path.Combine(folder, "Inbox.png");
        File.WriteAllText(existing, "existing file");
        var store = f.Open();
        var window = new ShelfWindow("Mail", "mail.exe", "Inbox");
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), window, hold: true, screenshotFolder: folder))!.Value;
        store.Release(id, copy: false);
        await store.Idle();
        Assert.Equal("existing file", File.ReadAllText(existing));
        var saved = Assert.Single(Directory.GetFiles(folder, "*.png"), path => path != existing);
        Assert.True(Naming.IsMade(Path.GetFileNameWithoutExtension(saved), "Inbox"));
        var bytes = File.ReadAllBytes(store.FileFor(store.Item(id)!.Value)!);
        Assert.Equal(bytes, File.ReadAllBytes(saved));

        store.AddFile(saved, source);
        await store.Idle();
        Assert.Equal(id, Assert.Single(store.Items).Id);
        store.Remove([id], forGood: true);
        await store.Idle();
        Assert.Equal(bytes, File.ReadAllBytes(saved));
    });

    [Fact]
    public Task AnUnavailableScreenshotFolderLeavesTheShelfCaptureIntact() => StoreFixture.Run(async f =>
    {
        var path = Path.Combine(f.Root, "Screenshots");
        File.WriteAllText(path, "existing file");
        var store = f.Open();
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: true, screenshotFolder: path))!.Value;
        store.Release(id, copy: false);
        await store.Idle();
        Assert.NotEmpty(f.Toasts.Shown);
        Assert.Equal("existing file", File.ReadAllText(path));
        var item = store.Item(id)!.Value;
        Assert.Null(item.AwaitingCheck);
        Assert.True(File.Exists(item.Url));
    });

    [Fact]
    public Task ACaptureWhoseRuleWasRemovedIsCopiedAsAnyIs() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, false);
        var store = f.Open();
        store.Styles.SetDefault(new CaptureFrame(), StyleLibrary.Slots.Plain);
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), new ShelfWindow("Slack", "slack.exe", null), hold: true))!.Value;
        await store.Idle();
        store.Release(id);
        await store.Idle();
        Assert.Null(store.Item(id)!.Value.AwaitingCheck);
        Assert.Equal(store.Item(id)!.Value.Url, f.Board.PictureFile);
    });

    [Fact]
    public Task ACheckThatFailsLeavesTheCaptureHeldAndNothingCopied() => StoreFixture.Run(async f =>
    {
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>(null);
        var store = f.Open();
        store.SetRule(PrivacyLevel.Details, on: true, new HideRule.Sources.App("slack.exe"), "Slack");
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), new ShelfWindow("Slack", "slack.exe", null), hold: true))!.Value;
        store.Release(id);
        await store.Idle();
        Assert.True(store.Item(id)!.Value.AwaitingCheck);
        Assert.Null(f.Board.PictureFile);
        Assert.Equal("Couldn’t check for private details. Quit and reopen Snapario to try again.", store.Toast);
        // It is checked again at the next launch, with nothing copied then either.
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([]);
        var reopened = f.Open();
        await reopened.Idle();
        Assert.Null(reopened.Item(id)!.Value.AwaitingCheck);
        Assert.Null(f.Board.PictureFile);
    });

    [Fact]
    public Task ARuleSwitchedOnFromAnItemHidesThatItemAtOnce() => StoreFixture.Run(async f =>
    {
        var found = Found();
        f.Find = (_, _) => Task.FromResult<List<HiddenArea>?>([found]);
        var store = f.Open();
        var item = f.Add(store, "mail", tweak: (ref ShelfItem i) => (i.SourceHost, i.SourceBundleID) = ("mail.example.com", "chrome.exe"));
        await store.Idle();
        var (source, name) = HideRule.SourceOf(store.Item(item.Id)!.Value)!.Value;
        store.SetRule(PrivacyLevel.Details, on: true, source, name, item.Id);
        await store.Idle();
        Assert.Equal([found], store.Item(item.Id)!.Value.Covered);
        Assert.True(store.Item(item.Id)!.Value.Guarded);
        // The rule outlives the launch.
        Assert.Single(f.Disk.Rules()!);
        store.SetRule(PrivacyLevel.Details, on: false, source, name);
        Assert.Empty(f.Disk.Rules()!);
    });
}
