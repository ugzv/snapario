using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Snapario.Capture;
using Snapario.Core;
using Snapario.Record;
using Snapario.Notes;
using Snapario.Services;
using Snapario.Shelf;
using Snapario.Store;

namespace Snapario;

/// <summary>
/// Sets the app up, and carries out what the tray menu, the shortcuts and the shelf's buttons ask
/// for. The app lives in the notification area, as the Mac app lives in the menu bar.
///
/// It is written without XAML, so it compiles on a Mac too. Without XAML nothing generates the
/// type lookup WinUI needs for its own controls, so the app hands it over itself.
/// </summary>
public partial class App : Application, IXamlMetadataProvider
{
    public static new App? Current { get; private set; }

    readonly XamlControlsXamlMetaDataProvider controls = new();
    internal ShelfStore Store { get; private set; } = null!;
    internal ShelfPanel Panel { get; private set; } = null!;
    internal ShelfTimeout Timeout { get; private set; } = null!;
    internal AreaCapture Capture { get; private set; } = null!;
    internal DispatcherQueue Queue { get; } = DispatcherQueue.GetForCurrentThread();
    Tray? tray;
    ClipboardWatcher? clipboard;
    readonly List<FolderWatcher> screenshotFolders = [];
    FolderWatcher? downloads;
    FileSystemWatcher? fetched;
    DispatcherQueueTimer? purgeTimer;
    Task cleaningCopies = Task.CompletedTask;
    CancellationTokenSource? copyCleanup;

    public App()
    {
        Current = this;
        // A tray app has no main window: closing Settings or the editor must not end it.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        UnhandledException += (_, e) => CrashLog.Write(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => CrashLog.Write(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        CaptureStrip.Lockup = Brand.Lockup;
        Reading.Reader = new WindowsTextReader();
        PrivateDetails.Faces = WindowsFaceFinder.IfAvailable();
        // The shelf may search a picture as it opens, so it waits for the name, but not for a slow network.
        Task.Run(() => PrivateDetails.FullUserName = Account.FullName()).Wait(300);
        Annotator.Options.ShrinkCaptures = () => Setting.On(Setting.ShrinkCaptures);

        var settings = new StoreSettings();
        Store = new ShelfStore(settings: settings, platform: StoreServices.Make(),
            projectFolders: new ProjectFolders(settings, spelling: new WindowsSpelling()), context: SynchronizationContext.Current);
        var actions = new ShelfActions(
            Capture: () => Capture?.Begin(),
            // With one already set up, its own bar is what starts and stops it.
            Record: () =>
            {
                if (Capture.Phase is not null) return;
                Panel.Hide();
                Capture.ToggleRecording();
            },
            More: MenuFromShelf);
        Panel = new ShelfPanel(Store, actions);
        // The parts that reach into each other, joined here so none needs to know the others.
        ItemMenu.OpenLooks = SetLooks.Open;
        Settings.SettingsWindow.HasShelfSpot = () => ShelfPanel.HasSavedSpot;
        Settings.SettingsWindow.ForgetShelfSpot = ShelfPanel.ForgetSpot;
        Panel.Hidden += () => Store.Selected = [];
        Store.OnPreview = item => Panel.Preview(item);
        Timeout = new ShelfTimeout(Panel, Store);
        Panel.PointedAt += Timeout.Restart;

        // Clearing items whose file was deleted here keeps blank thumbnails off the shelf.
        Store.OnNewItem = async item =>
        {
            Store.Purge();
            if (!Panel.IsShown && !Panel.FirstLift.IsCompleted)
            {
                await Panel.FirstLift;
                if (Store.Item(item.Id) is null || Panel.IsShown) return;
            }
            if (item.CapturedArea is { } area) Panel.JustCaptured = area.Rect;
            if (Opening.Shows(item.Source)) Panel.Show();
            else
            {
                Panel.JustCaptured = null;
                if (!Panel.IsShown) return;
            }
            // More may follow, so the wait starts over.
            Timeout.HideAfter(Panel.OpenedByHand ? ShelfTimeout.AskedFor : ShelfTimeout.Unused);
        };
        // A drop or a copy is what the shelf was up for, whatever else still waits on it.
        Store.OnUsed = () => Timeout.HideAfter(ShelfTimeout.AfterUse);
        Store.OnUnsaved = () =>
        {
            Panel.Show();
            Timeout.HideAfter(ShelfTimeout.Unused);
        };
        Store.OnCaptureAgain = CaptureAgain;
        WatchAgent();

        Capture = new AreaCapture(Store, Panel);
        Capture.RecordingFailed += () =>
        {
            Beep();
            Panel.Show();
            Store.ReportLostRecording();
            Timeout.HideAfter(ShelfTimeout.Unused);
        };
        Platform.MessageWindow.Shared.Ending = FinishForSignOut;
        HotKeys.Shared.Start(new()
        {
            [ShortcutAction.Record] = () => Capture.ToggleRecording(),
            [ShortcutAction.RecordScreen] = () => Capture.ToggleRecording(wholeScreen: true),
            [ShortcutAction.ToggleShelf] = ToggleShelf,
            [ShortcutAction.Capture] = () => Capture.Begin(),
            [ShortcutAction.CaptureScreen] = Capture.CaptureScreen,
            [ShortcutAction.CaptureAgain] = Capture.RepeatLast,
            [ShortcutAction.CaptureToMark] = () => Capture.Begin(forMarking: true),
            [ShortcutAction.CaptureLong] = Capture.BeginLong,
            [ShortcutAction.AddNotes] = AnnotateLatest,
            [ShortcutAction.CopyLatest] = CopyLatestSet,
        });

        purgeTimer = Queue.CreateTimer();
        purgeTimer.Interval = TimeSpan.FromMinutes(10);
        CleanCopies();
        purgeTimer.Tick += (_, _) =>
        {
            Store.Purge();
            CleanCopies();
        };
        purgeTimer.Start();

        // Let WinUI finish launching before the first shelf starts loading images.
        // A restored shelf has no incoming capture to trigger another layout pass.
        var notice = Store.StartupNotice ?? Setting.Notice;
        if (HasUnusedSets || notice is not null) Queue.TryEnqueue(() =>
        {
            ShowShelf();
            if (notice is not null) Store.Show(notice);
        });
        tray = new Tray(this);
        Queue.TryEnqueue(DispatcherQueuePriority.Low, Board.Prepare);
        // A new PC is welcomed first, so the shelf's sources start after it says what they are.
        if (Settings.SettingsWindow.CheckSetUp()) UpdateSources();
        Setting.Changed += name =>
        {
            if (name is Setting.Clipboard or Setting.Screenshots or Setting.Downloads) UpdateSources();
            if (name is Setting.ScreenshotFolder or SettingKeys.CopyDays) copyCleanup?.Cancel();
        };

        // Not in the middle of a capture or an edit, with a window open, nor while changes are not saved.
        Updater.Start(() => Capture.IsBusy || MarkerEditor.HasOpen || Settings.SettingsWindow.HasOpen || Store.CanUndo || !Store.SaveUnsaved());
        UsageCount.Start();
    }

