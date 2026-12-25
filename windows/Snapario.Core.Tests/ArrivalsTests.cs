namespace Snapario.Core.Tests;

/// <summary>Downloads came onto the shelf empty or half written, and one downloaded again did not come at all.</summary>
public class ArrivalsTests
{
    /// <summary>A made-up folder and clock.</summary>
    sealed class Folder(params string[] present)
    {
        public readonly Dictionary<string, long> Files = present.ToDictionary(n => n, _ => 5L);
        public readonly HashSet<string> Open = [];
        readonly Arrivals arrivals = new(present);
        DateTimeOffset now = DateTimeOffset.UnixEpoch;

        public string[] Change(params (string From, string To)[] renames) =>
            [.. arrivals.Update(Files.Keys, renames.ToDictionary(r => r.To, r => r.From), now).Select(r => $"{r.From} > {r.To}")];

        public string[] Look(double after = 0.3)
        {
            now = now.AddSeconds(after);
            return [.. arrivals.Complete(now, n => Files.TryGetValue(n, out var size) ? new(size, default) : null, Open.Contains)];
        }

        public bool LooksAgain => arrivals.NextLook(now) is not null;
    }

    [Theory]
    [InlineData("crdownload")]
    [InlineData("opdownload")]
    [InlineData("PART")]
    [InlineData("tmp")]
    public void ABrowsersDownloadLandsOnceItGetsItsName(string ending)
    {
        var folder = new Folder("old.pdf");
        folder.Files[$"a.pdf.{ending}"] = 50;
        Assert.Empty(folder.Change());
        Assert.Empty(folder.Look());
        Assert.False(folder.LooksAgain);
        folder.Files.Remove($"a.pdf.{ending}");
        folder.Files["a.pdf"] = 90;
        Assert.Empty(folder.Change(($"a.pdf.{ending}", "a.pdf")));
        Assert.Equal(["a.pdf"], folder.Look());
        Assert.Empty(folder.Look());
    }

    [Fact]
    public void FirefoxsEmptyFileWaitsForTheWholeOne()
    {
        var folder = new Folder { Files = { ["a.pdf"] = 0, ["a.x1.pdf.part"] = 50 } };
        folder.Change();
        Assert.Empty(folder.Look());
        Assert.Empty(folder.Look());
        Assert.Empty(folder.Look(after: 600));
        folder.Files.Remove("a.x1.pdf.part");
        folder.Files["a.pdf"] = 90;
        Assert.Empty(folder.Change(("a.x1.pdf.part", "a.pdf")));
        Assert.Equal(["a.pdf"], folder.Look());
    }

    [Fact]
    public void AFileWrittenUnderItsOwnNameWaitsUntilItIsLetGo()
    {
        var folder = new Folder { Files = { ["a.zip"] = 10 }, Open = { "a.zip" } };
        folder.Change();
        Assert.Empty(folder.Look());
        Assert.Empty(folder.Look(after: 30));
        folder.Files["a.zip"] = 20;
        Assert.Empty(folder.Look(after: 40));
        Assert.Empty(folder.Look());
        folder.Open.Clear();
        Assert.Equal(["a.zip"], folder.Look());
    }

    [Fact]
    public void AFileSomeoneKeepsOpenLandsInTheEnd()
    {
        var folder = new Folder { Files = { ["a.mov"] = 10 }, Open = { "a.mov" } };
        folder.Change();
        Assert.Empty(folder.Look());
        Assert.Empty(folder.Look(after: 30));
        Assert.True(folder.LooksAgain);
        Assert.Equal(["a.mov"], folder.Look(after: 31));
    }

    [Fact]
    public void AnotherNameIsNoArrival()
    {
        var folder = new Folder("old.pdf");
        folder.Files.Remove("old.pdf");
        folder.Files["new.pdf"] = 5;
        Assert.Equal(["old.pdf > new.pdf"], folder.Change(("old.pdf", "new.pdf")));
        Assert.Empty(folder.Look());
        Assert.Empty(folder.Look());
    }

    /// <summary>Word moves the old file away and gives the new one its name.</summary>
    [Fact]
    public void ASavedDocumentIsNoArrival()
    {
        var folder = new Folder("a.docx");
        folder.Files["~WRL1.tmp"] = 5;
        Assert.Empty(folder.Change(("a.docx", "~WRL1.tmp"), ("~WRD1.tmp", "a.docx")));
        Assert.Empty(folder.Look());
        Assert.Empty(folder.Look());
    }

    [Fact]
    public void AFileDeletedAndDownloadedAgainLandsAgain()
    {
        var folder = new Folder();
        for (var round = 0; round < 2; round++)
        {
            folder.Files["a.pdf"] = 5;
            folder.Change();
            Assert.Empty(folder.Look());
            Assert.Equal(["a.pdf"], folder.Look());
            folder.Files.Clear();
            Assert.Empty(folder.Change());
        }
    }
}
