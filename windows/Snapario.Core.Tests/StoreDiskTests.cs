using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>Where the shelf is kept, the lists in it, and the library of designs beside it.</summary>
public class StoreDiskTests
{
    [Fact]
    public void TheShelfLivesInLocalAppDataUnlessToldOtherwise()
    {
        var other = Environment.GetEnvironmentVariable("SNAPARIO_DATA");
        if (string.IsNullOrEmpty(other))
            Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnaparioData"), ShelfDisk.DefaultFolder);
        else
            Assert.Equal(other, ShelfDisk.DefaultFolder);
        var disk = new ShelfDisk(@"C:\Temp\Shelf");
        Assert.Equal(@"C:\Temp\Shelf", disk.Folder);
        Assert.Equal(new[] { "Captures", "Exports", "Agent", "Favicons" }, new[] { disk.Captures, disk.Exports, disk.Agent, disk.Favicons }.Select(Path.GetFileName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task UpdatingOrReinstallingKeepsCapturesAndNeverMovesDroppedOriginals(bool reinstall) => StoreFixture.Run(f =>
    {
        var old = new ShelfDisk(Path.Combine(f.Root, "Snapario", "Data"));
        Directory.CreateDirectory(old.Captures);
        var original = Path.Combine(f.Root, "Snapario", "Data-other", "photo.jpg");
        var image = Path.Combine(old.Captures, "capture.png");
        File.WriteAllText(image, "image contents");
        var capture = new ShelfItem(image, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now)
        {
            OwnsFile = true, Markers = [new Marker(0.1, 0.2, "note")]
        };
        old.Save([capture, new ShelfItem(original, ShelfItem.Kinds.Image, ShelfItem.Sources.Dropped, DateTimeOffset.Now)]);
        string? backup = null;
        if (reinstall)
        {
            backup = Path.Combine(f.Root, "Snapario_0123456789abcdef");
            Directory.Move(Path.Combine(f.Root, "Snapario"), backup);
        }
        var moved = new ShelfDisk(ShelfDisk.DataFolder(f.Root, backup));
        Assert.Equal(Path.Combine(f.Root, "SnaparioData"), moved.Folder);
        Assert.Equal(moved.Folder, ShelfDisk.DataFolder(f.Root));
        var items = moved.Items()!;
        Assert.Equal(capture.Id, items[0].Id);
        Assert.Equal("image contents", File.ReadAllText(items[0].Url));
        Assert.Equal("note", items[0].Markers!.Single().Note);
        Assert.Equal(original, items[1].Url);
    });

    // Velopack 0.0.1298 Setup renames the old install to Snapario_<16>, 1.2 to Snapario.<16>.
    // Missing either loses a shelf kept in the old install folder on reinstall.
    [Theory]
    [InlineData("Snapario_0123456789abcdef", true)]
    [InlineData("Snapario.0123456789abcdef", true)]
    [InlineData("SnaparioData", false)]
    [InlineData("Snapario.old", false)]
    [InlineData("Snapario-0123456789abcdef", false)]
    [InlineData("Snapario.0123456789abcde!", false)]
    public void SetupRollbackFoldersAreFoundByName(string name, bool rollback) =>
        Assert.Equal(rollback, ShelfDisk.IsRollbackName(name));

    [Fact]
    public Task TheListsAreSavedWholeAndReadBack() => StoreFixture.Run(f =>
    {
        var item = new ShelfItem(@"C:\Users\ana\Pictures\a.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Dropped, DateTimeOffset.Now) { Title = "a", Markers = [new Marker(0.1, 0.2, "note")] };
        f.Disk.Save([item]);
        f.Disk.Save([new HideRule(new HideRule.Sources.Site("example.com"), "example.com", PrivacyLevel.Details | PrivacyLevel.People)]);
        f.Disk.Save(new Dictionary<string, string> { ["example.com"] = "snapario" });
        var read = f.Disk.Items()!.Single();
        Assert.Equal((item.Id, item.Url, item.Title), (read.Id, read.Url, read.Title));
        Assert.Equal("note", read.Markers![0].Note);
        Assert.Equal(PrivacyLevel.Details | PrivacyLevel.People, f.Disk.Rules()!.Single().Levels);
        Assert.Equal("snapario", f.Disk.Sites()["example.com"]);
        // A write leaves no half-written or spare file behind.
        Assert.Equal(new[] { "hide-rules.json", "items.json", "project-sites.json" }, Directory.GetFiles(f.Disk.Folder).Select(Path.GetFileName).Order());
    });

    [Fact]
    public Task ListsThatAreMissingAreEmptyAndOnesThatAreBrokenAreKeptAsTheyWere() => StoreFixture.Run(f =>
    {
        Assert.Empty(f.Disk.Items()!);
        Assert.Empty(f.Disk.Rules()!);
        Assert.Empty(f.Disk.Sites());
        Directory.CreateDirectory(f.Disk.Folder);
        File.WriteAllText(Path.Combine(f.Disk.Folder, "hide-rules.json"), "{ not a list");
        var loaded = f.Disk.Load();
        Assert.Empty(loaded.Rules);
        Assert.Equal("Some privacy rules didn\u2019t load. Check Settings \u2192 Privacy.", loaded.Notice);
        Assert.Single(Directory.GetFiles(f.Disk.Folder, "hide-rules (unreadable *).json"));
    });

    [Fact]
    public Task SavingARecordingWhileTheAgentReadsKeepsBothSnapshots() => StoreFixture.Run(f =>
    {
        var old = new ShelfItem("first.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now);
        var movie = new ShelfItem("next.mp4", ShelfItem.Kinds.Video, ShelfItem.Sources.Snapario, DateTimeOffset.Now);
        f.Disk.Save([old]);
        var file = Path.Combine(f.Disk.Folder, "items.json");
        using var reader = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        f.Disk.Save([old, movie]);
        Assert.Equal(new[] { old.Id, movie.Id }, f.Disk.Items()!.Select(i => i.Id));
        using var snapshot = System.Text.Json.JsonDocument.Parse(reader);
        Assert.Equal(1, snapshot.RootElement.GetArrayLength());
        Assert.Equal(old.Id, snapshot.RootElement[0].GetProperty("id").GetGuid());
        Assert.Empty(Directory.GetFiles(f.Disk.Folder, "*.tmp"));
    });

    [Fact]
    public Task AReaderNeverSeesAHalfWrittenListWhileTheAppSaves() => StoreFixture.Run(async f =>
    {
        var items = Enumerable.Range(0, 200).Select(n => new ShelfItem($"C:\\x\\{n}.png", ShelfItem.Kinds.File, ShelfItem.Sources.Dropped, DateTimeOffset.Now)).ToArray();
        f.Disk.Save(items);
        var writing = Task.Run(() => { for (var i = 0; i < 60; i++) f.Disk.Save(items.Take(100 + i)); });
        var agent = new ShelfDisk(f.Disk.Folder);
        while (!writing.IsCompleted)
        {
            Assert.True(agent.Items()!.Count >= 100);
        }
        await writing;
    });

    [Fact]
    public Task ANameThatIsTakenGetsItsTime() => StoreFixture.Run(f =>
    {
        Directory.CreateDirectory(f.Disk.Captures);
        var first = ShelfDisk.Unused(f.Disk.Captures, "Inbox", "png");
        Assert.Equal("Inbox.png", Path.GetFileName(first));
        File.WriteAllText(first, "");
        var date = new DateTimeOffset(new DateTime(2026, 12, 26, 9, 5, 0, DateTimeKind.Local));
        Assert.Equal("Inbox 09.05.png", Path.GetFileName(ShelfDisk.Unused(f.Disk.Captures, "Inbox", "png", date)));
        // Windows allows no colon, slash or quote in a file name, and no dot at the end.
        Assert.Equal("Re Quarterly plan", Path.GetFileNameWithoutExtension(ShelfDisk.Unused(f.Disk.Captures, "Re: Quarterly/plan...", "png")));
        Assert.Equal("Untitled", PathText.SafeFileName("???"));
    });

    [Fact]
    public Task SimultaneousCapturesWithTheSameTitleNeverReplaceEachOther() => StoreFixture.Run(async f =>
    {
        var pictures = await Task.WhenAll(Enumerable.Range(0, 12).Select(n => Task.Run(() =>
        {
            var png = StoreFixture.Png(30 + n, 20, SKColors.Red);
            return (png, item: f.Disk.Keep(png, 30 + n, 20, "Inbox"));
        })));
        await f.Disk.Packing;
        foreach (var (png, item) in pictures)
        {
            Assert.NotNull(item);
            StoreFixture.AssertSamePicture(png, File.ReadAllBytes(item.Value.Url));
        }
        Assert.Equal(pictures.Length, Directory.GetFiles(f.Disk.Captures).Length);
    });

    /// Prevents: no copy in the user's folder, when it is made just as the capture's smaller file moves in.
    [Fact]
    public Task ACaptureIsSavedToTheFolderWhileItsFileIsBeingReplaced() => StoreFixture.Run(f =>
    {
        var file = f.Picture("moving");
        var png = File.ReadAllBytes(file);
        var folder = Directory.CreateDirectory(Path.Combine(f.Disk.Captures, "..", "chosen")).FullName;
        // Opened so that it may be deleted, as Windows has a file open while it moves.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose))
        {
            if (OperatingSystem.IsWindows()) Assert.Throws<IOException>(() => File.ReadAllBytes(file));
            Assert.True(ShelfDisk.SaveCopy(file, folder, null, _ => { }));
        }
        StoreFixture.AssertSamePicture(png, File.ReadAllBytes(Assert.Single(Directory.GetFiles(folder))));
    });

    [Fact]
    public Task ANewPictureIsSavedUnderAReadableNameAndAnItemIsMadeForIt() => StoreFixture.Run(f =>
    {
        var item = f.Disk.Keep(StoreFixture.Png(30, 20, SKColors.Red), 30, 20)!.Value;
        Assert.StartsWith("Screenshot ", Path.GetFileName(item.Url));
        Assert.True(File.Exists(item.Url));
        Assert.Equal((ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, true, 30, 20), (item.Kind, item.Source, item.OwnsFile, item.PixelWidth ?? 0, item.PixelHeight ?? 0));
        Assert.Null(f.Disk.Keep(null, 1, 1));
        var export = f.Disk.NewExportFolder(item.Id);
        Assert.StartsWith(ShelfIds.Text(item.Id) + "-", Path.GetFileName(export));
        Assert.NotEqual(export, f.Disk.NewExportFolder(item.Id));
        Directory.CreateDirectory(export);
        f.Disk.Packing.Wait();
        f.Disk.ClearExports();
        Assert.False(Directory.Exists(f.Disk.Exports));
    });

    // MARK: Key frames

    [Fact]
    public Task KeyFramesAreReadFromTheFolderOfTheirRecording() => StoreFixture.Run(f =>
    {
        var id = Guid.NewGuid();
        var folder = KeyFrames.FolderFor(f.Disk.Folder, id);
        Assert.Equal(Path.Combine(f.Disk.Folder, "Frames", ShelfIds.Text(id)), folder);
        Assert.Empty(KeyFrames.Read(folder));
        Directory.CreateDirectory(folder);
        foreach (var n in new[] { 10, 2, 1 }) File.WriteAllBytes(Path.Combine(folder, $"Frame {n}.png"), StoreFixture.Png(4, 4, SKColors.Red));
        // Without the index, the order of the pictures still tells which came first.
        Assert.Equal(new[] { "Frame 1.png", "Frame 2.png", "Frame 10.png" }, KeyFrames.Read(folder).Select(k => Path.GetFileName(k.File)));
        KeyFrames.Write(folder, [new KeyFrame(0, Path.Combine(folder, "Frame 1.png")), new KeyFrame(2.5, Path.Combine(folder, "Frame 2.png")), new KeyFrame(9, Path.Combine(folder, "Frame 9.png"))]);
        var read = KeyFrames.Read(folder);
        // A listed picture that is gone is left out.
        Assert.Equal(new[] { (0.0, "Frame 1.png"), (2.5, "Frame 2.png") }, read.Select(k => (k.Seconds, Path.GetFileName(k.File))));
    });

    // MARK: The library of designs

    [Fact]
    public Task PresetsAndDefaultsSurviveARestartAndAWindowDefaultIsUsedAtCaptureTime() => StoreFixture.Run(async f =>
    {
        var library = new StyleLibrary(f.Disk.Folder);
        var first = f.Picture("first", 50, 30, SKColors.Red);
        var second = f.Picture("second", 50, 30, SKColors.Blue);
        var wallpaper = await library.Load(second, logo: false);
        var logo = await library.Load(first, logo: true);
        Assert.NotNull(wallpaper);
        Assert.NotNull(logo);
        var design = new CaptureFrame(CaptureFrame.Backgrounds.Custom)
        {
            Wallpaper = wallpaper, Watermark = logo, Blur = 0.02, Canvas = CaptureFrame.Canvases.Custom,
            CustomSize = new Size(720, 480), Footer = true,
        };
        library.Save(design, "Example");
        library.SetDefault(design, StyleLibrary.Slots.Window);

        var loaded = new StyleLibrary(f.Disk.Folder);
        Assert.Equal(design, loaded.Presets.Single().Frame);
        Assert.Equal(design, loaded.DefaultFrame(StyleLibrary.Slots.Window));
        Assert.Equal(new[] { "first", "second" }, loaded.Assets.Select(a => a.Name).Order());
        var shot = StoreFixture.Shot(window: 1);
        Assert.Equal(design, loaded.FrameFor(shot));
        // Other kinds of capture get their colours from the picture.
        Assert.Equal(CaptureFrame.Backgrounds.Adaptive, loaded.FrameFor(shot with { WindowID = null, Frame = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive) }).Background);
        Assert.Equal(CaptureFrame.Backgrounds.Adaptive, loaded.FrameFor(shot with { WindowID = null }).Background);
    });

    [Fact]
    public Task AnImportedPictureIsKeptOnceUnderANameMadeFromItsBytes() => StoreFixture.Run(f =>
    {
        var one = PixelImage.Draw(10, 10, c => c.Clear(SKColors.Green));
        var folder = Path.Combine(f.Root, "images");
        var id = StyleLibrary.Keep(one, folder)!.Value;
        Assert.Equal(id, StyleLibrary.Keep(one, folder));
        Assert.Single(Directory.GetFiles(folder));
        Assert.NotEqual(id, StyleLibrary.Keep(PixelImage.Draw(10, 10, c => c.Clear(SKColors.Red)), folder));
        Assert.Equal(Path.Combine(folder, ShelfIds.Text(id) + ".png"), Directory.GetFiles(folder).First(p => p.Contains(ShelfIds.Text(id))));
    });

    [Fact]
    public Task APictureThatCannotBeImportedSaysSo() => StoreFixture.Run(async f =>
    {
        var library = new StyleLibrary(f.Disk.Folder);
        var text = Path.Combine(f.Root, "not a picture.png");
        File.WriteAllText(text, "no");
        Assert.Null(await library.Load(text, logo: false));
        Assert.Equal("Couldn\u2019t import this picture. Try another image.", library.Error);
        Assert.Empty(library.Assets);
    });

    [Fact]
    public Task PresetNamesAreCutAndMadeUnique() => StoreFixture.Run(f =>
    {
        var library = new StyleLibrary(f.Disk.Folder);
        library.Save(new CaptureFrame(), "   ");
        Assert.Empty(library.Presets);
        library.Save(new CaptureFrame(), "Calm");
        library.Save(new CaptureFrame(), "Calm");
        library.Save(new CaptureFrame(), new string('x', 80));
        Assert.Equal(new[] { "Calm", "Calm 2", new string('x', 48) }, library.Presets.Select(p => p.Name));
        library.RemovePreset(library.Presets[0].Id);
        Assert.Equal(2, new StyleLibrary(f.Disk.Folder).Presets.Count);
    });

    [Fact]
    public Task ALibraryThatCannotBeReadIsNeverWrittenOver() => StoreFixture.Run(f =>
    {
        Directory.CreateDirectory(f.Disk.Folder);
        var file = Path.Combine(f.Disk.Folder, "styles.json");
        File.WriteAllText(file, "{ broken");
        var library = new StyleLibrary(f.Disk.Folder);
        library.Save(new CaptureFrame(), "New");
        Assert.Equal("{ broken", File.ReadAllText(file));
        Assert.Equal("Couldn\u2019t read the style library. Your previous styles are still on disk.", library.Error);
        Assert.Empty(library.Presets);
    });

    [Fact]
    public Task CleaningUpKeepsWhatAnItemAPresetOrAnAssetStillUses() => StoreFixture.Run(async f =>
    {
        var library = new StyleLibrary(f.Disk.Folder);
        var folder = library.Folder;
        Guid Keep(SKColor color) => StyleLibrary.Keep(PixelImage.Draw(8, 8, c => c.Clear(color)), folder)!.Value;
        var inAsset = (await library.Load(f.Picture("asset", 9, 9, SKColors.Red), logo: true))!.Value;
        var inItemFrame = Keep(SKColors.Blue);
        var inDesktop = Keep(SKColors.Green);
        var inPreset = Keep(SKColors.Yellow);
        var unused = Keep(SKColors.Black);
        library.Save(new CaptureFrame(CaptureFrame.Backgrounds.Custom) { Wallpaper = inPreset }, "Preset");
        var item = new ShelfItem("C:\\a.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now)
        {
            Frame = new CaptureFrame(CaptureFrame.Backgrounds.Custom) { Watermark = inItemFrame },
            DesktopImage = inDesktop,
        };
        library.CleanUp([item]);
        Assert.True(File.Exists(library.Url(inAsset)));
        Assert.True(File.Exists(library.Url(inItemFrame)));
        Assert.True(File.Exists(library.Url(inDesktop)));
        Assert.True(File.Exists(library.Url(inPreset)));
        Assert.False(File.Exists(library.Url(unused)));
    });

    // A list that could not be written looked saved, and was gone at the next start.
    [Fact]
    public Task AFailedSaveIsToldOnceAndMadeUpFor() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "one");
        await store.Idle();
        var told = 0;
        store.OnUnsaved = () => told++;
        // Nothing can be written over a folder, on any system.
        var file = Path.Combine(f.Disk.Folder, "items.json");
        File.Delete(file);
        Directory.CreateDirectory(file);
        store.Record(item.Id, (ref ShelfItem i) => i.Project = "a");
        store.Record(item.Id, (ref ShelfItem i) => i.Project = "b");
        Assert.Equal(1, told);
        Assert.StartsWith("Couldn\u2019t save your changes.", store.Toast);
        Assert.False(store.SaveUnsaved());

        Directory.Delete(file);
        for (var i = 0; i < 200 && !File.Exists(file); i++) await Task.Delay(10);
        Assert.Equal("b", new ShelfDisk(f.Disk.Folder).Items()!.Single().Project);
        Assert.True(store.SaveUnsaved());
    });
}
