using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.UI.ViewManagement;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Snapario.Shelf;

/// <summary>What the shelf's own buttons can start.</summary>
/// <param name="More">Opens the tray icon's menu.</param>
sealed record ShelfActions(Action Capture, Action Record, Action<FrameworkElement> More);

/// <summary>
/// What the floating shelf shows: the strip of buttons along the top, the projects, the sets of
/// items newest first, what is picked, and what the shelf has to say. It is drawn again from the
/// store whenever that changes, keeping the rows that stay.
/// </summary>
sealed class ShelfView
{
    /// <summary>A list longer than this always runs past the tallest the shelf gets, since no row is shorter than 48 points. So it takes that height outright.</summary>
    const int LazyAfter = 12;

    readonly ShelfStore store;
    readonly ShelfLayout layout;
    readonly ShelfActions actions;
    readonly ShelfPanel panel;
    readonly Action onClose;
    readonly DispatcherQueue queue = App.Current!.Queue;
    readonly UISettings colors = new();

    readonly Grid root = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    readonly StackPanel column = new();
    readonly Border reflection;
    readonly Dictionary<Guid, SetRow> rows = [];
    readonly StackPanel rowList = new() { Spacing = 6, Margin = new Thickness(ShelfLayout.Inset, 0, ShelfLayout.Inset, 0) };
    readonly ScrollViewer scroller = new();
    readonly ProjectBar projectBar = new();
    readonly Grid taskSlot = new(), newsSlot = new(), projectSlot = new(), bodySlot = new(), selectionSlot = new(), toastSlot = new(), footerSlot = new();
    readonly Dictionary<Grid, string> keys = [];
    readonly DispatcherQueueTimer clock;
    Button? capture, record;
    int lastCount = -1;
    string? project;
    bool dirty, queued;
    long lastPointed;

    public FrameworkElement Root => root;

    public ShelfView(ShelfStore store, ShelfLayout layout, ShelfActions actions, ShelfPanel panel, Action onClose)
    {
        this.store = store;
        this.layout = layout;
        this.actions = actions;
        this.panel = panel;
        this.onClose = onClose;
        Ui.Dark = IsDark();
        reflection = Glass.Reflection(root, () => panel.HasPointer);
        HotKeys.Shared.Changed += Invalidate;
        // The picture marked as copied may no longer be the one on the clipboard.
        Platform.MessageWindow.Shared.ClipboardChanged += Invalidate;
        projectBar.Chose = name =>
        {
            project = name;
            Refresh();
            scroller.ChangeView(null, 0, null, disableAnimation: true);
        };
        scroller.Content = rowList;
        scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        scroller.VerticalScrollMode = ScrollMode.Enabled;
        scroller.HorizontalScrollMode = ScrollMode.Disabled;
        scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        scroller.ViewChanging += (_, _) =>
        {
            panel.Scrolling = true;
            // Scrolling is a way of using the shelf: it does not leave mid-scroll.
            if (Environment.TickCount64 - lastPointed > 500)
            {
                lastPointed = Environment.TickCount64;
                panel.RaisePointedAt();
            }
        };
        scroller.ViewChanged += (_, e) => { if (!e.IsIntermediate) panel.Scrolling = false; };
        scroller.Unloaded += (_, _) => panel.Scrolling = false;

        root.PointerEntered += (_, _) => panel.RaisePointedAt();
        root.PointerExited += (_, _) =>
        {
            panel.RaisePointedAt();
            if (!panel.ContainsCursor()) GiveListItsHeight();
        };
        root.AllowDrop = true;
        root.DragOver += (_, e) =>
        {
            if (store.Dragging.Count == 0 && e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "Add to Shelf";
            }
        };
        root.Drop += async (_, e) =>
        {
            if (store.Dragging.Count != 0 || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var deferral = e.GetDeferral();
            var failed = false;
            try
            {
                foreach (var dropped in await e.DataView.GetStorageItemsAsync()) failed |= !await TakeIn(dropped);
            }
            catch (Exception error)
            {
                Trail.Note($"[shelf] The drop could not be read: {error.Message}");
                failed = true;
            }
            finally { deferral.Complete(); }
            if (failed) store.Show("Couldn’t add that file.");
        };
        root.ActualThemeChanged += (_, _) => Rebuild();
        colors.ColorValuesChanged += (_, _) => queue.TryEnqueue(() => { if (IsDark() != Ui.Dark || Contrast.On != Ui.Contrasted) Rebuild(); });

        // Re-reads the clock now and then, so each set's age stays right.
        clock = queue.CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(15);
        clock.Tick += (_, _) => Refresh();
        Build();
        Refresh();
    }

    /// <summary>Adds what was dropped. A mail attachment or a file inside a zip has no path of its own, so it is copied to the shelf's folder.</summary>
    async Task<bool> TakeIn(IStorageItem dropped)
    {
        if (dropped.Path is { Length: > 0 } path)
        {
            store.AddFile(path, ShelfItem.Sources.Dropped);
            return true;
        }
        if (dropped is not StorageFile file) return false;
        try
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(store.Disk.Captures);
            var copy = await file.CopyAsync(folder, PathText.SafeFileName(file.Name), NameCollisionOption.GenerateUniqueName);
            store.AddFile(copy.Path, ShelfItem.Sources.Dropped, owns: true);
            return true;
        }
        catch (Exception error)
        {
            Trail.Note($"[shelf] A dropped file could not be copied: {error.Message}");
            return false;
        }
    }

