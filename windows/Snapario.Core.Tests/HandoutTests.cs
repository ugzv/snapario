namespace Snapario.Core.Tests;

public class HandoutTests
{
    const string App = "Safari";
    const string SiteName = "hr.acme.test";

    // One person per place text can come from, so a leak shows its source.
    const string WindowTitle = "Petra Zelenko <petra.zelenko@posta.test> - Inbox";
    const string FileName = "maja.kranjc@posta.test salary review";
    const string PageAddress = $"https://{SiteName}/staff/janez-horvat/payslips?email=janez.horvat@posta.test#iban-details";
    const string ProjectName = "nina-oblak-severance";
    static readonly string[] PrivateWords =
    [
        "petra", "zelenko", "inbox",  // window title
        "maja", "kranjc", "salary", "review",  // file name
        "staff", "janez", "horvat", "payslips", "email=", "iban",  // page path, query, fragment
        "nina", "oblak", "severance",  // project
        "posta",  // every email address
    ];

    const string Original = $"/tmp/shots/{FileName}.png";
    const string Finished = "/tmp/finished/covered.png";

    static ShelfItem Item(
        ShelfItem.Sources source = ShelfItem.Sources.Snapario,
        string? title = WindowTitle, string? page = PageAddress, string? site = SiteName,
        HiddenArea[]? hidden = null, bool? guarded = null, bool? awaiting = null, string? named = null)
    {
        var item = new ShelfItem(Original, ShelfItem.Kinds.Image, source, DateTimeOffset.FromUnixTimeSeconds(1_000_000), sourceApp: App);
        item.Title = title;
        item.PageURL = page;
        item.SourceHost = site;
        item.Hidden = hidden;
        item.Guarded = guarded;
        item.AwaitingCheck = awaiting;
        item.Project = ProjectName;
        item.FileName = named;
        return item;
    }

    static HiddenArea Area(string? standIn = null, bool? off = null, bool? person = null, bool? face = null) =>
        new(new Rect(0.1, 0.1, 0.3, 0.1), standIn, off, person, face);

    public record Areas(string Description, HiddenArea[]? List, bool? Guarded = null, bool? Awaiting = null)
    {
        public override string ToString() => Description;
    }

    static readonly Areas[] KeptIn =
    [
        new("a covered detail", [Area(standIn: "name@example.com")]),
        new("one on among switched off", [Area(off: true), Area(off: true, person: true), Area(face: true)]),
        new("guarded, with nothing covered", null, Guarded: true),
        new("awaiting a check, with nothing covered", null, Awaiting: true),
    ];

    static readonly Areas[] NothingHidden =
    [
        new("no areas", null),
        new("empty list", []),
        new("all switched off", [Area(standIn: "name@example.com", off: true), Area(off: true, person: true), Area(off: true, face: true)]),
    ];

    /// <summary>Which of the title, page and site are on file. Each missing one is a fallback that could leak.</summary>
    public record Origin(string Description, string? Title, string? Page, string? Site)
    {
        public override string ToString() => Description;
    }

    static readonly Origin[] Origins =
    [
        new("title, page and site", WindowTitle, PageAddress, SiteName),
        new("no title", null, PageAddress, SiteName),
        new("no site", WindowTitle, PageAddress, null),
        new("title only", WindowTitle, null, null),
        new("file only", null, null, null),
    ];

    public static TheoryData<int> KeptInIndices => [0, 1, 2, 3];
    public static TheoryData<int> NothingIndices => [0, 1, 2];

    static string StripOf(ShelfItem item) => string.Join("\n", item.Strip ?? []);

