namespace Snapario.Core.Tests;

/// <summary>Offering to put captures of one task together, though other things came between them.</summary>
public class StoreTaskTests
{
    /// <summary>Two sets in different apps, a few minutes apart.</summary>
    static (ShelfItem Earlier, ShelfItem Latest) TwoSets(StoreFixture f, ShelfStore store, string? project = null)
    {
        var now = DateTimeOffset.Now;
        var earlier = f.Add(store, "terminal", at: now.AddMinutes(-6), tweak: (ref ShelfItem i) => (i.SourceApp, i.SourceBundleID, i.Project, i.ProjectFrom) = ("Terminal", "wt.exe", project, project is null ? null : ProjectEvidence.Hand));
        var latest = f.Add(store, "browser", at: now.AddMinutes(-1), tweak: (ref ShelfItem i) => (i.SourceApp, i.SourceBundleID, i.Project, i.ProjectFrom) = ("Browser", "chrome.exe", project, project is null ? null : ProjectEvidence.Hand));
        return (earlier, latest);
    }

    [Fact]
    public Task CapturesOfOneProjectInTwoAppsAreOffered() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var (earlier, latest) = TwoSets(f, store, "snapario");
        var changes = 0;
        store.Changed += () => changes++;
        store.SuggestTask();
        await store.Idle();
        // The offer is the items of the earlier set and the newest one's.
        Assert.Equal(new[] { earlier.Id, latest.Id }, store.RelatedPicks);
        Assert.True(changes > 0);
        var offered = store.TaskSuggestion(DateTimeOffset.Now)!;
        Assert.Equal(new[] { earlier.Id, latest.Id }, offered.Select(i => i.Id));
    });

    [Fact]
    public Task AnOfferGoesWhenSomethingNewArrivesOrWhenTheSettingIsOff() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        TwoSets(f, store, "snapario");
        store.SuggestTask();
        await store.Idle();
        Assert.NotEmpty(store.RelatedPicks);
        f.Add(store, "third", tweak: (ref ShelfItem i) => i.SourceApp = "Third");
        Assert.Empty(store.RelatedPicks);
        Assert.Null(store.TaskSuggestion(DateTimeOffset.Now));

        store.SuggestTask();
        await store.Idle();
        f.Settings.SetOn(SettingKeys.SuggestTasks, false);
        Assert.Null(store.TaskSuggestion(DateTimeOffset.Now));
        store.SuggestTask();
        await store.Idle();
        Assert.Empty(store.RelatedPicks);
    });

    [Fact]
    public Task WithNoProjectInCommonTheModelIsAskedAndOnlyItsAnswerCounts() => StoreFixture.Run(async f =>
    {
        f.Model = new FakeModel("Sure! {\"indices\": [0]}");
        f.Text = path => path.Contains("terminal") ? "error E1042 in orders" : "ignored";
        var store = f.Open();
        var (earlier, latest) = TwoSets(f, store);
        store.SuggestTask();
        await store.Idle();
        Assert.Equal(new[] { earlier.Id, latest.Id }, store.RelatedPicks);
        // The model is given the records as data: where, what app, and a piece of what is on show.
        var prompt = ((FakeModel)f.Model).LastPrompt!;
        Assert.Contains("\"app\":\"Terminal\"", prompt);
        Assert.Contains("error E1042 in orders", prompt);
        Assert.Contains("\"index\":\"1\"", prompt);

        // An answer that is no list, or names a set that is not there, offers nothing.
        foreach (var answer in new[] { "no idea", "{\"indices\": [7]}", "{\"indices\": []}", null })
        {
            f.Model = new FakeModel(answer);
            var again = f.Open();
            again.SuggestTask();
            await again.Idle();
            Assert.Empty(again.RelatedPicks);
        }
    });

    /// <summary>
    /// The search for private details often ends while the model thinks, and notes that on the
    /// picture. The offer was dropped for it (seen on a slow PC, December 2026). A picture that
    /// may no longer be compared still ends it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnOfferOutlivesWhatIsNotedWhileTheModelThinks(bool guarded) => StoreFixture.Run(async f =>
    {
        var thinking = new TaskCompletionSource();
        var model = new FakeModel("{\"indices\": [0]}") { Thinking = thinking.Task };
        f.Model = model;
        var store = f.Open();
        var (earlier, latest) = TwoSets(f, store);
        await store.Idle();
        store.SuggestTask();
        while (model.LastPrompt is null) await Task.Delay(5);
        store.Record(earlier.Id, (ref ShelfItem i) => (i.UsedIn, i.Guarded) = ("Slack", guarded ? true : null));
        thinking.SetResult();
        await store.Idle();
        Assert.Equal(guarded ? [] : new[] { earlier.Id, latest.Id }, store.RelatedPicks);
    });

    [Fact]
    public Task APrivatePictureIsNeverEvidenceAboutAnother() => StoreFixture.Run(async f =>
    {
        f.Model = new FakeModel("{\"indices\": [0]}");
        var store = f.Open();
        var (earlier, _) = TwoSets(f, store);
        store.Record(earlier.Id, (ref ShelfItem i) => i.Guarded = true);
        store.SuggestTask();
        await store.Idle();
        // The guarded picture is no candidate, so nothing is asked and nothing is offered.
        Assert.Empty(store.RelatedPicks);
        Assert.Null(((FakeModel)f.Model).LastPrompt);
    });

    [Fact]
    public Task AModelThatIsNotReadyIsNotAsked() => StoreFixture.Run(async f =>
    {
        var model = new FakeModel("{\"indices\": [0]}", ready: false);
        f.Model = model;
        var store = f.Open();
        TwoSets(f, store);
        store.SuggestTask();
        await store.Idle();
        Assert.Empty(store.RelatedPicks);
        Assert.Null(model.LastPrompt);
    });

    [Theory]
    [InlineData("{\"indices\": [0, 2]}", new[] { 0, 2 })]
    [InlineData("```json\n{\"indices\":[1]}\n```", new[] { 1 })]
    [InlineData("{\"indices\": [1, \"x\", 2.5, null]}", new[] { 1 })]
    [InlineData("{\"indices\": \"0\"}", new int[0])]
    [InlineData("{\"other\": [0]}", new int[0])]
    [InlineData("[0]", new int[0])]
    [InlineData("", new int[0])]
    [InlineData(null, new int[0])]
    public void AnAnswerIsReadOnlyWhenItIsAListOfWholeNumbers(string? answer, int[] expected)
    {
        Assert.Equal(expected, ShelfStore.ParseIndices(answer));
    }

    [Fact]
    public void BrowsersAreToldByTheirProgram()
    {
        Assert.True(Browser.IsOne("chrome.exe"));
        Assert.True(Browser.IsOne("MSEdge.exe"));
        Assert.True(Browser.IsOne("com.apple.Safari"));
        Assert.False(Browser.IsOne("notepad.exe"));
        Assert.False(Browser.IsOne(null));
    }

    [Theory]
    [InlineData("snapario.com/help", "https://snapario.com/help")]
    [InlineData("http://localhost:3000/home", "http://localhost:3000/home")]
    [InlineData("localhost:5000", "http://localhost:5000/")]
    [InlineData("https://user:pass@github.com/org/project?code=a#section", "https://github.com/org/project")]
    [InlineData("about:blank", null)]
    [InlineData("search", null)]
    [InlineData("street address", null)]
    [InlineData("edge://settings/privacy", null)]
    public void TheBrowserAddressOmitsSearchesAndPrivateParameters(string shown, string? expected) =>
        Assert.Equal(expected, Browser.Address(shown)?.AbsoluteUri);

    [Theory]
    [InlineData("Lisbon - Wikipedia - Personal", "Lisbon - Wikipedia", "Lisbon - Wikipedia")]
    [InlineData("Lisbon - Wikipedia - Personal", "Paris", "Lisbon - Wikipedia - Personal")]
    [InlineData("Lisbon - Wiki…", "Lisbon - Wikipedia", "Lisbon - Wikipedia")]
    public void TheTabTitleRemovesAnEdgeProfileButCannotReplaceAnUnrelatedWindow(string window, string tab, string expected) =>
        Assert.Equal(expected, ShelfItem.CaptureTitle(window, tab, "Microsoft Edge"));

    [Fact]
    public Task ASiteIconThatArrivesLateRedrawsThePicturesAlreadyDressedWithTheBrowsersIcon() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "icon", tweak: (ref ShelfItem i) =>
        {
            i.SourceHost = "example.test";
            i.Markers = [new Marker(0.5, 0.5, "x")];
        });
        await store.Idle();
        var first = store.FileFor(item)!;
        store.FaviconDownloaded("example.test");
        await store.Idle();
        Assert.NotEqual(first, store.FileFor(store.Item(item.Id)!.Value));
        var second = store.FileFor(store.Item(item.Id)!.Value);
        // Another site's icon changes nothing.
        store.FaviconDownloaded("other.test");
        await store.Idle();
        Assert.Equal(second, store.FileFor(store.Item(item.Id)!.Value));
    });
}
