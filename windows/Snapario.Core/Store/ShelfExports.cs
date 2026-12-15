namespace Snapario.Core;

/// <summary>
/// The dressed-up pictures handed out in place of items' own files: hidden parts covered, notes
/// and the context strip drawn on. They are made in the background, ahead of a drag.
/// </summary>
public sealed class ShelfExports
{
    readonly UiContext ui;
    readonly ShelfDisk disk;
    readonly ISettings settings;
    readonly StyleLibrary styles;
    readonly ProjectFolders projectFolders;
    readonly IWallpaper wallpaper;

    internal ShelfExports(UiContext ui, ShelfDisk disk, ISettings settings, StyleLibrary styles, ProjectFolders projectFolders, IWallpaper wallpaper)
    {
        this.ui = ui;
        this.disk = disk;
        this.settings = settings;
        this.styles = styles;
        this.projectFolders = projectFolders;
        this.wallpaper = wallpaper;
    }

    /// <summary>What goes on a picture handed out, as the settings have it.</summary>
    public Annotator.Options Options => new()
    {
        Context = settings.On(SettingKeys.ContextStrip),
        Shrink = false,
        Presentation = true,
        Branding = settings.On(SettingKeys.Branding),
        BlendStrip = settings.On(SettingKeys.BlendStrip),
        Assets = styles.Folder,
        Favicons = disk.Favicons,
        Projects = projectFolders.Roots.ToArray(),
    };

    /// <summary>Only read the isolated wallpaper layer. A burst shares a single snapshot.</summary>
    sealed class Desktop
    {
        public readonly DateTimeOffset Time = DateTimeOffset.Now;
        public readonly Task<PixelImage?> Shot;
        public PixelImage? Image;
        Task<Guid?>? saved;

        public Desktop(Task<PixelImage?> shot) => Shot = shot;

        public async Task<Guid?> Save(PixelImage image, string folder)
        {
            saved ??= Task.Run(() => StyleLibrary.Keep(image, folder));
            return await saved.ConfigureAwait(false);
        }
    }

    readonly Dictionary<string, Desktop> desktops = [];

    /// <summary>The screen whose wallpaper goes behind the item. Null when it needs none, or has kept one.</summary>
    string? Display(ShelfItem item)
    {
        if (item.Frame?.Background != CaptureFrame.Backgrounds.Desktop || item.DesktopImage is not null || item.AwaitingCheck == true) return null;
        return wallpaper.Display(item.CapturedArea);
    }

    /// <summary>The options for an item, with the wallpaper behind it when it has the desktop as its background.</summary>
    public async Task<Annotator.Options> Presentation(ShelfItem item, bool remember = false)
    {
        var result = Options;
        if (Display(item) is not string screen) return result;
        var now = DateTimeOffset.Now;
        foreach (var old in desktops.Where(d => (now - d.Value.Time).TotalSeconds >= 60).Select(d => d.Key).ToList()) desktops.Remove(old);
        if (!desktops.TryGetValue(screen, out var current))
        {
            current = new Desktop(Task.Run(() => wallpaper.Capture(screen)));
            desktops[screen] = current;
        }
        if (await current.Shot.ConfigureAwait(false) is PixelImage image)
        {
            current.Image = image;
            result.Wallpaper = image;
            if (remember) result.DesktopID = await current.Save(image, styles.Folder).ConfigureAwait(false);
        }
        return result;
    }

    /// <summary>How long a replaced picture stays on disk.</summary>
    internal static TimeSpan Grace { get; set; } = TimeSpan.FromSeconds(120);

    // A group of large canvases should only need one full-size render at a time.
    Task lastExport = Task.CompletedTask;
    readonly Dictionary<Guid, string> ready = [];
    /// <summary>Each item's plain file under the name it goes out by, when that is not the file's own.</summary>
    readonly Dictionary<Guid, string> clones = [];
    /// <summary>
    /// The newest remake under way for each item. While one runs, the picture on file is out of
    /// date; a remake that is no longer the newest throws its picture away.
    /// </summary>
    readonly Dictionary<Guid, Guid> remaking = [];

    /// <summary>True when the item is due a finished picture and none is made or on the way.</summary>
    public bool Lacks(ShelfItem item) =>
        !ready.ContainsKey(item.Id) && !remaking.ContainsKey(item.Id) && Annotator.HasAdditions(item, Options);

    public bool HasExport(Guid id) => ready.ContainsKey(id) || IsRemaking(id);