    void CleanCopies()
    {
        var days = Setting.Get<int>(SettingKeys.CopyDays);
        if (!cleaningCopies.IsCompleted || !ScreenshotCopies.Periods.Contains(days)
            || Setting.Get<string>(Setting.ScreenshotFolder) is not { Length: > 0 } path) return;
        copyCleanup?.Dispose();
        copyCleanup = new CancellationTokenSource();
        var token = copyCleanup.Token;
        cleaningCopies = Task.Run(() => Store.Copies.Purge(path, days, DateTimeOffset.UtcNow,
            file => !token.IsCancellationRequested && RecycleBin.RecycleCopy(file)));
    }

    static ShelfOpening Opening =>
        Enum.TryParse<ShelfOpening>(Setting.Get<string>(Setting.Opening), ignoreCase: true, out var opening) ? opening : ShelfOpening.All;

    /// <summary>
    /// Starts each watch at the current clipboard or folder contents. A change to one source leaves
    /// pending arrivals from the other sources alone.
    /// </summary>
    public void UpdateSources()
    {
        if (!Setting.On(Setting.Clipboard)) { clipboard?.Dispose(); clipboard = null; }
        else clipboard ??= new ClipboardWatcher(AddCopiedImage);

        if (!Setting.On(Setting.Screenshots))
        {
            screenshotFolders.ForEach(w => w.Dispose());
            screenshotFolders.Clear();
        }
        else if (screenshotFolders.Count == 0 && FolderWatcher.Watch(FolderWatcher.ScreenshotsFolder,
                     path => Store.AddFile(path, ShelfItem.Sources.ScreenshotFolder)) is FolderWatcher screenshots)
        {
            screenshotFolders.Add(screenshots);
        }

        if (!Setting.On(Setting.Downloads)) { downloads?.Dispose(); downloads = null; }
        else downloads ??= FolderWatcher.Watch(FolderWatcher.DownloadsFolder, path => Store.AddFile(path, ShelfItem.Sources.Downloads));
    }

