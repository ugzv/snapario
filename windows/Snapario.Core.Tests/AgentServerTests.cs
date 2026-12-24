using System.Text.Json.Nodes;
using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>What an agent sees of the shelf, over the Model Context Protocol.</summary>
public class AgentServerTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A made-up shelf: a marked capture a few minutes old, and a download just now.</summary>
    sealed class Shelf : IDisposable
    {
        public StoreFixture F { get; } = new();
        public ShelfItem Capture { get; private set; }
        public ShelfItem Download { get; private set; }
        public ShelfItem Recording { get; private set; }
        public AgentServer Server { get; }

        public Shelf(bool withRecording = false)
        {
            var items = new List<ShelfItem>();
            var picture = F.Picture("Inbox", 80, 50);
            Capture = new ShelfItem(picture, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, Now.AddMinutes(-3), "Contoso Mail", 80, 50, ownsFile: true)
            {
                SourceBundleID = "contoso.exe", Title = "Inbox", SourceHost = "mail.example.com", Project = "snapario",
                Markers = [new Marker(0.25, 0.5, "wrong total"), new Marker(new Rect(40, 10, 20, 10), new Rect(0, 0, 80, 50)) { Note = "typo here" }],
                Numbering = Numbering.Always,
            };
            items.Add(Capture);
            var file = Path.Combine(F.Root, "Downloads", "report.pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "%PDF");
            Download = new ShelfItem(file, ShelfItem.Kinds.File, ShelfItem.Sources.Downloads, Now.AddSeconds(-20)) { SourceHost = "example.com" };
            items.Add(Download);
            if (withRecording)
            {
                var video = Path.Combine(F.Disk.Captures, "Recording.mp4");
                File.WriteAllText(video, "video");
                Recording = new ShelfItem(video, ShelfItem.Kinds.Video, ShelfItem.Sources.Snapario, Now.AddMinutes(-30), "Contoso", 1280, 720, ownsFile: true)
                {
                    SourceBundleID = "contoso.exe", Duration = 4,
                };
                items.Add(Recording);
                var frames = F.Disk.FramesFor(Recording.Id);
                Directory.CreateDirectory(frames);
                File.WriteAllBytes(Path.Combine(frames, "Frame 1.png"), StoreFixture.Png(8, 8, SKColors.Red));
                File.WriteAllBytes(Path.Combine(frames, "Frame 2.png"), StoreFixture.Png(8, 8, SKColors.Blue));
                KeyFrames.Write(frames, [new KeyFrame(0, Path.Combine(frames, "Frame 1.png")), new KeyFrame(1.5, Path.Combine(frames, "Frame 2.png"))]);
            }
            F.Disk.Save(items);
            Server = new AgentServer(F.Disk, now: () => Now);
        }

        public void Dispose() => F.Dispose();

        public JsonObject Call(object? arguments, object id = null!)
        {
            var args = arguments is null ? "" : $",\"arguments\":{arguments}";
            return Ask($"{{\"jsonrpc\":\"2.0\",\"id\":{id ?? 1},\"method\":\"tools/call\",\"params\":{{\"name\":\"shelf\"{args}}}}}");
        }

        public JsonObject Ask(string line) => (JsonObject)JsonNode.Parse(Server.Handle(line)!)!;
    }

    static string Text(JsonObject answer) => answer["result"]!["content"]![0]!["text"]!.GetValue<string>();

    static JsonArray Items(JsonObject answer) => answer["result"]!["structuredContent"]!["items"]!.AsArray();

    // MARK: The protocol

    [Fact]
    public void ItIntroducesItselfAndHandsOverItsInstructions()
    {
        using var shelf = new Shelf();
        var answer = shelf.Ask("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{}}}""");
        Assert.Equal("2.0", answer["jsonrpc"]!.GetValue<string>());
        Assert.Equal(0, answer["id"]!.GetValue<int>());
        var result = answer["result"]!;
        Assert.Equal("2025-03-26", result["protocolVersion"]!.GetValue<string>());
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Equal("snapario", result["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("1", result["serverInfo"]!["version"]!.GetValue<string>());
        Assert.Equal(
            "Snapario holds the user's recent screenshots and downloads. When they point at something they captured or downloaded "
            + "without attaching it, even loosely (\"I just grabbed the error\"), call the shelf tool before searching folders or "
            + "asking them to attach it. Fetching marks items as used on their shelf, so call it only for such a request.",
            result["instructions"]!.GetValue<string>());
        // Without a version asked for, the one it knows.
        var plain = shelf.Ask("""{"jsonrpc":"2.0","id":"a","method":"initialize"}""");
        Assert.Equal("2025-06-18", plain["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("a", plain["id"]!.GetValue<string>());
    }

    [Fact]
    public void ItListsOneToolWithItsDescriptionAndInputs()
    {
        using var shelf = new Shelf();
        var tool = Assert.Single(shelf.Ask("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""")["result"]!["tools"]!.AsArray())!;
        Assert.Equal("shelf", tool["name"]!.GetValue<string>());
        Assert.Equal(
            "Find recent screenshots, recordings and files the user refers to without attaching. Each available item includes its file path, "
            + "source if known and any notes. Use note numbers when \"numbered\" is true and coordinates otherwise. Coordinates are fractions "
            + "of the picture\u2019s width and height, measured from the top left. Box dimensions use the same units. Read the list first. "
            + "Open only the pictures needed for the request. For recordings, use the key frames instead of the video. For a long page, open its parts "
            + "instead of the whole picture.",
            tool["description"]!.GetValue<string>());
        var schema = tool["inputSchema"]!;
        Assert.Equal("object", schema["type"]!.GetValue<string>());
        var sets = schema["properties"]!["sets"]!;
        Assert.Equal(("integer", 1, 5), (sets["type"]!.GetValue<string>(), sets["minimum"]!.GetValue<int>(), sets["maximum"]!.GetValue<int>()));
        Assert.Equal("Number of recent sets to return. Defaults to 1, or 5 when searching.", sets["description"]!.GetValue<string>());
        var find = schema["properties"]!["find"]!;
        Assert.Equal("string", find["type"]!.GetValue<string>());
        Assert.Equal("Search the shelf by project folder, app, site, title or filename. Each item must match every word.", find["description"]!.GetValue<string>());
    }

    [Fact]
    public void APingGetsAnEmptyAnswer()
    {
        using var shelf = new Shelf();
        var answer = shelf.Ask("""{"jsonrpc":"2.0","id":7,"method":"ping"}""");
        Assert.Empty(answer["result"]!.AsObject());
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":3,"method":"resources/list"}""", "Unknown method: resources/list")]
    [InlineData("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"other"}}""", "Unknown method: tools/call")]
    [InlineData("""{"jsonrpc":"2.0","id":3,"method":"tools/call"}""", "Unknown method: tools/call")]
    public void AnythingElseIsAnUnknownMethod(string line, string message)
    {
        using var shelf = new Shelf();
        var answer = shelf.Ask(line);
        Assert.Equal(-32601, answer["error"]!["code"]!.GetValue<int>());
        Assert.Equal(message, answer["error"]!["message"]!.GetValue<string>());
        Assert.Equal(3, answer["id"]!.GetValue<int>());
        Assert.Null(answer["result"]);
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"tools/call","params":{"name":"shelf"}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":5}""")]
    [InlineData("[1,2]")]
    [InlineData("not json")]
    [InlineData("")]
    public void ANoticeOrAnythingThatIsNoMessageGetsNoAnswer(string line)
    {
        using var shelf = new Shelf();
        Assert.Null(shelf.Server.Handle(line));
        // And a notice never fetches anything.
        Assert.Empty(AgentServer.CollectFetched(shelf.F.Disk.Folder));
    }

    [Fact]
    public void ItAnswersOneLineForEachMessageUntilTheInputEnds()
    {
        using var shelf = new Shelf();
        var input = new StringReader(
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""" + "\n"
            + """{"jsonrpc":"2.0","id":1,"method":"ping"}""" + "\n"
            + "garbage\n"
            + """{"jsonrpc":"2.0","id":"two","method":"tools/list"}""" + "\n");
        var output = new StringWriter();
        shelf.Server.Run(input, output);
        var lines = output.ToString().Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal("", lines[2]);
        Assert.Equal(1, JsonNode.Parse(lines[0])!["id"]!.GetValue<int>());
        Assert.Equal("two", JsonNode.Parse(lines[1])!["id"]!.GetValue<string>());
        // Each answer is one line, with the picture's apostrophe as it is.
        Assert.Contains("picture\u2019s", lines[1]);
    }

    // MARK: Reading the shelf

    [Fact]
    public void TheNewestSetComesFirstAndAnItemTellsWhereItsFileIsAndWhatIsOnIt()
    {
        using var shelf = new Shelf();
        var one = shelf.Call(null);
        var items = Items(one);
        // One set unless more are asked for: the download just now.
        Assert.Single(items);
        Assert.Equal(shelf.Download.Url, items[0]!["file"]!.GetValue<string>());
        Assert.Equal(("file", 1), (items[0]!["type"]!.GetValue<string>(), items[0]!["set"]!.GetValue<int>()));
        Assert.Equal("example.com", items[0]!["source"]!["site"]!.GetValue<string>());
        Assert.False(items[0]!["protected"]!.GetValue<bool>());
        Assert.Empty(items[0]!["notes"]!.AsArray());

        var all = shelf.Call("""{"sets":5}""");
        Assert.Equal(2, Items(all).Count);
        var text = Text(all);
        Assert.StartsWith("Set 1: 1 item, newest now\n1. report.pdf  \u00B7  from example.com\n   File: " + shelf.Download.Url, text);
        Assert.Contains("\n\nSet 2: 1 item, newest 3 minutes ago\n", text);
    }

    [Fact]
    public void ACaptureIsGivenAsItsCleanPictureWithItsNotesNumberedAndPlaced()
    {
        using var shelf = new Shelf();
        var answer = shelf.Call("""{"sets":2}""");
        var capture = Items(answer).Single(i => i!["type"]!.GetValue<string>() == "image")!;
        var file = capture["file"]!.GetValue<string>();
        Assert.True(File.Exists(file));
        Assert.StartsWith(Path.Combine(shelf.F.Disk.Agent, ShelfIds.Text(shelf.Capture.Id)), file);
        Assert.EndsWith("(notes).png", file);
        Assert.Equal(2, capture["set"]!.GetValue<int>());
        Assert.True(capture["numbered"]!.GetValue<bool>());
        var source = capture["source"]!;
        Assert.Equal(("Contoso Mail", "mail.example.com", "snapario", "Inbox"), (source["app"]!.GetValue<string>(), source["site"]!.GetValue<string>(), source["project"]!.GetValue<string>(), source["title"]!.GetValue<string>()));
        var notes = capture["notes"]!.AsArray();
        Assert.Equal(2, notes.Count);
        Assert.Equal((1, "wrong total", 0.25, 0.5), (notes[0]!["number"]!.GetValue<int>(), notes[0]!["text"]!.GetValue<string>(), notes[0]!["x"]!.GetValue<double>(), notes[0]!["y"]!.GetValue<double>()));
        Assert.Null(notes[0]!["width"]);
        Assert.Equal(2, notes[1]!["number"]!.GetValue<int>());
        Assert.Equal(0.25, notes[1]!["width"]!.GetValue<double>(), 3);
        Assert.Contains("   (1) wrong total", Text(answer));
        Assert.Contains("   (2) typo here", Text(answer));
        // The shelf's own file is left as it was.
        Assert.NotEqual(shelf.Capture.Url, file);
    }

    // Prevents: a long page handed over only whole, where a model shrinks it past reading.
    [Fact]
    public void ALongPageIsAlsoGivenInPartsFromItsTop()
    {
        using var shelf = new Shelf();
        var picture = shelf.F.Picture("Page", 300, 4000);
        shelf.F.Disk.Save([shelf.Capture with { Url = picture, PixelWidth = 300, PixelHeight = 4000, Markers = null }]);
        var answer = shelf.Call(null);
        var parts = Items(answer)[0]!["parts"]!.AsArray().Select(p => p!.GetValue<string>()).ToList();
        Assert.Equal(3, parts.Count);
        Assert.Equal(4000, parts.Sum(p => Upright.PixelSize(p)!.Value.Height));
        Assert.Contains($"\n   Part 1 of 3: {parts[0]}\n", Text(answer) + "\n");
    }

    [Fact]
    public void ACaptureWhoseWordsAreKeptInNeverGivesItsTitleItsPageOrItsProject()
    {
        using var shelf = new Shelf();
        var guarded = shelf.Capture with { Guarded = true, PageURL = "https://mail.example.com/inbox?secret=1" };
        shelf.F.Disk.Save([guarded, shelf.Download]);
        var answer = shelf.Call("""{"sets":2}""");
        var capture = Items(answer).Single(i => i!["type"]!.GetValue<string>() == "image")!;
        Assert.True(capture["protected"]!.GetValue<bool>());
        var source = capture["source"]!.AsObject();
        Assert.Equal(new[] { "app", "site" }, source.Select(p => p.Key).Order());
        Assert.StartsWith("Screenshot ", Path.GetFileName(capture["file"]!.GetValue<string>()));
        Assert.DoesNotContain("Inbox", Text(answer));
        Assert.DoesNotContain("secret", Text(answer));
    }

    [Fact]
    public void SearchingNeedsEveryWordAndSearchesFiveSetsByDefault()
    {
        using var shelf = new Shelf();
        var found = shelf.Call("""{"find":"inbox contoso"}""");
        var items = Items(found);
        Assert.Single(items);
        Assert.Equal("image", items[0]!["type"]!.GetValue<string>());
        // Matching reaches back past the newest set.
        Assert.Equal(1, items[0]!["set"]!.GetValue<int>());
        Assert.StartsWith("Set 1: 1 item, newest 3 minutes ago", Text(found));

        var none = shelf.Call("""{"find":"inbox zebra"}""");
        Assert.Equal("Nothing on the shelf matches \u201Cinbox zebra\u201D.", Text(none));
        Assert.Empty(Items(none));
    }

    [Theory]
    [InlineData("""{"sets":0}""", 1)]
    [InlineData("""{"sets":-4}""", 1)]
    [InlineData("""{"sets":2}""", 2)]
    [InlineData("""{"sets":2.0}""", 2)]
    [InlineData("""{"sets":99}""", 2)]
    [InlineData("""{"sets":"3"}""", 1)]
    [InlineData("""{"sets":2.5}""", 1)]
    [InlineData("""{"find":""}""", 2)]
    [InlineData("""{}""", 1)]
    public void HowManySetsIsKeptBetweenOneAndFive(string arguments, int expected)
    {
        using var shelf = new Shelf();
        Assert.Equal(expected, Items(shelf.Call(arguments)).Count);
    }

    [Fact]
    public void AnEmptyShelfSaysSo()
    {
        using var shelf = new Shelf();
        File.Delete(shelf.Capture.Url);
        File.Delete(shelf.Download.Url);
        var answer = shelf.Call(null);
        Assert.Equal("The shelf is empty.", Text(answer));
        Assert.Empty(Items(answer));
        // Nothing was fetched, so nothing is reported.
        Assert.Empty(AgentServer.CollectFetched(shelf.F.Disk.Folder));
    }

    [Fact]
    public void ARecordingComesWithItsKeyFramesAndIsWithheldWhenARuleHidesItsSource()
    {
        using var shelf = new Shelf(withRecording: true);
        var answer = shelf.Call("""{"sets":5}""");
        var text = Text(answer);
        var frames = shelf.F.Disk.FramesFor(shelf.Recording.Id);
        Assert.Contains($"   Frame at 0.0 s: {Path.Combine(frames, "Frame 1.png")}", text);
        Assert.Contains($"   Frame at 1.5 s: {Path.Combine(frames, "Frame 2.png")}", text);
        Assert.Equal(shelf.Recording.Url, Items(answer).Single(i => i!["type"]!.GetValue<string>() == "video")!["file"]!.GetValue<string>());

        shelf.F.Disk.Save([new HideRule(new HideRule.Sources.App("contoso.exe"), "Contoso", PrivacyLevel.Details)]);
        var withheld = shelf.Call("""{"sets":5}""");
        Assert.Contains("1 recording withheld by privacy rules. Snapario can\u2019t hide details in video.", Text(withheld));
        Assert.DoesNotContain(Items(withheld), i => i!["type"]!.GetValue<string>() == "video");
        Assert.DoesNotContain("Frame at", Text(withheld));
        // The rule covers pictures from that app too, but only a video is withheld.
        Assert.Contains(Items(withheld), i => i!["type"]!.GetValue<string>() == "image");
    }

    /// Prevents: a recording a rule keeps from agents going out because the rules could not be read.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordingsAreWithheldWhileTheRulesCannotBeRead(bool damaged)
    {
        using var shelf = new Shelf(withRecording: true);
        var rules = Path.Combine(shelf.F.Disk.Folder, "hide-rules.json");
        File.WriteAllText(rules, damaged ? "[{\"source\"" : "[]");
        using var held = damaged ? null : File.Open(rules, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var answer = shelf.Call("""{"sets":5}""");
        Assert.DoesNotContain(Items(answer), i => i!["type"]!.GetValue<string>() == "video");
        Assert.Contains("1 recording withheld because Snapario couldn\u2019t read the privacy rules.", Text(answer));
        Assert.Contains(Items(answer), i => i!["type"]!.GetValue<string>() == "image");
    }

    /// Prevents: an agent being told there is nothing when the list could not be read.
    [Fact]
    public void AShelfThatCannotBeReadIsNotCalledEmpty()
    {
        using var shelf = new Shelf();
        using var held = File.Open(Path.Combine(shelf.F.Disk.Folder, "items.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal("Snapario couldn\u2019t read the shelf. Try again.", Text(shelf.Call(null)));
    }

    /// Prevents: a recording nobody was given counting as used, which has it deleted after a day.
    [Fact]
    public void WhatIsWithheldIsNotReportedAsFetched()
    {
        using var shelf = new Shelf(withRecording: true);
        shelf.F.Disk.Save([new HideRule(new HideRule.Sources.App("contoso.exe"), "Contoso", PrivacyLevel.Details)]);
        shelf.Call("""{"sets":5}""");
        var fetched = AgentServer.CollectFetched(shelf.F.Disk.Folder);
        Assert.Contains(shelf.Capture.Id, fetched);
        Assert.DoesNotContain(shelf.Recording.Id, fetched);
    }

    [Fact]
    public void KeyFramesCanComeFromAnotherPlaceWhenTheAppSaysSo()
    {
        using var shelf = new Shelf(withRecording: true);
        var server = new AgentServer(shelf.F.Disk, frames: item => [new KeyFrame(3, @"C:\Elsewhere\Frame.png")], now: () => Now);
        var answer = (JsonObject)JsonNode.Parse(server.Handle("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"shelf","arguments":{"sets":5}}}""")!)!;
        Assert.Contains(@"   Frame at 3.0 s: C:\Elsewhere\Frame.png", Text(answer));
    }

    [Fact]
    public void TheServerReadsTheShelfAndWritesNothingToIt()
    {
        using var shelf = new Shelf();
        var before = File.ReadAllBytes(Path.Combine(shelf.F.Disk.Folder, "items.json"));
        shelf.Call("""{"sets":5}""");
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(shelf.F.Disk.Folder, "items.json")));
        Assert.Equal(new[] { "items.json" }, Directory.GetFiles(shelf.F.Disk.Folder).Select(Path.GetFileName));
    }

    // MARK: Telling the app

    [Fact]
    public void WhatWasFetchedIsToldToTheRunningAppThroughAFileItReadsAndDeletes()
    {
        using var shelf = new Shelf();
        shelf.Call(null);
        shelf.Call("""{"sets":5}""");
        var folder = AgentServer.FetchedFolder(shelf.F.Disk.Folder);
        Assert.Equal(Path.Combine(shelf.F.Disk.Folder, "Agent", "fetched"), folder);
        var files = Directory.GetFiles(folder);
        Assert.Equal(2, files.Length);
        Assert.All(files, f => Assert.EndsWith(".ids", f));
        Assert.Contains(ShelfIds.Text(shelf.Download.Id), File.ReadAllText(files.Order().First()));

        var ids = AgentServer.CollectFetched(shelf.F.Disk.Folder);
        // The first fetch had the download; the second had both sets.
        Assert.Equal(3, ids.Count);
        Assert.Equal(new[] { shelf.Download.Id, shelf.Download.Id, shelf.Capture.Id }.Order(), ids.Order());
        Assert.Empty(Directory.GetFiles(folder));
        Assert.Empty(AgentServer.CollectFetched(shelf.F.Disk.Folder));
    }

    [Fact]
    public void ACollectorSkipsUnfinishedNoticesAndAnythingItCannotRead()
    {
        using var f = new StoreFixture();
        var folder = AgentServer.FetchedFolder(f.Disk.Folder);
        Directory.CreateDirectory(folder);
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        File.WriteAllText(Path.Combine(folder, "000000000000001-aaaa.ids"), ShelfIds.Text(one));
        File.WriteAllText(Path.Combine(folder, "000000000000002-bbbb.ids"), $"{ShelfIds.Text(two)},not an id,,{ShelfIds.Text(one)}");
        File.WriteAllText(Path.Combine(folder, "000000000000003-cccc.tmp"), ShelfIds.Text(two));
        Assert.Equal(new[] { one, two, one }, AgentServer.CollectFetched(f.Disk.Folder));
        // A notice still being written is left for the next time.
        Assert.Equal(new[] { "000000000000003-cccc.tmp" }, Directory.GetFiles(folder).Select(Path.GetFileName));
        Assert.Empty(AgentServer.CollectFetched(Path.Combine(f.Root, "no such shelf")));
    }

    [Fact]
    public void PicturesMadeForItemsThatLeftTheShelfAreRemovedButNoticesStay()
    {
        using var shelf = new Shelf();
        var gone = Path.Combine(shelf.F.Disk.Agent, ShelfIds.Text(Guid.NewGuid()));
        Directory.CreateDirectory(gone);
        File.WriteAllText(Path.Combine(gone, "old.png"), "x");
        File.WriteAllText(Path.Combine(shelf.F.Disk.Agent, "stray.txt"), "x");
        shelf.Call(null);
        shelf.Call(null);
        Assert.False(Directory.Exists(gone));
        Assert.False(File.Exists(Path.Combine(shelf.F.Disk.Agent, "stray.txt")));
        Assert.True(Directory.Exists(AgentServer.FetchedFolder(shelf.F.Disk.Folder)));
        // The first call's notice survived the second call's cleaning.
        Assert.Equal(2, Directory.GetFiles(AgentServer.FetchedFolder(shelf.F.Disk.Folder)).Length);
    }

    [Fact]
    public Task TheAppMarksFetchedItemsUsedWithoutLeavingTheShelf() => SingleThreadContext.Run(async () =>
    {
        using var shelf = new Shelf();
        shelf.Call("""{"sets":5}""");
        var store = shelf.F.Open();
        var left = 0;
        store.OnUsed = () => left++;
        store.MarkUsed(AgentServer.CollectFetched(shelf.F.Disk.Folder), byHand: false);
        await store.Idle();
        Assert.Equal(0, left);
        Assert.All(store.Items, i => Assert.NotNull(i.UsedAt));
    });

    // MARK: Time

    [Theory]
    [InlineData(0, "now")]
    [InlineData(59, "now")]
    [InlineData(60, "1 minute ago")]
    [InlineData(5 * 60, "5 minutes ago")]
    [InlineData(59 * 60, "59 minutes ago")]
    [InlineData(3600, "1 hour ago")]
    [InlineData(23 * 3600, "23 hours ago")]
    [InlineData(24 * 3600, "yesterday")]
    [InlineData(3 * 24 * 3600, "3 days ago")]
    [InlineData(7 * 24 * 3600, "last week")]
    [InlineData(15 * 24 * 3600, "2 weeks ago")]
    [InlineData(45 * 24 * 3600, "last month")]
    [InlineData(100 * 24 * 3600, "3 months ago")]
    [InlineData(400 * 24 * 3600, "last year")]
    [InlineData(-30, "now")]
    public void HowLongAgoIsToldInWords(int seconds, string expected)
    {
        Assert.Equal(expected, AgentServer.RelativeAge(Now.AddSeconds(-seconds), Now));
    }
}
