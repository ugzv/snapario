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
        var saving = new[] { 100, 80, 60 }.Select(width =>
            store.AddCaptureAsync(StoreFixture.Shot(width, 30, batch), null, hold: false)).ToArray();
        await store.Idle();
        Assert.All(saving, capture => Assert.True(capture.IsCompletedSuccessfully));
        var ids = (await Task.WhenAll(saving)).Select(id => id!.Value);
        var set = store.Sets.Single(s => s.Items[0].SetID == batch);
        Assert.Equal(ids, set.Items.Select(i => i.Id));
        Assert.Equal(3, set.Items.Select(i => i.Url).Distinct().Count());
        // A batch goes to the shelf together: nothing is copied once for each item.
        Assert.Equal(before, f.Board.ChangeCount);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task AScreenshotFinishesWithoutReplacingANewerClipboardCopy(bool hold, bool mark) => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var saving = store.AddCaptureAsync(StoreFixture.Shot(marks: mark ? [new Marker(0.5, 0.5, "note")] : null), null, hold);
        Assert.False(saving.IsCompleted);
        if (mark) await saving;
        f.Board.SetText("later");
        var id = (await saving)!.Value;
        if (hold) store.Release(id);
        await store.Idle();
        Assert.NotNull(store.Item(id));
        Assert.Equal("later", f.Board.Text);
    });

    [Fact]
    public Task ALockedClipboardDoesNotLoseTheScreenshotOrStopTheNextCopy() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Board.SetText("other app");
        f.Board.Locked = true;
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false))!.Value;
        await store.Idle();
        Assert.True(File.Exists(store.Item(id)!.Value.Url));
        Assert.False(store.Clipboard.Holds);
        Assert.Equal("other app", f.Board.Text);
        f.Board.Locked = false;
        var next = (await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false))!.Value;
        Assert.Equal(next, store.Clipboard.Item);
        Assert.True(store.Clipboard.Holds);
    });

    [Fact]
    public Task ACaptureIsSavedUnderItsWindowsNameAndCopiedAtOnce() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, false);
        var store = f.Open();
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(90, 50, window: 7), new ShelfWindow("Contoso Mail", "contoso.exe", "Inbox: today?"), hold: false))!.Value;
        var item = store.Item(id)!.Value;
        Assert.Equal(Path.Combine(f.Disk.Captures, "Inbox - today.png"), item.Url);
        Assert.Equal(("Contoso Mail", "contoso.exe", "Inbox: today?"), (item.SourceApp, item.SourceBundleID, item.Title));
        Assert.Equal((90, 50), (item.PixelWidth, item.PixelHeight));
        Assert.Equal(7u, item.CapturedWindow);
        Assert.Equal(new Area(new Rect(10, 20, 90, 50)), item.CapturedArea);
        Assert.True(item.OwnsFile);
        // The plain picture is on the clipboard at once, so a paste never waits.
        Assert.Equal(item.Url, f.Board.PictureFile);
        Assert.Equal(File.ReadAllBytes(item.Url), f.Board.Picture);
        // With no default chosen, the background takes its colours from the picture.
        Assert.Equal(CaptureFrame.Backgrounds.Adaptive, item.Frame!.Value.Background);
        await store.Idle();
    });

    [Fact]
    public Task ACaptureTakenTwiceInOneSecondIsSavedTwiceWithoutOverwriting() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var window = new ShelfWindow("App", "app.exe", "Same title");
        var one = store.Item((await store.AddCaptureAsync(StoreFixture.Shot(), window, hold: false))!.Value)!.Value;
        var two = store.Item((await store.AddCaptureAsync(StoreFixture.Shot(40, 20), window, hold: false))!.Value)!.Value;
        Assert.NotEqual(one.Url, two.Url);
        Assert.Equal("Same title 2.png", Path.GetFileName(two.Url));
        await store.Idle();
    });

    [Fact]
    public Task AHeldCaptureWaitsAndAClipboardMadeEarlierIsNotPastedInItsPlace() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        f.Board.SetText("something copied before");
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: true))!.Value;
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
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(70, 40, marks: marks), null, hold: false))!.Value;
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
        Assert.Equal(new[] { item.Url }, f.Board.Files);
        Assert.Equal("Video saved and copied.", store.Toast);

        store.SetRule(PrivacyLevel.Details, on: true, new HideRule.Sources.App("contoso.exe"), "Contoso");
        f.Board.Clear();
        var second = Path.Combine(f.Disk.Captures, "Recording b.mp4");
        File.WriteAllText(second, "video");
        store.AddRecording(new ShelfRecording(second, new Size(640, 360), 2, new ShelfWindow("Contoso", "contoso.exe", null)));
        Assert.Empty(f.Board.Files);
        Assert.Equal("Video saved, not copied. You always hide private details there.", store.Toast);
        // Nothing is searched in a video.
        await store.Idle();
        Assert.All(store.Items, i => Assert.Equal(PrivacyLevel.None, i.Searched));
        store.ReportLostRecording();
        Assert.Equal("Couldn’t save the video.", store.Toast);
    });

    // A paste gave "Recording 2026-…" where a drag of the same recording gave its title.
    [Theory]
    [InlineData("Demo", "Demo.mp4", "Demo 2.mp4")]
    [InlineData("Contoso", "Recording 1.mp4", "Recording 2.mp4")]
    [InlineData(null, "Recording 1.mp4", "Recording 2.mp4")]
    public Task ARecordingIsPastedUnderTheNameItIsDraggedOutUnder(string? title, string first, string second) => StoreFixture.Run(f =>
    {
        var store = f.Open();
        Directory.CreateDirectory(f.Disk.Captures);
        foreach (var (number, expected) in new[] { (1, first), (2, second) })
        {
            var file = Path.Combine(f.Disk.Captures, $"Recording {number}.mp4");
            File.WriteAllText(file, $"video {number}");
            var id = store.AddRecording(new ShelfRecording(file, new Size(640, 360), 2, new ShelfWindow("Contoso", "contoso.exe", title)));
            var pasted = Assert.Single(f.Board.Files);
            Assert.Equal(expected, Path.GetFileName(pasted));
            Assert.Equal($"video {number}", File.ReadAllText(pasted));
            Assert.Equal(pasted, store.FileFor(store.Item(id)!.Value));
        }
        Assert.Equal(2, Directory.GetFiles(f.Disk.Captures, "*.mp4").Length);
    });

    [Fact]
    public Task APictureThatFailedToSaveGivesNoItem() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        // The captures folder is a file: nothing can be written there.
        Directory.Delete(f.Disk.Captures);
        File.WriteAllText(f.Disk.Captures, "in the way");
        Assert.Null(await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false));
        Assert.Empty(store.Items);
        await store.Idle();
    });

    [Fact]
    public Task AFreshCaptureIsNotPlacedUntilItsPageHasBeenRead() => StoreFixture.Run(async f =>
    {
        Directory.CreateDirectory(Path.Combine(f.Projects, "marigold.test"));
        var store = f.Open();
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), new ShelfWindow("Browser", "chrome.exe", "Marigold"), hold: false))!.Value;
        await store.Idle();
        Assert.Null(store.Item(id)!.Value.ProjectFrom);
        store.Record(id, (ref ShelfItem i) => i.SourceHost = "marigold.test");
        await store.PlaceCaptured(id, "Marigold", []);
        await store.Idle();
        Assert.Equal("marigold.test", store.Item(id)!.Value.Project);
    });
}
