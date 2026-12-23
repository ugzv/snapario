using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;
using Snapario.Notes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace Snapario.Settings;

/// <summary>
/// The pages of the settings window, in the Mac's words, except where the Mac's words name a Mac
/// thing. Each is built anew when it is opened, so it shows what is true now.
/// </summary>
static class SettingsPages
{
    static ShelfStore Store => App.Current!.Store;

    // General

    public static UIElement General()
    {
        var page = new PageView("General");
        var startup = new Section("Startup");
        startup.Add(LoginRow());
        page.Add(startup.Root);
        if (Updater.IsOn) page.Add(Updates());
        return page;
    }

    /// <summary>Switches on scrolling pages by itself. Off until someone wants it. The welcome shows it too.</summary>
    public static RowView AutoScrollRow()
    {
        var keys = HotKeys.Shared.ShortcutFor(ShortcutAction.CaptureLong)?.Label;
        return Form.Switch("Scroll pages for me",
            $"Captures a whole page without you scrolling: press {keys ?? "Scroll in the capture bar"} and click it.",
            Setting.Get<bool>(Setting.AutoScroll), on => Setting.Set(Setting.AutoScroll, on));
    }

    /// <summary>Whether Snapario opens when the person signs in to Windows. The welcome shows it too.</summary>
    public static RowView LoginRow()
    {
        const string help = "So your shortcuts work after you restart your PC.";
        RowView? row = null;
        row = Form.Switch("Open Snapario at login", help, LoginItem.IsOn, on =>
        {
            try
            {
                LoginItem.IsOn = on;
                row!.SetHelp(help);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                row!.SetOn(LoginItem.IsOn);
                row.SetHelp(e.Message);
            }
        });
        return row;
    }

    static UIElement Updates()
    {
        var section = new Section("Updates");
        section.Add(Form.Switch("Update automatically",
            "Looks for a new version once a day and installs it when you lock your PC or quit Snapario.",
            Updater.IsAutomatic, on => Updater.IsAutomatic = on));
        var button = new Button();
        var row = new RowView("Check for updates", null, button);
        void Rest(string? help)
        {
            button.IsEnabled = true;
            button.Content = Updater.Ready is null ? "Check Now" : "Restart Now";
            row.SetHelp(Updater.Ready is string version ? $"Version {version} is ready. It goes in when you lock your PC or quit Snapario." : help);
        }
        // Start, the running state, and what came of it.
        async void Check()
        {
            button.IsEnabled = false;
            button.Content = "Checking…";
            row.SetHelp("Looking for a new version…");
            Rest(await Updater.Check() == Updater.Found.Nothing ? "Snapario is up to date." : "Couldn’t get the update. Try again later.");
        }
        button.Click += (_, _) =>
        {
            if (Updater.Ready is null) Check();
            else App.Current!.Quit(restart: true);
        };
        if (Updater.IsChecking) Check(); else Rest(LastChecked());
        section.Add(row);
        return section.Root;
    }

    static string? LastChecked() => Updater.LastCheck is DateTimeOffset last ? $"Last checked {Form.Ago(last)}." : null;

    // Capture

    public static UIElement Capture()
    {
        var page = new PageView("Capture");
        page.Add(ScreenshotFolder());

        var selecting = new Section("Selecting");
        selecting.Add(Form.SettingSwitch(Setting.SnapEdges, "Snap to edges",
            "The orange corner marks equal margins. Hold Ctrl to drag freely."));
        selecting.Add(Form.SettingSwitch(Setting.Magnifier, "Show a magnifier", "See the corner up close while dragging a screenshot."));
        // The Mac's trackpad feedback is left out: a PC has no trackpad tap to give.
        page.Add(selecting.Root);

        var scrolling = new Section("Scrolling pages");
        scrolling.Add(Form.SettingSwitch(Setting.KeepScrolling, "Scroll on for a longer picture",
            "Scroll right after a screenshot and it grows with the page. Press Enter when it has it all."));
        scrolling.Add(AutoScrollRow());
        page.Add(scrolling.Root);

        var video = new Section("Video");
        video.Add(Form.SettingSwitch(Setting.ShowCursor, "Include the pointer in videos", null));
        var limits = new[] { 30, 60, 120, 300 }.Select(s => (Form.Duration(s), s)).ToList();
        video.Add(Form.Choice("Stop and save after", null, limits, Setting.Get<int?>(Setting.RecordingLimit) ?? 120,
            value => Setting.Set(Setting.RecordingLimit, value)));
        video.AddNote("Videos have no sound.");
        page.Add(video.Root);
        return page;
    }

