namespace Snapario.Core;

/// <summary>Changes an item in place, as Swift's <c>(inout ShelfItem) -> Void</c> does.</summary>
public delegate void ItemChange(ref ShelfItem item);

/// <summary>
/// Holds the shelf's items and saves them between launches. This file keeps the list itself;
/// what else the shelf does is in the files beside it: taking things in, handing them out,
/// hiding private details and naming pictures.
///
/// Use it from one thread, the one it was made on. Work that runs on the thread pool, such
/// as the search for private details, comes back to that thread through the
/// <see cref="SynchronizationContext"/> that was current when the store was made. With none
/// (a test, a console program) it carries on where it is: wait for it with <see cref="Idle"/>.
/// <see cref="Changed"/> says that anything the shelf shows has changed.
/// </summary>
public sealed partial class ShelfStore
{
    ShelfItem[] items = [];
    readonly ShelfDisk disk;
    readonly ISettings settings;
    readonly StorePlatform platform;
    readonly UiContext ui;

    /// <summary>Called, on the store's thread, after anything the shelf shows has changed.</summary>
    public event Action? Changed;

    public ShelfDisk Disk => disk;
    public ScreenshotCopies Copies { get; }
    public StyleLibrary Styles { get; }
    public ProjectFolders ProjectFolders { get; }
    /// <summary>Kept here for the other files, which cannot hold state of their own.</summary>
    public ShelfExports Exports { get; }
    public OwnClipboard Clipboard { get; }

    /// <summary>The items, oldest first. A new list each time anything changes: keep it as a snapshot.</summary>
    public IReadOnlyList<ShelfItem> Items => items;

    IReadOnlyCollection<Guid> dragging = new HashSet<Guid>();
    /// <summary>Items being dragged right now, so the shelf can dim them.</summary>
    public IReadOnlyCollection<Guid> Dragging
    {
        get => dragging;
        set { dragging = value; Touch(); }
    }

    IReadOnlyList<Guid> relatedPicks = [];
    /// <summary>The items of earlier sets that belong to the same task as the newest one.</summary>
    public IReadOnlyList<Guid> RelatedPicks
    {
        get => relatedPicks;
        private set { relatedPicks = value; Touch(); }
    }

    IReadOnlyList<Guid> selected = [];
    /// <summary>A temporary selection can span sets. It never changes what an agent reads.</summary>
    public IReadOnlyList<Guid> Selected
    {
        get => selected;
        set { selected = value; Touch(); }
    }

    public IReadOnlyList<ShelfItem> Selection => selected.Select(Item).Where(i => i is not null).Select(i => i!.Value).ToList();

    public void ToggleSelection(Guid id)
    {
        Selected = selected.Contains(id) ? selected.Where(s => s != id).ToList() : [.. selected, id];
        PrepareExports(Selection);
    }

    public void Pin(ShelfSet group)
    {
        var ids = group.Items.Select(i => i.Id).ToHashSet();
        var pinned = group.IsPinned;
        var copy = Cloned();
        for (var index = 0; index < copy.Length; index++)
            if (ids.Contains(copy[index].Id)) copy[index].Pinned = pinned ? null : true;
        items = copy;
        Save();
    }

    public void Group(IEnumerable<ShelfItem> picked, bool together)
    {
        var list = picked.ToList();
        var ids = list.Select(i => i.Id).ToHashSet();
        if (ids.Count == 0 || !list.All(i => i.Source.IsCapture())) return;
        Guid? setID = together ? Guid.NewGuid() : null;
        var copy = Cloned();
        for (var index = 0; index < copy.Length; index++)
        {
            if (!ids.Contains(copy[index].Id)) continue;
            copy[index].SetID = setID;
            if (together && list.Any(i => i.Pinned == true)) copy[index].Pinned = true;
        }
        items = copy;
        selected = [];
        Save();
    }

    HashSet<Guid> arriving = [];
    /// <summary>Captures still on their way to the shelf, whose cells wait empty for them to land.</summary>
    public IReadOnlyCollection<Guid> Arriving
    {
        get => arriving;
        set { arriving = [.. value]; Touch(); }
    }

    HideRule[] rules = [];
    /// <summary>The sites and apps whose captures are hidden as soon as they are taken.</summary>
    public IReadOnlyList<HideRule> HideRules => rules;

