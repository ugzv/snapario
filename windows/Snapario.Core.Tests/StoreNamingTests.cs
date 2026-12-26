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
        Assert.True(first.Title == "build-server" && Naming.IsMade(Stem(first), "build-server"), "a capture is called after its window, without the spinner");
        Assert.True(Stem(second) != Stem(first) && second.FileName is null, "a second capture of the window gets its time on disk only");

        var page = "Pricing: Plans | Example";
        store.Update(first.Id, (ref ShelfItem i) => i.Title = page);
        store.Update(second.Id, (ref ShelfItem i) => i.Title = page);
        var named = store.Item(first.Id)!.Value;
        var twin = store.Item(second.Id)!.Value;
        Assert.True(named.FileName == "Pricing - Plans - Example" && twin.FileName == Naming.Unused("Pricing - Plans - Example", twin.CreatedAt, name => name == "Pricing - Plans - Example"),
            "a later title names what goes out, with its time when another has it");
        Assert.True(named.Url == first.Url && File.Exists(first.Url), "the file on disk keeps its name");
        var plain = store.Exports.Plain(named);
        Assert.Equal("Pricing - Plans - Example.png", Path.GetFileName(plain));
        StoreFixture.AssertSamePicture(File.ReadAllBytes(first.Url), File.ReadAllBytes(plain!));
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

    /// Prevents the model naming what already has a name, a download or a dropped file, or
    /// being asked again and again for a picture it cannot name.
    [Fact]
    public Task TheModelNamesOnlyACaptureWhoseTitleSaysLittleAndIsNotAskedTwiceForOneItCannotName() => StoreFixture.Run(async f =>
    {
        var asked = new List<string>();
        var answer = "Orders table";
        f.NamerReady = true;
        f.NameOf = item =>
        {
            asked.Add($"{item.SourceApp}|{item.Title}");
            return Task.FromResult<string?>(answer);
        };
        var store = f.Open();

        // A fresh capture waits until its page has been read.
        var id = (await store.AddCaptureAsync(StoreFixture.Shot(batch: Guid.NewGuid()), new ShelfWindow("Contoso", "contoso.exe", "Contoso"), hold: false))!.Value;
        await store.Idle();
        Assert.Empty(asked);
        var written = store.Item(id)!.Value.Url;
        await store.PlaceCaptured(id, null, []);
        await store.Idle();
        var named = store.Item(id)!.Value;
        Assert.Equal(["Contoso|Contoso"], asked);
        // The title and the name it goes out under change. The file does not.
        Assert.Equal(("Orders table", "Orders table", written), (named.Title, named.FileName, named.Url));
        Assert.True(File.Exists(written));

        // A title that says what the window shows, a download and a file dropped in are not asked about.
        var inbox = (await store.AddCaptureAsync(StoreFixture.Shot(batch: Guid.NewGuid()), new ShelfWindow("Contoso", "contoso.exe", "Inbox"), hold: false))!.Value;
        await store.PlaceCaptured(inbox, null, []);
        f.Add(store, "download", ShelfItem.Sources.Downloads, tweak: (ref ShelfItem i) => i.Title = null);
        f.Add(store, "dropped", ShelfItem.Sources.Dropped, tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        Assert.Single(asked);

        // A picture the model has no name for is asked about once.
        answer = null!;
        var other = f.Add(store, "other", ShelfItem.Sources.Clipboard, tweak: (ref ShelfItem i) => (i.Title, i.SourceApp) = (null, "Contoso"));
        await store.Idle();
        Assert.Equal(2, asked.Count);
        store.NameUnnamed();
        await store.Idle();
        Assert.Equal(2, asked.Count);
        Assert.Null(store.Item(other.Id)!.Value.Title);

        // Turned off, nothing is named.
        f.Settings.SetOn(SettingKeys.NameImages, false);
        f.Add(store, "quiet", ShelfItem.Sources.Clipboard, tweak: (ref ShelfItem i) => i.Title = null);
        await store.Idle();
        Assert.Equal(2, asked.Count);
    });
}
