namespace Snapario.Core.Tests;

public class HideRuleTests
{
    // MARK: - Rules

    const string Browser = "com.apple.Safari";
    const string RuledBrowser = "com.google.Chrome";
    const string RuledApp = "com.tinyspeck.slackmacgap";
    const string OtherApp = "com.apple.TextEdit";
    const string DetailsHost = "hr.acme.test";
    const string PeopleHost = "clinic.acme.test";
    const string UnruledHost = "example.org";

    public enum Want { Nothing, Details, People, Both }

    static PrivacyLevel LevelsOf(Want want) => want switch
    {
        Want.Nothing => PrivacyLevel.None,
        Want.Details => PrivacyLevel.Details,
        Want.People => PrivacyLevel.People,
        _ => PrivacyLevel.Details | PrivacyLevel.People,
    };

    static HideRule AppRule(string id, PrivacyLevel levels) => new(new HideRule.Sources.App(id), id, levels);

    static HideRule SiteRule(string host, PrivacyLevel levels) => new(new HideRule.Sources.Site(host), host, levels);

    static HideRule[] AppRules => [AppRule(RuledApp, PrivacyLevel.People), AppRule(RuledBrowser, PrivacyLevel.People)];
    // One rule written with capitals, so matching has to ignore case on both sides.
    static HideRule[] SiteRules => [SiteRule("HR.Acme.test", PrivacyLevel.Details), SiteRule(PeopleHost, PrivacyLevel.People)];

    static string Describe(HideRule.Sources source) => source switch
    {
        HideRule.Sources.App app => $"app {app.Id}",
        HideRule.Sources.Site site => $"site {site.Host}",
        _ => throw new InvalidOperationException(),
    };

    static List<string> Describe(IEnumerable<HideRule> rules) =>
        rules.Select(r => $"{Describe(r.Source)}, {r.Name}, levels {(int)r.Levels}").Order(StringComparer.Ordinal).ToList();

    public record Lookup(string Description, string? App, string? Site, bool IsBrowser, Want Want)
    {
        public override string ToString() => Description;
    }

    static readonly Lookup[] Lookups =
    [
        new("no matching rule", OtherApp, null, false, Want.Nothing),
        new("no app, not a browser", null, null, false, Want.Nothing),
        new("app rule", RuledApp, null, false, Want.People),
        new("rule has capitals", Browser, DetailsHost, true, Want.Details),
        new("host has capitals", Browser, "CLINIC.Acme.TEST", true, Want.People),
        new("app and site rules add up", RuledBrowser, DetailsHost, true, Want.Both),
        new("ruled browser, other site", RuledBrowser, UnruledHost, true, Want.People),
        new("browser, site with no rule", Browser, UnruledHost, true, Want.Nothing),
        new("browser, site unknown", Browser, null, true, Want.Both),
        new("unnamed browser, site unknown", null, null, true, Want.Both),
    ];

