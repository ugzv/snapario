using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>A clipboard that remembers what was put on it.</summary>
internal sealed class FakeBoard : IBoard
{
    readonly object gate = new();
    long count;
    public long ChangeCount { get { lock (gate) return count; } }
    public string? Text { get; private set; }
    public List<string> Files { get; private set; } = [];
    public string? PictureFile { get; private set; }
    public byte[]? Picture { get; private set; }
    public Func<byte[]?>? Held { get; private set; }
    public bool PasteKeyHeld { get; set; }
    public bool Locked { get; set; }

    void Reset()
    {
        (Text, Files, PictureFile, Picture, Held) = (null, [], null, null, null);
    }

    public bool Clear()
    {
        if (Locked) return false;
        lock (gate) { count++; Reset(); return true; }
    }
    public bool SetText(string text)
    {
        if (Locked) return false;
        lock (gate) { count++; Reset(); Text = text; return true; }
    }
    public bool SetFiles(IReadOnlyList<string> files)
    {
        if (Locked) return false;
        lock (gate) { count++; Reset(); Files = [.. files]; return true; }
    }

    public long SetPicture(string file, byte[] png)
    {
        if (Locked) return -1;
        lock (gate) { count++; Reset(); PictureFile = file; Picture = png; return count; }
    }

    public long SetHeldPicture(string file, Func<byte[]?> provide)
    {
        lock (gate) { count++; Reset(); PictureFile = file; Held = provide; return count; }
    }

    /// <summary>Somebody asks for the picture that was held back.</summary>
    public byte[]? Ask() => Held?.Invoke();
}

internal sealed class FakeTrash : ITrash
{
    public List<string> Trashed { get; } = [];

    /// <summary>What happens before the files go, while the shelf goes on.</summary>
    public Action? Before { get; set; }

    public void MoveToTrash(IReadOnlyList<string> paths)
    {
        Before?.Invoke();
        Trashed.AddRange(paths);
        foreach (var path in paths) File.Delete(path);
    }
}

internal sealed class FakeFront : IFrontApp
{
    public FrontApp? App { get; set; }
    public FrontApp? Current() => App;
}

internal sealed class FakeServers : ILocalServers
{
    public Dictionary<int, string[]> Folders_ { get; } = [];
    public Task<IReadOnlyList<string>> Folders(int port) =>
        Task.FromResult<IReadOnlyList<string>>(Folders_.TryGetValue(port, out var f) ? f : []);
}

internal sealed class FakeRecordings : IRecordings
{
    public Dictionary<string, (Size, double)> Known { get; } = [];
    public Task<(Size Size, double Seconds)?> Measure(string file) =>
        Task.FromResult<(Size, double)?>(Known.TryGetValue(Path.GetFileName(file), out var m) ? m : null);
}

internal sealed class FakeKeyFrames : IKeyFrames
{
    public int Calls { get; private set; }

    public Task<IReadOnlyList<KeyFrame>> Write(string video, string folder)
    {
        Calls++;
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "Frame 1.png");
        File.WriteAllBytes(file, StoreFixture.Png(8, 8, SKColors.Gray));
        KeyFrames.Write(folder, [new KeyFrame(0.5, file)]);
        return Task.FromResult<IReadOnlyList<KeyFrame>>([new KeyFrame(0.5, file)]);
    }
}

internal sealed class FakeModel(string? answer, bool ready = true) : ILanguageModel
{
    public bool IsReady => ready;
    public string? LastPrompt { get; private set; }
    /// <summary>What the answer waits for.</summary>
    public Task Thinking { get; init; } = Task.CompletedTask;
    public async Task<string?> Respond(string instructions, string prompt)
    {
        LastPrompt = prompt;
        await Thinking.ConfigureAwait(false);
        return answer;
    }
}

internal sealed class FakeWallpaper : IWallpaper
{
    public int Captures { get; private set; }
    public string? Display(Area? area) => "screen 1";

    public Task<PixelImage?> Capture(string display)
    {
        Captures++;
        return Task.FromResult<PixelImage?>(PixelImage.Draw(40, 30, c => c.Clear(SKColors.Teal)));
    }
}

internal sealed class FakeToasts : IToasts
{
    public List<string> Shown { get; } = [];
    public void Show(string message) => Shown.Add(message);
}

/// <summary>
/// One thread that runs what is posted to it, in order: the app's UI thread. The store is for one
/// thread, and work it does in the background comes back through the context that was current
/// when it was made. A test runs on this, so it sees the store as the app does.
/// </summary>
internal sealed class SingleThreadContext : SynchronizationContext
{
    readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback, object?)> queue = [];

    public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        var done = new ManualResetEventSlim();
        Exception? failure = null;
        Post(_ => { try { d(state); } catch (Exception e) { failure = e; } finally { done.Set(); } }, null);
        done.Wait();
        if (failure is not null) throw failure;
    }

    /// <summary>Runs the body on a thread of its own, with this as its context, and finishes with it.</summary>
    public static Task Run(Func<Task> body)
    {
        var finished = new TaskCompletionSource();
        var context = new SingleThreadContext();
        var thread = new Thread(() =>
        {
            SetSynchronizationContext(context);
            Task task;
            try { task = body(); }
            catch (Exception e) { finished.SetException(e); return; }
            task.ContinueWith(_ => context.queue.Add((_ => { }, null)), TaskScheduler.Default);
            while (!task.IsCompleted)
            {
                var (callback, state) = context.queue.Take();
                callback(state);
            }
            if (task.IsFaulted) finished.SetException(task.Exception!.InnerExceptions);
            else if (task.IsCanceled) finished.SetCanceled();
            else finished.SetResult();
        });
        thread.Start();
        return finished.Task;
    }
}

