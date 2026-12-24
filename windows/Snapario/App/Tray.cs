using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Snapario;

/// <summary>The icon in the notification area: a click shows the shelf, the menu has the rest.</summary>
sealed class Tray : IDisposable
{
    readonly TaskbarIcon icon;

    public Tray(App app)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(Item("Show Shelf", app.ShowShelf));
        menu.Items.Add(Item("Settings…", app.ShowSettings));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Quit Snapario", () => app.Quit()));

        icon = new TaskbarIcon
        {
            ToolTipText = "Snapario. Click for the shelf, right-click for more.",
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "Snapario.ico")),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            ContextFlyout = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = new Command(app.ShowShelf),
        };
        try { icon.ForceCreate(); }
        catch (InvalidOperationException) when (!icon.IsCreated)
        {
            // Explorer may not have a notification area yet. TaskbarIcon listens for
            // TaskbarCreated and tries again. Setup and the shelf can open without it.
        }
    }

    // The native popup invokes the command without raising the WinUI Click event.
    static MenuFlyoutItem Item(string text, Action action) => new() { Text = text, Command = new Command(action) };

    public void Dispose() => icon.Dispose();

    sealed class Command(Action action) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