    Dictionary<string, string> sites = [];
    /// <summary>The sites whose captures the person has given to a project, by lower-case host.</summary>
    public IReadOnlyDictionary<string, string> Sites => sites;

    string? toast;
    /// <summary>A short message for the shelf to show, such as what was just put on the clipboard.</summary>
    public string? Toast
    {
        get => toast;
        private set { toast = value; Touch(); }
    }

    /// <summary>What was just taken off by hand and the places it had, for as long as that can be undone.</summary>
    (int Place, ShelfItem Item)[] removed = [];
    /// <summary>What is off the shelf for good, but whose files are still on their way to the Recycle Bin.</summary>
    (int Place, ShelfItem Item)[] leaving = [];
    /// <summary>True while the message on the shelf tells of a removal that can be taken back.</summary>
    public bool CanUndo => removed.Length != 0;

    /// <summary>
    /// The picture whose background was just changed on the shelf, as it will be sent. The shelf
    /// shows it so while it is pointed at.
    /// </summary>
    public (Guid Id, string File)? Restyled { get; private set; }
    Guid? restyling;

    /// <summary>The pointer moved on, so the picture shows bare again.</summary>
    public void EndRestyling() => (Restyled, restyling) = (null, null);

    /// <summary>Something to tell the user once the shelf is up.</summary>
    public string? StartupNotice { get; }

    /// <summary>Called after a new item lands on the shelf.</summary>
    public Action<ShelfItem>? OnNewItem { get; set; }
    /// <summary>Called to show an item large.</summary>
    public Action<ShelfItem>? OnPreview { get; set; }
    /// <summary>Called after items were dragged out or copied.</summary>
    public Action? OnUsed { get; set; }
    /// <summary>Called to capture once more the place a capture on the shelf shows.</summary>
    public Action<ShelfItem>? OnCaptureAgain { get; set; }

    /// <summary>Only the last copy request can still own the clipboard when its picture is ready.</summary>
    (Guid Id, long Revision, string? Message)? awaitingClipboard;

    bool TakeCopyRequest(Guid id, out string? message)
    {
        message = null;
        if (awaitingClipboard is not { } pending || pending.Id != id) return false;
        awaitingClipboard = null;
        if (pending.Revision != Clipboard.Revision) return false;
        message = pending.Message;
        return true;
    }
    /// <summary>Fresh captures whose page is still being read, so their project cannot be told yet.</summary>
    readonly HashSet<Guid> unread = [];
    /// <summary>True while items are being placed in projects.</summary>
    bool placing;
    /// <summary>Items the language model is naming now or has been asked to.</summary>
    readonly HashSet<Guid> naming = [];
    /// <summary>
    /// The newest naming asked for. Each waits for the one before, since the model answers one
    /// picture at a time.
    /// </summary>
    Task? lastNaming;
    /// <summary>Items the model had no name for. They are asked again only after a restart.</summary>
    readonly HashSet<Guid> namingFailed = [];
    CancellationTokenSource? grouping;

    /// <summary>How long a new capture waits before the shelf looks for a task it belongs to.</summary>
    internal TimeSpan SuggestDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>What reads and names pictures. Tests put their own in place.</summary>
    internal sealed class Hooks
    {
        public Func<PrivacyLevel, string, Task<List<HiddenArea>?>> FindPrivate { get; init; } = PrivateDetails.Find;
        public Func<string, string?> ReadText { get; init; } = PrivateDetails.Text;
        public Func<ShelfItem, Task<string?>> NameOf { get; init; } = Namer.Name;
        public Func<bool> NamerIsReady { get; init; } = () => Namer.IsReady;
    }

    readonly Hooks hooks;
    Func<PrivacyLevel, string, Task<List<HiddenArea>?>> FindPrivate => hooks.FindPrivate;
    Func<string, string?> ReadText => hooks.ReadText;
    Func<ShelfItem, Task<string?>> NameOf => hooks.NameOf;
    Func<bool> NamerIsReady => hooks.NamerIsReady;

    /// <summary>Raise this when the search for private details learns to find more.</summary>
    const int SearchRules = 9;

    public List<ShelfSet> Sets => Grouper.Sets(items);