/// <summary>A made-up shelf on a temporary folder, with the services the store asks the system for.</summary>
internal sealed class StoreFixture : IDisposable
{
    static StoreFixture()
    {
        // Short, so a test does not wait for the clipboard to be armed.
        OwnClipboard.ArmDelay = TimeSpan.FromMilliseconds(20);
        OwnClipboard.RearmDelay = TimeSpan.FromMilliseconds(5);
        ShelfExports.Grace = TimeSpan.FromMilliseconds(20);
        ShelfStore.SaveAgainDelay = TimeSpan.FromMilliseconds(20);
        ShelfStore.ToastShort = TimeSpan.FromSeconds(1);
        ShelfStore.ToastLong = TimeSpan.FromSeconds(1);
        ShelfStore.ToastUndo = TimeSpan.FromSeconds(1);
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "snapario-store-" + Guid.NewGuid().ToString("N")[..10]);
    public ShelfDisk Disk { get; }
    public string Home => Path.Combine(Root, "home");
    public string Projects => Path.Combine(Root, "Projects");
    public MemorySettings Settings { get; } = new();
    public FakeBoard Board { get; } = new();
    public FakeTrash Trash { get; } = new();
    public FakeFront Front { get; } = new();
    public FakeServers Servers { get; } = new();
    public FakeRecordings Recordings { get; } = new();
    public FakeKeyFrames Frames { get; } = new();
    public FakeToasts Toasts { get; } = new();
    public IWallpaper? Wallpaper { get; set; }
    public ILanguageModel? Model { get; set; }

    /// <summary>What finds private details: nothing, unless a test says what.</summary>
    public Func<PrivacyLevel, string, Task<List<HiddenArea>?>> Find { get; set; } = (_, _) => Task.FromResult<List<HiddenArea>?>([]);
    public Func<string, string?> Text { get; set; } = _ => null;
    public Func<ShelfItem, Task<string?>> NameOf { get; set; } = _ => Task.FromResult<string?>(null);
    public bool NamerReady { get; set; }

    /// <summary>Runs a test on a thread of its own, the shelf's, and cleans up after it.</summary>
    public static Task Run(Func<StoreFixture, Task> body) => SingleThreadContext.Run(async () =>
    {
        using var fixture = new StoreFixture();
        await body(fixture);
    });

    public static Task Run(Action<StoreFixture> body) => Run(f => { body(f); return Task.CompletedTask; });

    public StoreFixture()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(Projects);
        // Without the strip under it, a capture goes out as it is: a test that wants the strip turns it on.
        Settings.SetOn(SettingKeys.ContextStrip, false);
        Disk = new ShelfDisk(Path.Combine(Root, "Data"));
    }

    public StorePlatform Platform => new()
    {
        Board = Board, Trash = Trash, Front = Front, Frames = Frames, Toasts = Toasts, LocalServers = Servers,
        Recordings = Recordings, LanguageModel = Model, Wallpaper = Wallpaper ?? new StorePlatform().Wallpaper,
    };

    /// <summary>The store as the app starts it, on this shelf. Opening it again is a restart.</summary>
    public ShelfStore Open(ProjectFolders? folders = null)
    {
        var store = new ShelfStore(
            Disk, Settings, Platform, folders ?? new ProjectFolders(Settings, Home, roots: Projects, windows: false), null,
            new ShelfStore.Hooks { FindPrivate = (l, p) => Find(l, p), ReadText = p => Text(p), NameOf = i => NameOf(i), NamerIsReady = () => NamerReady });
        store.SuggestDelay = TimeSpan.FromMilliseconds(10);
        return store;
    }

    public ProjectFolders Folders(ISpelling? spelling = null) => new(Settings, Home, spelling, Projects, windows: false);

    /// <summary>A file is packed a moment after it is written, so its bytes may change but never a pixel.</summary>
    public static void AssertSamePicture(byte[] one, byte[] other) =>
        Assert.Equal(PixelImage.Decode(one)!.Pixels, PixelImage.Decode(other)!.Pixels);

    public static byte[] Png(int width, int height, SKColor color) =>
        PixelImage.Draw(width, height, canvas => canvas.Clear(color)).Encoded(ImageFormat.Png)!;

    /// <summary>Writes a made-up picture into the captures folder and returns its path.</summary>
    public string Picture(string name, int width = 64, int height = 40, SKColor? color = null)
    {
        Directory.CreateDirectory(Disk.Captures);
        var path = Path.Combine(Disk.Captures, name + ".png");
        File.WriteAllBytes(path, Png(width, height, color ?? SKColors.CornflowerBlue));
        return path;
    }

    /// <summary>A picture that is on the shelf, as one that arrived from a watched folder.</summary>
    public ShelfItem Add(ShelfStore store, string name, ShelfItem.Sources source = ShelfItem.Sources.Snapario, DateTimeOffset? at = null,
        bool owned = true, ItemChange? tweak = null)
    {
        var item = new ShelfItem(Picture(name), ShelfItem.Kinds.Image, source, at ?? DateTimeOffset.Now, pixelWidth: 64, pixelHeight: 40, ownsFile: owned);
        item.Title = name;
        tweak?.Invoke(ref item);
        store.Add(item);
        return store.Item(item.Id) ?? item;
    }

    public static ShelfCapture Shot(int width = 60, int height = 30, Guid? batch = null, Marker[]? marks = null, uint? window = null) =>
        new(PixelImage.Draw(width, height, c => c.Clear(SKColors.Orange)), 1, new Rect(10, 20, width, height), window, marks, null, batch);

    public void Dispose()
    {
        // Pictures made in the background may still be written.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); return; }
            catch (IOException) { Thread.Sleep(50); }
            catch (UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }
}