    /// Prevents the title, file name, page address or project spelling out, in text or in the strip
    /// drawn into the picture, what is covered or held back.
    [Theory(DisplayName = "Text that goes out says nothing private while words are kept in, only the app and site")]
    [MemberData(nameof(KeptInIndices))]
    public void HiddenDetailsStayOutOfText(int index)
    {
        var areas = KeptIn[index];
        foreach (var origin in Origins)
        {
            foreach (var source in new[] { ShelfItem.Sources.Snapario, ShelfItem.Sources.Downloads })
            {
                var item = Item(source, origin.Title, origin.Page, origin.Site, areas.List, areas.Guarded, areas.Awaiting, named: FileName);
                foreach (var text in new[] { item.Caption ?? "", item.OutgoingTitle, item.OutgoingName, StripOf(item), string.Join(" ", item.AgentSource.Values) })
                    Assert.DoesNotContain(PrivateWords, word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
                // Prevents the leak being fixed by naming nothing at all.
                Assert.NotEmpty(item.OutgoingName);
                if (source != ShelfItem.Sources.Snapario) continue;
                foreach (var text in new[] { item.Caption!, StripOf(item) })
                    Assert.True(text.Contains(App) && text.Contains(origin.Site ?? App), $"{origin}: {text}");
            }
        }
    }

    /// Prevents the guard firing with nothing covered: a stripped caption, a renamed file or a
    /// picture that cannot be sent.
    [Theory(DisplayName = "With nothing covered, the item goes out as it is")]
    [MemberData(nameof(NothingIndices))]
    public void UncoveredItemGoesOutAsIs(int index)
    {
        var areas = NothingHidden[index].List;
        const string page = $"{SiteName}/staff/janez-horvat/payslips";
        var item = Item(hidden: areas);
        Assert.True(item.Caption!.Contains(App) && item.Caption.Contains(page), item.Caption);
        Assert.All(new[] { App, page, WindowTitle, ProjectName }, part => Assert.Contains(part, StripOf(item)));
        Assert.Contains(WindowTitle, Item(page: null, hidden: areas).Caption);
        Assert.Equal((FileName, Original, Finished), (item.OutgoingName, item.Handout(null), item.Handout(Finished)));
        // Prevents a name given after the file was written being lost on the way out.
        Assert.Equal("Payslip review", Item(hidden: areas, named: "Payslip review").OutgoingName);
    }

    /// Prevents a caption or strip being drawn on, or copied with, a picture Snapario did not capture.
    [Fact]
    public void OtherSourcesHaveNoCaption()
    {
        foreach (var source in Enum.GetValues<ShelfItem.Sources>().Where(s => s != ShelfItem.Sources.Snapario))
            Assert.Equal((null, null), (Item(source).Caption, Item(source).Strip));
    }

    [Fact]
    public void BrowserContextFitsTwoRowsAndDoesNotRepeatTheProjectOrExposeURLParameters()
    {
        var capture = Item(title: "Cars for sale | find.auto", page: "https://www.find.auto/?ref=tracking#private", site: "find.auto");
        capture.Project = "Find.Auto";
        var rows = capture.Strip!;
        Assert.Equal(2, rows.Length);
        Assert.Equal("Cars for sale", rows[0]);
        Assert.Equal(2, string.Concat(rows).ToLowerInvariant().Split("find.auto").Length);
        Assert.DoesNotContain("find.auto/", rows[^1]);
        capture.PageURL = "https://user:password@www.find.auto:8443/cars/42?ref=tracking#private";
        var text = (capture.Strip ?? []).Concat([capture.OutgoingTitle]).Concat(capture.AgentSource.Values);
        foreach (var part in text)
            Assert.True(!part.Contains("tracking") && !part.Contains("private") && !part.Contains("password"));
        Assert.Contains("find.auto:8443/cars/42", capture.Caption);
        Assert.Equal("https://www.find.auto:8443/cars/42", capture.AgentSource["page"]);
        Assert.Equal(capture.Project, capture.AgentSource["project"]);
    }

    [Fact]
    public void MissingPageTitleFallsBackToTheSiteWithoutDuplicatingTheApp()
    {
        var capture = Item(title: null, page: null, site: SiteName);
        capture.Project = null;
        Assert.Equal(SiteName, capture.Strip?.First());
        capture.SourceHost = null;
        capture.Title = App;
        Assert.Equal(2, string.Concat(capture.Strip!).Split(App).Length);
    }

    [Fact]
    public void TabTitleOnlyExpandsAMatchingClippedWindowTitle()
    {
        const string full = "Search Used Cars Across Europe";
        foreach (var clipped in new[] { "Search Used Cars Across...", "Search Used Cars Across…", "Search Used Cars Across" })
        {
            Assert.Equal(full, ShelfItem.CaptureTitle(clipped, full));
            Assert.Equal(clipped, ShelfItem.CaptureTitle(clipped, "Unrelated tab"));
        }
        Assert.Equal("Search used cars", ShelfItem.CaptureTitle(null, "  Search\nused cars  "));
        Assert.Equal(full, ShelfItem.CaptureTitle(full, null));
        Assert.Null(ShelfItem.CaptureTitle("  ", null));
    }

    /// A saved item keeps the Mac's names, and what is worked out from it is not saved.
    [Fact]
    public void ASavedItemWritesOnlyItsOwnFieldsAndReadsThemBack()
    {
        var item = Item(hidden: [Area(standIn: "name@example.com")]);
        item.Markers = [new Marker(0.25, 0.5, "here") { Style = Marker.Styles.Arrow, ArrowTail = new Point(0.5, 0.75) }];
        item.Searched = PrivacyLevel.Details;
        var text = Json.Write(item);
        foreach (var worked in new[] { "\"caption\"", "\"strip\"", "\"covered\"", "\"displayName\"", "\"searched\"", "\"showsNumbers\"" })
            Assert.DoesNotContain(worked, text);
        Assert.Contains("\"searchedForPrivate\":true", text);
        Assert.Contains("\"arrowTail\":[0.5,0.75]", text);
        Assert.Contains("\"source\":\"snapario\"", text);
        Assert.Contains("\"pageURL\":", text);
        var read = Json.Read<ShelfItem>(text);
        Assert.Equal(item.Id, read.Id);
        Assert.Equal(PrivacyLevel.Details, read.Searched);
        Assert.Equal(item.Markers![0], read.Markers![0]);
        Assert.Equal(item.Hidden![0], read.Hidden![0]);
        Assert.Equal(item.Caption, read.Caption);
    }
}
