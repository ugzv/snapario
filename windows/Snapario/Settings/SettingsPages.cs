using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;
using Snapario.Notes;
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
        var startup = new Section();
        AddLogin(startup);
        page.Add(startup.Root);
        if (Updater.IsOn) page.Add(Updates());
        return page;
    }

    /// <summary>Switches on scrolling pages by itself. Off until someone wants it. The welcome shows it too.</summary>
    public static RowView AutoScrollRow()
    {
        var keys = HotKeys.Shared.ShortcutFor(ShortcutAction.CaptureLong)?.Label;
        return Form.Switch("Scroll long pages for me",
            $"{(keys is null ? "Choose Long Page" : $"Press {keys}")} and click a page to get all of it.",
            Setting.Get<bool>(Setting.AutoScroll), on => Setting.Set(Setting.AutoScroll, on));
    }

    /// <summary>Whether Snapario opens when the person signs in to Windows. The welcome shows it too.</summary>
    public static void AddLogin(Section section)
    {
        RowView? row = null;
        FrameworkElement? blocked = null;
        row = Form.Switch("Open Snapario when I sign in", null, LoginItem.IsOn, on =>
        {
            try
            {
                LoginItem.IsOn = on;
                row!.SetHelp(null);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                row!.SetOn(LoginItem.IsOn);
                row.SetHelp(e.Message);
            }
            Show();
        });
        section.Add(row);
        blocked = section.Add(new RowView("Allow Snapario in Startup Apps to open it when you sign in.", null,
            Form.Push("Startup Apps…", () => Snapario.Shelf.ItemMenu.Launch("ms-settings:startupapps"))));
        void Show()
        {
            var isBlocked = LoginItem.IsBlocked;
            row!.SetOn(LoginItem.IsOn && !isBlocked);
            row.Toggle!.IsEnabled = !isBlocked;
            blocked!.Visibility = isBlocked ? Visibility.Visible : Visibility.Collapsed;
        }
        Show();
        Form.WhileShown(row.Root, () => SettingsWindow.Reactivated += Show, () => SettingsWindow.Reactivated -= Show);
    }

    static UIElement Updates()
    {
        var section = new Section();
        section.Add(Form.Switch("Update automatically",
            "Installs new versions when you lock your PC or quit Snapario.",
            Updater.IsAutomatic, on => Updater.IsAutomatic = on));
        var button = new Button();
        var row = new RowView("Updates", null, button);
        void Rest(string? help)
        {
            button.IsEnabled = true;
            button.Content = Updater.Ready is null ? "Check Now" : "Restart Now";
            row.SetHelp(Updater.Ready is string version ? $"Version {version} is ready" : help);
        }
        var checking = false;
        // Start, the running state, and what came of it.
        async void Check()
        {
            checking = true;
            button.IsEnabled = false;
            button.Content = "Checking…";
            row.SetHelp("Looking for a new version…");
            Rest(await Updater.Check() == Updater.Found.Nothing ? "Snapario is up to date." : "Couldn’t get the update. Try again later.");
            checking = false;
        }
        // It also looks once a day by itself.
        void Follow()
        {
            if (checking) return;
            if (Updater.IsChecking) Check();
            else if (Updater.Ready is not null) Rest(null);
        }
        button.Click += (_, _) =>
        {
            if (Updater.Ready is null) Check();
            else App.Current!.Quit(restart: true);
        };
        Rest(LastChecked());
        Follow();
        Form.WhileShown(row.Root, () => Updater.Changed += Follow, () => Updater.Changed -= Follow);
        section.Add(row);
        return section.Root;
    }

    static string? LastChecked() => Updater.LastCheck is DateTimeOffset last ? $"Last checked {Form.Ago(last)}" : null;

    // Capture

    public static UIElement Capture()
    {
        var page = new PageView("Capture");
        page.Add(ScreenshotFolder());

        var selecting = new Section("Selecting");
        RowView? markFirst = null;
        string held() => Setting.Get<bool>(Setting.MarkFirst) ? "Hold Alt to skip it for one." : "Or hold Alt to do it for one.";
        markFirst = Form.Switch("Mark every screenshot before it’s copied", held(), Setting.Get<bool>(Setting.MarkFirst), on =>
        {
            Setting.Set(Setting.MarkFirst, on);
            markFirst!.SetHelp(held());
        });
        selecting.Add(markFirst);
        selecting.Add(Form.SettingSwitch(Setting.SnapEdges, "Snap to edges", "Hold Ctrl to drag freely."));
        selecting.Add(Form.SettingSwitch(Setting.Magnifier, "Magnify the corner while dragging", null));
        selecting.Add(Form.SettingSwitch(Setting.KeepScrolling, "Keep scrolling for a longer screenshot",
            "Take one, then just scroll. Press Enter when you have it all."));
        selecting.Add(AutoScrollRow());
        // The Mac's trackpad feedback is left out: a PC has no trackpad tap to give.
        selecting.Add(Form.SettingSwitch(Setting.LearnPicks, "Remember what I pick",
            "Scroll while pointing to pick more or less. After the same pick twice, it comes first."));
        FrameworkElement? learned = null;
        learned = selecting.Add(new RowView("Picks it remembers", null, Form.Push("Forget Them", () =>
        {
            Snapario.Capture.SelectionLearning.Reset();
            learned!.Visibility = Visibility.Collapsed;
        })));
        learned.Visibility = Snapario.Capture.SelectionLearning.HasCorrections ? Visibility.Visible : Visibility.Collapsed;
        page.Add(selecting.Root);

        var video = new Section("Video");
        video.Add(Form.SettingSwitch(Setting.ShowCursor, "Show the pointer", null));
        var limits = new[] { 30, 60, 120, 300 }.Select(s => (Form.Duration(s), s)).ToList();
        video.Add(Form.Choice("Stop after", null, limits, Setting.Get<int?>(Setting.RecordingLimit) ?? 120,
            value => Setting.Set(Setting.RecordingLimit, value)));
        video.AddNote("Videos have no sound.");
        page.Add(video.Root);
        return page;
    }

    static UIElement ScreenshotFolder()
    {
        var screenshots = new Section("Screenshots");
        screenshots.Add(Form.SettingSwitch(Setting.ShareLight, "Share smaller files",
            "They look the same. Your original doesn’t change.", _ => Store.RefreshAllExports()));
        var note = screenshots.AddNote("");
        void Say(string? text)
        {
            note.Text = text ?? "";
            note.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        }
        var reveal = new Button { Content = Snapario.Shelf.Ui.Icon(Glyph.Folder) };
        AutomationProperties.SetName(reveal, "Show in File Explorer");
        ToolTipService.SetToolTip(reveal, "Show in File Explorer");
        var stop = new Button { Content = "Stop" };
        var choose = new Button();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(reveal);
        buttons.Children.Add(stop);
        buttons.Children.Add(choose);
        var row = new RowView("Save a copy to a folder", null, buttons);
        screenshots.Add(row);
        var picker = new Grid();
        var cleanup = screenshots.Add(picker);
        void Describe(int days) => Say(days == 0 ? null
            : "Goes for new copies, pinned ones too. They move to the Recycle Bin, unless you have changed them or the folder is on a network drive.");
        void ShowFolder(string? path)
        {
            picker.Children.Clear();
            cleanup.Visibility = reveal.Visibility = stop.Visibility = path is null ? Visibility.Collapsed : Visibility.Visible;
            choose.Content = path is null ? "Choose Folder…" : "Change…";
            if (path is null)
            {
                row.SetHelp(null);
                Say(null);
                return;
            }
            row.SetFolder(path);
            var choices = ScreenshotCopies.Periods.Select(d => (d == 1 ? "After 1 day" : $"After {d} days", d))
                .Prepend(("Never", 0)).ToList();
            var days = Setting.Get<int>(SettingKeys.CopyDays);
            Describe(days);
            picker.Children.Add(Form.Choice("Delete the copy", null, choices, days, value =>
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
            var path = Setting.Get<string>(Setting.ScreenshotFolder);
            if (Directory.Exists(path)) Snapario.Shelf.ItemMenu.ShowInExplorer([path]);
            else Say("Snapario can’t find this folder. Choose another one, or reconnect the drive.");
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

        var sources = new Section("Also put on the shelf");
        sources.Add(Form.SettingSwitch(Setting.Screenshots, "Screenshots and videos from other apps",
            "Taken with Windows, or saved in your Screenshots folder."));
        sources.Add(Form.SettingSwitch(Setting.Clipboard, "Images you copy", null));
        sources.Add(Form.SettingSwitch(Setting.Downloads, "Downloads", "The files stay in your Downloads folder."));
        page.Add(sources.Root);

        var cleanup = new Section("Cleaning up");
        var choices = new (string, int)[] { ("Automatically", 0), ("After 7 days", 7), ("After 30 days", 30), ("After 90 days", 90), ("Never", -1) };
        var days = Setting.Get<int>(SettingKeys.KeepDays);
        var note = cleanup.AddNote(CleanupNote(days));
        cleanup.Add(Form.Choice("Clear old ones", null, choices, days, value =>
        {
            Setting.Set(SettingKeys.KeepDays, value);
            note.Text = CleanupNote(value);
        }));
        page.Add(cleanup.Root);

        var opening = new Section("Opening");
        var modes = new (string, string)[]
        {
            ("For anything new", "all"), ("For screenshots and copied images", "captures"), ("For Snapario’s screenshots", "snapario"), ("Only when I ask", "manual"),
        };
        var current = Setting.Get<string>(Setting.Opening)?.ToLowerInvariant() ?? "all";
        var timed = new List<FrameworkElement>();
        FrameworkElement? moved = null;
        void Show()
        {
            foreach (var entry in timed) entry.Visibility = current == "manual" ? Visibility.Collapsed : Visibility.Visible;
            if (moved is not null)
                moved.Visibility = current != "manual" && SettingsWindow.HasShelfSpot?.Invoke() == true ? Visibility.Visible : Visibility.Collapsed;
        }
        opening.Add(Form.Choice("Open the shelf", null, modes, current, value =>
        {
            Setting.Set(Setting.Opening, value);
            current = value;
            Show();
        }));
        var delays = new[] { 10, 30, 60, 120 }.Select(s => (Form.Duration(s), s)).ToList();
        timed.Add(opening.Add(Form.Choice("Hide it after", null, delays, Setting.Get<int?>(Setting.ShelfDelay) ?? 30,
            value => Setting.Set(Setting.ShelfDelay, value))));
        var animations = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        var flight = Form.SettingSwitch(Setting.Flight, "Fly new screenshots to the shelf",
            animations ? null : "Paused while animations are off in Windows.");
        flight.Toggle!.IsEnabled = animations;
        timed.Add(opening.Add(flight));
        if (SettingsWindow.HasShelfSpot is not null && SettingsWindow.ForgetShelfSpot is not null)
            moved = opening.Add(new RowView("You moved the shelf", null, Form.Push("Move It Back", () =>
            {
                SettingsWindow.ForgetShelfSpot();
                Show();
            })));
        Show();
        Form.WhileShown(opening.Root, () => SettingsWindow.Reactivated += Show, () => SettingsWindow.Reactivated -= Show);
        page.Add(opening.Root);

        var names = new Section("Names and groups");
        // Needs a language model, which Windows gives only to packaged apps. Without one it is not offered.
        if (Namer.IsReady)
        {
            names.Add(Form.SettingSwitch(Setting.NameImages, "Name screenshots by what they show",
                "The AI in Windows does it on your PC.",
                on => { if (on) Store.NameUnnamed(); }));
        }
        names.Add(Form.SettingSwitch(Setting.SuggestTasks, "Suggest what belongs together", "You decide what gets grouped.",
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
        if (days == -1) return "Everything stays until you remove it.";
        var timing = days == 0
            ? "Used screenshots are deleted after a day. Unused ones go to the Recycle Bin after a week."
            : "Counted from the last use. Used screenshots are deleted, unused ones go to the Recycle Bin.";
        return timing + " Pinned ones and files in your own folders stay.";
    }

    // Style

    public static UIElement Style()
    {
        var page = new PageView("Style");
        var library = Store.Styles;

        var looks = new Section("Background for new screenshots");
        foreach (var slot in Enum.GetValues<StyleLibrary.Slots>())
        {
            var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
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
                swatch.Update(library.DefaultFrame(slot) ?? StyleLibrary.Automatic, null);
                label.Text = Summary(library, slot);
                ToolTipService.SetToolTip(button, label.Text);
                AutomationProperties.SetItemStatus(button, label.Text);
            }
            Show();
            // A null frame is the one a new PC starts with.
            void Item(string text, CaptureFrame? frame, bool chosen, string? id = null)
            {
                var item = Entry(text, chosen, id);
                item.Icon = LookSwatch.Sample(frame ?? StyleLibrary.Automatic);
                item.Click += (_, _) =>
                {
                    library.SetDefault(frame, slot);
                    Show();
                    _ = NoteViews.ReportLibrary(button, library);
                };
            }
            ToggleMenuFlyoutItem Entry(string text, bool chosen, string? id)
            {
                // As wide as the button, but for the room the menu keeps round its lines.
                var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = chosen, MinWidth = Math.Max(button.ActualWidth - 10, 0) };
                if (id is not null) AutomationProperties.SetAutomationId(item, id);
                menu.Items.Add(item);
                return item;
            }
            // The picture editor can add a preset while Settings is open.
            menu.Opening += (_, _) =>
            {
                menu.Items.Clear();
                var saved = library.DefaultFrame(slot);
                var preset = library.Presets.FirstOrDefault(p => p.Frame == saved);
                var found = preset is not null;
                // The one a new PC starts with is kept as no choice at all.
                foreach (var look in CaptureFrame.Looks)
                {
                    CaptureFrame? frame = look == StyleLibrary.Automatic.Background ? null : new CaptureFrame(look);
                    var chosen = preset is null && (saved ?? StyleLibrary.Automatic) == (frame ?? StyleLibrary.Automatic);
                    found |= chosen;
                    Item(look.Title(), frame, chosen, frame is null ? "automatic" + slot : null);
                }
                if (library.Presets.Count > 0)
                {
                    menu.Items.Add(new MenuFlyoutSeparator());
                    foreach (var own in library.Presets) Item(own.Name, own.Frame, own == preset);
                }
                menu.Items.Add(new MenuFlyoutSeparator());
                Entry("Customize…", !found, "customize" + slot).Click += (_, _) => SettingsWindow.CustomizeDefault(slot);
            };
            looks.Add(new RowView(StyleLibrary.Title(slot), null, button, Drawn(slot)));
        }
        page.Add(looks.Root);

        var strip = new Section("Caption");
        var blend = new List<FrameworkElement>();
        var on = Setting.On(Setting.ContextStrip);
        strip.Add(Form.SettingSwitch(Setting.ContextStrip, "Say where it’s from",
            "The title, the app or site, and the time.", enabled =>
            {
                foreach (var entry in blend) entry.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
                Store.RefreshAllExports();
            }));
        blend.Add(strip.Add(Form.SettingSwitch(Setting.BlendStrip, "Put it on the background", null, _ => Store.RefreshAllExports())));
        blend.Add(strip.Add(Form.SettingSwitch(Setting.Branding, "Show the Snapario logo", null, _ => Store.RefreshAllExports())));
        foreach (var entry in blend) entry.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        page.Add(strip.Root);
        return page;
    }

    static Glyph Drawn(StyleLibrary.Slots slot) => slot switch
    {
        StyleLibrary.Slots.Window => Glyph.Window,
        StyleLibrary.Slots.Selection => Glyph.Card,
        _ => Glyph.Crop,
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
        if (library.DefaultFrame(slot) is not CaptureFrame saved) return StyleLibrary.Automatic.Background.Title();
        if (library.Presets.FirstOrDefault(p => p.Frame == saved) is { } preset) return preset.Name;
        var name = library.Assets.FirstOrDefault(a => a.Id == saved.Wallpaper)?.Name ?? saved.Background.Title();
        var shape = saved.Canvas ?? CaptureFrame.Canvases.Original;
        return shape == CaptureFrame.Canvases.Original ? name : $"{name} · {CanvasName(shape)}";
    }

    // Privacy

    public static UIElement Privacy()
    {
        var page = new PageView("Privacy");
        var rules = new Section("Always hide on");
        var note = rules.AddNote("It can miss something, so take a look before you share. Videos can’t be covered, so agents don’t get them.");
        var shown = "";
        void Fill()
        {
            var sorted = Store.HideRules.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var signature = string.Join("\n", sorted.Select(r => $"{r.Source}|{r.Name}|{r.Levels}"));
            if (signature == shown && !rules.IsEmpty) return;
            shown = signature;
            rules.Clear();
            note.Visibility = sorted.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (sorted.Count == 0)
                rules.Add(new Border
                {
                    Padding = new Thickness(16, 12, 16, 12),
                    Child = Form.Secondary("Right-click a screenshot and choose “Always Hide on…”. Snapario then covers private details in every new one from there.", 14),
                });
            foreach (var rule in sorted)
            {
                var levels = string.Join(" · ", new[]
                {
                    rule.Levels.HasFlag(PrivacyLevel.Details) ? "Private details" : null,
                    rule.Levels.HasFlag(PrivacyLevel.People) ? "Other people’s names" : null,
                }.Where(t => t is not null));
                var remove = new Button { Content = "Remove…" };
                AutomationProperties.SetName(remove, $"Stop hiding on {rule.Name}");
                var row = new RowView(rule.Name, levels, remove, rule.Source is HideRule.Sources.Site ? Glyph.Globe : Glyph.Apps);
                var captured = rule;
                remove.Click += (_, _) => Form.Confirm(remove, "Stop hiding automatically?",
                    $"New screenshots from {captured.Name} will show everything. Agents you connected can see videos from there.",
                    "Stop Hiding", () => Store.SetRule(captured.Levels, false, captured.Source, captured.Name));
                rules.Add(row);
            }
        }
        Fill();
        Form.WhileShown(rules.Root, () =>
        {
            Store.Changed += Fill;
            Fill();
        }, () => Store.Changed -= Fill);
        page.Add(rules.Root);

        var online = new Section("What goes online");
        // The shelf reads this setting when it asks for an icon, so turning it off stops the downloads.
        online.Add(Form.SettingSwitch(Setting.SiteIcons, "Get website icons", "From the sites you take screenshots of."));
        var count = Form.SettingSwitch(Setting.CountCopies, "Count this PC",
            "Once a day, snapario.com hears Snapario’s version, your Windows version and chip, and roughly how long you’ve had it. No ID, nothing about you or your screenshots.");
        count.AddLink("See for yourself", "https://snapario.com/privacy#count");
        online.Add(count);
        page.Add(online.Root);
        return page;
    }

    // Developers

    public static UIElement Developers()
    {
        var page = new PageView("Developers");

        var projects = new Section();
        var find = Form.Push("Find Automatically", () => { });
        var choose = Form.Push("Choose Folder…", () => { });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(find);
        buttons.Children.Add(choose);
        var folders = new RowView("Projects folder", null, buttons);
        void ShowFolders()
        {
            var roots = Store.ProjectFolders.Roots;
            find.Visibility = Store.ProjectFolders.Chosen.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            folders.SetHelp(roots.Count == 0
                ? "Sorts screenshots by project. Choose the folder that holds yours."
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
        var connect = new RowView("Connect Claude Code", "Run this once in a terminal. Claude can then look at your shelf.", copy);
        copy.Click += async (_, _) =>
        {
            copy.Content = new Services.Board().SetText(ConnectCommand) ? "Copied" : "Try Again";
            await Task.Delay(TimeSpan.FromSeconds(2));
            copy.Content = "Copy Command";
        };
        agents.Add(connect);
        agents.Add(Form.SettingSwitch(Setting.ShrinkCaptures, "Shrink large screenshots",
            "Agents read them faster. Yours stay full size."));
        agents.AddNote("Agents see your notes, never what you’ve hidden.");
        page.Add(agents.Root);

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
        // It is a row of the card, not a card of its own.
        foreach (var part in new[] { "ExpanderHeaderBackground", "ExpanderHeaderBorderBrush", "ExpanderContentBackground", "ExpanderContentBorderBrush" })
            expander.Resources[part] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var list = new StackPanel { Padding = new Thickness(16, 4, 16, 12), Spacing = 6 };
        string? shown = null;
        void Fill()
        {
            var signature = string.Join("\n", Store.Sites.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}|{s.Value}"));
            if (signature == shown) return;
            shown = signature;
            expander.Header = Store.Sites.Count == 0 ? "Websites in projects" : $"Websites in projects ({Store.Sites.Count})";
            list.Children.Clear();
            list.Children.Add(Form.Secondary("To add one, right-click a screenshot of it and choose Project, then “Always for…”.", 13));
            foreach (var host in Store.Sites.Keys.Order(StringComparer.Ordinal))
            {
                var stop = new Button { Content = "Remove" };
                AutomationProperties.SetName(stop, $"Remove {host} from its project");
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
        Form.WhileShown(expander, () =>
        {
            Store.Changed += Fill;
            Fill();
        }, () => Store.Changed -= Fill);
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
        try { return (await picker.PickSingleFolderAsync())?.Path; }
        catch (System.Runtime.InteropServices.COMException)
        {
            App.Beep();
            return null;
        }
    }
}
