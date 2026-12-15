using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Windows.Graphics;

namespace Snapario.Settings;

/// <summary>
/// The settings window, and the welcome a new PC gets. The settings window is a NavigationView with
/// the Mac's pages in the Mac's order, on Mica. Each is built in <see cref="SettingsPages"/>.
/// </summary>
static class SettingsWindow
{
    static Window? settings, setup;

    // What the shelf's and the editor's ports give this window, so that it can offer what they own.

    /// <summary>True when the person has dragged the shelf somewhere. The shelf sets it; while it is null the row is left out.</summary>
    public static Func<bool>? HasShelfSpot { get; set; }
    /// <summary>Puts the shelf back where it opens by itself.</summary>
    public static Action? ForgetShelfSpot { get; set; }
    /// <summary>Opens the design editor for a kind of capture's default. While it is null, the menu has no "Customize…".</summary>
    public static Action<StyleLibrary.Slots>? CustomizeDefault { get; set; }
    /// <summary>The window came back to the front, so what changed elsewhere may be shown anew.</summary>
    public static event Action? Reactivated;

    /// <summary>The window to put a file picker over.</summary>
    internal static IntPtr Handle => (settings ?? setup)?.Handle() ?? IntPtr.Zero;

    enum Tab { General, Capture, Shelf, Sharing, Privacy, Shortcuts, Advanced }

    /// <summary>Opens the settings, or brings them forward when they are open.</summary>
    public static void Show()
    {
        if (settings is not null)
        {
            Bring(settings);
            return;
        }
        var window = Create("Settings", 764, 664, Navigation(), resizable: true);
        settings = window;
        window.Closed += (_, _) =>
        {
            HotKeys.Shared.StopListening();
            settings = null;
        };
        window.Activate();
    }

    /// <summary>
    /// Shows the welcome on a PC that has not set Snapario up. True when it was set up already.
    /// Closing it finishes the set-up and starts watching the clipboard and the folders, so
    /// nothing is watched before it has said what is.
    /// </summary>
    public static bool CheckSetUp()
    {
        if (Setting.Get<string>(Setting.Setup) == "done") return true;
        ShowSetup();
        return false;
    }

    static void ShowSetup()
    {
        if (setup is not null)
        {
            Bring(setup);
            return;
        }
        Setting.Set(Setting.Setup, "open");
        Window? window = null;
        var content = SetupView.Build(capture =>
        {
            window!.Close();
            // After the window has gone, so that it is not in the picture.
            App.Current?.Queue.TryEnqueue(() =>
            {
                if (capture) App.Current.Capture.Begin();
                else App.Current.ShowShelf();
            });
        });
        Tint(content);
        window = Create("Set Up Snapario", SetupView.Width, SetupView.Height, content, resizable: false);
        setup = window;
        window.Closed += (_, _) =>
        {
            HotKeys.Shared.StopListening();
            setup = null;
            Setting.Set(Setting.Setup, "done");
            App.Current?.UpdateSources();
        };
        window.Activate();
    }

    static void Bring(Window window)
    {
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        window.Activate();
        Platform.Native.SetForegroundWindow(window.Handle());
    }

    /// <summary>A window with Mica behind it, as big as asked in points, in the middle of the screen the pointer is on.</summary>
    static Window Create(string title, double width, double height, UIElement content, bool resizable)
    {
        var window = new Window { Title = title, Content = content, SystemBackdrop = new MicaBackdrop() };
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Snapario.ico");
        if (File.Exists(icon)) window.AppWindow.SetIcon(icon);
        if (window.AppWindow.Presenter is OverlappedPresenter presenter && !resizable)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
        }

        var screen = Platform.Screen.UnderPointer();
        var scale = screen?.Scale ?? window.Scale();
        var area = screen?.WorkArea ?? new Core.Rect(0, 0, 1920, 1080);
        var pixelWidth = (int)Math.Min(width * scale, area.Width);
        var pixelHeight = (int)Math.Min(height * scale, area.Height);
        window.AppWindow.MoveAndResize(new RectInt32(
            (int)(area.X + (area.Width - pixelWidth) / 2), (int)(area.Y + (area.Height - pixelHeight) / 2), pixelWidth, pixelHeight));

        // Keys typed in another window are not for a shortcut waiting here, and while one waits
        // none is registered, so leaving must not leave them all off.
        window.Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) HotKeys.Shared.StopListening();
            else Reactivated?.Invoke();
        };
        return window;
    }

    /// <summary>Orange marks what is on, as on the Mac.</summary>
    static void Tint(FrameworkElement root)
    {
        var orange = Brand.OrangeBrush();
        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        foreach (var name in new[] { "ToggleSwitchFillOn", "ToggleSwitchFillOnPointerOver", "ToggleSwitchFillOnPressed" })
            root.Resources[name] = orange;
        foreach (var name in new[] { "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed" })
            root.Resources[name] = white;
        root.Resources["NavigationViewSelectionIndicatorForeground"] = orange;
    }

    static UIElement Navigation()
    {
        var nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Left,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            IsPaneToggleButtonVisible = false,
            OpenPaneLength = 220,
            PaneHeader = Header(),
        };
        Tint(nav);
        NavigationViewItem? first = null;
        foreach (var tab in Enum.GetValues<Tab>())
        {
            // Advanced is for what only some people need, so it stands apart.
            if (tab == Tab.Advanced) nav.MenuItems.Add(new NavigationViewItemSeparator());
            var item = new NavigationViewItem { Content = tab.ToString(), Tag = tab, Icon = new FontIcon { Glyph = Glyph(tab) } };
            AutomationProperties.SetAutomationId(item, "settings" + tab);
            nav.MenuItems.Add(item);
            first ??= item;
        }
        nav.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItemContainer?.Tag is Tab tab) nav.Content = Build(tab);
        };
        nav.SelectedItem = first;
        // Before it is shown the selection may not report itself.
        nav.Content ??= Build(Tab.General);
        ShortcutRow.Attach(nav);
        return nav;
    }

    static UIElement Build(Tab tab) => tab switch
    {
        Tab.General => SettingsPages.General(),
        Tab.Capture => SettingsPages.Capture(),
        Tab.Shelf => SettingsPages.Shelf(),
        Tab.Sharing => SettingsPages.Sharing(),
        Tab.Privacy => SettingsPages.Privacy(),
        Tab.Shortcuts => ShortcutsPage.Build(),
        _ => SettingsPages.Advanced(),
    };

    static string Glyph(Tab tab) => tab switch
    {
        Tab.General => "",
        Tab.Capture => "",
        Tab.Shelf => "",
        Tab.Sharing => "",
        Tab.Privacy => "",
        Tab.Shortcuts => "",
        _ => "",
    };

    /// <summary>The app's icon, its name and its version, above the pages.</summary>
    static UIElement Header()
    {
        var row = new Grid { ColumnSpacing = 10, Margin = new Thickness(14, 8, 8, 12) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(Form.AppIcon(40));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = "Snapario", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        if (typeof(SettingsWindow).Assembly.GetName().Version is Version version)
            text.Children.Add(Form.Secondary($"Version {version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}"));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }
}