    public ShelfStore(
        ShelfDisk? disk = null, ISettings? settings = null, StorePlatform? platform = null,
        ProjectFolders? projectFolders = null, SynchronizationContext? context = null)
        : this(disk, settings, platform, projectFolders, context, null)
    {
    }

    internal ShelfStore(
        ShelfDisk? disk, ISettings? settings, StorePlatform? platform, ProjectFolders? projectFolders,
        SynchronizationContext? context, Hooks? hooks)
    {
        this.hooks = hooks ?? new Hooks();
        this.disk = disk ?? new ShelfDisk();
        Copies = new ScreenshotCopies(this.disk.Folder);
        this.settings = settings ?? new MemorySettings();
        this.platform = platform ?? new StorePlatform();
        ui = new UiContext(context ?? SynchronizationContext.Current);
        Styles = new StyleLibrary(this.disk.Folder);
        ProjectFolders = projectFolders ?? new ProjectFolders(this.settings);
        Exports = new ShelfExports(ui, this.disk, this.settings, Styles, ProjectFolders, this.platform.Wallpaper);
        Clipboard = new OwnClipboard(this.platform.Board, ui);

        try { Directory.CreateDirectory(this.disk.Captures); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var saved = this.disk.Load();
        items = [.. saved.Items];
        if (saved.Notice is null) Styles.CleanUp(items);
        rules = [.. saved.Rules];
        StartupNotice = saved.Notice;
        sites = this.disk.Sites();
        Purge();
        // Without its list a recording would come back without its app, and so without its rules.
        if (!saved.IsBlind)
        {
            SearchOutdated();
            RecoverRecordings();
        }
        // A check that was cut off by quitting is made again.
        foreach (var item in items.Where(i => i.AwaitingCheck == true).ToArray()) Release(item.Id, copy: false);
        // Exports are remade from the items, so stale ones never pile up.
        this.disk.ClearExports();
        PrepareCurrentExports();
        PlaceItems();
        // Those from before frames were made, or cut off by quitting.
        foreach (var item in items) MakeFrames(item);
    }

    /// <summary>Completes when the work the store started in the background is done. For tests and for quitting.</summary>
    public Task Idle() => ui.Idle();

    /// <summary>
    /// Call when a site's icon has arrived, so a picture dressed up with the browser's icon
    /// meanwhile is drawn again with the site's own.
    /// </summary>
    public void FaviconDownloaded(string site)
    {
        foreach (var item in items.Where(i => i.SourceHost == site && Exports.HasExport(i.Id)).ToArray()) RefreshExport(item.Id);
    }

    /// <summary>
    /// Pictures searched under older rules are searched again when their details are next asked
    /// for, so they gain what the newer rules find. Those with finds on file are searched right
    /// away, since what older rules found may be the wrong size, or the wrong person's photo.
    /// The old finds, and their covers, stay until that search has succeeded.
    /// </summary>
    void SearchOutdated()
    {
        if (settings.GetInt(SettingKeys.PrivateSearchRules) < SearchRules)
        {
            var copy = Cloned();
            for (var index = 0; index < copy.Length; index++) copy[index].Searched &= ~PrivacyLevel.Details;
            items = copy;
            settings.SetInt(SettingKeys.PrivateSearchRules, SearchRules);
            Save();
        }
        // Also those whose search failed or was cut off by quitting.
        foreach (var item in items.Where(i => (i.Hidden ?? []).At(PrivacyLevel.Details, onlyFound: true).Length != 0).ToArray())
            SearchForPrivate(item.Id);
    }

    public ShelfItem? Item(Guid id)
    {
        foreach (var item in items) if (item.Id == id) return item;
        return null;
    }

    ShelfItem[] Cloned() => (ShelfItem[])items.Clone();

    void Touch() => Changed?.Invoke();

    // MARK: Changing

    public void Add(ShelfItem item)
    {
        if (items.Any(i => PathText.Same(i.Url, item.Url))) return;
        if (items.Any(i => Grouper.MayBeSameCapture(i, item))) ui.Track(AddUnlessTwin(item));
        else Insert(item);
    }

    /// <summary>Adds an item that may be a capture already here, once their pixels have been compared.</summary>
    async Task AddUnlessTwin(ShelfItem item)
    {
        var compared = new HashSet<Guid>();
        // Another one may arrive during a comparison, so the shelf is asked again each time.
        while (items.Where(i => !compared.Contains(i.Id) && Grouper.MayBeSameCapture(i, item)).Take(1).ToArray() is [var twin])
        {
            compared.Add(twin.Id);
            // False also when one cannot be opened, so that both are kept.
            var same = await Task.Run(() => Upright.Image(twin.Url) is { } first && Upright.Image(item.Url) is { } second && first.LooksSame(second))
                .ConfigureAwait(false);
            await ui.Switch();
            if (!same || Item(twin.Id) is null) continue;
            // The same capture arrived as a clipboard copy and a saved file: keep the saved file.
            if (item.Source == ShelfItem.Sources.Clipboard)
            {
                DeleteOwnedFile(item);
                return;
            }
            items = items.Where(i => i.Id != twin.Id).ToArray();
            selected = selected.Where(s => s != twin.Id).ToList();
            DeleteOwnedFile(twin);
        }
        Insert(item);
    }

    void Insert(ShelfItem item)
    {
        DismissTask();
        item.FileName = FileNameFor(item);
        items = [.. items, item];
        Save();
        RefreshExport(item.Id);
        MakeFrames(item);
        OnNewItem?.Invoke(item);
        Name(item);
        // A fresh capture is placed once its page has been read.
        if (!unread.Contains(item.Id)) PlaceItems();
        if (item.AwaitingCheck != true) SearchForPrivate(item.Id);
    }

    /// <summary>
    /// Changes what is known about an item and saves it, without drawing its picture again: for
    /// what does not show on the picture. False when the item has left the shelf.
    /// </summary>
    public bool Record(Guid id, ItemChange change)
    {
        var index = Array.FindIndex(items, i => i.Id == id);
        if (index < 0) return false;
        var copy = Cloned();
        var title = copy[index].Title;
        change(ref copy[index]);
        if (copy[index].Title != title) copy[index].FileName = FileNameFor(copy[index]);
        items = copy;
        Save();
        return true;
    }

    /// <summary>Changes an item, saves it and draws its picture again.</summary>
    public void Update(Guid id, ItemChange change)
    {
        if (Record(id, change)) RefreshExport(id);
    }

    /// <summary>
    /// Validate the whole selection before making a single change. Reuse a design, never the
    /// source item's redactions, notes or corner measurements.
    /// </summary>
    public bool ApplyStyle(CaptureFrame frame, IEnumerable<Guid> ids)
    {
        var wanted = ids.ToHashSet();
        var indices = Enumerable.Range(0, items.Length).Where(i => wanted.Contains(items[i].Id)).ToList();
        if (indices.Count == 0 || indices.Count != wanted.Count || !indices.All(i => items[i].IsReadyPicture)) return false;
        var copy = Cloned();
        foreach (var index in indices) copy[index].Frame = frame.Applying(copy[index].Frame);
        items = copy;
        Save();
        foreach (var id in wanted) RefreshExport(id);
        return true;
    }

    /// <summary>Steps the pictures on to the next background, all of them to the same one.</summary>
    public void NextBackground(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0 || Item(ids[0]) is not ShelfItem item) return;
        var frame = (item.Frame ?? new CaptureFrame()).Next;
        if (ids.Count == 1) restyling = ids[0];
        if (ApplyStyle(frame, ids) && ids.Count > 1) Show($"{BackgroundTitle(frame.Background)} background.");
    }

