using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>Captures, recordings and files arriving on the shelf, and what goes on the clipboard with them.</summary>
public class StoreIntakeTests
{
    [Fact]
    public Task ABatchKeepsSeparateFilesInOneSetInClickOrderAndLeavesTheClipboardAlone() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        await store.Idle();
        var before = f.Board.ChangeCount;
        var batch = Guid.NewGuid();
        var ids = new List<Guid>();
        foreach (var width in new[] { 100, 80, 60 })
            ids.Add(store.AddCapture(StoreFixture.Shot(width, 30, batch), null, hold: false)!.Value);
        await store.Idle();
        var set = store.Sets.Single(s => s.Items[0].SetID == batch);
        Assert.Equal(ids, set.Items.Select(i => i.Id));
        Assert.Equal(3, set.Items.Select(i => i.Url).Distinct().Count());
        // A batch goes to the shelf together: nothing is copied once for each item.
        Assert.Equal(before, f.Board.ChangeCount);
    });

    [Fact]
    public Task ACaptureIsSavedUnderItsWindowsNameAndCopiedAtOnce() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, false);
        var store = f.Open();
        var id = store.AddCapture(StoreFixture.Shot(90, 50, window: 7), new ShelfWindow("Contoso Mail", "contoso.exe", "Inbox: today?"), hold: false)!.Value;
        var item = store.Item(id)!.Value;
        Assert.Equal(Path.Combine(f.Disk.Captures, "Inbox today.png"), item.Url);
        Assert.Equal(("Contoso Mail", "contoso.exe", "Inbox: today?"), (item.SourceApp, item.SourceBundleID, item.Title));
        Assert.Equal((90, 50), (item.PixelWidth, item.PixelHeight));
        Assert.Equal(7u, item.CapturedWindow);
        Assert.Equal(new Area(new Rect(10, 20, 90, 50)), item.CapturedArea);
        Assert.True(item.OwnsFile);
        // The plain picture is on the clipboard at once, so a paste never waits.
        Assert.Equal(item.Url, f.Board.PictureFile);
        Assert.Equal(File.ReadAllBytes(item.Url), f.Board.Picture);
        // A window capture gets the design chosen for windows.
        Assert.Equal(CaptureFrame.Backgrounds.Desktop, item.Frame!.Value.Background);
        await store.Idle();
    });

    [Fact]
    public Task ACaptureTakenTwiceInOneSecondIsSavedTwiceWithoutOverwriting() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var window = new ShelfWindow("App", "app.exe", "Same title");
        var one = store.Item(store.AddCapture(StoreFixture.Shot(), window, hold: false)!.Value)!.Value;
        var two = store.Item(store.AddCapture(StoreFixture.Shot(40, 20), window, hold: false)!.Value)!.Value;
        Assert.NotEqual(one.Url, two.Url);
        Assert.Equal("Same title 2.png", Path.GetFileName(two.Url));
        await store.Idle();
    });

    [Fact]
    public Task AHeldCaptureWaitsAndAClipboardMadeEarlierIsNotPastedInItsPlace() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Board.SetText("something copied before");
        var id = store.AddCapture(StoreFixture.Shot(), null, hold: true)!.Value;
        Assert.True(store.Item(id)!.Value.AwaitingCheck);
        Assert.Null(f.Board.Text);
        Assert.Null(f.Board.PictureFile);
        // Nothing of it goes out until it has been checked.
        Assert.Null(store.FileFor(store.Item(id)!.Value));
        await store.Idle();
        Assert.Null(f.Board.PictureFile);
    });

    [Fact]
    public Task ACaptureWithMarksWaitsForItsMarkedPictureBeforeCopying() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Board.SetText("something copied before");
        var marks = new[] { new Marker(0.4, 0.4, "this one") };
        var id = store.AddCapture(StoreFixture.Shot(70, 40, marks: marks), null, hold: false)!.Value;
        // Only the marked picture will do, so the clipboard waits empty until it is drawn.
        Assert.Null(f.Board.Text);
        await store.Idle();
        Assert.NotNull(f.Board.PictureFile);
        Assert.Contains("(notes)", Path.GetFileName(f.Board.PictureFile));
        Assert.True(File.Exists(f.Board.PictureFile));
        Assert.Equal("Copied with 1 mark.", f.Toasts.Shown.Last());
        Assert.NotNull(store.Item(id));
    });

    [Fact]
    public Task ARecordingIsCopiedUnlessARuleCouldCoverItAndAVideoIsNeverHidden() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var file = Path.Combine(f.Disk.Captures, "Recording a.mp4");
        Directory.CreateDirectory(f.Disk.Captures);
        File.WriteAllText(file, "video");
        var id = store.AddRecording(new ShelfRecording(file, new Size(1280, 720), 4.5, new ShelfWindow("Contoso", "contoso.exe", "Demo")));
        var item = store.Item(id)!.Value;
        Assert.Equal((ShelfItem.Kinds.Video, 4.5, 1280, 720), (item.Kind, item.Duration, item.PixelWidth, item.PixelHeight));
        Assert.Equal(new[] { file }, f.Board.Files);
        Assert.Equal("Recording saved and copied.", store.Toast);

        store.SetRule(PrivacyLevel.Details, on: true, new HideRule.Sources.App("contoso.exe"), "Contoso");
        f.Board.Clear();
        var second = Path.Combine(f.Disk.Captures, "Recording b.mp4");
        File.WriteAllText(second, "video");
        store.AddRecording(new ShelfRecording(second, new Size(640, 360), 2, new ShelfWindow("Contoso", "contoso.exe", null)));
        Assert.Empty(f.Board.Files);
        Assert.Equal("Recording saved. A privacy rule blocked automatic copying.", store.Toast);
        // Nothing is searched in a video.
        await store.Idle();
        Assert.All(store.Items, i => Assert.Equal(PrivacyLevel.None, i.Searched));
        store.ReportLostRecording();
        Assert.Equal("Couldn’t save the recording.", store.Toast);
    });

    [Fact]
    public Task APictureThatFailedToSaveGivesNoItem() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        // The captures folder is a file: nothing can be written there.
        Directory.Delete(f.Disk.Captures);
        File.WriteAllText(f.Disk.Captures, "in the way");
        Assert.Null(store.AddCapture(StoreFixture.Shot(), null, hold: false));
        Assert.Empty(store.Items);
        await store.Idle();
    });

    [Fact]
    public Task AFreshCaptureIsNotPlacedUntilItsPageHasBeenRead() => StoreFixture.Run(async f =>
    {
        Directory.CreateDirectory(Path.Combine(f.Projects, "marigold.test"));
        var store = f.Open();
        var id = store.AddCapture(StoreFixture.Shot(), new ShelfWindow("Browser", "chrome.exe", "Marigold"), hold: false)!.Value;
        await store.Idle();
        Assert.Null(store.Item(id)!.Value.ProjectFrom);
        store.Record(id, (ref ShelfItem i) => i.SourceHost = "marigold.test");
        await store.PlaceCaptured(id, "Marigold", []);
        await store.Idle();
        Assert.Equal("marigold.test", store.Item(id)!.Value.Project);
    });

    [Fact]
    public Task ACapturedFileIsNamedAfterWhatTheModelSaysItShows() => StoreFixture.Run(async f =>
    {
        f.NameOf = (path, app) => Task.FromResult<string?>("Orders table " + app);
        var store = f.Open();
        var item = f.Add(store, "IMG_0001", ShelfItem.Sources.Clipboard, tweak: (ref ShelfItem i) =>
        {
            i.Title = null;
            i.SourceApp = "Contoso";
        });
        await store.Idle();
        var named = store.Item(item.Id)!.Value;
        // A clipboard capture of ours is renamed, since the name shows wherever it is dropped.
        Assert.Equal("Orders table Contoso", named.Title);
        Assert.Equal("Orders table Contoso.png", Path.GetFileName(named.Url));
        Assert.True(File.Exists(named.Url));
        Assert.False(File.Exists(item.Url));

        // A capture of Snapario's own is left alone: its path may be on the clipboard.
        var own = f.Add(store, "kept", ShelfItem.Sources.Snapario, tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        var kept = store.Item(own.Id);
        Assert.NotNull(kept);
        Assert.NotNull(kept.Value.Title);
        Assert.StartsWith("Orders table", kept.Value.Title);
        Assert.Equal(own.Url, kept.Value.Url);

        // Turned off, nothing is named.
        f.Settings.SetOn(SettingKeys.NameImages, false);
        var third = f.Add(store, "quiet", tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        Assert.Null(store.Item(third.Id)!.Value.Title);
    });
}
