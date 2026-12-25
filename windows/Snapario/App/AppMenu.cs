using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Snapario.Platform;
using Snapario.Record;
using Snapario.Shelf;
using Windows.Graphics;

namespace Snapario;

/// <summary>The menu of the tray icon and of the shelf's own button, drawn as every other menu here.</summary>
static class AppMenu
{
    const string Area = "\uF407", Screen = "\uE7F4", Start = "\uE7C8", Stop = "\uE71A", Bin = "\uE74D";
    const string Used = "\uE930", Gear = "\uE713", News = "\uE789", Update = "\uE895", Power = "\uE7E8";

    /// <summary>
    /// The menu, in groups that say what each thing makes or acts on. It is built anew for each
    /// opening, so it shows what can be done now.
    /// </summary>
    public static MenuFlyout Of(App app)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        var (capture, store) = (app.Capture, app.Store);
        // Run once the menu has gone, so it is in no screenshot it asks for.
        Action? picked = null;
        menu.Closed += (_, _) => picked?.Invoke();

        MenuFlyoutItem Add(string title, string glyph, Action run, ShortcutAction? keys = null, bool enabled = true, string? detail = null)
        {
            var shortcut = keys is { } action ? HotKeys.Shared.ShortcutFor(action)?.Label : null;
            var entry = ItemMenu.Action(title, glyph, () => picked = run, detail, shortcut, enabled);
            menu.Items.Add(entry);
            return entry;
        }
        void AddRed(string title, string glyph, Action run, ShortcutAction? keys = null)
        {
            var entry = Add(title, glyph, run, keys);
            if (!Contrast.On) entry.Icon.Foreground = Ui.Dark ? Ui.Rgb(255, 107, 104) : Ui.Rgb(196, 43, 28);
        }
        void Section(string title)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(new MenuFlyoutItem { Text = title, IsEnabled = false, FontSize = 12, Padding = new Thickness(11, 4, 11, 2) });
        }

        Section("Screenshot");
        Add("Area or Window", Area, () => capture.Begin(), ShortcutAction.Capture);
        Add("Whole Screen", Screen, capture.CaptureScreen, ShortcutAction.CaptureScreen);
        Add("Long Page", ShelfGlyphs.Download, capture.BeginLong, ShortcutAction.CaptureLong);
        Add("Take and Mark", ShelfGlyphs.Edit, () => capture.Begin(forMarking: true), ShortcutAction.CaptureToMark);
        Add("Same Area Again", ShelfGlyphs.Refresh, capture.RepeatLast, ShortcutAction.CaptureAgain, capture.CanRepeat);

        Section("Video");
        switch (capture.Phase)
        {
            case null:
                AddRed("Area or Window", Area, () => capture.ToggleRecording(), ShortcutAction.Record);
                AddRed("Whole Screen", Screen, () => capture.ToggleRecording(wholeScreen: true), ShortcutAction.RecordScreen);
                break;
            case RecordingPhase.Ready:
                AddRed("Start Recording", Start, () => capture.ToggleRecording(), ShortcutAction.Record);
                Add("Cancel", ShelfGlyphs.Close, capture.CancelRecording);
                break;
            case RecordingPhase.Recording:
                AddRed("Stop & Save", Stop, () => capture.ToggleRecording(), ShortcutAction.Record);
                Add("Discard Recording", Bin, capture.CancelRecording);
                break;
            case RecordingPhase.Saving:
                Add("Saving…", ShelfGlyphs.More, () => { }, enabled: false);
                break;
        }

        Section("Shelf");
        Add(app.Panel.IsShown ? "Hide Shelf" : "Show Shelf", ShelfGlyphs.Library, app.ToggleShelf, ShortcutAction.ToggleShelf);
        Add("Edit Latest", ShelfGlyphs.Edit, app.AnnotateLatest, ShortcutAction.AddNotes, store.Items.Any(i => i.Kind == ShelfItem.Kinds.Image));
        Add("Copy Latest", ShelfGlyphs.Copy, app.CopyLatestSet, ShortcutAction.CopyLatest, store.Items.Count > 0);
        Add("Clear Used", Used, () => app.Clear(store.ClearUsed), enabled: store.Items.Any(i => i.UsedAt is not null && i.Pinned != true));
        Add("Clear Shelf", Bin, () => app.Clear(store.ClearAll), enabled: store.Items.Count > 0,
            detail: store.Items.Any(i => i.Pinned == true) ? "Pinned ones too" : null);

        menu.Items.Add(new MenuFlyoutSeparator());
        Add("Settings…", Gear, app.ShowSettings);
        Add("What’s New", News, Updater.OpenNotes);
        if (Updater.Ready is { } version) Add("Restart to Update", Update, () => app.Quit(restart: true), detail: $"Version {version} is ready");
        else if (Updater.IsChecking) Add("Checking for Updates…", Update, () => { }, enabled: false);
        else if (Updater.IsOn) Add("Check for Updates…", Update, Settings.SettingsWindow.CheckForUpdates);
        Add("Quit Snapario", Power, () => app.Quit());
        return menu;
    }

    /// <summary>A menu needs a window to belong to, and the tray icon has none. This one is clipped to nothing.</summary>
    static Window? host;
    static MenuFlyout? open;

    /// <summary>Opens it at the pointer, for the tray icon.</summary>
    public static void ShowAtPointer(App app)
    {
        Native.GetCursorPos(out var point);
        var window = host ??= MakeHost();
        var root = (FrameworkElement)window.Content;
        window.AppWindow.MoveAndResize(new RectInt32(point.X, point.Y, 1, 1));
        var menu = open = Of(app);
        // WinUI sees no mouse behind this opening and would space the rows for a finger.
        foreach (var entry in menu.Items.OfType<MenuFlyoutItem>().Where(e => e.Icon is not null)) entry.Padding = new Thickness(11, 4, 11, 5);
        menu.Closed += (_, _) =>
        {
            if (open == menu) window.AppWindow.Hide();
        };
        window.Activate();
        // Without this the menu stays open when the person clicks elsewhere.
        Native.SetForegroundWindow(window.Handle());
        void Open() => menu.ShowAt(root, new FlyoutShowOptions { Position = new Windows.Foundation.Point(0, 0) });
        if (root.IsLoaded)
        {
            Open();
            return;
        }
        void Loaded(object sender, RoutedEventArgs e)
        {
            root.Loaded -= Loaded;
            Open();
        }
        root.Loaded += Loaded;
    }

    static Window MakeHost()
    {
        var window = new Window { Title = "Snapario", Content = new Grid() };
        window.MakeFloating();
        Native.SetWindowRgn(window.Handle(), Native.CreateRoundRectRgn(0, 0, 0, 0, 0, 0), false);
        return window;
    }
}
