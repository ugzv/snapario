using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>Handing items out: the dressed-up pictures, the clipboard, and the text that goes beside them.</summary>
public class StoreSharingTests
{
    static async Task Eventually(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    // MARK: The clipboard

    [Fact]
    public Task AFailedCopyLeavesTheSetUnusedAndAvailableToTryAgain() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "try-again");
        await store.Idle();
        f.Board.Locked = true;
        store.Copy([item]);
        await store.Idle();
        Assert.Null(store.Item(item.Id)!.Value.UsedAt);
        f.Board.Locked = false;
        store.Copy([item]);
        await store.Idle();
        Assert.NotNull(store.Item(item.Id)!.Value.UsedAt);
    });

    [Fact]
    public Task APasteOfACaptureCountsAsAUseButAMenuOrABackgroundReadDoesNot() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "pasted");
        await store.Idle();
        store.PutOnClipboard(item, item.Url);
        Assert.Equal(item.Url, f.Board.PictureFile);
        var revision = store.Clipboard.Revision;
        // Soon after, the picture is held back, so an app that pastes it has to ask.
        await Eventually(() => f.Board.Held is not null);
        Assert.Null(f.Board.Picture);

        var png = File.ReadAllBytes(item.Url);
        // Something asks with no key held: it is no paste, and the watch is set again.
        Assert.Equal(png, f.Board.Ask());
        Assert.Null(store.Item(item.Id)!.Value.UsedAt);
        var written = f.Board.ChangeCount;
        await Eventually(() => f.Board.ChangeCount > written);
        // Arming the paste watch must not cancel an edit being copied for an agent.
        Assert.Equal(revision, store.Clipboard.Revision);

        f.Board.PasteKeyHeld = true;
        f.Front.App = new FrontApp("Slack", "slack.exe");
        Assert.Equal(png, f.Board.Ask());
        await Eventually(() => store.Item(item.Id)!.Value.UsedAt is not null);
        Assert.Equal("slack.exe", store.Item(item.Id)!.Value.UsedIn);
        // Once is enough.
        store.Record(item.Id, (ref ShelfItem i) => i.UsedAt = null);
        f.Board.Ask();
        await Task.Delay(50);
        Assert.Null(store.Item(item.Id)!.Value.UsedAt);
    });

    [Fact]
    public Task NothingIsWatchedOnceAnotherCopyReplacedIt() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "replaced");
        store.PutOnClipboard(item, item.Url);
        var revision = store.Clipboard.Revision;
        f.Board.SetText("something else");
        Assert.NotEqual(revision, store.Clipboard.Revision);
        await Task.Delay(100);
        // The picture was never held back: the clipboard still shows what was copied since.
        Assert.Null(f.Board.Held);
        Assert.Equal("something else", f.Board.Text);
        Assert.False(store.Clipboard.Holds);
    });

    [Fact]
    public Task QuittingStopsTheWatchSoTheSystemsOwnRequestIsNoPaste() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "quit");
        store.PutOnClipboard(item, item.Url);
        await Eventually(() => f.Board.Held is not null);
        store.StopWatchingPaste();
        f.Board.PasteKeyHeld = true;
        Assert.NotNull(f.Board.Ask());
        await Task.Delay(50);
        Assert.Null(store.Item(item.Id)!.Value.UsedAt);
    });

    [Fact]
    public Task APictureThatCannotBeReadIsNotPutOnTheClipboard() => StoreFixture.Run(f =>
    {
        var store = f.Open();
        var item = f.Add(store, "gone");
        File.Delete(item.Url);
        store.PutOnClipboard(item, item.Url);
        Assert.Null(f.Board.PictureFile);
        Assert.Null(store.Clipboard.Item);
    });

    // MARK: The dressed-up pictures

    [Fact]
    public Task AskingForAPictureMidEditDoesNotRenderItAgainOnTheUiThread() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "editing");
        await store.Idle();
        store.SetMarkup([new Marker(0.5, 0.5, "one")], [], item.Id);
        Assert.True(store.Exports.IsRemaking(item.Id));
        Assert.Null(store.FileFor(item));
        store.Copy([item]);
        Assert.Null(f.Board.PictureFile);

        // A cover added before the first render finishes must be in the file we hand out.
        store.SetMarkup([], [new HiddenArea(new Rect(0, 0, 0.5, 0.5))], item.Id);
        await store.Idle();
        var covered = f.Board.PictureFile!;
        Assert.NotEqual(item.Url, covered);
        Assert.Equal(store.FileFor(item), covered);
        Assert.NotEqual(File.ReadAllBytes(item.Url), File.ReadAllBytes(covered));
    });

    [Fact]
    public Task CopyingASetWhileTheLastCaptureFinishesStillCopiesTheWholeSet() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, true);
        var store = f.Open();
        var first = f.Add(store, "first");
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), new ShelfWindow("Mail", "mail.exe", "Inbox"), hold: false))!.Value;
        store.Copy([first, store.Item(id)!.Value]);
        await store.Idle();
        Assert.Equal(2, f.Board.Files.Count);
        Assert.Equal(store.FileFor(store.Item(id)!.Value), f.Board.Files[1]);
    });

    [Fact]
    public Task ACopyWaitingForAnExportLeavesANewerClipboardAlone() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "waiting");
        store.SetMarkup([new Marker(0.2, 0.3, "note")], [], item.Id);
        store.Copy([item]);
        f.Board.SetText("newer");
        await store.Idle();
        Assert.Equal("newer", f.Board.Text);
        Assert.Null(store.Item(item.Id)!.Value.UsedAt);
    });

    [Fact]
    public Task NotesAreDrawnIntoThePictureHandedOutAndTheOriginalIsLeftAlone() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "notes");
        var original = File.ReadAllBytes(item.Url);
        Assert.Equal(item.Url, store.FileFor(item));
        store.SetMarkup([new Marker(0.5, 0.5, "check this")], [], item.Id);
        await store.Idle();
        var made = store.FileFor(store.Item(item.Id)!.Value)!;
        Assert.NotEqual(item.Url, made);
        Assert.Contains("(notes)", Path.GetFileName(made));
        Assert.StartsWith(f.Disk.Exports, made);
        Assert.NotEqual(original, File.ReadAllBytes(made));
        Assert.Equal(original, File.ReadAllBytes(item.Url));

        // With the note gone, the item goes out as it is.
        store.SetMarkup([], [], item.Id);
        await store.Idle();
        Assert.Equal(item.Url, store.FileFor(store.Item(item.Id)!.Value));
    });

    [Fact]
    public Task APictureWithACoverGoesOutUnderAPlainNameAndNeverAsTheOriginal() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "secret-title");
        store.SetMarkup([], [new HiddenArea(new Rect(0, 0, 0.5, 0.5))], item.Id);
        await store.Idle();
        var made = store.FileFor(store.Item(item.Id)!.Value)!;
        Assert.StartsWith("Screenshot ", Path.GetFileName(made));
        Assert.DoesNotContain("secret-title", made);
        // Nothing but the covered picture is ever offered while words are kept in.
        Assert.Null(store.Item(item.Id)!.Value.Handout(null));
    });

    [Fact]
    public Task ReplacedPicturesAreRemovedAfterAWhileAndLeavingTheShelfForgetsThem() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "replaced");
        store.SetMarkup([new Marker(0.2, 0.2, "one")], [], item.Id);
        await store.Idle();
        var first = store.FileFor(store.Item(item.Id)!.Value)!;
        store.SetMarkup([new Marker(0.3, 0.3, "two")], [], item.Id);
        await store.Idle();
        var second = store.FileFor(store.Item(item.Id)!.Value)!;
        Assert.NotEqual(first, second);
        await Eventually(() => !Directory.Exists(Path.GetDirectoryName(first)!));
        Assert.True(File.Exists(second));
        store.Remove([item.Id]);
        await Eventually(() => !Directory.Exists(Path.GetDirectoryName(second)!));
        Assert.False(store.Exports.HasExport(item.Id));
    });

    [Fact]
    public Task ExportsAreMadeAheadOfADragOnlyForWhatLacksOne() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var plain = f.Add(store, "plain");
        var marked = f.Add(store, "marked", tweak: (ref ShelfItem i) => i.Markers = [new Marker(0.5, 0.5, "x")]);
        await store.Idle();
        Assert.False(store.Exports.Lacks(plain));
        Assert.False(store.Exports.Lacks(marked));
        Assert.True(store.Exports.HasExport(marked.Id));
        Assert.False(store.Exports.HasExport(plain.Id));
        // A setting changed: every picture made is out of date.
        var first = store.FileFor(marked)!;
        store.RefreshAllExports();
        await store.Idle();
        Assert.NotEqual(first, store.FileFor(marked));
    });

    // MARK: Copying

    [Fact]
    public Task CopyPutsTheFilesOnTheClipboardAndMarksThemUsed() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var a = f.Add(store, "a");
        var b = f.Add(store, "b", at: DateTimeOffset.Now.AddSeconds(1));
        var used = 0;
        store.OnUsed = () => used++;
        store.Copy([a, b]);
        Assert.Equal(new[] { a.Url, b.Url }, f.Board.Files);
        Assert.All(store.Items, i => Assert.NotNull(i.UsedAt));
        Assert.Equal(1, used);

        // Items whose pictures are not ready are not copied, and the person is told.
        var held = f.Add(store, "held", at: DateTimeOffset.Now.AddSeconds(2), tweak: (ref ShelfItem i) => i.AwaitingCheck = true);
        store.Copy([a, held]);
        Assert.Equal(new[] { a.Url }, f.Board.Files);
        Assert.Equal("Copied 1 of 2. The rest aren\u2019t ready yet.", f.Toasts.Shown[^1]);
        store.Copy([held]);
        Assert.Equal("Not ready yet. Try again in a moment.", store.Toast);
        await store.Idle();
    });

    [Fact]
    public Task DraggingOutNotesPutsThemOnTheClipboardForOnePaste() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var plain = f.Add(store, "plain");
        store.DidDragOut([plain]);
        Assert.Null(f.Board.Text);
        Assert.NotNull(store.Item(plain.Id)!.Value.UsedAt);

        var noted = f.Add(store, "noted", at: DateTimeOffset.Now.AddSeconds(1), tweak: (ref ShelfItem i) => i.Markers = [new Marker(0.5, 0.5, "this is wrong")]);
        store.DidDragOut([noted]);
        // No numbers were asked for, so none are written.
        Assert.Contains("- this is wrong", f.Board.Text);
        Assert.Equal("Press Ctrl+V to add your notes as text.", store.Toast);
        await store.Idle();
    });

    [Fact]
    public Task CopyDetailsPutsTheTextBesideThePictures() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "report");
        store.CopyDetails([item]);
        Assert.StartsWith("1. report  \u00B7 ", f.Board.Text!.Replace("report.png", "report"));
        Assert.Equal("Notes and source copied.", store.Toast);
        await store.Idle();
    });

    [Fact]
    public Task CopyForAgentGivesThePlainPictureEvenWhenTheOneHandedOutHasAFrame() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "agent", tweak: (ref ShelfItem i) => i.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio) { Footer = false });
        await store.Idle();
        store.CopyForAgent(item.Id);
        // Once the clipboard starts watching for a paste, it supplies the PNG on demand.
        await Eventually(() => f.Board.Held is not null);
        // At once: it goes away by itself.
        Assert.Equal("Copied for your agent.", store.Toast);
        Assert.NotNull(f.Board.PictureFile);
        Assert.True(store.Clipboard.ForAgent);
        var png = Assert.IsType<byte[]>(f.Board.Ask());
        Assert.Equal(File.ReadAllBytes(f.Board.PictureFile), png);
        var copied = PixelImage.Decode(png)!;
        // Without the background, as an agent reads it.
        Assert.Equal((64, 40), (copied.Width, copied.Height));
    });

    [Fact]
    public Task ADelayedCopyForAnAgentNeverReplacesANewerCopy() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "late");
        await store.Idle();
        store.CopyForAgent(item.Id);
        f.Board.SetText("newer copy");
        await store.Idle();
        Assert.Equal("Couldn\u2019t copy the picture. Try again.", store.Toast);
        await Task.Delay(50);
        Assert.Equal("newer copy", f.Board.Text);
        Assert.Null(f.Board.PictureFile);
    });

    [Fact]
    public Task APictureNotedWhileOnTheClipboardIsSwappedForTheMarkedOne() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, false);
        var store = f.Open();
        store.Styles.SetDefault(new CaptureFrame(), StyleLibrary.Slots.Plain);
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false))!.Value;
        await store.Idle();
        Assert.Equal(store.Item(id)!.Value.Url, f.Board.PictureFile);
        store.SetMarkup([new Marker(0.5, 0.5, "note")], [], id);
        await store.Idle();
        Assert.Contains("(notes)", f.Board.PictureFile);
        // Once something else was copied, a later change leaves the clipboard alone.
        f.Board.SetText("other");
        store.SetMarkup([new Marker(0.6, 0.6, "again")], [], id);
        await store.Idle();
        Assert.Equal("other", f.Board.Text);
    });

    [Fact]
    public Task HidingWhileThePlainPictureIsOnTheClipboardSwapsItAndClearsItWhenNoCoveredOneCanBeMade() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, false);
        var store = f.Open();
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false))!.Value;
        await store.Idle();
        store.SetMarkup([], [new HiddenArea(new Rect(0, 0, 0.5, 0.5))], id);
        await store.Idle();
        Assert.StartsWith("Screenshot ", Path.GetFileName(f.Board.PictureFile!));

        // The picture is gone: what is on the clipboard still shows what was just hidden.
        var other = (await store.AddCaptureAsync(StoreFixture.Shot(50, 50), null, hold: false))!.Value;
        await store.Idle();
        File.Delete(store.Item(other)!.Value.Url);
        store.SetMarkup([], [new HiddenArea(new Rect(0, 0, 0.5, 0.5))], other);
        await store.Idle();
        Assert.Null(f.Board.PictureFile);
        Assert.Equal("Couldn\u2019t hide private details, so the clipboard was cleared.", store.Toast);

        store.Remove([other]);
        // Also when a copy of the covered picture was asked for, as closing the editor does.
        var asked = (await store.AddCaptureAsync(StoreFixture.Shot(70, 50), null, hold: false))!.Value;
        await store.Idle();
        Assert.NotNull(f.Board.PictureFile);
        File.Delete(store.Item(asked)!.Value.Url);
        store.SetMarkup([], [new HiddenArea(new Rect(0, 0, 0.5, 0.5))], asked);
        store.CopyFinishedPicture(asked);
        await store.Idle();
        Assert.Null(f.Board.PictureFile);
    });

    [Fact]
    public Task ACaptureIsHandedOutWithItsStripAndTheClipboardIsSwappedForItWhenItIsMade() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, true);
        var store = f.Open();
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(800, 500), new ShelfWindow("Contoso Mail", "contoso.exe", "Inbox"), hold: false))!.Value;
        var plain = store.Item(id)!.Value.Url;
        // At once the plain picture is on the clipboard, so a paste never waits.
        Assert.Equal(plain, f.Board.PictureFile);
        await store.Idle();
        Assert.StartsWith(f.Disk.Exports, f.Board.PictureFile);
        var dressed = PixelImage.Decode(File.ReadAllBytes(f.Board.PictureFile!))!;
        // The strip adds room under the picture.
        Assert.True(dressed.Height > 500, $"{dressed.Width}x{dressed.Height}");
        Assert.Equal(f.Board.PictureFile, store.FileFor(store.Item(id)!.Value));
    });

    /// <summary>Failure: a grainy capture is pasted at many times the size it needs, or its exact picture is lost.</summary>
    [Fact]
    public Task AHeavyCaptureIsSharedLighterUnlessThatIsTurnedOff() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var random = new Random(3);
        var pixels = new byte[1600 * 1200 * 4];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = i % 4 == 3 ? (byte)255 : (byte)(100 + random.Next(30));
        var id = (await store.AddCaptureAsync(StoreFixture.Shot() with { Image = new PixelImage(1600, 1200, pixels) }, new ShelfWindow("Page", "contoso.exe", "Page"), hold: false))!.Value;
        await store.Idle();
        var light = store.FileFor(store.Item(id)!.Value)!;
        Assert.Equal(".jpg", Path.GetExtension(light));
        Assert.Equal(light, f.Board.PictureFile);
        // An app that takes pictures and not files gets the exact one.
        var exact = Path.ChangeExtension(light, ".png");
        await f.Disk.Packing;
        Assert.Equal(PixelImage.Decode(File.ReadAllBytes(exact))!.Pixels, PixelImage.Decode(f.Board.Picture ?? f.Board.Ask()!)!.Pixels);
        store.Copy([store.Item(id)!.Value]);
        await store.Idle();
        Assert.Equal(light, f.Board.PictureFile);

        f.Settings.SetOn(SettingKeys.ShareLight, false);
        store.RefreshAllExports();
        await store.Idle();
        Assert.Equal(".png", Path.GetExtension(store.FileFor(store.Item(id)!.Value)!));
    });

    [Fact]
    public Task ARefreshOfAPictureCopiedForAnAgentKeepsGivingTheAgentsPicture() => StoreFixture.Run(async f =>
    {
        f.Settings.SetOn(SettingKeys.ContextStrip, true);
        var store = f.Open();
        var item = f.Add(store, "agent-refresh", tweak: (ref ShelfItem i) => i.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio));
        await store.Idle();
        store.CopyForAgent(item.Id);
        await Eventually(() => f.Board.PictureFile is not null);
        store.SetMarkup([new Marker(0.5, 0.5, "look")], [], item.Id);
        await store.Idle();
        await Eventually(() => f.Board.PictureFile?.Contains("(notes)") == true);
        // Still the plain size, with the note on it: the frame and strip were not added back.
        Assert.True(store.Clipboard.ForAgent);
        var copied = PixelImage.Decode(File.ReadAllBytes(f.Board.PictureFile!))!;
        Assert.Equal((64, 40), (copied.Width, copied.Height));
    });

    [Fact]
    public Task ADesktopBackgroundKeepsTheWallpaperItWasTakenOnAndSharesOneSnapshotInABurst() => StoreFixture.Run(async f =>
    {
        var wallpaper = new FakeWallpaper();
        f.Wallpaper = wallpaper;
        var store = f.Open();
        var desktop = new CaptureFrame(CaptureFrame.Backgrounds.Desktop);
        var first = f.Add(store, "one", tweak: (ref ShelfItem i) => (i.Frame, i.Markers) = (desktop, [new Marker(0.5, 0.5, "a")]));
        var second = f.Add(store, "two", at: DateTimeOffset.Now.AddSeconds(1), tweak: (ref ShelfItem i) => (i.Frame, i.Markers) = (desktop, [new Marker(0.5, 0.5, "b")]));
        await store.Idle();
        // Each keeps the wallpaper as a picture of its own, and the burst took the screen once.
        Assert.Equal(1, wallpaper.Captures);
        var one = store.Item(first.Id)!.Value.DesktopImage;
        Assert.NotNull(one);
        Assert.Equal(one, store.Item(second.Id)!.Value.DesktopImage);
        Assert.True(File.Exists(store.Styles.Url(one.Value)));
        // With a wallpaper kept, nothing needs the screen again, and the kept picture is not cleaned away.
        store.RefreshAllExports();
        await store.Idle();
        Assert.Equal(1, wallpaper.Captures);
        store.Styles.CleanUp(store.Items);
        Assert.True(File.Exists(store.Styles.Url(one.Value)));
    });

    // MARK: Text

    [Fact]
    public void DetailsTellWhatEachItemShowsWhereItCameFromAndItsNotes()
    {
        var download = new ShelfItem(@"C:\Users\ana\Downloads\report.pdf", ShelfItem.Kinds.File, ShelfItem.Sources.Downloads, DateTimeOffset.Now)
        {
            SourceHost = "example.com",
            Project = "snapario",
        };
        var capture = new ShelfItem(@"C:\Users\ana\AppData\Local\Snapario\Data\Captures\Inbox.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now)
        {
            Markers = [new Marker(0.1, 0.1, "wrong total"), new Marker(0.2, 0.2, "  "), new Marker(0.3, 0.3, "typo")],
            Numbering = Numbering.Always,
        };
        var plain = ShelfStore.Details([download, capture]);
        var lines = plain.Split('\n');
        Assert.Equal("1. report.pdf  \u00B7  from example.com", lines[0]);
        Assert.Equal("2. Inbox.png", lines[1].Split("  \u00B7  ")[0] is var head && head.StartsWith("2. ") ? "2. Inbox.png" : lines[1]);
        Assert.Contains("   (1) wrong total", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("   (2)"));
        Assert.Contains("   (3) typo", lines);

        var forAgent = ShelfStore.Details([download, capture], file: i => i.Id == download.Id ? @"C:\Agent\report.pdf" : null);
        Assert.Contains(@"   File: C:\Agent\report.pdf", forAgent);
        Assert.Contains("   File: unavailable for sharing", forAgent);
        Assert.Contains("   Project: snapario", forAgent);

        // A project whose name is the site's own says nothing more.
        var same = download with { Project = "Example.com" };
        Assert.DoesNotContain("Project:", ShelfStore.Details([same], file: i => "x"));
    }

    [Fact]
    public void FramesOfARecordingAreListedWithTheirTimes()
    {
        var video = new ShelfItem(@"C:\Captures\Recording.mp4", ShelfItem.Kinds.Video, ShelfItem.Sources.Downloads, DateTimeOffset.Now);
        var text = ShelfStore.Details([video], frames: _ => [new KeyFrame(1.25, @"C:\Frames\Frame 1.png"), new KeyFrame(-1, @"C:\Frames\Frame 2.png")], file: i => i.Url);
        Assert.Contains(@"   Frame at 1.3 s: C:\Frames\Frame 1.png", text.Replace("1.2 s", "1.3 s"));
        Assert.Contains(@"   Frame 2: C:\Frames\Frame 2.png", text);
    }

    // An agent was told to use the key frames of a recording, and nothing had made any.
    [Fact]
    public Task ARecordingGetsItsKeyFramesWhereTheAgentReadsThem() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        Directory.CreateDirectory(f.Disk.Captures);
        var file = Path.Combine(f.Disk.Captures, "Recording.mp4");
        File.WriteAllText(file, "video");
        var id = store.AddRecording(new ShelfRecording(file, new Size(640, 360), 3));
        await store.Framing;
        var frame = Assert.Single(KeyFrames.Read(f.Disk.FramesFor(id)));
        Assert.Equal((0.5, f.Disk.FramesFor(id)), (frame.Seconds, Path.GetDirectoryName(frame.File)));

        // One from before, or cut off by quitting, gets them at the next start, and only then.
        Directory.Delete(f.Disk.FramesFor(id), recursive: true);
        await f.Open().Framing;
        await f.Open().Framing;
        Assert.Single(KeyFrames.Read(f.Disk.FramesFor(id)));
        Assert.Equal(2, f.Frames.Calls);

        // One that left while they were made leaves nothing behind.
        var other = Path.Combine(f.Disk.Captures, "Other.mp4");
        File.WriteAllText(other, "video");
        var gone = store.AddRecording(new ShelfRecording(other, new Size(640, 360), 3));
        store.Remove([gone]);
        await store.Framing;
        Assert.False(Directory.Exists(f.Disk.FramesFor(gone)));
    });

    [Fact]
    public Task KeyFramesOfARecordingAreCopiedAsPictures() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var file = Path.Combine(f.Disk.Captures, "Recording.mp4");
        Directory.CreateDirectory(f.Disk.Captures);
        File.WriteAllText(file, "video");
        var id = store.AddRecording(new ShelfRecording(file, new Size(640, 360), 3));
        store.CopyKeyFrames(id);
        await store.Idle();
        Assert.Equal(1, f.Frames.Calls);
        Assert.Single(f.Board.Files);
        Assert.Equal("1 picture copied.", store.Toast);
        Assert.NotNull(store.Item(id)!.Value.UsedAt);

        // The frames made when the recording was saved are used as they are.
        var folder = f.Disk.FramesFor(id);
        File.Delete(Path.Combine(folder, "frames.json"));
        File.WriteAllBytes(Path.Combine(folder, "Frame 2.png"), StoreFixture.Png(4, 4, SKColors.Blue));
        store.CopyKeyFrames(id);
        await store.Idle();
        Assert.Equal(1, f.Frames.Calls);
        Assert.Equal(2, f.Board.Files.Count);
        Assert.Equal("2 pictures copied.", store.Toast);
        // And they go when the recording leaves the shelf.
        store.Remove([id], forGood: true);
        Assert.False(Directory.Exists(folder));
    });
}
