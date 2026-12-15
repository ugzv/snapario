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
    static readonly ShelfItem.Sources[] Sources = Enum.GetValues<ShelfItem.Sources>();

    static ShelfItem Item(
        ShelfItem.Sources source = ShelfItem.Sources.Snapario, ShelfItem.Kinds kind = ShelfItem.Kinds.Image,
        string? title = WindowTitle, string? page = PageAddress, string? site = SiteName,
        HiddenArea[]? hidden = null, bool? guarded = null, bool? awaiting = null, string? named = null)
    {
        var item = new ShelfItem(Original, kind, source, DateTimeOffset.FromUnixTimeSeconds(1_000_000), sourceApp: App);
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

    static readonly Areas[] SomethingHidden =
    [
        new("detail", [Area(standIn: "name@example.com")]),
        new("person's name", [Area(standIn: "Person 1", person: true)]),
        new("face", [Area(face: true)]),
        new("hand-drawn box", [Area()]),
        new("explicitly on", [Area(off: false)]),
        new("one on among switched off", [Area(off: true), Area(off: true, person: true), Area(face: true)]),
    ];

    // Words are kept in here too, with nothing covered.
    static readonly Areas[] HeldBack =
    [
        new("guarded", null, Guarded: true),
        new("awaiting a check", null, Awaiting: true),
    ];

    static readonly Areas[] NothingHidden =
    [
        new("no areas", null),
        new("empty list", []),
        new("all switched off",
        [
            Area(standIn: "name@example.com", off: true), Area(standIn: "Person 1", off: true, person: true),
            Area(off: true, face: true), Area(off: true),
        ]),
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

    static TheoryData<int> Indices(int count)
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < count; i++) data.Add(i);
        return data;
    }

    static readonly Areas[] Hiding = [.. SomethingHidden, .. HeldBack];

    public static TheoryData<int, int> HidingAndOrigins
    {
        get
        {
            var data = new TheoryData<int, int>();
            for (var a = 0; a < Hiding.Length; a++)
                for (var o = 0; o < Origins.Length; o++) data.Add(a, o);
            return data;
        }
    }

    public static TheoryData<int> SomethingIndices => Indices(SomethingHidden.Length);
    public static TheoryData<int> NothingIndices => Indices(NothingHidden.Length);

    /// Prevents the title, file name, page address or project spelling out, in text or in the strip
    /// drawn into the picture, what is covered or held back.
    [Theory(DisplayName = "Text that goes out says nothing private while words are kept in")]
    [MemberData(nameof(HidingAndOrigins))]
    public void HiddenDetailsStayOutOfText(int a, int o)
    {
        var (areas, origin) = (Hiding[a], Origins[o]);
        foreach (var source in Sources)
        {
            var item = Item(source, title: origin.Title, page: origin.Page, site: origin.Site, hidden: areas.List,
                guarded: areas.Guarded, awaiting: areas.Awaiting, named: FileName);
            var strip = item.Strip is { } rows ? string.Join("\n", rows) : "";
            (string, string)[] outgoing =
            [
                ("caption", item.Caption ?? ""), ("outgoingTitle", item.OutgoingTitle),
                ("outgoingName", item.OutgoingName), ("strip", strip),
                ("agent metadata", string.Join(" ", item.AgentSource.Values)),
            ];
            foreach (var (field, text) in outgoing)
            {
                var leaked = PrivateWords.Where(w => text.ToLowerInvariant().Contains(w)).ToList();
                Assert.True(leaked.Count == 0, $"{field} from {source} leaked {string.Join(", ", leaked)}: {text}");
            }
            // Prevents the leak being fixed by sending the picture out under no name at all.
            Assert.True(item.OutgoingName.Length != 0, $"{source}");
            // Prevents the leak being fixed by dropping where the picture came from off the strip.
            if (source == ShelfItem.Sources.Snapario)
            {
                Assert.True(strip.Contains(App), $"strip: {strip}");
                Assert.True(origin.Site == null || strip.Contains(SiteName), $"strip: {strip}");
            }
        }
    }

    /// Prevents covering a detail from also dropping where the picture came from.
    [Theory(DisplayName = "A covered capture's caption still names the app and site")]
    [MemberData(nameof(SomethingIndices))]
    public void CoveredCaptionNamesAppAndSite(int a)
    {
        var areas = SomethingHidden[a];
        foreach (var page in new string?[] { PageAddress, null })
        {
            var caption = Item(page: page, hidden: areas.List).Caption ?? "";
            Assert.True(caption.Contains(App), $"page: {page ?? "none"}, caption: {caption}");
            Assert.True(caption.Contains(SiteName), $"page: {page ?? "none"}, caption: {caption}");
        }
        var noSite = Item(site: null, hidden: areas.List).Caption ?? "";
        Assert.True(noSite.Contains(App), $"no site, caption: {noSite}");
    }

    /// Prevents the guard firing with nothing covered: a stripped caption, a renamed file or a
    /// picture that cannot be sent.
    [Theory(DisplayName = "With nothing covered, the item goes out as it is")]
    [MemberData(nameof(NothingIndices))]
    public void UncoveredItemGoesOutAsIs(int a)
    {
        var areas = NothingHidden[a];
        var withPage = Item(hidden: areas.List).Caption ?? "";
        Assert.True(withPage.Contains(App) && withPage.Contains($"{SiteName}/staff/janez-horvat/payslips"), $"caption: {withPage}");
        var withoutPage = Item(page: null, hidden: areas.List).Caption ?? "";
        Assert.True(withoutPage.Contains(App) && withoutPage.Contains(WindowTitle), $"caption: {withoutPage}");
        var strip = Item(hidden: areas.List).Strip is { } rows ? string.Join("\n", rows) : "";
        foreach (var part in new[] { App, $"{SiteName}/staff/janez-horvat/payslips", WindowTitle, ProjectName })
            Assert.True(strip.Contains(part), $"no {part}, strip: {strip}");

        // Prevents a name given after the file was written being lost on the way out.
        foreach (var source in Sources)
            Assert.True(Item(source, hidden: areas.List, named: "Payslip review").OutgoingName == "Payslip review", $"{source}");

        foreach (var source in Sources)
        {
            var item = Item(source, hidden: areas.List);
            Assert.True(item.OutgoingName == FileName, $"{source}");
            Assert.True(item.Handout(null) == Original, $"{source}");
            Assert.True(item.Handout(Finished) == Finished, $"{source}");

            // Prevents switched-off areas still changing anything that goes out.
            var bare = item;
            bare.Hidden = null;
            Assert.True(item.Caption == bare.Caption, $"{source}");
            Assert.True((item.Strip ?? []).SequenceEqual(bare.Strip ?? []) && (item.Strip is null) == (bare.Strip is null), $"{source}");
            Assert.True(item.OutgoingTitle == bare.OutgoingTitle, $"{source}");
            Assert.True(item.OutgoingName == bare.OutgoingName, $"{source}");
            Assert.True(item.Handout(null) == bare.Handout(null), $"{source}");
        }
    }

    public static TheoryData<ShelfItem.Sources> OtherSources
    {
        get
        {
            var data = new TheoryData<ShelfItem.Sources>();
            foreach (var source in Sources.Where(s => s != ShelfItem.Sources.Snapario)) data.Add(source);
            return data;
        }
    }

    /// Prevents a caption or strip being drawn on, or copied with, a picture Snapario did not capture.
    [Theory(DisplayName = "Only Snapario captures have a caption or strip")]
    [MemberData(nameof(OtherSources))]
    public void OtherSourcesHaveNoCaption(ShelfItem.Sources source)
    {
        foreach (var areas in NothingHidden.Concat(SomethingHidden).Concat(HeldBack))
        {
            foreach (var page in new string?[] { PageAddress, null })
            {
                var item = Item(source, page: page, hidden: areas.List, guarded: areas.Guarded, awaiting: areas.Awaiting);
                Assert.True(item.Caption == null, $"{areas}");
                Assert.True(item.Strip == null, $"{areas}");
            }
        }
    }

    /// Prevents the uncovered original being sent while the covered copy is not ready.
    [Theory(DisplayName = "A covered item hands out the finished copy or nothing")]
    [MemberData(nameof(SomethingIndices))]
    public void UncoveredOriginalIsNeverHandedOut(int a)
    {
        var areas = SomethingHidden[a];
        foreach (var source in Sources)
        {
            foreach (var kind in Enum.GetValues<ShelfItem.Kinds>())
            {
                var item = Item(source, kind, hidden: areas.List);
                Assert.True(item.Handout(null) == null, $"{source}, {kind}");
                Assert.True(item.Handout(Finished) == Finished, $"{source}, {kind}");
            }
        }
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