    /// <summary>What a background is called to the person.</summary>
    public static string BackgroundTitle(CaptureFrame.Backgrounds background) => background switch
    {
        CaptureFrame.Backgrounds.Clean => "None",
        CaptureFrame.Backgrounds.Adaptive => "Auto",
        CaptureFrame.Backgrounds.Studio => "Studio",
        CaptureFrame.Backgrounds.Ember => "Ember",
        CaptureFrame.Backgrounds.Tide => "Tide",
        CaptureFrame.Backgrounds.Summit => "Summit",
        CaptureFrame.Backgrounds.Desktop => "Wallpaper",
        CaptureFrame.Backgrounds.Transparent => "Transparent",
        CaptureFrame.Backgrounds.Solid => "Color",
        _ => "Imported",
    };

    /// <summary>Saves the notes and hidden areas on a picture. Returns false when nothing changed.</summary>
    public bool SetMarkup(IReadOnlyList<Marker> markers, IReadOnlyList<HiddenArea> hidden, Guid id)
    {
        if (Item(id) is not ShelfItem item) return false;
        if ((item.Markers ?? []).SequenceEqual(markers) && (item.Hidden ?? []).SequenceEqual(hidden)) return false;
        Update(id, (ref ShelfItem i) =>
        {
            i.Markers = markers.Count == 0 ? null : [.. markers];
            i.Hidden = hidden.Count == 0 ? null : [.. hidden];
            i.StampMarkup();
        });
        return true;
    }