    static UIElement ScreenshotFolder()
    {
        var screenshots = new Section("Screenshots");
        var note = screenshots.AddNote("");
        var reveal = new Button { Content = new FontIcon { Glyph = "\uE8B7", FontSize = 16 } };
        AutomationProperties.SetName(reveal, "Show in Explorer");
        ToolTipService.SetToolTip(reveal, "Show in Explorer");
        var stop = new Button { Content = "Stop Saving Copies" };
        var choose = new Button { Content = "Choose Folder…" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(reveal);
        buttons.Children.Add(stop);
        buttons.Children.Add(choose);
        var row = new RowView("Save to", null, buttons);
        screenshots.Add(row);
        var picker = new Grid();
        var cleanup = screenshots.Add(picker);
        void Describe(int days)
        {
            note.Text = days == 0
                ? "Shelf cleanup leaves saved PNGs alone. A time limit applies only to new copies."
                : "Only new, unchanged copies on local drives go to the Recycle Bin. This also applies to pinned screenshots. Choose Never to cancel.";
        }
        void ShowFolder(string? path)
        {
            picker.Children.Clear();
            cleanup.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
            row.SetFolder(path ?? Store.Disk.Captures, path is null ? "SnaparioData › Captures" : null);
            stop.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
            if (path is null)
            {
                note.Text = "The shelf keeps the originals. Choose a folder to also save a PNG of each new screenshot.";
                return;
            }
            var choices = ScreenshotCopies.Periods.Select(d => (d == 1 ? "After 1 day" : $"After {d} days", d))
                .Prepend(("Never", 0)).ToList();
            var days = Setting.Get<int>(SettingKeys.CopyDays);
            Describe(days);
            picker.Children.Add(Form.Choice("Move copies to Recycle Bin", null, choices, days, value =>
            {
                if (value == 0 || Setting.Get<int>(SettingKeys.CopyDays) == 0) Store.Copies.Forget();
                Setting.Set(SettingKeys.CopyDays, value);
                Describe(value);
            }));
        }
        void UseFolder(string? path)
        {
            if (path == Setting.Get<string>(Setting.ScreenshotFolder)) return;
            Setting.Set<int?>(SettingKeys.CopyDays, null);
            Store.Copies.Forget();
            Setting.Set(Setting.ScreenshotFolder, path);
            ShowFolder(path);
        }
        reveal.Click += (_, _) =>
        {
            var path = Setting.Get<string>(Setting.ScreenshotFolder) ?? Store.Disk.Captures;
            if (Directory.Exists(path)) Snapario.Shelf.ItemMenu.ShowInExplorer([path]);
            else note.Text = "This folder is unavailable. Choose another folder or reconnect the drive.";
        };
        stop.Click += (_, _) => UseFolder(null);
        choose.Click += async (_, _) =>
        {
            if (await PickFolder(PickerLocationId.PicturesLibrary) is not { Length: > 0 } path) return;
            UseFolder(path);
        };
        ShowFolder(Setting.Get<string>(Setting.ScreenshotFolder));
        return screenshots.Root;
    }

    // Shelf

    public static UIElement Shelf()
    {
        var page = new PageView("Shelf");

        var sources = new Section("Add automatically");
        sources.Add(Form.SettingSwitch(Setting.Screenshots, "Captures from other apps",
            "Include Windows screenshots and recordings, plus pictures and videos from your Screenshots folder."));
        sources.Add(Form.SettingSwitch(Setting.Clipboard, "Clipboard images", "Save a PNG when you copy just an image."));
        sources.Add(Form.SettingSwitch(Setting.Downloads, "Downloads", "Show new files from Downloads without moving them."));
        sources.AddNote("Turning a source off keeps existing items. Turning it back on adds only new items.");
        page.Add(sources.Root);

        var cleanup = new Section("Automatic cleanup");
        var choices = new (string, int)[] { ("Smart", 0), ("After 7 days", 7), ("After 30 days", 30), ("After 90 days", 90), ("Never", -1) };
        var days = Setting.Get<int>(SettingKeys.KeepDays);
        var note = cleanup.AddNote(CleanupNote(days));
        cleanup.Add(Form.Choice("Remove from shelf", null, choices, days, value =>
        {
            Setting.Set(SettingKeys.KeepDays, value);
            note.Text = CleanupNote(value);
        }));
        page.Add(cleanup.Root);

        var opening = new Section("Opening and hiding");
        var modes = new (string, string)[]
        {
            ("For all new items", "all"), ("For Snapario captures only", "snapario"), ("Manually", "manual"),
        };
        var current = Setting.Get<string>(Setting.Opening)?.ToLowerInvariant() ?? "all";
        var timed = new List<FrameworkElement>();
        opening.Add(Form.Choice("Open the shelf", null, modes, current, value =>
        {
            Setting.Set(Setting.Opening, value);
            foreach (var entry in timed) entry.Visibility = value == "manual" ? Visibility.Collapsed : Visibility.Visible;
        }));
        var delays = new[] { 10, 30, 60, 120 }.Select(s => (Form.Duration(s), s)).ToList();
        timed.Add(opening.Add(Form.Choice("Hide if unused after", null, delays, Setting.Get<int?>(Setting.ShelfDelay) ?? 30,
            value => Setting.Set(Setting.ShelfDelay, value))));
        var animations = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        var flight = Form.SettingSwitch(Setting.Flight, "Animate captures into the shelf",
            animations ? null : "Paused while animations are off in Windows.");
        flight.Toggle!.IsEnabled = animations;
        timed.Add(opening.Add(flight));
        if (SettingsWindow.HasShelfSpot is not null && SettingsWindow.ForgetShelfSpot is not null)
            timed.Add(opening.Add(ShelfPosition()));
        var keys = HotKeys.Shared.ShortcutFor(ShortcutAction.ToggleShelf);
        opening.AddNote($"Click the tray icon{(keys is Shortcut shortcut ? $" or press {shortcut.Label}" : "")} to open the shelf. " +
            "It hides after five idle minutes, or six seconds after a copy, paste or drop.");
        foreach (var entry in timed) entry.Visibility = current == "manual" ? Visibility.Collapsed : Visibility.Visible;
        page.Add(opening.Root);

        var names = new Section("Names and sets");
        // Windows names pictures with the model built into Copilot+ PCs; without one the option is not offered.
        if (Namer.IsReady)
        {
            names.Add(Form.SettingSwitch(Setting.NameImages, "Name pictures from what they show",
                "When a window’s title says little, the AI model built into Windows names the picture on this PC.",
                on => { if (on) Store.NameUnnamed(); }));
        }
        names.Add(Form.SettingSwitch(Setting.SuggestTasks, "Suggest related captures",
            Namer.IsReady ? "Find matches by project, title and visible text on this PC. You decide what to group."
                : "Match recent captures by project. Text matching needs the AI model built into Copilot+ PCs.",
            on =>
            {
                if (on) Store.SuggestTask();
                else Store.DismissTask();
            }));
        page.Add(names.Root);
        return page;
    }

    static string CleanupNote(int days)
    {
        if (days == -1) return "Items stay on the shelf until you remove them.";
        var timing = days == 0
            ? "Snapario deletes used originals a day after last use and moves unused ones to the Recycle Bin after a week."
            : "Time starts when an item arrives and resets on use. Snapario deletes used originals and moves unused ones to the Recycle Bin.";
        return timing + " Pinned items and files in other folders stay put.";
    }

    /// <summary>The shelf remembers where it was dragged to. The shelf's port gives the window the means to ask.</summary>
    static RowView ShelfPosition()
    {
        var has = SettingsWindow.HasShelfSpot!;
        var reset = Form.Push("Reset Position", () => { });
        var row = new RowView("Shelf position", null, reset);
        void Show()
        {
            var saved = has();
            reset.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
            row.SetHelp(saved ? "Reset affects all displays." : "Drag the shelf to set its position on this display.");
        }
        reset.Click += (_, _) =>
        {
            SettingsWindow.ForgetShelfSpot!();
            Show();
        };
        Show();
        Form.WhileShown(row.Root, () => SettingsWindow.Reactivated += Show, () => SettingsWindow.Reactivated -= Show);
        return row;
    }

    // Sharing

    public static UIElement Sharing()
    {
        var page = new PageView("Sharing");
        var library = Store.Styles;

        var looks = new Section("Background for new captures");
        foreach (var slot in Enum.GetValues<StyleLibrary.Slots>())
        {
            var menu = new MenuFlyout();
            var swatch = new LookSwatch(34, 22, 5);
            var label = new TextBlock { Width = 156, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var button = new DropDownButton
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { swatch, label } },
                Flyout = menu,
            };
            AutomationProperties.SetAutomationId(button, "background" + slot);
            AutomationProperties.SetName(button, StyleLibrary.Title(slot));
            void Show()
            {
                swatch.Update(library.DefaultFrame(slot) ?? StyleLibrary.Automatic(slot), null);
                label.Text = Summary(library, slot);
                ToolTipService.SetToolTip(button, label.Text);
                AutomationProperties.SetItemStatus(button, label.Text);
            }
            Show();
            void Item(string text, CaptureFrame? frame, string? id = null)
            {
                var item = new MenuFlyoutItem { Text = text };
                if (id is not null) AutomationProperties.SetAutomationId(item, id);
                item.Click += (_, _) =>
                {
                    library.SetDefault(frame, slot);
                    Show();
                    _ = NoteViews.ReportLibrary(button, library);
                };
                menu.Items.Add(item);
            }
            // The picture editor can add a preset while Settings is open.
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                Item("Automatic", null, "automatic" + slot);
                menu.Items.Add(new MenuFlyoutSeparator());
                foreach (var look in CaptureFrame.Looks) Item(look.Title(), new CaptureFrame(look));
                if (library.Presets.Count > 0)
                {
                    menu.Items.Add(new MenuFlyoutSeparator());
                    foreach (var preset in library.Presets) Item(preset.Name, preset.Frame);
                }
                menu.Items.Add(new MenuFlyoutSeparator());
                var item = new MenuFlyoutItem { Text = "Customize…" };
                AutomationProperties.SetAutomationId(item, "customize" + slot);
                item.Click += (_, _) => SettingsWindow.CustomizeDefault(slot);
                menu.Items.Add(item);
            };
            looks.Add(new RowView(StyleLibrary.Title(slot), null, button, Glyph(slot)));
        }
        looks.AddNote("Adaptive uses colors from the picture. Wallpaper saves a copy of yours on this PC.");
        page.Add(looks.Root);

