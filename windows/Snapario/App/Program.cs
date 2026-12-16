using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Snapario.Core;
using Velopack;

namespace Snapario;

/// <summary>
/// Starts the app. Velopack runs first, since it starts the program with arguments of its own
/// while installing and updating. One copy runs at a time: a second start shows the shelf of the
/// first and ends.
/// </summary>
public static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => ShelfDisk.PreservePreviousInstall())
            .Run();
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