    public bool IsRemaking(Guid id) => remaking.ContainsKey(id);

    /// <summary>
    /// The file to hand out for this item, which is made now when it is missing or out of date:
    /// a short wait beats handing out a picture without the notes just written on it.
    /// </summary>
    public string? FileFor(ShelfItem item)
    {
        if (item.AwaitingCheck == true) return null;
        if (ready.TryGetValue(item.Id, out var done) && !remaking.ContainsKey(item.Id)) return done;
        var options = Options;
        if (Display(item) is string screen) options.Wallpaper = desktops.GetValueOrDefault(screen)?.Image;
        if (!Annotator.HasAdditions(item, options)) return Plain(item);
        var made = Annotator.Export(item, options, disk.NewExportFolder(item.Id));
        if (made is not null) ready[item.Id] = made;
        return made;
    }

    /// <summary>
    /// A file with nothing added goes out as it is. One of Snapario's own that was named after
    /// it was written goes out under that name, as a copy in a fresh folder, and the original
    /// stays where an earlier paste may point.
    /// </summary>
    public string? Plain(ShelfItem item)
    {
        if (item.Handout(null) is not string original) return null;
        var name = item.OutgoingName;
        if (!item.OwnsFile || name == SwiftSupport.NameWithoutExtension(original)) return original;
        if (clones.TryGetValue(item.Id, out var known) && SwiftSupport.NameWithoutExtension(known) == name) return known;
        var folder = disk.NewExportFolder(item.Id);
        var clone = Path.Combine(folder, PathText.SafeFileName(name) + Path.GetExtension(original));
        try
        {
            Directory.CreateDirectory(folder);
            File.Copy(original, clone);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return original;
        }
        clones[item.Id] = clone;
        if (known is not null) Discard(known);
        return clone;
    }

    /// <summary>
    /// Makes the item's picture anew. <paramref name="done"/> gets it, or null when none was made,
    /// unless a newer remake or <see cref="Forget"/> overtook this one.
    /// </summary>
    public void Remake(ShelfItem item, Action<string?, Guid?> done)
    {
        var id = item.Id;
        var folder = disk.NewExportFolder(id);
        var run = Guid.NewGuid();
        remaking[id] = run;
        var previous = lastExport;
        lastExport = ui.Track(RemakeAsync(item, done, folder, run, previous));
    }

    async Task RemakeAsync(ShelfItem item, Action<string?, Guid?> done, string folder, Guid run, Task previous)
    {
        var id = item.Id;
        // Behind the one before, and after the caller has gone on.
        try { await previous.ConfigureAwait(false); } catch { /* reported where it was started */ }
        await ui.Yield();
        if (!Current(id, run)) return;
        var options = await Presentation(item, remember: true).ConfigureAwait(false);
        await ui.Switch();
        if (!Current(id, run)) return;
        var made = await Task.Run(() => Annotator.Export(item, options, folder)).ConfigureAwait(false);
        await ui.Switch();
        if (!Current(id, run))
        {
            DeleteFolder(folder);
            return;
        }
        remaking.Remove(id);
        ready.TryGetValue(id, out var old);
        if (made is null) ready.Remove(id);
        else ready[id] = made;
        if (old is not null && old != made) Discard(old);
        done(made, options.DesktopID);
    }

    bool Current(Guid id, Guid run) => remaking.TryGetValue(id, out var current) && current == run;

    /// <summary>Call when the item leaves the shelf.</summary>
    public void Forget(Guid id)
    {
        remaking.Remove(id);
        if (ready.Remove(id, out var old)) Discard(old);
        if (clones.Remove(id, out var clone)) Discard(clone);
    }

    /// <summary>
    /// Throws away every picture made, as they are all out of date, and returns the items whose
    /// pictures were still being made, which are to be made again.
    /// </summary>
    public List<Guid> ForgetAll()
    {
        foreach (var file in ready.Values) Discard(file);
        ready.Clear();
        return remaking.Keys.ToList();
    }

    /// <summary>
    /// Removes a picture that has been replaced, but not at once: it may have been pasted or
    /// dropped a moment ago, and the app that took it may only read the file now. A fresh
    /// capture is remade within its first second or two, as its page address arrives, so a
    /// quick paste would otherwise point at a file that is already gone.
    /// </summary>
    static void Discard(string file)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(Grace).ConfigureAwait(false);
            if (Path.GetDirectoryName(file) is string folder) DeleteFolder(folder);
        });
    }

    static void DeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
