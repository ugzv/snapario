using Velopack;
using Velopack.Sources;

namespace Snapario;

/// <summary>
/// Keeps an installed copy up to date. Velopack looks once a day at the newest GitHub release and
/// downloads what is new for this kind of PC. It sends nothing about the person or the PC.
///
/// A tray app is rarely quit, so an update left for that could wait for weeks. It goes in when
/// the screen locks instead, where nobody sees the app restart, or else when Snapario quits.
/// </summary>
static class Updater
{
    const string Releases = "https://github.com/ugzv/snapario";
    static readonly UpdateManager manager = new(new GithubSource(Releases, null, false));
    static UpdateInfo? ready;
    static Func<bool> isBusy = () => false;
    static System.Threading.Timer? daily;

    /// <summary>False in a copy built from source, which Velopack did not install.</summary>
    public static bool IsOn => manager.IsInstalled;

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
        Platform.MessageWindow.Shared.Locked += InstallIfReady;
        daily = new System.Threading.Timer(_ => { if (IsAutomatic) _ = Check(); }, null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(24));
    }

    /// <summary>Looks for an update now and downloads it. True when one is ready to go in.</summary>
    public static async Task<bool> Check()
    {
        if (!IsOn) return false;
        try
        {
            var update = await manager.CheckForUpdatesAsync();
            Setting.Set(Setting.LastUpdateCheck, DateTimeOffset.Now);
            if (update is null) return ready != null;
            await manager.DownloadUpdatesAsync(update);
            ready = update;
            return true;
        }
        catch (Exception)
        {
            // No connection, or GitHub said no: the next day tries again.
            return false;
        }
    }

    static void InstallIfReady()
    {
        if (ready is null || isBusy()) return;
        manager.ApplyUpdatesAndRestart(ready.TargetFullRelease);
    }

    /// <summary>Puts a downloaded update in after Snapario has quit.</summary>
    public static void InstallOnQuit()
    {
        if (ready is not null) manager.WaitExitThenApplyUpdates(ready.TargetFullRelease, silent: true, restart: false);
    }
}
