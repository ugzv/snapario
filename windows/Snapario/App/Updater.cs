using Velopack;
using Velopack.Sources;

namespace Snapario;

/// <summary>
/// Keeps an installed copy up to date. Velopack looks once a day at the newest GitHub release and
/// downloads what is new for this kind of PC. It sends nothing about the person or the PC.
///
/// A tray app is rarely quit, so an update left for that could wait for weeks. It goes in when
/// the screen locks or goes dark instead, where nobody sees the app restart, or else when Snapario quits.
/// </summary>
static class Updater
{
    const string Releases = "https://github.com/ugzv/snapario";
    static readonly UpdateManager manager = new(new GithubSource(Releases, null, false));
    static UpdateInfo? ready;
    static Task<Found>? checking;
    static readonly Lock gate = new();
    static Func<bool> isBusy = () => false;
    static System.Threading.Timer? daily;

    /// <summary>False in a copy built from source, which Velopack did not install.</summary>
    public static bool IsOn => manager.IsInstalled;

    public enum Found { Ready, Nothing, Failed }

    /// <summary>The version that is downloaded and goes in at the next chance.</summary>
    public static string? Ready => ready?.TargetFullRelease.Version.ToString();

    /// <summary>Called on the UI thread when a check starts, and when a version is ready.</summary>
    public static event Action? Changed;

    static void Announce() => App.Current?.Queue.TryEnqueue(() => Changed?.Invoke());

    public static bool IsChecking => checking is { IsCompleted: false };

    /// <summary>This version, while it came in as an update and its notes were neither opened nor dismissed.</summary>
    public static string? News { get; private set; } =
        Setting.Get<string>(Setting.UpdateNews) is string news && news == Version ? news : null;

    public static string? Version => manager.CurrentVersion?.ToString();

    public static DateTimeOffset? LastCheck => Setting.Get<DateTimeOffset?>(Setting.LastUpdateCheck);

    public static bool IsAutomatic
    {
        get => Setting.On(Setting.AutomaticUpdates);
        set => Setting.Set(Setting.AutomaticUpdates, value);
    }

    /// <summary><paramref name="busy"/> says when the app must not restart: during a capture, a recording or an edit.</summary>
    public static void Start(Func<bool> busy)
    {
        isBusy = busy;
        if (!IsOn) return;
        Platform.MessageWindow.Shared.Unseen += InstallIfReady;
        // On the UI thread, where the settings it writes are read.
        daily = new System.Threading.Timer(_ => App.Current?.Queue.TryEnqueue(() => { if (IsAutomatic) _ = Check(); }),
            null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    /// <summary>
    /// Looks for an update now and downloads it. A check that is already running is joined, since
    /// Velopack refuses a second one. Call it on the UI thread.
    /// </summary>
    public static Task<Found> Check()
    {
        lock (gate)
        {
            if (IsChecking) return checking!;
            checking = Look();
        }
        Announce();
        return checking;
    }

    static async Task<Found> Look()
    {
        if (!IsOn) return Found.Nothing;
        try
        {
            var update = await Task.Run(manager.CheckForUpdatesAsync);
            Setting.Set(Setting.LastUpdateCheck, DateTimeOffset.Now);
            if (update is null) return ready is null ? Found.Nothing : Found.Ready;
            await Task.Run(() => manager.DownloadUpdatesAsync(update));
            ready = update;
            Announce();
            // A release that changed nothing on Windows comes without notes, and is not announced.
            if (!string.IsNullOrEmpty(update.TargetFullRelease.NotesMarkdown)) Setting.Set(Setting.UpdateNews, Ready);
            return Found.Ready;
        }
        catch (Exception)
        {
            // No connection, or GitHub said no: the next day tries again.
            return ready is null ? Found.Failed : Found.Ready;
        }
    }

    /// <summary>Opens what is new in this version.</summary>
    public static void OpenNotes()
    {
        DismissNews();
        Shelf.ItemMenu.Launch($"https://snapario.com/release-notes?platform=windows#v{Version}");
    }

    public static void DismissNews()
    {
        News = null;
        Setting.Set<string>(Setting.UpdateNews, null);
    }

    static void InstallIfReady()
    {
        if (ready is null || isBusy()) return;
        App.Current?.LeaveClipboard();
        manager.ApplyUpdatesAndRestart(ready.TargetFullRelease);
    }

    /// <summary>Puts a downloaded update in after Snapario has quit, and opens it again when asked to.</summary>
    public static void InstallOnQuit(bool restart)
    {
        if (ready is not null) manager.WaitExitThenApplyUpdates(ready.TargetFullRelease, silent: true, restart: restart);
    }
}
