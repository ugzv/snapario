using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;

namespace Snapario.Settings;

/// <summary>
/// The settings window, and the welcome a new PC gets. The settings window is a NavigationView with
/// the Mac's pages in the Mac's order, over acrylic. Each is built in <see cref="SettingsPages"/>.
/// </summary>
static class SettingsWindow
{
    static Window? settings, setup;

    // What the shelf's and the editor's ports give this window, so that it can offer what they own.

    /// <summary>True when the person has dragged the shelf somewhere. The shelf sets it; while it is null the row is left out.</summary>
    public static Func<bool>? HasShelfSpot { get; set; }
    /// <summary>Puts the shelf back where it opens by itself.</summary>
    public static Action? ForgetShelfSpot { get; set; }
    /// <summary>The window came back to the front, so what changed elsewhere may be shown anew.</summary>
    public static event Action? Reactivated;

    public static bool HasOpen => (settings ?? setup) is not null;

    /// <summary>The window to put a file picker over.</summary>
    internal static IntPtr Handle => (settings ?? setup)?.Handle() ?? IntPtr.Zero;

    enum Tab { General, Capture, Shelf, Style, Privacy, Shortcuts, Developers }

    /// <summary>Opens the settings, or brings them forward when they are open.</summary>
    public static void Show()
    {
        if (settings is not null)
        {
            Bring(settings);
            Chrome.MakeRoom(settings);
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
        Chrome.MakeRoom(window);
    }

    /// <summary>Looks for an update and shows on the General page how that goes.</summary>
    public static void CheckForUpdates()
    {
        _ = Updater.Check();
        Show(Tab.General);
    }

    public static void ShowPrivacy() => Show(Tab.Privacy);

    static void Show(Tab tab)
    {
        Show();
        // A default being styled keeps its draft: the page is there after it.
        if (settings?.Content is not NavigationView { IsPaneVisible: true } nav) return;
        nav.SelectedItem = nav.MenuItems.OfType<NavigationViewItem>().First(item => item.Tag is Tab own && own == tab);
        nav.Content = Build(tab);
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
        // The welcome's glow runs up behind the close button, as on the Mac, with no other buttons.
        window.ExtendsContentIntoTitleBar = true;
        window.AppWindow.TitleBar.ButtonBackgroundColor = window.AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        if (window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsMinimizable = false;
        setup = window;
        window.Closed += (_, _) =>
        {
            HotKeys.Shared.StopListening();
            setup = null;
            Setting.Set(Setting.Setup, "done");
            // The window said so.
            UsageCount.Answered();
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

    /// <summary>A window with a system backdrop behind it, as big as asked in points, in the middle of the screen the pointer is on.</summary>
    static Window Create(string title, double width, double height, UIElement content, bool resizable)
    {
        var window = new Window { Title = title, Content = content };
        Chrome.ApplyTheme(window, backdrop: true);
        var screen = Platform.Screen.UnderPointer();
        var scale = screen?.Scale ?? window.Scale();
        var area = screen?.WorkArea ?? new Rect(0, 0, 1920, 1080);
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = presenter.IsMaximizable = resizable;
            if (resizable)
            {
                presenter.PreferredMinimumWidth = (int)Math.Min(500 * scale, area.Width);
                presenter.PreferredMinimumHeight = (int)Math.Min(380 * scale, area.Height);
            }
        }

        var pixelWidth = (int)Math.Min(width * scale, area.Width);
        var pixelHeight = (int)Math.Min(height * scale, area.Height);
        // First onto the screen: Windows sizes a window anew as it moves to one with another scale.
        window.AppWindow.Move(new Windows.Graphics.PointInt32((int)area.X + 80, (int)area.Y + 80));
        window.Place(new Rect(area.MidX - pixelWidth / 2.0, area.MidY - pixelHeight / 2.0, pixelWidth, pixelHeight));

        // Restore the normal shortcuts as soon as this window loses focus.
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
        root.Resources["NavigationViewItemBackgroundSelected"] = Brand.OrangeBrush(0.11);
        root.Resources["NavigationViewItemBackgroundSelectedPointerOver"] = Brand.OrangeBrush(0.17);
    }

    static UIElement Navigation()
    {
        var header = Header();
        var nav = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            ExpandedModeThresholdWidth = 680,
            CompactModeThresholdWidth = 0,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsSettingsVisible = false,
            IsPaneToggleButtonVisible = false,
            OpenPaneLength = 194,
            PaneHeader = header,
        };
        nav.DisplayModeChanged += (_, args) =>
            header.Visibility = args.DisplayMode == NavigationViewDisplayMode.Expanded ? Visibility.Visible : Visibility.Collapsed;
        Chrome.Wash(nav);
        nav.Resources["NavigationViewContentBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        nav.Resources["NavigationViewContentGridBorderBrush"] = new SolidColorBrush(Windows.UI.Color.FromArgb(56, 255, 255, 255));
        nav.Resources["NavigationViewContentGridCornerRadius"] = new CornerRadius(18, 0, 0, 0);
        Tint(nav);
        NavigationViewItem? first = null;
        foreach (var tab in Enum.GetValues<Tab>())
        {
            // What only developers need stands apart.
            if (tab == Tab.Developers) nav.MenuItems.Add(new NavigationViewItemSeparator());
            var item = new NavigationViewItem { Content = tab.ToString(), Tag = tab, CornerRadius = new CornerRadius(10), Icon = new FontIcon { Glyph = Glyph(tab), FontSize = 17 } };
            AutomationProperties.SetAutomationId(item, "settings" + tab);
            nav.MenuItems.Add(item);
            first ??= item;
        }
        nav.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem is not NavigationViewItem { Tag: Tab tab } selected) return;
            foreach (var item in nav.MenuItems.OfType<NavigationViewItem>())
                item.FontWeight = item == selected ? FontWeights.SemiBold : FontWeights.Normal;
            nav.Content = Build(tab);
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
        Tab.Style => SettingsPages.Style(),
        Tab.Privacy => SettingsPages.Privacy(),
        Tab.Shortcuts => ShortcutsPage.Build(),
        _ => SettingsPages.Developers(),
    };

    /// <summary>Give the preview the whole window. The draft stays here until saved or cancelled.</summary>
    public static void CustomizeDefault(StyleLibrary.Slots slot)
    {
        if (settings?.Content is not NavigationView nav) return;
        nav.IsPaneVisible = false;
        nav.Content = new DefaultStyleEditor(slot, () =>
        {
            nav.IsPaneVisible = true;
            nav.Content = SettingsPages.Style();
        });
    }

    static string Glyph(Tab tab) => tab switch
    {
        Tab.General => "",
        Tab.Capture => "",
        Tab.Shelf => "",
        Tab.Style => "\uE790",
        Tab.Privacy => "",
        Tab.Shortcuts => "",
        _ => "\uE943",
    };

    /// <summary>The app's icon, its name and its version, above the pages.</summary>
    static UIElement Header()
    {
        var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(14, 14, 8, 16) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(Brand.AppIcon(44));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = "Snapario", FontSize = 16, FontWeight = FontWeights.Bold });
        if (typeof(SettingsWindow).Assembly.GetName().Version is Version version)
            text.Children.Add(Form.Secondary($"Version {version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}", 12));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }
}
