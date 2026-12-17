namespace Snapario.Core.Tests;

public class ScreenshotCopiesTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string Folder => Path.Combine(root.FullName, "Screenshots");
    private ScreenshotCopies Copies => new(root.FullName);
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    private static DateTimeOffset Old => Now.AddDays(-100);

    public ScreenshotCopiesTests() => Directory.CreateDirectory(Folder);
    public void Dispose() => root.Delete(true);

    private string Write(string name)
    {
        var file = Path.Combine(Folder, name);
        File.WriteAllText(file, "original");
        return file;
    }

    // Reopen the saved list on each run. Fake trash leaves files in place to catch repeat attempts.
    private List<string> Purge(int days, bool succeeds = true)
    {
        var attempts = new List<string>();
        Copies.Purge(Folder, days, Now, file =>
        {
            attempts.Add(file);
            return succeeds;
        });
        return attempts;
    }

    [Fact]
    public Task FolderCopiesSurviveShelfRemovalAndOnlyExpireIfTrackingWasOnAtCapture() => StoreFixture.Run(async f =>
    {
        f.Settings.SetInt(SettingKeys.CopyDays, 7);
        var store = f.Open();
        var first = await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false, screenshotFolder: Folder);
        await store.Idle();
        var tracked = Assert.Single(Directory.GetFiles(Folder, "*.png"));

        f.Settings.SetInt(SettingKeys.CopyDays, 0);
        var second = await store.AddCaptureAsync(StoreFixture.Shot(), null, hold: false, screenshotFolder: Folder);
        await store.Idle();
        var untracked = Assert.Single(Directory.GetFiles(Folder, "*.png"), file => file != tracked);

        store.Remove([first!.Value, second!.Value], forGood: true);
        await store.Idle();
        Assert.True(File.Exists(tracked));
        Assert.True(File.Exists(untracked));

        var attempts = new List<string>();
        new ScreenshotCopies(f.Disk.Folder).Purge(Folder, 7, DateTimeOffset.UtcNow.AddDays(8), file =>
        {
            attempts.Add(file);
            return true;
        });
        Assert.Equal(tracked, Assert.Single(attempts));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(30)]
    [InlineData(90)]
    public void OnlyCopiesStrictlyOlderThanTheCutoffExpire(int days)
    {
        var cutoff = Now.AddDays(-days);
        var expired = Write("expired.png");
        var list = Copies;
        list.Record(expired, cutoff.AddSeconds(-1));
        list.Record(Write("boundary.png"), cutoff);
        list.Record(Write("recent.png"), Now);
        Assert.Equal(expired, Assert.Single(Purge(days)));
        Assert.Empty(Purge(days));
    }

    [Fact]
    public void CleanupLeavesUntrackedMovedChangedAndNonPngFilesAlone()
    {
        var list = Copies;
        Write("untracked.png");
        list.Record(Write("other.jpg"), Old);
        list.Record(Directory.CreateDirectory(Path.Combine(Folder, "directory.png")).FullName, Old);
        var outside = Path.Combine(root.FullName, "outside.png");
        File.WriteAllText(outside, "original");
        list.Record(outside, Old);
        var moved = Write("moved.png");
        list.Record(moved, Old);
        File.Move(moved, Path.Combine(Folder, "renamed.png"));
        var edited = Write("edited.png");
        list.Record(edited, Old);
        File.WriteAllText(edited, "modified");
        var replaced = Write("replaced.png");
        list.Record(replaced, Old);
        File.Move(Write("new.png"), replaced, true);
        File.WriteAllText(replaced, "new file");
        var original = Write("original.png");
        list.Record(original, Old);
        Assert.Equal(original, Assert.Single(Purge(1)));
    }

    [Fact]
    public void DisabledOrInvalidPeriodsKeepCopiesAndFailedTrashRetries()
    {
        var file = Write("copy.png");
        Copies.Record(file, Old);
        foreach (var days in new[] { 0, -1, 2 }) Assert.Empty(Purge(days));
        Assert.Equal(file, Assert.Single(Purge(7, succeeds: false)));
        Assert.Equal(file, Assert.Single(Purge(7)));
    }

    [Fact]
    public void ForgettingClearsTrackingWithoutRemovingFiles()
    {
        var file = Write("copy.png");
        var list = Copies;
        list.Record(file, Old);
        var pending = Write("pending.png");
        var save = list.Prepare(pending, Old);
        Assert.NotNull(save);
        list.Forget();
        save(pending);
        Assert.Empty(Purge(1));
        Assert.Equal("original", File.ReadAllText(file));
    }
}