    public static TheoryData<int> LookupIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < Lookups.Length; i++) data.Add(i);
            return data;
        }
    }

    /// Prevents a capture from a ruled app or site going out with a level not applied.
    [Theory(DisplayName = "Levels add up over every matching rule")]
    [MemberData(nameof(LookupIndices))]
    public void LevelsAddUp(int index)
    {
        var lookup = Lookups[index];
        var levels = AppRules.Concat(SiteRules).Levels(lookup.App, lookup.Site, lookup.IsBrowser);
        Assert.Equal(LevelsOf(lookup.Want), levels);
    }

    /// Prevents a recording from a hidden source reaching an agent: video cannot be covered.
    [Theory(DisplayName = "A recording from a source with any level is withheld, a picture or file never")]
    [MemberData(nameof(LookupIndices))]
    public void RecordingsFromHiddenSourcesAreWithheld(int index)
    {
        var lookup = Lookups[index];
        foreach (var kind in Enum.GetValues<ShelfItem.Kinds>())
        {
            var item = new ShelfItem(Original, kind, ShelfItem.Sources.Snapario, Created);
            item.SourceBundleID = lookup.App;
            item.SourceHost = lookup.Site;
            var withheld = AppRules.Concat(SiteRules).Withholds(item, lookup.IsBrowser);
            Assert.True(withheld == (kind == ShelfItem.Kinds.Video && lookup.Want != Want.Nothing), $"{kind}");
        }
    }

    public record Hold(string Description, bool Apps, bool Sites, string? App, bool IsBrowser, bool Held)
    {
        public override string ToString() => Description;
    }

    static readonly Hold[] Holds =
    [
        new("no rules, browser", false, false, Browser, true, false),
        new("app rule names it", true, false, RuledApp, false, true),
        new("app rule names this browser", true, false, RuledBrowser, true, true),
        new("app rules for others", true, false, OtherApp, false, false),
        new("browser, app rules for others", true, false, Browser, true, false),
        new("browser with a site rule", false, true, Browser, true, true),
        new("unnamed browser with a site rule", false, true, null, true, true),
        new("not a browser, site rules only", false, true, OtherApp, false, false),
    ];

    public static TheoryData<int> HoldIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < Holds.Length; i++) data.Add(i);
            return data;
        }
    }

    /// Prevents a ruled capture being copied at once, or every unrelated capture being held.
    [Theory(DisplayName = "Only captures that could need hiding are held")]
    [MemberData(nameof(HoldIndices))]
    public void HoldsOnlyWhatMightNeedHiding(int index)
    {
        var hold = Holds[index];
        var rules = (hold.Apps ? AppRules : []).Concat(hold.Sites ? SiteRules : []);
        Assert.Equal(hold.Held, rules.MightCover(hold.App, hold.IsBrowser));
    }

    /// Prevents a capture that needs hiding being copied at once because nothing said to hold it.
    [Theory(DisplayName = "Whatever gets levels is held first")]
    [InlineData(true)]
    [InlineData(false)]
    public void WhateverGetsLevelsIsHeld(bool isBrowser)
    {
        var pool = AppRules.Concat(SiteRules).Append(AppRule(Browser, PrivacyLevel.Details)).ToArray();
        string?[] apps = [null, Browser, RuledBrowser, RuledApp, OtherApp];
        string?[] sites = [null, DetailsHost, "HR.ACME.TEST", PeopleHost, UnruledHost];
        var missed = new SortedSet<string>(StringComparer.Ordinal);
        for (var mask = 0; mask < 1 << pool.Length; mask++)  // every subset of the pool
        {
            var rules = Enumerable.Range(0, pool.Length).Where(i => (mask & (1 << i)) != 0).Select(i => pool[i]).ToArray();
            foreach (var app in apps)
            {
                foreach (var site in sites.Where(s => rules.Levels(app, s, isBrowser) != PrivacyLevel.None))
                {
                    if (!rules.MightCover(app, isBrowser)) missed.Add($"app {app ?? "nil"} on {site ?? "no site"}");
                }
            }
        }
        Assert.True(missed.Count == 0, $"isBrowser {isBrowser}, gets levels but is not held: {string.Join(", ", missed)}");
    }

    /// Prevents a switch in settings touching another rule, doubling one, or leaving an empty one behind.
    [Theory(DisplayName = "Switching a level changes only that level of that source")]
    [InlineData(true)]
    [InlineData(false)]
    public void SettingChangesOneThing(bool targetIsSite)
    {
        const string id = "acme.test";
        HideRule.Sources target = targetIsSite ? new HideRule.Sources.Site(id) : new HideRule.Sources.App(id);
        // Same text, other kind: an app and a site must not be taken for each other.
        var both = PrivacyLevel.Details | PrivacyLevel.People;
        var twin = targetIsSite ? AppRule(id, both) : SiteRule(id, both);
        var others = new[] { twin }.Concat(AppRules).Concat(SiteRules).ToArray();
        (PrivacyLevel Level, bool On, PrivacyLevel Left)[] steps =
        [
            (PrivacyLevel.Details, false, PrivacyLevel.None),  // off with no rule yet
            (PrivacyLevel.Details, true, PrivacyLevel.Details),
            (PrivacyLevel.Details, true, PrivacyLevel.Details),
            (PrivacyLevel.People, true, both),
            (PrivacyLevel.People, true, both),
            (PrivacyLevel.Details, false, PrivacyLevel.People),
            (PrivacyLevel.Details, false, PrivacyLevel.People),
            (PrivacyLevel.People, false, PrivacyLevel.None),
            (PrivacyLevel.People, false, PrivacyLevel.None),
        ];
        var rules = others;
        for (var number = 0; number < steps.Length; number++)
        {
            var step = steps[number];
            rules = rules.Setting(step.Level, step.On, target, "Acme");
            HideRule[] own = step.Left == PrivacyLevel.None ? [] : [new HideRule(target, "Acme", step.Left)];
            Assert.True(Describe(rules).SequenceEqual(Describe(others.Concat(own))), $"after step {number}");
        }
    }

    // MARK: - Where an item came from

    public record Place(string Description, string? Host = null, string? BundleID = null, string? AppName = null, string? Want = null)
    {
        public override string ToString() => Description;

        public ShelfItem Item
        {
            get
            {
                var item = new ShelfItem(Original, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, Created, sourceApp: AppName);
                item.SourceHost = Host;
                item.SourceBundleID = BundleID;
                return item;
            }
        }
    }

    static readonly Place[] Places =
    [
        new("site, host in capitals", Host: "HR.Acme.TEST", BundleID: Browser, AppName: "Safari", Want: $"site {DetailsHost}"),
        new("site with no app", Host: DetailsHost, Want: $"site {DetailsHost}"),
        new("app", BundleID: RuledApp, AppName: "Slack", Want: $"app {RuledApp}"),
        new("app with no display name", BundleID: RuledApp, Want: $"app {RuledApp}"),
        new("display name only", AppName: "Slack"),
        new("nothing known"),
    ];

    public static TheoryData<int> PlaceIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < Places.Length; i++) data.Add(i);
            return data;
        }
    }

    public static TheoryData<int> RuledPlaceIndices
    {
        get
        {
            var data = new TheoryData<int>();
            for (var i = 0; i < Places.Length; i++) if (Places[i].Want != null) data.Add(i);
            return data;
        }
    }

    /// Prevents "always hide this" making a rule for the wrong place, or one from a display name.
    [Theory(DisplayName = "An item's source is its site, else its app, else none")]
    [MemberData(nameof(PlaceIndices))]
    public void SourceOfAnItem(int index)
    {
        var place = Places[index];
        var found = HideRule.SourceOf(place.Item);
        Assert.Equal(place.Want, found is { } f ? Describe(f.Source) : null);
        Assert.False(found?.Name.Length == 0);
    }

    /// Prevents "always hide this" on an item not covering the next capture from the same place.
    [Theory(DisplayName = "A rule made from an item covers that item's source")]
    [MemberData(nameof(RuledPlaceIndices))]
    public void RuleFromAnItemCoversIt(int index)
    {
        var place = Places[index];
        var found = HideRule.SourceOf(place.Item)!.Value;
        var rules = Array.Empty<HideRule>().Setting(PrivacyLevel.Details, true, found.Source, found.Name);
        var isBrowser = place.Host != null;
        Assert.True(rules.MightCover(place.BundleID, isBrowser));
        Assert.Equal(PrivacyLevel.Details, rules.Levels(place.BundleID, place.Host, isBrowser));
    }

    /// A saved rule keeps the Mac's shape: a source written as a case with its value, and the level as a number.
    [Fact]
    public void ARuleIsSavedTheWayTheMacSavesIt()
    {
        var rule = new HideRule(new HideRule.Sources.Site("hr.acme.test"), "hr.acme.test", PrivacyLevel.Details | PrivacyLevel.People);
        var text = Json.Write(rule);
        Assert.Equal("""{"source":{"site":{"_0":"hr.acme.test"}},"name":"hr.acme.test","levels":3}""", text);
        Assert.Equal(rule, Json.Read<HideRule>(text));
    }

    // MARK: - What leaves with an item

    // One person per place text can come from, so a leak shows its source.
    const string WindowTitle = "Petra Zelenko <petra.zelenko@posta.test> - Odpoved";
    const string FileName = "maja.kranjc@posta.test dismissal";
    const string FullPage =
        $"https://{DetailsHost}/staff-files/janez-horvat/payslips?employee=janez.horvat@posta.test&iban=SI5619100#termination";
    const string QueryPage = $"https://{DetailsHost}/?employee=janez.horvat&iban=SI5619100";
    const string FragmentPage = $"https://{DetailsHost}/#termination-of-janez-horvat";
    static readonly string[] PrivateWords =
    [
        "petra", "zelenko", "odpoved",  // window title
        "maja", "kranjc", "dismissal",  // file name
        "staff-files", "janez", "horvat", "payslips", "employee=", "iban", "si5619100", "termination",  // page
        "posta",  // every email address
    ];

    const string Original = $"/tmp/shots/{FileName}.png";
    const string Finished = "/tmp/finished/covered.png";
    static readonly DateTimeOffset Created = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    static readonly ShelfItem.Sources[] AllSources = Enum.GetValues<ShelfItem.Sources>();

    public record Covering(string Description, HiddenArea[]? Areas, bool Covers)
    {
        public override string ToString() => Description;
    }

    static HiddenArea Box(bool? off) => new(new Rect(0.1, 0.1, 0.3, 0.1), off: off);

    static readonly Covering[] Coverings =
    [
        new("no areas", null, false),
        new("empty list", [], false),
        new("all switched off", [Box(true), Box(true)], false),
        new("one area", [Box(null)], true),
        new("one on among switched off", [Box(true), Box(false)], true),
    ];

    public record Flags(bool? Guarded, bool? Awaiting)
    {
        public override string ToString() =>
            $"guarded {Guarded?.ToString().ToLowerInvariant() ?? "nil"}, awaitingCheck {Awaiting?.ToString().ToLowerInvariant() ?? "nil"}";

        public bool KeepsWordsIn(Covering covering) => covering.Covers || Guarded == true || Awaiting == true;
    }

    static readonly Flags[] AllFlags = new bool?[] { null, false, true }
        .SelectMany(guarded => new bool?[] { null, false, true }.Select(awaiting => new Flags(guarded, awaiting))).ToArray();

    static ShelfItem Item(ShelfItem.Sources source, ShelfItem.Kinds kind, Covering covering, Flags flags,
        string? title = WindowTitle, string? page = FullPage, string? site = DetailsHost)
    {
        var item = new ShelfItem(Original, kind, source, Created, sourceApp: "Safari");
        item.SourceBundleID = Browser;
        item.Title = title;
        item.PageURL = page;
        item.SourceHost = site;
        item.Hidden = covering.Areas;
        item.Guarded = flags.Guarded;
        item.AwaitingCheck = flags.Awaiting;
        return item;
    }

    public static TheoryData<int, int> CoveringsAndFlags
    {
        get
        {
            var data = new TheoryData<int, int>();
            for (var c = 0; c < Coverings.Length; c++)
                for (var f = 0; f < AllFlags.Length; f++) data.Add(c, f);
            return data;
        }
    }

    /// Prevents words leaving with a guarded or unchecked capture just because nothing is covered.
    [Theory(DisplayName = "Words are kept in when covered, guarded or awaiting a check")]
    [MemberData(nameof(CoveringsAndFlags))]
    public void WordsAreKeptIn(int c, int f)
    {
        var (covering, flags) = (Coverings[c], AllFlags[f]);
        var item = Item(ShelfItem.Sources.Snapario, ShelfItem.Kinds.Image, covering, flags);
        Assert.Equal(flags.KeepsWordsIn(covering), item.KeepsWordsIn);
    }

    /// Prevents an unchecked capture, or the uncovered original of a kept-in one, being handed out.
    [Theory(DisplayName = "Nothing is handed out unchecked, nor the original while words are kept in")]
    [MemberData(nameof(CoveringsAndFlags))]
    public void HandoutNeverLeaksTheOriginal(int c, int f)
    {
        var (covering, flags) = (Coverings[c], AllFlags[f]);
        foreach (var source in AllSources)
        {
            foreach (var kind in Enum.GetValues<ShelfItem.Kinds>())
            {
                var item = Item(source, kind, covering, flags);
                var ready = flags.Awaiting == true ? null : Finished;
                var unfinished = flags.KeepsWordsIn(covering) ? null : Original;
                Assert.True(item.Handout(Finished) == ready, $"{source}, {kind}");
                Assert.True(item.Handout(null) == unfinished, $"{source}, {kind}");
            }
        }
    }

    /// <summary>Which of the title, page and site are on file. Each missing one is a fallback that could leak.</summary>
    public record Origin(string Description, string? Title = null, string? Page = null, string? Site = null)
    {
        public override string ToString() => Description;
    }

    static readonly Origin[] Origins =
    [
        new("title, page and site", WindowTitle, FullPage, DetailsHost),
        new("no title", Page: FullPage, Site: DetailsHost),
        new("no site", Title: WindowTitle, Page: FullPage),
        new("no page", Title: WindowTitle, Site: DetailsHost),
        new("file only"),
        new("page with a query only", Page: QueryPage, Site: DetailsHost),
        new("page with a fragment only", Page: FragmentPage),
    ];

    public static TheoryData<int, int> CoveringsAndOrigins
    {
        get
        {
            var data = new TheoryData<int, int>();
            for (var c = 0; c < Coverings.Length; c++)
                for (var o = 0; o < Origins.Length; o++) data.Add(c, o);
            return data;
        }
    }

    /// Prevents a covered, guarded or unchecked capture spelling out its title, file name or page.
    [Theory(DisplayName = "Text that goes out says nothing private while words are kept in")]
    [MemberData(nameof(CoveringsAndOrigins))]
    public void KeptInTextSaysNothingPrivate(int c, int o)
    {
        var (covering, origin) = (Coverings[c], Origins[o]);
        foreach (var flags in AllFlags.Where(f => f.KeepsWordsIn(covering)))
        {
            foreach (var source in AllSources)
            {
                foreach (var kind in Enum.GetValues<ShelfItem.Kinds>())
                {
                    var item = Item(source, kind, covering, flags, origin.Title, origin.Page, origin.Site);
                    (string, string)[] outgoing =
                    [
                        ("caption", item.Caption ?? ""), ("outgoingTitle", item.OutgoingTitle), ("outgoingName", item.OutgoingName),
                    ];
                    foreach (var (field, text) in outgoing)
                    {
                        var leaked = PrivateWords.Where(w => text.ToLowerInvariant().Contains(w)).ToList();
                        Assert.True(leaked.Count == 0, $"{field}, {source}, {kind}, {flags} leaked {string.Join(", ", leaked)}: {text}");
                    }
                }
            }
        }
    }
}