    bool IsDark()
    {
        var back = colors.GetColorValue(UIColorType.Background);
        return back.R + back.G + back.B < 3 * 128;
    }

    /// <summary>Runs the clock that keeps ages right while the shelf is up.</summary>
    public void Run(bool on)
    {
        if (on) clock.Start(); else clock.Stop();
    }

    /// <summary>Draws it again from nothing: the theme changed.</summary>
    public void Rebuild()
    {
        Ui.Dark = IsDark();
        rows.Clear();
        rowList.Children.Clear();
        keys.Clear();
        foreach (var slot in new[] { taskSlot, newsSlot, projectSlot, bodySlot, selectionSlot, toastSlot, footerSlot }) slot.Children.Clear();
        Build();
        Refresh();
    }

    void Build()
    {
        root.Children.Clear();
        column.Children.Clear();
        root.Width = layout.Width;
        column.Background = Glass.Surface();
        column.Children.Add(Header());
        foreach (var slot in new[] { taskSlot, newsSlot, projectSlot, bodySlot, selectionSlot, toastSlot, footerSlot }) column.Children.Add(slot);
        root.Children.Add(column);
        root.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(Glass.Corner),
            BorderThickness = new Thickness(1), BorderBrush = Glass.Rim(), IsHitTestVisible = false,
        });
        root.Children.Add(reflection);
    }

    /// <summary>Asks for a draw soon: several changes in one go cost one.</summary>
    public void Invalidate()
    {
        dirty = true;
        if (queued || !panel.IsShown) return;
        queued = true;
        queue.TryEnqueue(async () =>
        {
            await panel.FirstLift;
            queued = false;
            if (dirty && panel.IsShown) Refresh();
        });
    }

    /// <summary>The cell of one item, as seen from the root, when it is on screen.</summary>
    public Rect? CellFrame(Guid id)
    {
        foreach (var row in rows.Values)
        {
            if (row.FrameOf(id, root) is not Rect frame) continue;
            // Only the part inside the list counts: one scrolled out of sight has no place.
            var visible = Ui.Bounds(scroller, root);
            return frame.Intersection(visible).IsEmpty ? null : frame;
        }
        return null;
    }

    public void StopPointing()
    {
        foreach (var row in rows.Values) row.ClearHover();
    }

    // MARK: The list's height

    /// <summary>The tallest the list may be for now, less than usual once it gave room to what came up under it.</summary>
    double listLimit = double.PositiveInfinity;
    /// <summary>A list shorter than this has nothing to spare.</summary>
    const double LeastList = 96;

    /// <summary>Makes the list so much shorter, in points. False when it has nothing to spare.</summary>
    public bool TakeFromList(double points)
    {
        var left = Math.Floor(scroller.ActualHeight - points);
        if (scroller.Parent is null || left < LeastList) return false;
        listLimit = left;
        FitList();
        return true;
    }

    /// <summary>Call once the pointer has left the shelf.</summary>
    public void GiveListItsHeight()
    {
        if (double.IsPositiveInfinity(listLimit)) return;
        listLimit = double.PositiveInfinity;
        FitList();
    }

    void FitList()
    {
        var most = Math.Min(layout.ListHeight, listLimit);
        scroller.Height = rowList.Children.Count > LazyAfter ? most : double.NaN;
        scroller.MaxHeight = most;
    }

    // MARK: Drawing

    public void Refresh()
    {
        dirty = false;
        root.Width = layout.Width;
        var now = DateTimeOffset.Now;
        // Newest first below the pinned sets. A set keeps its size and place as it ages.
        var sets = store.Sets;
        sets.Reverse();
        var projects = store.Items.ProjectCounts();
        // What just arrived is at the top, and may be of any project, so show all of that.
        if (store.Items.Count > lastCount && lastCount >= 0)
        {
            project = null;
            scroller.ChangeView(null, 0, null, disableAnimation: true);
        }
        lastCount = store.Items.Count;
        if (!projects.Any(p => p.Name == project)) project = null;
        var shown = project is not null
            ? sets.Keeping(i => i.Project == project)
            : [.. sets.Where(s => s.IsPinned), .. sets.Where(s => !s.IsPinned)];
        var clearable = project is null && sets.Any(s => s.IsUsed && !Grouper.IsCurrent(s, now));
        UpdateHeader();

        var related = project is null && store.Selected.Count == 0 ? store.TaskSuggestion(now) : null;
        Slot(taskSlot, related is null ? "" : "task " + string.Join(",", related.Select(r => r.Id)), () => TaskBar(related!));
        if (UsageCount.Asks) Slot(newsSlot, $"count {layout.Small}", CountBar);
        else Slot(newsSlot, Updater.News is null ? "" : $"news {layout.Small}", () => NewsBar(Updater.News!));
        Slot(projectSlot, projects.Count == 0 ? "" : "projects", () => projectBar);
        if (projects.Count != 0) projectBar.Update(projects, project, layout.Small, store.Joined);

        SyncRows(shown, now);
        if (shown.Count == 0) Slot(bodySlot, "empty " + Shortcut(ShortcutAction.Capture)?.Label, Empty);
        else
        {
            Slot(bodySlot, "list", () => scroller);
            if (!panel.ContainsCursor()) listLimit = double.PositiveInfinity;
            FitList();
        }
        if (store.Selected.Count == 0) Slot(selectionSlot, "", () => new Grid());
        else Selection(store.Selection);
        Slot(toastSlot, store.Toast is null ? "" : $"toast {store.CanUndo} {store.Toast}", () => Toast(store.Toast!));
        var bare = shown.Count == 0 && store.Toast is null;
        Slot(footerSlot, clearable ? "clear" : $"gap {bare}", () => clearable ? ClearBar() : new Grid { Height = bare ? 0 : ShelfLayout.Inset });
        foreach (var row in rows.Values) row.RefreshCells();
    }

    /// <summary>Puts what <paramref name="make"/> builds in a slot, unless the slot already holds what the key names. An empty key empties it.</summary>
    void Slot(Grid slot, string key, Func<UIElement> make)
    {
        if (keys.TryGetValue(slot, out var held) && held == key) return;
        keys[slot] = key;
        slot.Children.Clear();
        if (key.Length != 0) slot.Children.Add(make());
    }

    void SyncRows(List<ShelfSet> shown, DateTimeOffset now)
    {
        var present = new HashSet<Guid>();
        var ordered = new List<SetRow>();
        foreach (var set in shown)
        {
            present.Add(set.Id);
            if (rows.TryGetValue(set.Id, out var row)) row.Update(set, now);
            else
            {
                rows[set.Id] = row = new SetRow(set, store, panel, layout, now);
                Moves.Glide(row);
                // The first ones are there as the shelf opens. Those that come later fade in.
                if (rowList.Children.Count != 0) Moves.FadeIn(row);
            }
            ordered.Add(row);
        }
        foreach (var gone in rows.Keys.Where(id => !present.Contains(id)).ToList())
        {
            Moves.FadeOut(rows[gone]);
            rows.Remove(gone);
        }
        SetRow.Sync(rowList, ordered);
    }

    static Shortcut? Shortcut(ShortcutAction action) =>
        HotKeys.Shared.Unavailable.Contains(action) ? null : HotKeys.Shared.ShortcutFor(action);

    // MARK: The pieces

    /// <summary>A round button on the shelf itself.</summary>
    static Button RoundButton(string title, string glyph, Action click)
    {
        var icon = Ui.Art(glyph, 16);
        // Two fills, as one gradient cannot fade into another.
        Border Fill(bool hovering) => new() { CornerRadius = new CornerRadius(13), Background = Glass.Button(hovering), OpacityTransition = Ui.HoverFade };
        Border rest = Fill(false), lit = Fill(true);
        icon.OpacityTransition = Ui.HoverFade;
        var face = new Grid
        {
            Width = 26, Height = 26,
            Children = { rest, lit, icon, new Border { CornerRadius = new CornerRadius(13), BorderBrush = Glass.Rim(), BorderThickness = new Thickness(1) } },
        };
        void Paint(bool hovering)
        {
            rest.Opacity = hovering ? 0 : 1;
            lit.Opacity = hovering ? 1 : 0;
            icon.Opacity = hovering ? 1 : Ui.Dark ? 0.88 : 0.74;
        }
        Paint(false);
        var button = Ui.Plain(face, click, Paint);
        // The edge of the circle still accepts a click.
        button.Width = button.Height = 28;
        ToolTipService.SetToolTip(button, title);
        AutomationProperties.SetName(button, title);
        return button;
    }

    /// <summary>The strip along the top: close on the left, the grabber that moves the shelf, and on the right what makes something new.</summary>
    Grid Header()
    {
        var bar = new Grid { Height = 44, Padding = new Thickness(ShelfLayout.Inset, 0, ShelfLayout.Inset, 0), Background = Ui.Black(0.001), ColumnSpacing = 4 };
        for (var i = 0; i < 5; i++) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        var close = RoundButton("Hide Shelf", ShelfGlyphs.Close, onClose);
        AutomationProperties.SetAutomationId(close, "hide");
        capture = RoundButton("Screenshot", ShelfGlyphs.Camera, actions.Capture);
        AutomationProperties.SetAutomationId(capture, "shelfCapture");
        record = RoundButton("Record Video", ShelfGlyphs.Video, actions.Record);
        AutomationProperties.SetAutomationId(record, "shelfVideo");
        Button more = null!;
        more = RoundButton("More", ShelfGlyphs.More, () => actions.More(more));
        var grabber = new Border
        {
            Width = 32, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Contrasted ? Contrast.Text : Ui.Ink(Ui.Dark ? 0.24 : 0.17), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(capture, 2);
        Grid.SetColumn(record, 3);
        Grid.SetColumn(more, 4);
        bar.Children.Add(close);
        Grid.SetColumnSpan(grabber, 5);
        bar.Children.Add(grabber);
        bar.Children.Add(capture);
        bar.Children.Add(record);
        bar.Children.Add(more);
        bar.PointerPressed += (_, e) => BeginMove(e, bar);
        return bar;
    }

    void UpdateHeader()
    {
        if (capture is not null) ToolTipService.SetToolTip(capture, "Screenshot" + Shortcut(ShortcutAction.Capture).InBrackets());
        if (record is not null) ToolTipService.SetToolTip(record, "Record Video" + Shortcut(ShortcutAction.Record).InBrackets());
    }

    /// <summary>A press on the empty part of the header or the footer moves the shelf.</summary>
    void BeginMove(PointerRoutedEventArgs e, UIElement from)
    {
        if (!e.GetCurrentPoint(from).Properties.IsLeftButtonPressed) return;
        panel.BeginHandMove();
        e.Handled = true;
    }

    StackPanel Empty()
    {
        var hint = Shortcut(ShortcutAction.Capture) is Shortcut s
            ? $"Press {s.Label} for a screenshot"
            : "Click the camera for a screenshot";
        var view = new StackPanel { Spacing = 4, Padding = new Thickness(12, 4, 12, 20) };
        view.Children.Add(Brand.AppIcon(44));
        view.Children.Add(new TextBlock
        {
            Text = hint, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = Ui.Ink(0.85), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
        });
        view.Children.Add(new TextBlock { Text = "or drop a file here.", FontSize = 13, Foreground = Ui.Ink(0.65), TextAlignment = TextAlignment.Center });
        return view;
    }

    Grid TaskBar(List<ShelfItem> related)
    {
        var review = Chrome.Pill(Ui.Labelled(ShelfGlyphs.Stack, $"Select {related.Count} that go together"), () =>
        {
            // Inspect the exact images before grouping or dragging them.
            store.Selected = related.Select(i => i.Id).ToList();
            store.PrepareExports(related);
            store.DismissTask();
        });
        ToolTipService.SetToolTip(review, string.Join(" · ", related.Select(i => i.SourceApp).Where(a => a is not null)));
        return Offer(review, store.DismissTask);
    }

    /// <summary>An update goes in where nobody sees it, so the shelf says so once, until it is answered.</summary>
    Grid NewsBar(string version)
    {
        var open = Chrome.Pill(Ui.Labelled(ShelfGlyphs.Sparkle, layout.Small ? "What’s new" : $"What’s new in {version}"), () =>
        {
            Updater.OpenNotes();
            Invalidate();
        });
        ToolTipService.SetToolTip(open, "Snapario was updated. See what changed.");
        return Offer(open, () =>
        {
            Updater.DismissNews();
            Invalidate();
        });
    }

    /// <summary>Said once to people who had Snapario before it counted its users.</summary>
    Grid CountBar()
    {
        void Answer()
        {
            UsageCount.Answered();
            Invalidate();
        }
        var open = Chrome.Pill(Ui.Labelled(ShelfGlyphs.Person, layout.Small ? "Users counted" : "Snapario now counts its users"), () =>
        {
            Answer();
            Settings.SettingsWindow.ShowPrivacy();
        });
        ToolTipService.SetToolTip(open, "Without an ID, and nothing about you or your screenshots. Turn it off in Settings → Privacy.");
        return Offer(open, Answer);
    }

    /// <summary>Something to take up on the left, and the button that turns it down.</summary>
    Grid Offer(FrameworkElement button, Action turnDown)
    {
        var bar = new Grid { Padding = new Thickness(ShelfLayout.Inset, 0, ShelfLayout.Inset, 6), ColumnSpacing = 6 };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dismiss = RoundButton("Dismiss", ShelfGlyphs.Close, turnDown);
        Grid.SetColumn(dismiss, 2);
        bar.Children.Add(button);
        bar.Children.Add(dismiss);
        return bar;
    }

    /// <summary>What the shelf has to say, with Undo beside it after a removal.</summary>
    Grid Toast(string text)
    {
        var bar = new Grid { Padding = new Thickness(ShelfLayout.Inset * 2, 8, store.CanUndo ? ShelfLayout.Inset : ShelfLayout.Inset * 2, 0), ColumnSpacing = 8 };
        Moves.FadeIn(bar);
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(new TextBlock
        {
            Text = text, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = Ui.Ink(0.55),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        });
        if (!store.CanUndo) return bar;
        var undo = Chrome.Pill("Undo", store.TakeBack);
        AutomationProperties.SetAutomationId(undo, "undo");
        Grid.SetColumn(undo, 1);
        bar.Children.Add(undo);
        return bar;
    }

    /// <summary>Clears what was used, so the list does not fill up with it. Shown once a used set is no longer fresh.</summary>
    Grid ClearBar()
    {
        var bar = new Grid { Height = Chrome.PillHeight + 2 * ShelfLayout.Inset, Padding = new Thickness(ShelfLayout.Inset, 0, ShelfLayout.Inset, 0), Background = Ui.Black(0.001) };
        var button = Chrome.Pill(Ui.Labelled(ShelfGlyphs.Clear, "Clear Used"), store.ClearUsed);
        AutomationProperties.SetName(button, "Clear Used");
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(button, "Clears the ones with a tick. Pinned ones stay.");
        bar.Children.Add(button);
        bar.PointerPressed += (_, e) => BeginMove(e, bar);
        return bar;
    }

    /// <summary>The exact items a drag from any selected thumbnail will take, in drag order.</summary>
    void Selection(IReadOnlyList<ShelfItem> picked)
    {
        var key = $"selection {layout.Small} " + string.Join(",", picked.Select(p =>
            $"{p.Id}:{(p.AwaitingCheck == true ? "pending" : ThumbnailCache.Request(p, 96).Key)}"));
        Slot(selectionSlot, key, () => SelectionBar(picked));
    }

    UIElement SelectionBar(IReadOnlyList<ShelfItem> picked)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var item in picked)
        {
            var thumb = new SelectionThumbnail(item);
            var remove = Ui.Plain(thumb, () => store.ToggleSelection(item.Id));
            ToolTipService.SetToolTip(remove, "Leave out");
            strip.Children.Add(remove);
        }
        var scrolling = new ScrollViewer
        {
            Content = strip,
            HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var deselect = RoundButton("Deselect All", ShelfGlyphs.Close, () => store.Selected = []);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (PictureBoard.Available(picked))
            buttons.Children.Add(Chrome.Pill("Combine", () => PictureBoardView.Open(picked, store, compare: false)));
        if (picked.Count > 1 && picked.All(p => p.Source.IsCapture()))
            buttons.Children.Add(Chrome.Pill("Group", () => store.Group(picked, together: true)));
        buttons.Children.Add(Chrome.Pill(picked.Count > 1 ? $"Copy {picked.Count}" : "Copy", () => store.Copy(picked), lit: () => true));

        var pad = new Thickness(ShelfLayout.Inset, 8, ShelfLayout.Inset, 0);
        Grid Line(params (UIElement View, GridLength Width)[] parts)
        {
            var line = new Grid { ColumnSpacing = 6 };
            for (var i = 0; i < parts.Length; i++)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = parts[i].Width });
                Grid.SetColumn((FrameworkElement)parts[i].View, i);
                line.Children.Add(parts[i].View);
            }
            return line;
        }
        var auto = GridLength.Auto;
        var rest = new GridLength(1, GridUnitType.Star);
        if (layout.Small)
        {
            // Too narrow for the pictures and every button on one line: the buttons get their own.
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            var stack = new StackPanel { Spacing = 6, Padding = pad };
            stack.Children.Add(Line((deselect, auto), (scrolling, rest)));
            stack.Children.Add(buttons);
            return stack;
        }
        var bar = Line((deselect, auto), (scrolling, rest), (buttons, auto));
        bar.Padding = pad;
        return bar;
    }
}

/// <summary>One selected picture, small, in the strip of what a drag would take.</summary>
sealed class SelectionThumbnail : Grid
{
    const double Corner = 5;

    public SelectionThumbnail(ShelfItem item)
    {
        Width = Height = 28;
        Background = Ui.Ink(0.07);
        Ui.RoundClip(this, Corner);
        // A hairline, as on the shelf's own pictures, so a white one keeps its edge on the glass.
        Children.Add(new Border { BorderBrush = Ui.Ink(0.10), BorderThickness = new Thickness(0.5), CornerRadius = new CornerRadius(Corner) });
        if (item.AwaitingCheck != true) _ = Load(item);
    }

    async Task Load(ShelfItem item)
    {
        var made = await ThumbnailCache.Shared.Preview(ThumbnailCache.Request(item, 96));
        if (made.IsIcon) return;
        Children.Insert(0, new Image { Source = made.Image, Stretch = Stretch.UniformToFill, Width = 28, Height = 28 });
    }
}