    /// <summary>A copied image, saved as a file so it can be dragged, from the app in front.</summary>
    void AddCopiedImage(byte[] png, int width, int height)
    {
        if (Store.Disk.Keep(png, width, height, source: ShelfItem.Sources.Clipboard) is not ShelfItem item) return;
        var app = new Front().Current();
        item.SourceApp = app?.Name;
        item.SourceBundleID = app?.Id;
        Store.Add(item);
    }

    /// <summary>An agent that read items through snapario-mcp.exe has used them.</summary>
    void WatchAgent()
    {
        var folder = AgentServer.FetchedFolder(Folders.Data);
        Directory.CreateDirectory(folder);
        void Collect() => Queue.TryEnqueue(() =>
        {
            var ids = AgentServer.CollectFetched(Folders.Data);
            if (ids.Count > 0) Store.MarkUsed(ids, byHand: false);
        });
        fetched = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName };
        fetched.Created += (_, _) => Collect();
        fetched.Renamed += (_, _) => Collect();
        fetched.EnableRaisingEvents = true;
        Collect();
    }

    // Commands

    /// <summary>
    /// Shows or hides the shelf because the person asked. Any hide that was waiting gives way to
    /// the long wait of a shelf opened by hand.
    /// </summary>
    public void ToggleShelf()
    {
        Store.Purge();
        Panel.Toggle();
        Timeout.HideAfter(ShelfTimeout.AskedFor);
    }

    /// <summary>Clears from the menu. The shelf comes up to say what went, and to undo it.</summary>
    void Clear(Action those)
    {
        those();
        if (Panel.IsShown) return;
        ToggleShelf();
        Timeout.HideAfter(ShelfTimeout.AfterClearing);
    }

    public void ShowShelf()
    {
        Store.Purge();
        Panel.Show(byHand: true);
        Timeout.HideAfter(ShelfTimeout.AskedFor);
    }

    public void ShowSettings() => Settings.SettingsWindow.Show();

    /// <summary>The tray's menu, opened from the shelf, which stays while it is open.</summary>
    void MenuFromShelf()
    {
        Timeout.Hold();
        ShowMenu();
        Timeout.HideAfter(ShelfTimeout.AskedFor);
    }

    /// <summary>Captures the place an earlier capture showed once more.</summary>
    void CaptureAgain(ShelfItem item)
    {
        if (item.CapturedArea is Area area) Capture.RepeatCapture(area.Rect, item.CapturedWindow, item.Frame);
    }

    /// <summary>Opens the notes editor for the newest picture on the shelf.</summary>
    public void AnnotateLatest()
    {
        if (Store.Items.LastOrDefault(i => i.Kind == ShelfItem.Kinds.Image) is { } latest && latest.Kind == ShelfItem.Kinds.Image)
            MarkerEditor.Open(latest, Store);
        else Beep();
    }

    /// <summary>
    /// Puts the newest set on the clipboard, used or not, so one paste drops all of it. The shelf
    /// comes up to show what was copied, then leaves on its own.
    /// </summary>
    public void CopyLatestSet()
    {
        var sets = Store.Sets;
        if (sets.Count == 0)
        {
            Beep();
            return;
        }
        // The copy below shortens the shelf's wait. The wait is here for a copy that is held back.
        ShowShelf();
        Store.Copy(sets[^1].Items);
    }

    /// <summary>True when the shelf holds a fresh set that has not been used yet.</summary>
    bool HasUnusedSets
    {
        get
        {
            var now = DateTimeOffset.Now;
            var opening = Opening;
            return Store.Sets.Any(set => !set.IsUsed && Grouper.IsCurrent(set, now) && set.Items.Any(i => opening.Shows(i.Source)));
        }
    }

    /// <summary>
    /// The menu, in groups that say what each thing makes or acts on. It is built anew for each
    /// opening, so it shows what can be done now.
    /// </summary>
    public void ShowMenu()
    {
        var keys = HotKeys.Shared;
        var used = Store.Items.Where(i => i.UsedAt is not null && i.Pinned != true).ToList();
        var menu = new NativeMenu()
            .Section("Screenshot")
            .Add("Area or Window", () => Capture.Begin(), keys.ShortcutFor(ShortcutAction.Capture))
            .Add("Whole Screen", Capture.CaptureScreen, keys.ShortcutFor(ShortcutAction.CaptureScreen))
            .Add("Long Page", Capture.BeginLong, keys.ShortcutFor(ShortcutAction.CaptureLong))
            .Add("Take and Mark", () => Capture.Begin(forMarking: true), keys.ShortcutFor(ShortcutAction.CaptureToMark))
            .Add("Same Area Again", Capture.RepeatLast, keys.ShortcutFor(ShortcutAction.CaptureAgain), Capture.CanRepeat)
            .Section("Video");
        switch (Capture.Phase)
        {
            case null:
                menu.Add("Area or Window", () => Capture.ToggleRecording(), keys.ShortcutFor(ShortcutAction.Record))
                    .Add("Whole Screen", () => Capture.ToggleRecording(wholeScreen: true), keys.ShortcutFor(ShortcutAction.RecordScreen));
                break;
            case RecordingPhase.Ready:
                menu.Add("Start Recording", () => Capture.ToggleRecording(), keys.ShortcutFor(ShortcutAction.Record))
                    .Add("Cancel", Capture.CancelRecording);
                break;
            case RecordingPhase.Recording:
                menu.Add("Stop & Save", () => Capture.ToggleRecording(), keys.ShortcutFor(ShortcutAction.Record))
                    .Add("Discard Recording", Capture.CancelRecording);
                break;
            case RecordingPhase.Saving:
                menu.Add("Saving…", () => { }, enabled: false);
                break;
        }
        menu.Section("Shelf")
            .Add(Panel.IsShown ? "Hide Shelf" : "Show Shelf", ToggleShelf, keys.ShortcutFor(ShortcutAction.ToggleShelf))
            .Add("Edit Latest", AnnotateLatest, keys.ShortcutFor(ShortcutAction.AddNotes), Store.Items.Any(i => i.Kind == ShelfItem.Kinds.Image))
            .Add("Copy Latest", CopyLatestSet, keys.ShortcutFor(ShortcutAction.CopyLatest), Store.Items.Count > 0)
            .Add("Clear Used", () => Clear(Store.ClearUsed), enabled: used.Count > 0)
            .Add(Store.Items.Any(i => i.Pinned == true) ? "Clear Shelf, Pinned Too" : "Clear Shelf", () => Clear(Store.ClearAll),
                enabled: Store.Items.Count > 0)
            .Line()
            .Add("Settings…", ShowSettings)
            .Add("What’s New", Updater.OpenNotes);
        if (Updater.Ready is not null) menu.Add("Restart to Update", () => Quit(restart: true));
        else if (Updater.IsChecking) menu.Add("Checking for Updates…", () => { }, enabled: false);
        else if (Updater.IsOn) menu.Add("Check for Updates…", Settings.SettingsWindow.CheckForUpdates);
        menu.Add("Quit Snapario", () => Quit());
        menu.Show();
    }

    /// <summary>Quits, with an update that is waiting. <paramref name="restart"/> opens Snapario again after it.</summary>
    public async void Quit(bool restart = false)
    {
        if (quitting) return;
        quitting = true;
        LeaveClipboard();
        // The file is only whole once the recording has been stopped and saved.
        await Capture.FinishRecording();
        // What can still be brought back goes for good now, or it would be back at the next start.
        Store.EndUndo();
        await Store.Idle();
        if (!Store.SaveUnsaved() && !QuitsUnsaved())
        {
            quitting = false;
            return;
        }
        Updater.InstallOnQuit(restart);
        tray?.Dispose();
        Exit();
    }

    bool quitting;

    /// <summary>A picture Snapario holds back on the clipboard is drawn now, so it stays after Snapario has gone.</summary>
    internal void LeaveClipboard()
    {
        Store.StopWatchingPaste();
        try { Windows.ApplicationModel.DataTransfer.Clipboard.Flush(); }
        catch (Exception) { }
    }

    /// <summary>What must be done before Windows signs out, with no question asked. Done at once when nothing is being recorded.</summary>
    async Task FinishForSignOut()
    {
        Store.StopWatchingPaste();
        await Capture.FinishRecording();
        Store.SaveUnsaved();
    }

    /// <summary>Asks before what could not be saved is lost. A system box, since no window of Snapario's may be open.</summary>
    static bool QuitsUnsaved()
    {
        const uint yesNo = 0x4, warning = 0x30, secondButton = 0x100, toFront = 0x10000;
        const int yes = 6;
        return MessageBoxW(IntPtr.Zero,
            "Your disk may be full. Quit now and you could lose new screenshots, notes and what you’ve hidden. Free up some space first.\n\nQuit anyway?",
            "Your latest changes aren’t saved", yesNo | warning | secondButton | toFront) == yes;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr owner, string text, string title, uint type);

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool MessageBeep(uint type);

    /// <summary>The sound that says "nothing to do".</summary>
    public static void Beep() => MessageBeep(0);

    public IXamlType GetXamlType(Type type) => controls.GetXamlType(type);
    public IXamlType GetXamlType(string fullName) => controls.GetXamlType(fullName);
    public XmlnsDefinition[] GetXmlnsDefinitions() => controls.GetXmlnsDefinitions();
}