    /// <summary>
    /// Switches hiding as a rule on or off for one level of a source. Switched on from an item,
    /// that item is hidden right away.
    /// </summary>
    public void SetRule(PrivacyLevel level, bool on, HideRule.Sources source, string named, Guid? applyingTo = null)
    {
        rules = rules.Setting(level, on, source, named);
        Save(SavedList.Rules);
        if (!on)
        {
            // What the rule held back is checked against what is left of it.
            foreach (var held in items.Where(i => i.AwaitingCheck == true).ToArray()) Release(held.Id, copy: false);
            return;
        }
        if (applyingTo is not Guid id || Item(id) is not ShelfItem item) return;
        Update(id, (ref ShelfItem i) => i.Guarded = true);
        if (item.PrivacyStep(level) != ShelfItem.PrivacySteps.Show) TogglePrivateDetails(id, level);
    }

    /// <summary>
    /// Gives every capture of a site to a project, from now on, or takes that back with null.
    /// Items from the site that are in no project move there at once.
    /// </summary>
    public void AlwaysPlace(string site, string? project)
    {
        var key = site.ToLowerInvariant();
        if (project is null) sites.Remove(key);
        else sites[key] = project;
        Save(SavedList.Sites);
        if (project is null) return;
        var unplaced = items.Where(i => i.SourceHost?.ToLowerInvariant() == key && i.Project is null && i.ProjectFrom != ProjectEvidence.Hand);
        Move(unplaced.Select(i => i.Id).ToList(), project);
    }

    /// <summary>
    /// <paramref name="byHand"/> is false for an agent reading through the agent server: that is no
    /// reason for the shelf to leave. <paramref name="app"/> is where they went, by its program's
    /// file name, when that is known.
    /// </summary>
    public void MarkUsed(IEnumerable<Guid> ids, bool byHand = true, string? app = null)
    {
        var now = DateTimeOffset.Now;
        var wanted = ids.ToHashSet();
        var copy = Cloned();
        for (var index = 0; index < copy.Length; index++)
        {
            if (!wanted.Contains(copy[index].Id)) continue;
            copy[index].UsedAt = now;
            if (app is not null) copy[index].UsedIn = app;
        }
        items = copy;
        Save();
        if (byHand) OnUsed?.Invoke();
    }

    // MARK: Removing

    /// <summary>
    /// Files Snapario owns go to the Recycle Bin, so whatever is removed can be brought back.
    /// With <paramref name="forGood"/> they are deleted, for what was used and has had its day.
    /// </summary>
    public void Remove(IEnumerable<Guid> ids, bool forGood = false)
    {
        var wanted = ids.ToHashSet();
        LetGo(Placed(wanted), forGood);
        TakeOff(wanted);
        Save();
    }

    (int Place, ShelfItem Item)[] Placed(HashSet<Guid> wanted) =>
        items.Select((item, place) => (Place: place, Item: item)).Where(i => wanted.Contains(i.Item.Id)).ToArray();

    void LetGo((int Place, ShelfItem Item)[] gone, bool forGood)
    {
        foreach (var (_, item) in gone)
        {
            if (forGood) DeleteOwnedFile(item);
            Exports.Forget(item.Id);
            awaitingFolder.Remove(item.Id);
            DeleteFolder(disk.FramesFor(item.Id));
        }
        var owned = gone.Where(g => g.Item.OwnsFile).ToArray();
        if (forGood || owned.Length == 0) return;
        leaving = [.. leaving, .. owned];
        ui.Track(Bin(owned));
    }

