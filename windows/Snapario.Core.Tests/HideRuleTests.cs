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

    /// Prevents a capture from a ruled app or site going out with a level not applied, or copied before
    /// it is checked, and a recording from there reaching an agent: video cannot be covered.
    [Theory(DisplayName = "Levels add up over every matching rule, and whatever gets one is held first")]
    [MemberData(nameof(LookupIndices))]
    public void LevelsAddUp(int index)
    {
        var lookup = Lookups[index];
        var rules = AppRules.Concat(SiteRules).ToArray();
        Assert.Equal(LevelsOf(lookup.Want), rules.Levels(lookup.App, lookup.Site, lookup.IsBrowser));
        Assert.True(lookup.Want == Want.Nothing || rules.MightCover(lookup.App, lookup.IsBrowser));
        foreach (var kind in Enum.GetValues<ShelfItem.Kinds>())
        {
            var item = new ShelfItem(Original, kind, ShelfItem.Sources.Snapario, Created) { SourceBundleID = lookup.App, SourceHost = lookup.Site };
            Assert.Equal(kind == ShelfItem.Kinds.Video && lookup.Want != Want.Nothing, rules.Withholds(item, lookup.IsBrowser));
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
            (PrivacyLevel.Details, false, PrivacyLevel.People),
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

    /// Prevents "always hide this" making a rule for the wrong place, or one from a display name, or one
    /// that misses the next capture from the same place.
    [Theory(DisplayName = "An item's source is its site, else its app, else none, and a rule made from it covers it")]
    [MemberData(nameof(PlaceIndices))]
    public void SourceOfAnItem(int index)
    {
        var place = Places[index];
        var found = HideRule.SourceOf(place.Item);
        Assert.Equal(place.Want, found is { } f ? Describe(f.Source) : null);
        if (found is not { } source) return;
        Assert.NotEmpty(source.Name);
        var rules = Array.Empty<HideRule>().Setting(PrivacyLevel.Details, true, source.Source, source.Name);
        Assert.True(rules.MightCover(place.BundleID, isBrowser: place.Host != null));
        Assert.Equal(PrivacyLevel.Details, rules.Levels(place.BundleID, place.Host, isBrowser: place.Host != null));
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

    const string Original = "/tmp/shots/original.png";
    const string Finished = "/tmp/finished/covered.png";
    static readonly DateTimeOffset Created = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    static readonly HiddenArea[] SwitchedOff = [new(new Rect(0.1, 0.1, 0.3, 0.1), off: true)];
    static readonly HiddenArea[] OneOn = [.. SwitchedOff, new(new Rect(0.5, 0.5, 0.3, 0.1))];

    /// Prevents an unchecked capture, or the uncovered original of a kept-in one, being handed out.
    [Theory(DisplayName = "Nothing is handed out unchecked, nor the original while words are kept in")]
    [InlineData(false, null, null, Finished, Original)]
    [InlineData(false, false, false, Finished, Original)]
    [InlineData(true, null, null, Finished, null)]
    [InlineData(false, true, null, Finished, null)]
    [InlineData(false, null, true, null, null)]
    public void HandoutNeverLeaksTheOriginal(bool covered, bool? guarded, bool? awaiting, string? ready, string? unfinished)
    {
        var item = new ShelfItem(Original, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, Created)
        {
            Hidden = covered ? OneOn : SwitchedOff, Guarded = guarded, AwaitingCheck = awaiting,
        };
        Assert.Equal((ready, unfinished), (item.Handout(Finished), item.Handout(null)));
    }
}
