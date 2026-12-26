namespace Snapario.Core.Tests;

/// <summary>The shelf's list: what goes in, what comes out, and what survives a restart.</summary>
public class StoreTests
{
    [Fact]
    public Task AFileIsOnTheShelfOnce() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "first");
        var again = item with { Id = Guid.NewGuid() };
        store.Add(again);
        // A Windows path ignores case and takes either slash.
        var other = new ShelfItem(@"C:\Pictures\Shot.png", ShelfItem.Kinds.File, ShelfItem.Sources.Dropped, DateTimeOffset.Now);
        store.Add(other);
        store.Add(other with { Id = Guid.NewGuid(), Url = "c:/Pictures/shot.PNG" });
        await store.Idle();
        Assert.Equal(2, store.Items.Count);
    });

    [Fact]
    public Task ItemsSurviveARestart() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "kept", tweak: (ref ShelfItem i) => i.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio) { Footer = false });
        await store.Idle();
        // The list is on disk as the next launch, and the agent server, read it.
        Assert.Equal(item.Frame, f.Disk.Items()!.Single().Frame);
        var reopened = f.Open();
        Assert.Equal(item.Id, reopened.Items.Single().Id);
        Assert.Equal(item.Frame, reopened.Items.Single().Frame);
        Assert.Null(reopened.StartupNotice);
    });

    [Fact]
    public Task AListThatCannotBeReadInFullIsKeptAside() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "good");
        await store.Idle();
        var file = Path.Combine(f.Disk.Folder, "items.json");
        var text = File.ReadAllText(file);
        File.WriteAllText(file, text.TrimEnd(']') + ", {\"nonsense\": 1}]");
        var reopened = f.Open();
        Assert.Equal(item.Id, reopened.Items.Single().Id);
        Assert.NotNull(reopened.StartupNotice);
        Assert.Single(Directory.GetFiles(f.Disk.Folder, "items (unreadable *).json"));
    });

    /// Prevents: a list another program holds for a moment being taken for an empty one and written over.
    [Fact]
    public Task AShelfListThatCannotBeOpenedIsNeverWrittenOver() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Add(store, "kept");
        await store.Idle();
        var file = Path.Combine(f.Disk.Folder, "items.json");
        var before = File.ReadAllText(file);
        // Known only from the list, so without the list nobody can say what it shows.
        File.WriteAllText(Path.Combine(f.Disk.Captures, "Recording.mp4"), "video");
        f.Recordings.Known["Recording.mp4"] = (new Size(10, 10), 1);
        ShelfStore blind;
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            blind = f.Open();
            await blind.Idle();
            Assert.Empty(blind.Items);
            Assert.NotNull(blind.StartupNotice);
            f.Add(blind, "while locked");
            await blind.Idle();
        }
        f.Add(blind, "later");
        await blind.Idle();
        Assert.Contains(before, Directory.GetFiles(f.Disk.Folder, "items*.json").Select(File.ReadAllText));
        // Once the old list is out of the way, what is on the shelf now is saved.
        Assert.Equal(new[] { "while locked", "later" }, f.Open().Items.Select(i => i.Title));
    });

    [Fact]
    public Task AFilePutOnTheShelfAgainByAnotherRouteKeepsTheSavedOne() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var now = DateTimeOffset.Now;
        var saved = f.Add(store, "saved", ShelfItem.Sources.ScreenshotFolder, now, tweak: (ref ShelfItem i) => (i.PixelWidth, i.PixelHeight) = (10, 10));
        var clipboard = f.Add(store, "pasted", ShelfItem.Sources.Clipboard, now.AddSeconds(1), tweak: (ref ShelfItem i) => (i.PixelWidth, i.PixelHeight) = (10, 10));
        await store.Idle();
        Assert.Equal(new[] { saved.Id }, store.Items.Select(i => i.Id));
        // The copy that arrived second was ours to delete.
        Assert.False(File.Exists(clipboard.Url));

        // And the other way round: the saved file replaces the clipboard copy.
        var older = f.Add(store, "early", ShelfItem.Sources.Clipboard, now.AddMinutes(5), tweak: (ref ShelfItem i) => (i.PixelWidth, i.PixelHeight) = (12, 12));
        var replacing = f.Add(store, "late", ShelfItem.Sources.ScreenshotFolder, now.AddMinutes(5).AddSeconds(2), tweak: (ref ShelfItem i) => (i.PixelWidth, i.PixelHeight) = (12, 12));
        await store.Idle();
        Assert.DoesNotContain(store.Items, i => i.Id == older.Id);
        Assert.Contains(store.Items, i => i.Id == replacing.Id);
        Assert.False(File.Exists(older.Url));
    });

    /// Prevents: the first of two full-screen screenshots taken in a row being deleted for good.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TwoDifferentScreenshotsOfOneSizeAreBothKept(bool copiedFirst) => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        ShelfItem Arrive(string name, ShelfItem.Sources source, SkiaSharp.SKColor color)
        {
            var item = new ShelfItem(f.Picture(name, color: color), ShelfItem.Kinds.Image, source, DateTimeOffset.Now, pixelWidth: 64, pixelHeight: 40, ownsFile: true);
            store.Add(item);
            return item;
        }
        var sources = new[] { ShelfItem.Sources.Clipboard, ShelfItem.Sources.ScreenshotFolder };
        if (!copiedFirst) Array.Reverse(sources);
        var first = Arrive("first", sources[0], SkiaSharp.SKColors.Red);
        var second = Arrive("second", sources[1], SkiaSharp.SKColors.Blue);
        await store.Idle();
        Assert.Equal(new[] { first.Id, second.Id }, store.Items.Select(i => i.Id));
        Assert.True(File.Exists(first.Url) && File.Exists(second.Url));
        // The real twin of the second one is still told apart from the first.
        var twin = Arrive("twin", sources[0], SkiaSharp.SKColors.Blue);
        await store.Idle();
        Assert.Equal(2, store.Items.Count);
        Assert.Equal(!copiedFirst, File.Exists(twin.Url));
    });

    /// Prevents: a picture that cannot be opened being taken for another one and deleted.
    [Fact]
    public Task APictureThatCannotBeComparedIsKept() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var copied = f.Add(store, "copied", ShelfItem.Sources.Clipboard);
        var broken = Path.Combine(f.Disk.Captures, "broken.png");
        File.WriteAllText(broken, "not a picture");
        store.Add(new ShelfItem(broken, ShelfItem.Kinds.Image, ShelfItem.Sources.ScreenshotFolder, DateTimeOffset.Now, pixelWidth: 64, pixelHeight: 40));
        await store.Idle();
        Assert.Equal(2, store.Items.Count);
        Assert.True(File.Exists(copied.Url));
    });

    [Fact]
    public Task RemovingSendsOwnedFilesToTheRecycleBinAndLeavesTheirOwnersFilesAlone() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var owned = f.Add(store, "owned");
        var downloaded = f.Add(store, "theirs", ShelfItem.Sources.Downloads, owned: false);
        store.Selected = [owned.Id, downloaded.Id];
        store.Remove([owned.Id, downloaded.Id]);
        await store.Idle();
        Assert.Equal(new[] { owned.Url }, f.Trash.Trashed);
        Assert.True(File.Exists(downloaded.Url));
        Assert.Empty(store.Items);
        Assert.Empty(store.Selected);
        Assert.Empty(f.Disk.Items()!);
    });

    [Fact]
    public Task ForGoodDeletesWhatSnaparioOwns() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var owned = f.Add(store, "owned");
        store.Remove([owned.Id], forGood: true);
        Assert.False(File.Exists(owned.Url));
        Assert.Empty(f.Trash.Trashed);
    });

    [Fact]
    public Task PurgeDropsWhatIsGoneOrHasHadItsDay() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var now = DateTimeOffset.Now;
        var missing = f.Add(store, "missing");
        File.Delete(missing.Url);
        var old = f.Add(store, "old", at: now.AddDays(-8));
        var used = f.Add(store, "used", at: now.AddDays(-2), tweak: (ref ShelfItem i) => i.UsedAt = now.AddDays(-2));
        var pinned = f.Add(store, "pinned", at: now.AddDays(-30), tweak: (ref ShelfItem i) => i.Pinned = true);
        var fresh = f.Add(store, "fresh");
        store.Purge();
        await store.Idle();
        Assert.Equal(new[] { pinned.Id, fresh.Id }.Order(), store.Items.Select(i => i.Id).Order());
        // Nobody chose to let the unused one go, so it can be brought back; the used one is gone.
        Assert.Contains(old.Url, f.Trash.Trashed);
        Assert.DoesNotContain(used.Url, f.Trash.Trashed);
        Assert.False(File.Exists(used.Url));
    });

    [Fact]
    public Task PurgeHonorsTheChosenLifetimeAndProtectsPinsAndOriginalFiles() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Settings.SetInt(SettingKeys.KeepDays, 30);
        var now = DateTimeOffset.Now;
        var used = f.Add(store, "used", at: now.AddDays(-40), tweak: (ref ShelfItem i) => i.UsedAt = now.AddDays(-29));
        var pinned = f.Add(store, "pinned", at: now.AddDays(-35), tweak: (ref ShelfItem i) => i.Pinned = true);
        var download = f.Add(store, "download", ShelfItem.Sources.Downloads, now.AddDays(-31), owned: false);
        var old = f.Add(store, "old", at: now.AddDays(-32));

        store.Purge();
        await store.Idle();
        Assert.Equal(new[] { used.Id, pinned.Id }.Order(), store.Items.Select(i => i.Id).Order());
        Assert.Equal(new[] { old.Url }, f.Trash.Trashed);
        Assert.True(File.Exists(used.Url));
        Assert.True(File.Exists(pinned.Url));
        Assert.True(File.Exists(download.Url));
    });

    [Fact]
    public Task ClearUsedKeepsWhatIsPinned() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var plain = f.Add(store, "plain", tweak: (ref ShelfItem i) => i.UsedAt = DateTimeOffset.Now);
        var pinned = f.Add(store, "pinned", tweak: (ref ShelfItem i) => (i.UsedAt, i.Pinned) = (DateTimeOffset.Now, true));
        var unused = f.Add(store, "unused");
        store.ClearUsed();
        Assert.Equal(new[] { pinned.Id, unused.Id }.Order(), store.Items.Select(i => i.Id).Order());
        Assert.DoesNotContain(store.Items, i => i.Id == plain.Id);
    });

    [Fact]
    public Task UndoPutsARemovalBackInItsPlaceWithItsFile() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var items = new[] { "a", "b", "c" }.Select((n, i) => f.Add(store, n, at: DateTimeOffset.Now.AddSeconds(i))).ToList();
        store.Clear([items[1].Id]);
        Assert.Equal(new[] { items[0].Id, items[2].Id }, store.Items.Select(i => i.Id));
        Assert.True(store.CanUndo);
        store.TakeBack();
        Assert.Equal(items.Select(i => i.Id), store.Items.Select(i => i.Id));
        Assert.True(File.Exists(items[1].Url));
        Assert.Empty(f.Trash.Trashed);
        Assert.Null(store.Toast);
        Assert.False(store.CanUndo);
        Assert.Equal(3, f.Open().Items.Count);
    });

    [Theory]
    [InlineData("time")]
    [InlineData("another removal")]
    [InlineData("another message")]
    [InlineData("quitting")]
    public Task OnceUndoIsNoLongerOfferedTheFileGoesToTheRecycleBin(string end) => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var gone = f.Add(store, "gone");
        var other = f.Add(store, "other");
        store.Clear([gone.Id]);
        Assert.Empty(f.Trash.Trashed);
        if (end == "another removal") store.Clear([other.Id]);
        else if (end == "another message") store.Show("Text copied.");
        else if (end == "quitting") store.EndUndo();
        else for (var i = 0; i < 200 && store.CanUndo; i++) await Task.Delay(20);
        await store.Idle();
        // On a slow machine the time for the other one may be up by now as well.
        Assert.Equal(new[] { gone.Url }, end == "another removal" ? f.Trash.Trashed.Take(1) : f.Trash.Trashed);
        store.TakeBack();
        Assert.DoesNotContain(store.Items, i => i.Id == gone.Id);
        Assert.DoesNotContain(f.Open().Items, i => i.Id == gone.Id);
    });

    // No list would name the file any more, and it would stay on the disk unseen.
    [Fact]
    public Task ACrashWhileUndoIsOfferedLeavesNothingBehind() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var item = f.Add(store, "a");
        store.Clear([item.Id]);
        Assert.Equal(item.Id, Assert.Single(f.Open().Items).Id);
        Assert.True(File.Exists(item.Url));
    });

    /// Prevents: pictures on the disk that no list names, when the app ends while they go to the Recycle Bin.
    [Fact]
    public Task ACrashOnTheWayToTheRecycleBinLeavesNothingBehind() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var items = new[] { "a", "b" }.Select(n => f.Add(store, n)).ToList();
        await store.Idle();
        using var hold = new ManualResetEventSlim();
        f.Trash.Before = hold.Wait;
        store.Clear(items.Select(i => i.Id));
        store.EndUndo();
        Assert.Empty(store.Items);
        // Another change is saved meanwhile.
        var late = f.Add(store, "late");
        Assert.Equal([.. items.Select(i => i.Id), late.Id], f.Disk.Items()!.Select(i => i.Id));
        hold.Set();
        await store.Idle();
        Assert.Equal(items.Select(i => i.Url), f.Trash.Trashed);
        Assert.Equal([late.Id], f.Disk.Items()!.Select(i => i.Id));
    });

    /// Prevents: files on a USB drive or a share leaving the shelf because it was unplugged for a moment.
    [Theory]
    [InlineData(@"E:\Photos\a.png", @"E:\")]
    [InlineData(@"\\nas\team\Photos\a.png", @"\\nas\team")]
    public void OnlyAFileWhoseDriveIsThereIsGone(string path, string root)
    {
        Assert.Equal(root, PathText.Root(path));
        Assert.True(ShelfStore.IsGone(path, root, _ => false, r => r == root));
        Assert.False(ShelfStore.IsGone(path, root, _ => false, _ => false));
        Assert.False(ShelfStore.IsGone(path, root, _ => true, _ => true));
        // The drive comes back between the two looks.
        var back = false;
        Assert.False(ShelfStore.IsGone(path, root, _ => back, _ => back = true));
    }

    [Fact]
    public Task AFileOfThePersonsThatWasDeletedLeavesTheShelf() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var download = f.Add(store, "download", ShelfItem.Sources.Downloads, owned: false);
        var kept = f.Add(store, "kept", ShelfItem.Sources.Downloads, owned: false);
        File.Delete(download.Url);
        store.Purge();
        await store.Looking;
        Assert.Equal(kept.Id, Assert.Single(store.Items).Id);
    });

    [Fact]
    public Task PinningASetPinsAllItsItemsAndAgainTakesItOff() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var a = f.Add(store, "a");
        var b = f.Add(store, "b", at: DateTimeOffset.Now.AddSeconds(1));
        var set = store.Sets.Single();
        store.Pin(set);
        Assert.All(store.Items, i => Assert.True(i.Pinned));
        store.Pin(store.Sets.Single());
        Assert.All(store.Items, i => Assert.Null(i.Pinned));
        Assert.Equal(2, store.Items.Count);
    });

    [Fact]
    public Task OnlyCapturesAreGroupedByHand() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var now = DateTimeOffset.Now;
        var a = f.Add(store, "a", at: now.AddMinutes(-30));
        var b = f.Add(store, "b", at: now.AddMinutes(-10));
        Assert.Equal(2, store.Sets.Count);
        store.Selected = [a.Id];
        store.Group([a, b], together: true);
        Assert.Single(store.Sets);
        Assert.Empty(store.Selected);
        store.Group(store.Items, together: false);
        Assert.Equal(2, store.Sets.Count);
        var download = f.Add(store, "d", ShelfItem.Sources.Downloads, owned: false);
        store.Group([a, download], together: true);
        // A download is no capture: nothing changed.
        Assert.Equal(3, store.Sets.Count);
    });

    /// <summary>A renamed download left the shelf, and one downloaded again kept its old place and stayed used.</summary>
    [Fact]
    public Task ADownloadFollowsItsNameAndComesBackAsNew() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var (first, second) = (Path.Combine(f.Root, "a.pdf"), Path.Combine(f.Root, "b.pdf"));
        File.WriteAllText(first, "a");
        store.AddFile(first, ShelfItem.Sources.Downloads);
        await store.Idle();
        Assert.Single(store.Items);
        var item = store.Items[0];
        File.Move(first, second);
        store.FileRenamed(first, second);
        Assert.Equal(second, store.Item(item.Id)!.Value.Url);
        store.MarkUsed([item.Id]);
        store.AddFile(second, ShelfItem.Sources.Downloads);
        await store.Idle();
        Assert.Single(store.Items);
        Assert.NotEqual(item.Id, store.Items[0].Id);
        Assert.Null(store.Items[0].UsedAt);
        Assert.True(File.Exists(second));
    });

    [Fact]
    public Task UsingItemsMarksThemAndTellsTheShelfOnlyWhenItWasByHand() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var a = f.Add(store, "a");
        var used = 0;
        store.OnUsed = () => used++;
        store.MarkUsed([a.Id], byHand: false);
        Assert.NotNull(store.Item(a.Id)!.Value.UsedAt);
        Assert.Equal(0, used);
        store.MarkUsed([a.Id]);
        Assert.Equal(1, used);
    });

    [Fact]
    public Task ChangesAreAnnounced() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var changes = 0;
        store.Changed += () => changes++;
        var a = f.Add(store, "a");
        var afterAdd = changes;
        Assert.True(afterAdd > 0);
        store.Record(a.Id, (ref ShelfItem i) => i.Title = "renamed");
        Assert.True(changes > afterAdd);
        Assert.False(store.Record(Guid.NewGuid(), (ref ShelfItem i) => i.Title = "no one"));
    });

    [Fact]
    public Task ADesignAppliesToAllPickedPicturesOrToNone() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var first = f.Add(store, "first");
        var second = f.Add(store, "second", at: DateTimeOffset.Now.AddSeconds(1));
        var design = new CaptureFrame(CaptureFrame.Backgrounds.Tide);
        Assert.True(store.ApplyStyle(design, [first.Id, second.Id]));
        Assert.All(store.Items, i => Assert.Equal(design, i.Frame));
        // A selection that went stale cannot restyle part of a group.
        Assert.False(store.ApplyStyle(new CaptureFrame(), [first.Id, Guid.NewGuid()]));
        Assert.Equal(design, store.Item(first.Id)!.Value.Frame);
        await store.Idle();
    });

    [Fact]
    public Task NextBackgroundMovesAGroupOnTogether() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var first = f.Add(store, "first", tweak: (ref ShelfItem i) => i.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio));
        var second = f.Add(store, "second", at: DateTimeOffset.Now.AddSeconds(1), tweak: (ref ShelfItem i) => i.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio));
        var ids = new[] { first.Id, second.Id };
        store.NextBackground(ids);
        var look = store.Item(first.Id)!.Value.Frame;
        store.NextBackground(ids);
        Assert.NotEqual(look?.Background, store.Item(first.Id)!.Value.Frame?.Background);
        Assert.Equal(store.Item(first.Id)!.Value.Frame, store.Item(second.Id)!.Value.Frame);
        Assert.Contains("background.", store.Toast);
        await store.Idle();
    });

    [Fact]
    public Task MarkupIsSavedOnlyWhenItChanged() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "marked");
        var mark = new Marker(0.5, 0.5, "look here");
        Assert.False(store.SetMarkup([], [], item.Id));
        Assert.True(store.SetMarkup([mark], [], item.Id));
        var marked = store.Item(item.Id)!.Value;
        Assert.Equal(new[] { mark }, marked.Markers);
        Assert.NotNull(marked.MarkedUpAt);
        Assert.False(store.SetMarkup([mark], [], item.Id));
        Assert.True(store.SetMarkup([], [], item.Id));
        Assert.Null(store.Item(item.Id)!.Value.Markers);
        Assert.Null(store.Item(item.Id)!.Value.MarkedUpAt);
        await store.Idle();
    });

    [Fact]
    public Task ASiteGivenToAProjectTakesItsUnplacedItemsAlong() => StoreFixture.Run(async f =>
    {
        Directory.CreateDirectory(Path.Combine(f.Projects, "snapario"));
        var store = f.Open();
        var onSite = f.Add(store, "site", tweak: (ref ShelfItem i) => (i.SourceHost, i.ProjectFrom) = ("Docs.Example", ProjectEvidence.Nothing));
        var byHand = f.Add(store, "hand", at: DateTimeOffset.Now.AddSeconds(1), tweak: (ref ShelfItem i) => (i.SourceHost, i.ProjectFrom, i.Project) = ("docs.example", ProjectEvidence.Hand, "other"));
        store.AlwaysPlace("Docs.Example", "snapario");
        await store.Idle();
        Assert.Equal("snapario", store.Item(onSite.Id)!.Value.Project);
        Assert.Equal(ProjectEvidence.Hand, store.Item(onSite.Id)!.Value.ProjectFrom);
        Assert.Equal("other", store.Item(byHand.Id)!.Value.Project);
        // The choice is kept for the next launch, and for later captures.
        Assert.Equal("snapario", f.Disk.Sites()["docs.example"]);
        store.AlwaysPlace("docs.example", null);
        Assert.Empty(f.Disk.Sites());
    });

    [Fact]
    public Task ASelectionCanSpanSets() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var a = f.Add(store, "a", at: DateTimeOffset.Now.AddMinutes(-30));
        var b = f.Add(store, "b");
        store.ToggleSelection(a.Id);
        store.ToggleSelection(b.Id);
        Assert.Equal(new[] { a.Id, b.Id }, store.Selection.Select(i => i.Id));
        store.ToggleSelection(a.Id);
        Assert.Equal(new[] { b.Id }, store.Selected);
    });

    [Fact]
    public Task AFileFromAWatchedFolderIsAddedWithItsSizeAndSource() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Front.App = new FrontApp("Notepad", "notepad.exe");
        var screenshot = f.Picture("from-folder", 120, 80);
        store.AddFile(screenshot, ShelfItem.Sources.ScreenshotFolder);
        await store.Idle();
        var item = store.Items.Single();
        Assert.Equal((120, 80), (item.PixelWidth, item.PixelHeight));
        Assert.Equal(ShelfItem.Kinds.Image, item.Kind);
        Assert.Equal(("Notepad", "notepad.exe"), (item.SourceApp, item.SourceBundleID));
        Assert.False(item.OwnsFile);

        // A screenshot folder only holds pictures and videos; a drop can be anything.
        var text = Path.Combine(f.Root, "notes.txt");
        File.WriteAllText(text, "hi");
        store.AddFile(text, ShelfItem.Sources.ScreenshotFolder);
        await store.Idle();
        Assert.Single(store.Items);
        store.AddFile(text, ShelfItem.Sources.Dropped);
        await store.Idle();
        Assert.Equal(ShelfItem.Kinds.File, store.Items.Last().Kind);
    });

    [Theory]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://www.example.org/page\r\nHostUrl=https://cdn.example.net/file.zip\r\n", "cdn.example.net")]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://www.example.org/page\r\nHostUrl=about:internet\r\n", "example.org")]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\n", null)]
    public void ADownloadsSiteIsReadFromTheMarkWindowsPutsOnIt(string stream, string? site)
    {
        Assert.Equal(site, ShelfStore.DownloadHostIn(stream));
    }

    [Fact]
    public Task RecordingsLeftByACutOffSaveComeBack() => StoreFixture.Run(async f =>
    {
        Directory.CreateDirectory(f.Disk.Captures);
        File.WriteAllText(Path.Combine(f.Disk.Captures, "Recording good.mp4"), "video");
        File.WriteAllText(Path.Combine(f.Disk.Captures, "Recording unfinished.mp4"), "video");
        File.WriteAllBytes(Path.Combine(f.Disk.Captures, "stray picture.png"), StoreFixture.Png(4, 4, SkiaSharp.SKColors.Red));
        f.Recordings.Known["Recording good.mp4"] = (new Size(1280, 720), 12.5);
        var store = f.Open();
        await store.Idle();
        var item = Assert.Single(store.Items);
        Assert.Equal((ShelfItem.Kinds.Video, 12.5, 1280), (item.Kind, item.Duration, item.PixelWidth));
        Assert.True(item.OwnsFile);
        // A picture is on the list the moment it is taken: one that is not was not meant to stay.
        Assert.DoesNotContain(store.Items, i => i.Url.EndsWith(".png"));
    });

    [Fact]
    public Task MessagesFadeAndAreHandedToTheSystem() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        store.Show("Details copied.");
        Assert.Equal("Details copied.", store.Toast);
        Assert.Equal(new[] { "Details copied." }, f.Toasts.Shown);
        for (var i = 0; i < 200 && store.Toast is not null; i++) await Task.Delay(20);
        Assert.Null(store.Toast);
    });
}