    /// <summary>
    /// The Recycle Bin takes its time, so the files go there off the store's thread. The saved list
    /// keeps their items until then: a listed item whose file is gone is dropped at the next start,
    /// while a picture that is on no list would stay on the disk for ever.
    /// </summary>
    async Task Bin((int Place, ShelfItem Item)[] gone)
    {
        try { await Task.Run(() => platform.Trash.MoveToTrash(gone.Select(g => g.Item.Url).ToList())).ConfigureAwait(false); }
        finally
        {
            await ui.Switch();
            leaving = leaving.Except(gone).ToArray();
            Save();
        }
    }

    void TakeOff(HashSet<Guid> wanted)
    {
        selected = selected.Where(s => !wanted.Contains(s)).ToList();
        items = items.Where(i => !wanted.Contains(i.Id)).ToArray();
    }

    /// <summary>
    /// Takes items off the shelf by hand, with a way back. A file is hard to fetch out of the
    /// Recycle Bin, so files stay where they are until the offer ends. Until then the saved list
    /// keeps the items too (see <see cref="Write"/>), so after a crash they are simply back.
    /// </summary>
    public void Clear(IEnumerable<Guid> ids)
    {
        var wanted = ids.ToHashSet();
        var gone = Placed(wanted);
        if (gone.Length == 0) return;
        EndUndo();
        removed = gone;
        TakeOff(wanted);
        // Files in your own folders stay there, so not all of them go to the Recycle Bin.
        Show((gone.All(g => g.Item.OwnsFile), gone.Length) switch
        {
            (true, 1) => "Moved to the Recycle Bin.",
            (true, var many) => $"{many} moved to the Recycle Bin.",
            (false, 1) => "Removed from the shelf.",
            (false, var many) => $"{many} removed from the shelf.",
        }, undo: true);
        Save();
    }

    /// <summary>Puts what was just removed back in its old place.</summary>
    public void TakeBack()
    {
        if (!CanUndo) return;
        var back = removed.Select(r => r.Item.Id).ToArray();
        items = With(removed);
        removed = [];
        Toast = null;
        Save();
        PrepareCurrentExports();
        foreach (var id in back)
        {
            // What was cut off by the removal is taken up again.
            if (Item(id) is not ShelfItem item) continue;
            Release(id, copy: false);
            MakeFrames(item);
            if (awaitingFolder.ContainsKey(id)) RefreshExport(id);
        }
    }

    /// <summary>
    /// The removal stands: its files go to the Recycle Bin. Call before quitting, and wait for
    /// <see cref="Idle"/>.
    /// </summary>
    public void EndUndo()
    {
        if (!CanUndo) return;
        LetGo(removed, forGood: false);
        removed = [];
        Save();
    }

    /// <summary>
    /// The list with these in their old places. One of ours whose file is gone, or one that is on the
    /// shelf again, is left out. Other files are not looked for: their drive may be slow to answer.
    /// </summary>
    ShelfItem[] With(IEnumerable<(int Place, ShelfItem Item)> gone)
    {
        var all = items.ToList();
        foreach (var (place, item) in gone)
            if ((!item.OwnsFile || File.Exists(item.Url)) && !all.Any(i => PathText.Same(i.Url, item.Url))) all.Insert(Math.Min(place, all.Count), item);
        return [.. all];
    }

    public void ClearUsed() => Clear(items.Where(i => i.UsedAt is not null && i.Pinned != true).Select(i => i.Id));

    public void ClearAll() => Clear(items.Select(i => i.Id));

    /// <summary>
    /// Drops items past their lifetime and items whose file is gone. A capture that was never
    /// used goes to the Recycle Bin, since nobody chose to let it go; a used one is deleted.
    /// </summary>
    public void Purge()
    {
        var now = DateTimeOffset.Now;
        var keepDays = settings.GetInt(SettingKeys.KeepDays);
        Drop(items.Where(i => Grouper.IsExpired(i, now, keepDays) || i.OwnsFile && !File.Exists(i.Url)).ToList());
        foreach (var root in items.Where(i => !i.OwnsFile).GroupBy(i => PathText.Root(i.Url), StringComparer.OrdinalIgnoreCase))
            if (looking.Add(root.Key)) Looking = Task.WhenAll(Looking, DropMissing(root.Key, root.ToArray()));
        NameUnnamed();
    }

