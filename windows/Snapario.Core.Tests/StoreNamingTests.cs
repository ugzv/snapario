namespace Snapario.Core.Tests;

/// <summary>What a capture is called, and the file it goes out as.</summary>
public class StoreNamingTests
{
    /// A capture goes out under the best name known, while its file on disk keeps the name
    /// it was written under, since a paste may point at it.
    [Fact]
    public Task ACaptureGoesOutUnderTheBestNameWhileItsFileKeepsItsOwn() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var window = new ShelfWindow("Warp", "warp.exe", "✳ build-server");
        // A batch leaves the clipboard alone.
        async Task<ShelfItem?> Capture() => store.Item((await store.AddCaptureAsync(StoreFixture.Shot(batch: Guid.NewGuid()), window, hold: false))!.Value);
        var first = (await Capture())!.Value;
        var second = (await Capture())!.Value;
        string Stem(ShelfItem item) => SwiftSupport.NameWithoutExtension(item.Url);
        Assert.True(first.Title == "build-server" && Naming.IsNumbered(Stem(first), "build-server"), "a capture is called after its window, without the spinner");
        Assert.True(Stem(second) != Stem(first) && second.FileName is null, "a second capture of the window is numbered on disk only");

        var page = "Pricing: Plans | Example";
        store.Update(first.Id, (ref ShelfItem i) => i.Title = page);
        store.Update(second.Id, (ref ShelfItem i) => i.Title = page);
        var named = store.Item(first.Id)!.Value;
        var twin = store.Item(second.Id)!.Value;
        Assert.True(named.FileName == "Pricing - Plans - Example" && twin.FileName == "Pricing - Plans - Example 2",
            "a later title names what goes out, numbered when another has it");
        Assert.True(named.Url == first.Url && File.Exists(first.Url), "the file on disk keeps its name");
        var plain = store.Exports.Plain(named);
        Assert.Equal("Pricing - Plans - Example.png", Path.GetFileName(plain));
        Assert.Equal(File.ReadAllBytes(first.Url), File.ReadAllBytes(plain!));
        Assert.Equal(plain, store.Exports.Plain(named));
        store.Update(first.Id, (ref ShelfItem i) => i.Title = "Warp");
        Assert.Null(store.Item(first.Id)!.Value.FileName);
        await store.Idle();
    });

    /// Prevents a file name Windows refuses: the name a capture goes out under, and the copy
    /// made for it, have none of the marks it forbids.
    [Fact]
    public Task ANameWindowsRefusesIsMadeSafeInTheFileAWindowsPasteGets() => StoreFixture.Run(async f =>
    {
        var store = f.Open();
        var item = f.Add(store, "plain", ShelfItem.Sources.Snapario, tweak: (ref ShelfItem i) => i.Title = "Orders: <open> | \"paid\"? CON.");
        Assert.Equal("Orders - open - paid CON", store.Item(item.Id)!.Value.FileName);
        var plain = store.Exports.Plain(store.Item(item.Id)!.Value)!;
        Assert.Equal("Orders - open - paid CON.png", Path.GetFileName(plain));
        await store.Idle();
    });

    static List<string> Asked(StoreFixture f, string? answer)
    {
        var asked = new List<string>();
        f.NamerReady = true;
        f.NameOf = item =>
        {
            asked.Add($"{item.SourceApp}|{item.Title}");
            return Task.FromResult(answer);
        };
        return asked;
    }

    /// Prevents the model naming a capture before its page is known, or what already has a name.
    [Fact]
    public Task TheModelNamesOnlyACaptureWhoseTitleSaysLittleOnceItsPageIsRead() => StoreFixture.Run(async f =>
    {
        var asked = Asked(f, "Orders table");
        var store = f.Open();
        async Task<ShelfItem> Capture(string title) =>
            store.Item((await store.AddCaptureAsync(StoreFixture.Shot(batch: Guid.NewGuid()), new ShelfWindow("Contoso", "contoso.exe", title), hold: false))!.Value)!.Value;
        var capture = await Capture("Contoso");
        await store.Idle();
        Assert.Empty(asked);
        await store.PlaceCaptured(capture.Id, null, []);
        await store.PlaceCaptured((await Capture("Inbox")).Id, null, []);
        f.Add(store, "download", ShelfItem.Sources.Downloads, tweak: (ref ShelfItem i) => i.Title = null);
        f.Add(store, "dropped", ShelfItem.Sources.Dropped, tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        Assert.Equal(["Contoso|Contoso"], asked);
        // The title and the name it goes out under change. The file does not.
        var named = store.Item(capture.Id)!.Value;
        Assert.Equal(("Orders table", "Orders table", capture.Url), (named.Title, named.FileName, named.Url));
        Assert.True(File.Exists(capture.Url));
    });

    /// Prevents the model being asked again and again for a picture it cannot name.
    [Fact]
    public Task APictureTheModelCannotNameIsAskedAboutOnceAndNoneIsWhenTurnedOff() => StoreFixture.Run(async f =>
    {
        var asked = Asked(f, null);
        var store = f.Open();
        f.Add(store, "other", ShelfItem.Sources.Clipboard, tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        store.NameUnnamed();
        await store.Idle();
        Assert.Single(asked);
        f.Settings.SetOn(SettingKeys.NameImages, false);
        f.Add(store, "quiet", ShelfItem.Sources.Clipboard, tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        Assert.Single(asked);
    });
}
