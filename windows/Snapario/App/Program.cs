using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Snapario.Core;
using Velopack;

namespace Snapario;

/// <summary>
/// One copy runs at a time. A second start shows the shelf of the first and ends.
/// </summary>
public static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Setup kills this process after 30 seconds and deletes the old install even on timeout.
        // Move the library before loading Velopack, WinRT or the UI on a cold machine.
        if (args is ["--veloapp-install", _])
        {
            ShelfDisk.PreservePreviousInstall();
            return 0;
        }
        return Start();
    }

    static int Start()
    {
        // An uninstalled Snapario must not leave the Print Screen key doing nothing, nor Windows
        // looking for it at sign-in. An update does not call this.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ =>
        {
            Platform.PrintScreenKey.GiveBack();
            LoginItem.IsOn = false;
        }).Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var main = AppInstance.FindOrRegisterForKey("Snapario");
        if (!main.IsCurrent)
        {
            main.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs()).AsTask().Wait();
            return 0;
        }
        Application.Start(start =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            var app = new App();
            // Redirected launches can arrive off the UI thread, even while the shelf is hidden.
            main.Activated += (_, _) => app.Queue.TryEnqueue(app.ShowShelf);
        });
        GC.KeepAlive(main);
        return 0;
    }
}