    void Drop(List<ShelfItem> stale)
    {
        var unused = stale.Where(i => i.UsedAt is null).Select(i => i.Id).ToList();
        if (unused.Count != 0) Remove(unused);
        var used = stale.Where(i => i.UsedAt is not null).Select(i => i.Id).ToList();
        if (used.Count != 0) Remove(used, forGood: true);
    }

    /// <summary>The drives and shares whose files are being looked for now.</summary>
    readonly HashSet<string> looking = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Not tracked: quitting would wait for a share that does not answer.</summary>
    internal Task Looking { get; private set; } = Task.CompletedTask;

    /// <summary>Looks for the person's own files off the store's thread, one drive at a time, since a share can take long to answer.</summary>
    async Task DropMissing(string root, ShelfItem[] files)
    {
        var gone = await Task.Run(() => files.Where(i => IsGone(i.Url, root, File.Exists, Directory.Exists)).ToList()).ConfigureAwait(false);
        await ui.Switch();
        looking.Remove(root);
        Drop(gone.Where(g => Item(g.Id)?.Url == g.Url).ToList());
    }

    /// <summary>
    /// True for a file that was deleted or moved. With its USB drive or network share away it may be
    /// back later. The file is looked for once more, in case the drive came back in between.
    /// </summary>
    internal static bool IsGone(string path, string root, Func<string, bool> fileExists, Func<string, bool> folderExists) =>
        !fileExists(path) && folderExists(root) && !fileExists(path);

    static void DeleteOwnedFile(ShelfItem item)
    {
        if (!item.OwnsFile) return;
        try { File.Delete(item.Url); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void DeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Shows a message on the shelf for a few seconds.</summary>
    public void Show(string toast) => Show(toast, undo: false);

    int lastToast;

    void Show(string toast, bool undo)
    {
        // Undo stands beside the message about the removal, so another message ends the offer.
        if (!undo) EndUndo();
        Toast = toast;
        platform.Toasts.Show(toast);
        var turn = ++lastToast;
        _ = Task.Run(async () =>
        {
            // Leave time to read messages that wrap on a narrow shelf, and to think again.
            await Task.Delay(undo ? ToastUndo : SwiftSupport.Count(toast) > 40 ? ToastLong : ToastShort).ConfigureAwait(false);
            await ui.Switch();
            if (turn != lastToast) return;
            EndUndo();
            Toast = null;
        });
    }

    internal static TimeSpan ToastShort { get; set; } = TimeSpan.FromSeconds(2.5);
    internal static TimeSpan ToastLong { get; set; } = TimeSpan.FromSeconds(5);
    internal static TimeSpan ToastUndo { get; set; } = TimeSpan.FromSeconds(8);

    // MARK: Saving

    enum SavedList { Items, Rules, Sites }

    /// <summary>The lists that are newer here than on disk.</summary>
    readonly HashSet<SavedList> unsaved = [];
    bool savingAgain;
    /// <summary>Called when changes could not be saved, so the shelf can come up and say so.</summary>
    public Action? OnUnsaved { get; set; }
    internal static TimeSpan SaveAgainDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Saves a list. One that cannot be saved is told once, and tried again until it is.</summary>
    void Save(SavedList list = SavedList.Items)
    {
        if (!Write(list) && !savingAgain)
        {
            savingAgain = true;
            OnUnsaved?.Invoke();
            Show("Couldn’t save your changes. Check your disk space. Snapario keeps trying.");
            // Not tracked: Idle would wait for as long as the disk is full.
            _ = SaveAgain();
        }
        Touch();
    }

    async Task SaveAgain()
    {
        do
        {
            await Task.Delay(SaveAgainDelay).ConfigureAwait(false);
            await ui.Switch();
        }
        while (!SaveUnsaved());
        savingAgain = false;
        Show("Your changes are saved.");
    }

    bool Write(SavedList list)
    {
        var saved = list switch
        {
            SavedList.Items => disk.Save(With([.. removed, .. leaving])),
            SavedList.Rules => disk.Save(rules),
            _ => disk.Save(sites),
        };
        if (saved) unsaved.Remove(list);
        else unsaved.Add(list);
        return saved;
    }

    /// <summary>Tries once more to save what could not be saved. False while something still cannot.</summary>
    public bool SaveUnsaved()
    {
        foreach (var list in unsaved.ToArray()) Write(list);
        return unsaved.Count == 0;
    }
}