        var strip = new Section("Info strip");
        var blend = new List<FrameworkElement>();
        var on = Setting.On(Setting.ContextStrip);
        strip.Add(Form.SettingSwitch(Setting.ContextStrip, "Show info strip",
            "Show the source, title, project and time when they fit.", enabled =>
            {
                foreach (var entry in blend) entry.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
                Store.RefreshAllExports();
            }));
        blend.Add(strip.Add(Form.SettingSwitch(Setting.BlendStrip, "Blend into the background",
            "A picture with no background keeps a separate strip.", _ => Store.RefreshAllExports())));
        blend.Add(strip.Add(Form.SettingSwitch(Setting.Branding, "Show the Snapario logo", null, _ => Store.RefreshAllExports())));
        foreach (var entry in blend) entry.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        page.Add(strip.Root);
        return page;
    }

    static string Glyph(StyleLibrary.Slots slot) => slot switch
    {
        StyleLibrary.Slots.Window => "",
        StyleLibrary.Slots.Selection => "",
        _ => "",
    };

    static string CanvasName(CaptureFrame.Canvases canvas) => canvas switch
    {
        CaptureFrame.Canvases.Square => "1:1",
        CaptureFrame.Canvases.Portrait => "4:5",
        CaptureFrame.Canvases.Wide => "16:9",
        CaptureFrame.Canvases.Story => "9:16",
        CaptureFrame.Canvases.Custom => "Custom",
        _ => "Original",
    };

    /// <summary>The saved design in a few words: a preset's name, or its background and shape.</summary>
    static string Summary(StyleLibrary library, StyleLibrary.Slots slot)
    {
        if (library.DefaultFrame(slot) is not CaptureFrame saved) return "Automatic · " + StyleLibrary.Automatic(slot).Background.Title();
        if (library.Presets.FirstOrDefault(p => p.Frame == saved) is { } preset) return preset.Name;
        var name = library.Assets.FirstOrDefault(a => a.Id == saved.Wallpaper)?.Name ?? saved.Background.Title();
        var shape = saved.Canvas ?? CaptureFrame.Canvases.Original;
        return shape == CaptureFrame.Canvases.Original ? name : $"{name} · {CanvasName(shape)}";
    }

    // Privacy

    public static UIElement Privacy()
    {
        var page = new PageView("Privacy");
        var rules = new Section("Privacy rules");
        var shown = "";
        void Fill()
        {
            var sorted = Store.HideRules.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var signature = string.Join("\n", sorted.Select(r => $"{r.Source}|{r.Name}|{r.Levels}"));
            if (signature == shown && !rules.IsEmpty) return;
            shown = signature;
            rules.Clear();
            if (sorted.Count == 0)
                rules.Add(new RowView("No apps or sites selected", null, null, "", plain: true));
            foreach (var rule in sorted)
            {
                var levels = string.Join(" · ", new[]
                {
                    rule.Levels.HasFlag(PrivacyLevel.Details) ? "Private details" : null,
                    rule.Levels.HasFlag(PrivacyLevel.People) ? "Other people’s names" : null,
                }.Where(t => t is not null));
                var remove = new Button { Content = "Remove…" };
                AutomationProperties.SetName(remove, $"Remove rule for {rule.Name}");
                var row = new RowView(rule.Name, levels, remove, rule.Source is HideRule.Sources.Site ? "" : "", plain: true);
                var captured = rule;
                remove.Click += (_, _) => Form.Confirm(remove, "Remove this privacy rule?",
                    $"Snapario will stop checking new screenshots from {captured.Name} against this rule. Connected agents may gain access to existing recordings.",
                    "Remove Rule", () => Store.SetRule(captured.Levels, false, captured.Source, captured.Name));
                rules.Add(row);
            }
        }
        Fill();
        rules.AddNote("Right-click a Snapario screenshot and choose “Always Hide on…” to add a rule. Snapario hides what it finds in matching screenshots. " +
            "Check before sharing. Agents can’t access matching recordings through the shelf.");
        Form.WhileShown(rules.Root, () =>
        {
            Store.Changed += Fill;
            Fill();
        }, () => Store.Changed -= Fill);
        page.Add(rules.Root);

        var sites = new Section("Websites");
        // The shelf reads this setting when it asks for an icon, so turning it off stops the downloads.
        sites.Add(Form.SettingSwitch(Setting.SiteIcons, "Download website icons",
            "Snapario may contact sites you capture. Turn this off to use only icons already on your PC."));
        page.Add(sites.Root);

        var usage = new Section("Usage");
        usage.Add(Form.SettingSwitch(Setting.CountCopies, "Count this PC",
            "Once a day Snapario tells snapario.com its version, your Windows version and chip, and roughly how long you’ve had it. No ID, and nothing about you or your captures."));
        usage.AddNote("See what is counted at snapario.com/privacy.");
        page.Add(usage.Root);
        return page;
    }

    // Advanced

    public static UIElement Advanced()
    {
        var page = new PageView("Advanced");

        var projects = new Section("Projects");
        var find = Form.Push("Find Automatically", () => { });
        var choose = Form.Push("Choose…", () => { });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(find);
        buttons.Children.Add(choose);
        var folders = new RowView("Projects folder", null, buttons);
        void ShowFolders()
        {
            var roots = Store.ProjectFolders.Roots;
            find.Visibility = Store.ProjectFolders.Chosen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            folders.SetHelp(roots.Count == 0
                ? "None found. Choose the folder that holds your projects to sort captures by them."
                : List(roots));
        }
        find.Click += (_, _) =>
        {
            Store.ProjectFolders.Chosen = [];
            ShowFolders();
        };
        choose.Click += async (_, _) =>
        {
            if (await PickFolder() is not string folder) return;
            var chosen = Store.ProjectFolders.Chosen.ToList();
            if (!chosen.Contains(folder, StringComparer.OrdinalIgnoreCase)) chosen.Add(folder);
            Store.ProjectFolders.Chosen = chosen;
            ShowFolders();
        };
        ShowFolders();
        projects.Add(folders);
        projects.Add(Assignments());
        page.Add(projects.Root);

        var agents = new Section("Coding agents");
        var copy = new Button { Content = "Copy Command" };
        var connect = new RowView("Connect Claude Code", "Run the command once in a terminal. Agents can then ask for what is on your shelf.", copy);
        copy.Click += async (_, _) =>
        {
            var package = new DataPackage();
            package.SetText(ConnectCommand);
            Clipboard.SetContent(package);
            copy.Content = "Copied";
            await Task.Delay(TimeSpan.FromSeconds(2));
            copy.Content = "Copy Command";
        };
        agents.Add(connect);
        agents.Add(Form.SettingSwitch(Setting.ShrinkCaptures, "Shrink large screenshots",
            $"Limit the longer side to {Annotator.MaxLongSide} pixels, or the width to {Annotator.MaxTallWidth} for a long page."));
        agents.AddNote("Agent copies include notes and keep private areas covered. They omit backgrounds, watermarks and the info strip.");
        page.Add(agents.Root);

        var smart = new Section("Smart selection");
        smart.Add(Form.SettingSwitch(Setting.LearnPicks, "Learn from my selections",
            "Scroll or press ↑ or ↓ to change the selection. Make the same adjustment twice and Snapario can remember it for similar layouts."));
        var forget = Form.Push("Forget…", () => { });
        var corrections = new RowView("Saved corrections", null, forget);
        var entry = smart.Add(corrections);
        forget.Click += (_, _) => Form.Confirm(forget, "Forget all saved corrections?",
            "This clears corrections for all apps and sites on this PC. Your screenshots stay on the shelf.", "Forget", () =>
            {
                Snapario.Capture.SelectionLearning.Reset();
                entry.Visibility = Visibility.Collapsed;
            });
        entry.Visibility = Snapario.Capture.SelectionLearning.HasCorrections ? Visibility.Visible : Visibility.Collapsed;
        page.Add(smart.Root);
        return page;
    }

    /// <summary>Websites that always go to one project, which can be taken back here.</summary>
    static UIElement Assignments()
    {
        var expander = new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            BorderThickness = new Thickness(0),
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Padding = new Thickness(0),
        };
        var list = new StackPanel { Padding = new Thickness(16, 4, 16, 12), Spacing = 6 };
        void Fill()
        {
            expander.Header = Store.Sites.Count == 0 ? "Assign websites to projects" : $"Website assignments ({Store.Sites.Count})";
            list.Children.Clear();
            list.Children.Add(Form.Secondary("Right-click a website capture and choose a project. Reopen the Project menu and select “Always for…” to remember it.", 13));
            foreach (var host in Store.Sites.Keys.Order(StringComparer.Ordinal))
            {
                var stop = new Button { Content = "Stop Assigning" };
                AutomationProperties.SetName(stop, $"Stop assigning {host} to a project");
                var captured = host;
                stop.Click += (_, _) =>
                {
                    Store.AlwaysPlace(captured, null);
                    Fill();
                };
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = host, VerticalAlignment = VerticalAlignment.Center, IsTextSelectionEnabled = true });
                var project = Form.Secondary(Store.Sites[host], 14);
                project.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(project, 1);
                Grid.SetColumn(stop, 2);
                row.Children.Add(project);
                row.Children.Add(stop);
                list.Children.Add(row);
            }
        }
        Fill();
        expander.Content = list;
        return expander;
    }

    /// <summary>The path is quoted, as the program can be in a folder with a space in its name.</summary>
    static string ConnectCommand
    {
        get
        {
            var folder = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            return $"claude mcp add --scope user snapario -- \"{Path.Combine(folder, "snapario-mcp.exe")}\"";
        }
    }

    static string List(IReadOnlyList<string> items) =>
        items.Count < 2 ? string.Join("", items) : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    static async Task<string?> PickFolder(PickerLocationId start = PickerLocationId.DocumentsLibrary)
    {
        var picker = new FolderPicker { SuggestedStartLocation = start };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, SettingsWindow.Handle);
        return (await picker.PickSingleFolderAsync())?.Path;
    }
}
