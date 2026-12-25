using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Snapario.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Snapario.Shelf;

/// <summary>What the pointer is over in a set's row.</summary>
enum HoverKind
{
    Outside,
    /// <summary>On the heading, above the pictures: a drag takes the whole set.</summary>
    Row,
    /// <summary>On one picture: a drag takes that one.</summary>
    Item,
}

readonly record struct RowHover(HoverKind Kind, Guid Id = default)
{
    public static readonly RowHover Outside = new(HoverKind.Outside);
    public static readonly RowHover Row = new(HoverKind.Row);
    public static RowHover On(Guid id) => new(HoverKind.Item, id);
}

/// <summary>Keep the extension in view when Windows shortens a long filename.</summary>
sealed class FileLabel : Grid
{
    readonly TextBlock stem;
    readonly TextBlock suffix;

    public FileLabel(string name, double size = 13, Windows.UI.Text.FontWeight? weight = null, Microsoft.UI.Xaml.Media.Brush? ink = null)
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stem = Ui.Text("", size, weight ?? FontWeights.SemiBold, ink);
        suffix = Ui.Text("", size, weight ?? FontWeights.SemiBold, ink);
        stem.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetAutomationId(stem, "fileName");
        SetColumn(suffix, 1);
        Children.Add(stem);
        Children.Add(suffix);
        SetName(name);
    }

    public void SetName(string name)
    {
        var extension = Path.GetExtension(name);
        if (extension.Length > 10 || extension.Length == name.Length) extension = "";
        var split = name.Length - extension.Length;
        if (split > 12 && extension.Length > 0)
        {
            var letters = System.Globalization.StringInfo.ParseCombiningCharacters(name[..split]);
            if (letters.Length > 8) split = letters[extension.Length > 6 ? ^3 : ^4];
        }
        stem.Text = name[..split];
        suffix.Text = name[split..];
        AutomationProperties.SetName(stem, name);
    }
}

/// <summary>One download or document: a small picture of it beside its name.</summary>
sealed class FileLine : Grid
{
    /// <summary>The space between the line and the ring round it.</summary>
    public const double RingGap = 3;
    const double Corner = 5;

    readonly ItemCell cell;
    readonly FileLabel name;
    readonly TextBlock fullName = Ui.Text("", 12, FontWeights.SemiBold);
    readonly FirstThatFits label = new();
    readonly TextBlock detail = Ui.Text("", 12, null, Ui.Ink(0.62));
    readonly Border ring = new() { CornerRadius = new CornerRadius(Corner + RingGap), IsHitTestVisible = false };

    public ItemCell Cell => cell;

    public FileLine(ShelfItem item, ShelfStore store)
    {
        cell = new ItemCell(item, store, Corner) { Width = 36, Height = 46 };
        IsHitTestVisible = false;
        // Keep both the focus ring and the extension clear of the remove button.
        Padding = new Thickness(RingGap, RingGap, RingGap + 36, RingGap);
        ColumnSpacing = 8;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        name = new FileLabel(item.DisplayName);
        fullName.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(fullName, "fileName");
        label.Children.Add(fullName);
        label.Children.Add(name);
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(label);
        text.Children.Add(detail);
        SetColumn(text, 1);
        Children.Add(cell);
        Children.Add(text);
        // The ring is drawn over the whole line, round its padding.
        SetColumnSpan(ring, 2);
        Children.Add(ring);
    }

    /// <summary>Where it came from and when, for a file that has no header to say it.</summary>
    public void Update(ShelfItem item, string? where, bool ringed)
    {
        cell.Update(item, ringed: false, lifted: false, showsSource: false);
        name.SetName(item.DisplayName);
        fullName.Text = item.DisplayName;
        // A single download also needs a line for its source. Fall back to the
        // middle-trimmed label when the full name would make the row taller.
        label.MaxHeight = where is null ? cell.Height : cell.Height / 2;
        label.Opacity = item.UsedAt is null ? 1 : 0.62;
        detail.Text = where ?? "";
        detail.Visibility = where is null ? Visibility.Collapsed : Visibility.Visible;
        ring.BorderBrush = Brand.OrangeBrush();
        ring.BorderThickness = new Thickness(ringed ? 2 : 0);
    }
}

/// <summary>
/// Dragging the heading takes the whole set. Dragging a thumbnail takes that item. One layer on
/// top of the whole row handles every pointer action there: hover, drag, double-click and the
/// menu. It works out by position whether the pointer is on one picture or on the row.
/// </summary>
sealed class SetRow : Grid
{
    const double HeaderHeight = Chrome.PillHeight;

    readonly ShelfStore store;
    readonly ShelfPanel panel;
    readonly ShelfLayout layout;
    ShelfSet group;
    DateTimeOffset now;

    RowHover hover = RowHover.Outside;
    HashSet<Guid> folded = [];
    bool expanded;
    CancellationTokenSource? folding;
    IReadOnlyList<Guid> selection = [];
    bool dragging;

    readonly Dictionary<Guid, ItemCell> cells = [];
    readonly Dictionary<Guid, FileLine> lines = [];
    readonly JustifiedPanel pictures = new() { Spacing = 5 };
    readonly StackPanel fileLines = new() { Spacing = 2, Margin = new Thickness(-FileLine.RingGap) };
    readonly StackPanel content = new() { Spacing = Cells.HeadingGap, Margin = new Thickness(7) };
    readonly Grid header = new() { Height = HeaderHeight, ColumnSpacing = 6 };
    readonly Grid body = new() { Background = Ui.Black(0.001) };
    readonly Grid surface = new() { Background = Ui.Black(0.001), CanDrag = true };
    readonly Canvas controls = new();
    readonly StackPanel extras = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
    readonly Button clear;
    ToolTip? tip;
    // What a press would take, and where it was.
    List<ShelfItem> pressed = [];
    Windows.Foundation.Point pressPoint;
    bool consumed;
    /// <summary>What the pointer holds during a drag.</summary>
    List<DragLift> lifts = [];
    readonly Microsoft.UI.Xaml.Media.Brush edge = Fluent.Edge(Ui.Dark);
    string controlsKey = "";
    /// <summary>The item the controls are on now.</summary>
    Guid? controlled;

    public Guid Id => group.Id;
    public ShelfSet Group => group;

    public SetRow(ShelfSet group, ShelfStore store, ShelfPanel panel, ShelfLayout layout, DateTimeOffset now)
    {
        this.group = group;
        this.store = store;
        this.panel = panel;
        this.layout = layout;
        this.now = now;
        CornerRadius = new CornerRadius(Fluent.Corner);
        BorderThickness = new Thickness(1);
        Background = Fluent.Card(Ui.Dark);
        HorizontalAlignment = HorizontalAlignment.Stretch;

        clear = Chrome.Pill("Clear", () => store.Clear(Group.Items.Select(i => i.Id).ToList()));
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        clear.VerticalAlignment = VerticalAlignment.Top;
        clear.Margin = new Thickness(0, 7, 7, 0);
        clear.Visibility = Visibility.Collapsed;

        content.Children.Add(header);
        content.Children.Add(pictures);
        content.Children.Add(fileLines);
        body.Children.Add(content);
        body.Children.Add(surface);
        body.Children.Add(controls);
        body.Children.Add(clear);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(extras, 1);
        Children.Add(body);
        Children.Add(extras);

        // Hover is read on the whole body, so the controls on a picture do not count as leaving it.
        body.PointerEntered += (_, e) => Pointed(e);
        body.PointerMoved += (_, e) => Pointed(e);
        body.PointerExited += (_, _) => Leave();
        Unloaded += (_, _) => Leave();
        ToolTipService.SetPlacement(surface, PlacementMode.Left);
        surface.PointerPressed += Pressed;
        surface.Tapped += SurfaceTapped;
        surface.DoubleTapped += SurfaceDoubleTapped;
        surface.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => LetGo()), true);
        surface.PointerCaptureLost += (_, _) => (held, onceUp) = (false, null);
        // On the body, so it opens over the buttons on a picture too: they cover much of a small one.
        body.ContextRequested += Menu;
        surface.DragStarting += Starting;
        surface.DropCompleted += Dropped;
        Update(group, now);
    }

    // MARK: What the row shows

    List<ShelfItem> Visible => expanded
        ? [.. group.Items]
        : group.Items.Where(i => !folded.Contains(i.Id) || store.Selected.Contains(i.Id) || !i.CanStack).ToList();

    Guid? HoveredItem => hover.Kind == HoverKind.Item ? hover.Id : null;
    bool HoveringRow => hover.Kind != HoverKind.Outside;
    /// <summary>Downloads and documents are listed by name, one line each: a page of text shows little at thumbnail size. Pictures always show as pictures.</summary>
    bool ListsByName => group.Items.All(i => i.Kind == ShelfItem.Kinds.File);
    /// <summary>One file says everything on its own line, so its row needs no header.</summary>
    bool HasHeader => !ListsByName || group.Items.Length > 1;
    /// <summary>The captures come from more than one app, so each thumbnail carries its own app icon and the row shows none.</summary>
    bool MixedApps => group.IsCapture && group.Items.Select(i => i.SourceHost ?? i.SourceBundleID).Distinct().Count() > 1;
    bool ShowsClear => HoveringRow && group.Items.Length > 1;
    bool WholeSetTargeted => hover.Kind == HoverKind.Row && group.Items.Length > 1;

    /// <summary>
    /// Fewer pictures get bigger previews: up to three share one row, so each is large enough to
    /// read, and a long burst spreads over more, smaller rows.
    /// </summary>
    static int ThumbnailRows(int count) => count switch { <= 3 => 1, <= 6 => 2, <= 9 => 3, var n => (n + 3) / 4 };

    bool Ringed(ShelfItem item) => store.Selected.Contains(item.Id) || WholeSetTargeted || HoveredItem == item.Id && store.Selected.Count == 0;

    /// <summary>Takes in how the set is now. Cells and lines are kept for items that stay.</summary>
    public void Update(ShelfSet next, DateTimeOffset clock)
    {
        var itemsChanged = group != next;
        var age = Age;
        group = next;
        now = clock;
        if (itemsChanged || folding is null) Fold();
        else if (age == Age && ReferenceEquals(selection, store.Selected) && dragging == (store.Dragging.Count > 0)) return;
        Render();
    }

    /// <summary>Looks for pictures that are nearly the same, off the UI thread.</summary>
    void Fold()
    {
        folding?.Cancel();
        var items = group.Items;
        if (items.Length <= 1 || !items.Any(i => i.CanStack))
        {
            folding = new CancellationTokenSource();
            if (folded.Count != 0) folded = [];
            return;
        }
        var cancel = folding = new CancellationTokenSource();
        var queue = App.Current!.Queue;
        _ = Task.Run(() => ThumbnailCache.Similar(items, cancel.Token), cancel.Token).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully) return;
            queue.TryEnqueue(() =>
            {
                if (cancel.IsCancellationRequested) return;
                folded = task.Result;
                Render();
            });
        });
    }

    /// <summary>Draws everything from what is known now. Cheap when nothing changed.</summary>
    void Render()
    {
        selection = store.Selected;
        dragging = store.Dragging.Count > 0;
        BorderBrush = WholeSetTargeted ? Brand.OrangeBrush(0.65) : edge;
        var items = Visible;
        UpdateHeader();
        UpdateContent(items);
        UpdateExtras();
        clear.Visibility = ShowsClear ? Visibility.Visible : Visibility.Collapsed;
        var clearTip = $"Remove all {group.Items.Length} from the shelf";
        if (clear.Tag as string != clearTip)
        {
            clear.Tag = clearTip;
            ToolTipService.SetToolTip(clear, clearTip);
        }
        var many = group.Items.Length > 1;
        // Said until it has been done once.
        var dragTip = Setting.Get<bool>(many ? Setting.DraggedSet : Setting.DraggedOne) ? null
            : many ? $"Drag one into any app, or drag the heading for all {group.Items.Length}."
            : group.Items[0].Kind == ShelfItem.Kinds.Image ? "Drag it into any app. Double-click to edit." : "Drag it into any app.";
        if (!group.IsCapture && HoveredItem is Guid id && group.Items.FirstOrDefault(i => i.Id == id) is { Url: not null } file)
            dragTip = file.DisplayName;
        if (surface.Tag as string != dragTip)
        {
            surface.Tag = dragTip;
            // Beside the shelf: over the pointer it would cover the heading and the picture's buttons.
            tip = dragTip is null ? null : new ToolTip { Content = dragTip, Placement = PlacementMode.Left };
            ToolTipService.SetToolTip(surface, tip);
        }
        // The controls follow the layout, which happens after this.
        if (HoveredItem is not null || controls.Children.Count > 0)
            App.Current!.Queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateControls);
    }

    void UpdateContent(List<ShelfItem> items)
    {
        var previews = new List<UIElement>();
        var documents = new List<UIElement>();
        var detail = group.Items.Length == 1 && ListsByName
            ? string.Join(" · ", new[] { Origin, Age }.Where(t => t is not null))
            : null;
        // Newest first. Pictures put together by hand stand in the order they are sent.
        // A document keeps its filename even when it arrives with photos.
        foreach (var item in group.Items[0].SetID is null ? Enumerable.Reverse(items) : items)
        {
            if (item.Kind == ShelfItem.Kinds.File)
            {
                if (!lines.TryGetValue(item.Id, out var line)) lines[item.Id] = line = new FileLine(item, store);
                line.Update(item, detail, Ringed(item));
                documents.Add(line);
            }
            else
            {
                if (!cells.TryGetValue(item.Id, out var cell))
                {
                    cells[item.Id] = cell = new ItemCell(item, store);
                    if (pictures.IsLoaded && pictures.Children.Count != 0) Moves.PopIn(cell);
                }
                cell.Update(item, Ringed(item), HoveredItem == item.Id, MixedApps,
                    showName: !group.IsCapture && group.Items.Length > 1);
                previews.Add(cell);
            }
        }
        pictures.Rows = ThumbnailRows(previews.Count);
        pictures.TallestRow = layout.ThumbnailHeight;
        foreach (var (id, cell) in cells)
            if (group.Items.All(i => i.Id != id)) Moves.PopOut(cell);
        Sync(pictures, previews);
        Sync(fileLines, documents);
        pictures.Visibility = previews.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        fileLines.Visibility = documents.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Forget(cells, group.Items.Where(i => i.Kind != ShelfItem.Kinds.File));
        Forget(lines, group.Items.Where(i => i.Kind == ShelfItem.Kinds.File));
    }

    public void RefreshCells()
    {
        foreach (var cell in cells.Values) cell.Refresh();
        foreach (var line in lines.Values) line.Cell.Refresh();
    }

    // Keep existing previews attached when an item arrives. Rebuilding the whole list
    // cancels their outstanding image loads, even if they immediately return.
    internal static void Sync(Panel panel, IReadOnlyList<UIElement> wanted)
    {
        var children = panel.Children;
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < children.Count && ReferenceEquals(children[i], wanted[i])) continue;
            var old = children.IndexOf(wanted[i]);
            if (old >= 0) children.RemoveAt(old);
            children.Insert(i, wanted[i]);
        }
        while (children.Count > wanted.Count) children.RemoveAt(children.Count - 1);
    }

    static void Forget<T>(Dictionary<Guid, T> kept, IEnumerable<ShelfItem> items)
    {
        var present = items.Select(i => i.Id).ToHashSet();
        foreach (var gone in kept.Keys.Where(id => !present.Contains(id)).ToList()) kept.Remove(gone);
    }

    void UpdateExtras()
    {
        var pair = group.Items.Length == 2 && Grouper.SameFrame(group.Items[0], group.Items[1]) && PictureBoard.Available(group.Items);
        // One that is picked shows anyway, so it is not offered.
        var hidden = group.Items.Length - Visible.Count;
        var stacked = hidden > 0 || expanded && folded.Count != 0;
        var key = $"{pair}|{stacked}|{expanded}|{hidden}";
        if (extras.Tag as string == key) return;
        extras.Tag = key;
        extras.Children.Clear();
        extras.Visibility = pair || stacked ? Visibility.Visible : Visibility.Collapsed;
        if (pair)
            extras.Children.Add(Chrome.Pill(Ui.Labelled(Glyph.Compare, "Compare"), () => PictureBoardView.Open(group.Items, store, compare: true)));
        if (stacked)
        {
            extras.Children.Add(Chrome.Pill(Ui.Labelled(Glyph.Stack, expanded ? "Hide Similar" : $"Show {hidden} Similar"), () =>
            {
                expanded = !expanded;
                Render();
            }));
        }
    }

    // MARK: The heading

    void UpdateHeader()
    {
        header.Visibility = HasHeader ? Visibility.Visible : Visibility.Collapsed;
        if (!HasHeader) return;
        // Built again only when something it says has changed.
        var first = group.Items[0];
        var said = $"{ShowsClear}|{group.IsPinned}|{MixedApps}|{group.IsUsed}|{Title}|{Origin}|{Age}|{layout.Small}|{first.Id}|{first.SourceHost}|{first.SourceBundleID}";
        if (header.Tag as string == said) return;
        header.Tag = said;
        header.Children.Clear();
        header.ColumnDefinitions.Clear();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // Room for "Clear", so it never covers the text.
        header.Padding = new Thickness(0, 0, ShowsClear ? 52 : 0, 0);
        UIElement icon;
        if (group.IsPinned) icon = Ui.Icon(Glyph.Pin, 16, Brand.OrangeBrush());
        else if (MixedApps) icon = Ui.Icon(Glyph.Stack, 16, Ui.Ink(0.55));
        else icon = new SourceIcon(group.Items[0]) { Opacity = group.IsUsed ? 0.6 : 1 };
        ((FrameworkElement)icon).VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(icon);
        // Keep the age beside the name. Drop the site first when the row runs out of space.
        var fits = new FirstThatFits { HorizontalAlignment = HorizontalAlignment.Left };
        if (Origin is string origin && origin != Title) fits.Children.Add(Heading(origin));
        fits.Children.Add(Heading(null));
        Grid.SetColumn(fits, 1);
        header.Children.Add(fits);
    }

    /// <summary>Quieter than the pictures, which are what the eye should find first.</summary>
    Grid Heading(string? origin)
    {
        var line = new Grid { ColumnSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
        var quiet = Ui.Ink(Ui.Dark ? 0.72 : 0.61);
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var column = 1;
        if (!group.IsCapture && !ListsByName && (HoveredItem is Guid id && !lines.ContainsKey(id) || group.Items.Length == 1))
            line.Children.Add(new FileLabel(Title, 12, FontWeights.Medium, quiet));
        else
        {
            var title = Ui.Text(Title, 12, FontWeights.Medium, quiet);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(title);
        }
        void Part(UIElement part)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn((FrameworkElement)part, column++);
            line.Children.Add(part);
        }
        void Dot() => Part(new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 2, Height = 2, Fill = quiet, VerticalAlignment = VerticalAlignment.Center,
        });
        if (origin is not null)
        {
            Dot();
            var site = Ui.Text(origin, 12, FontWeights.Medium, quiet);
            site.TextTrimming = TextTrimming.CharacterEllipsis;
            site.MaxWidth = 130;
            Part(site);
        }
        Dot();
        Part(Ui.Text(Age, 12, FontWeights.Medium, quiet));
        return line;
    }

    /// <summary>The name of the item in focus, or else what the whole set is.</summary>
    string Title
    {
        get
        {
            var items = group.Items;
            // A file's line shows its own name, so the header above the lines stays put.
            ShelfItem? pointed = items.Cast<ShelfItem?>().FirstOrDefault(i => i!.Value.Kind != ShelfItem.Kinds.File && i.Value.Id == HoveredItem);
            ShelfItem? only = items.Length == 1 ? items[0] : null;
            if ((pointed ?? only) is ShelfItem one)
            {
                if (one.Title is string title) return title;
                if (!group.IsCapture) return Path.GetFileName(one.Url);
                return one.Kind == ShelfItem.Kinds.Video ? "Video" : "Screenshot";
            }
            if (items.Length == 2 && Grouper.SameFrame(items[0], items[1])) return "Before & After";
            if (!group.IsCapture) return $"{items.Length} files";
            var kinds = items.Select(i => i.Kind).ToHashSet();
            var noun = kinds.SetEquals([ShelfItem.Kinds.Image]) ? "screenshots" : kinds.SetEquals([ShelfItem.Kinds.Video]) ? "videos" : "items";
            return $"{items.Length} {noun}";
        }
    }

    /// <summary>How old the set is.</summary>
    string Age
    {
        get
        {
            var minutes = (int)(now - group.Newest).TotalMinutes;
            return minutes < 1 ? "now" : minutes < 60 ? $"{minutes} min" : minutes < 1440 ? $"{minutes / 60} hr" : minutes < 2880 ? "1 day" : $"{minutes / 1440} days";
        }
    }

    /// <summary>The one site or app the set, or the item pointed at, came from.</summary>
    string? Origin
    {
        get
        {
            var shown = group.Items.Where(i => i.Id == HoveredItem).ToList();
            if (shown.Count == 0) shown = [.. group.Items];
            var origins = shown.Select(i => i.SourceHost ?? (group.IsCapture ? i.SourceApp : null)).Where(o => o is not null).Distinct().ToList();
            return origins.Count == 1 ? origins[0] : null;
        }
    }

    // MARK: Finding what is under the pointer

    /// <summary>What stands for each shown item when the pointer is placed: a file's whole line, or a picture's cell.</summary>
    List<(ShelfItem Item, FrameworkElement View)> Placed()
    {
        var placed = new List<(ShelfItem, FrameworkElement)>();
        foreach (var item in group.Items)
        {
            if (lines.TryGetValue(item.Id, out var line) && line.Parent is not null) placed.Add((item, line));
            else if (cells.TryGetValue(item.Id, out var cell) && cell.Parent is not null) placed.Add((item, cell));
        }
        return placed;
    }

    /// <summary>
    /// The picture the pointer is on, or the nearest one when it is in a gap, beside a short row or
    /// in the margin under the pictures. Only above them, on the heading, is it on no picture, so
    /// what lights up is what a press would take.
    /// </summary>
    ShelfItem? ItemAt(Windows.Foundation.Point point)
    {
        var placed = Placed();
        var frames = placed.Select(p => Ui.Bounds(p.View, body)).ToList();
        return Cells.Cell(new Point(point.X, point.Y), frames, yUp: false) is int index ? placed[index].Item : null;
    }

    /// <summary>The frame of an item's cell, or of its line, as seen from <paramref name="from"/>, when it is on screen.</summary>
    public Rect? FrameOf(Guid id, UIElement from, bool line = false)
    {
        FrameworkElement? view = line ? (lines.TryGetValue(id, out var l) ? l : null) : (cells.TryGetValue(id, out var c) ? c : null);
        if (view is null || view.Parent is null || view.ActualWidth <= 0 || view.XamlRoot is null) return null;
        return Ui.Bounds(view, from);
    }

    /// <summary>The preview an item's cell or line shows now.</summary>
    public Made? Shown(Guid id) => (lines.TryGetValue(id, out var line) ? line.Cell : cells.GetValueOrDefault(id))?.Shown;

    // MARK: Hover

    void SetHover(RowHover next)
    {
        if (next == hover) return;
        var entered = !HoveringRow && next.Kind != HoverKind.Outside;
        var before = HoveredItem;
        hover = next;
        // A new background shows on a picture only while it is pointed at.
        if (HoveredItem != before) store.EndRestyling();
        // A pointer on the row may be about to drag it: get its pictures ready to hand out.
        if (entered) store.PrepareExports(group.Items);
        if (HoveredItem is Guid id && id != before && store.Item(id) is ShelfItem pointed) DragPreview.Face(pointed, store);
        Render();
    }

    void Pointed(PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch || !panel.HasPointer) return;
        UpdateHover(e.GetCurrentPoint(body).Position);
    }

    void UpdateHover(Windows.Foundation.Point point)
    {
        if (!panel.IsShown) return;
        panel.HoveredRow = this;
        if (panel.Scrolling) return;
        var hit = ItemAt(point);
        panel.Previewer.Point(hit);
        SetHover(hit is ShelfItem found ? RowHover.On(found.Id) : RowHover.Row);
    }

    /// <summary>After a scroll: where the pointer rests now is what it is on.</summary>
    public void UpdateHoverFromCursor()
    {
        if (panel.CursorIn(body) is { } point && point.X >= 0 && point.Y >= 0 && point.X < body.ActualWidth && point.Y < body.ActualHeight) UpdateHover(point);
        else Leave();
    }

    public void ClearHover()
    {
        panel.Previewer.StopPointing();
        // Windows takes it down only when it sees the pointer leave.
        if (tip is { IsOpen: true }) tip.IsOpen = false;
        SetHover(RowHover.Outside);
    }

    /// <summary>The picture the pointer is on now, if any.</summary>
    public Guid? PointedItemId => panel.CursorIn(body) is { } p && p.X >= 0 && p.Y >= 0 && p.X < body.ActualWidth && p.Y < body.ActualHeight ? ItemAt(p)?.Id : null;

    void Leave()
    {
        if (ReferenceEquals(panel.HoveredRow, this)) panel.HoveredRow = null;
    }

    /// <summary>The controls of the item pointed at, drawn on it. None while something is being dragged.</summary>
    void UpdateControls()
    {
        // While picking several, a click anywhere on a picture picks it.
        if (store.Dragging.Count != 0 || store.Selected.Count != 0 || HoveredItem is not Guid id || group.Items.All(i => i.Id != id)
            || FrameOf(id, body, lines.ContainsKey(id)) is not Rect found)
        {
            controls.Children.Clear();
            controlsKey = "";
            controlled = null;
            return;
        }
        var item = group.Items.First(i => i.Id == id);
        var isLine = lines.ContainsKey(id);
        // The same controls stay as they are, so a press on one is not lost to a redraw.
        var key = $"{id}|{Math.Round(found.Width)}x{Math.Round(found.Height)}|{item.Kind}|{item.PrivacyStep()}|{item.IsReadyPicture}|{item.CapturedArea is not null}";
        if (key != controlsKey || controls.Children.Count == 0)
        {
            controls.Children.Clear();
            controlsKey = key;
            var made = ItemControls.Make(item, store, new Windows.Foundation.Size(found.Width, found.Height), isLine, item.Kind != ShelfItem.Kinds.File,
                (found.X, body.ActualWidth - found.MaxX));
            controls.Children.Add(made);
            // In as the pointer comes onto the item, not again as one of its buttons changes.
            if (controlled != id) Animator.Run(0.12, t => made.Opacity = Ease.Out(t));
            controlled = id;
        }
        var view = controls.Children[0];
        Canvas.SetLeft(view, found.X);
        Canvas.SetTop(view, found.Y);
    }

    // MARK: Press and drag

    void Pressed(object sender, PointerRoutedEventArgs e)
    {
        panel.Previewer.StopPointing();
        var point = e.GetCurrentPoint(surface);
        if (!point.Properties.IsLeftButtonPressed) return;
        held = true;
        pressPoint = point.Position;
        var hit = ItemAt(point.Position);
        consumed = false;
        if (hit is ShelfItem picked && e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control))
        {
            store.ToggleSelection(picked.Id);
            consumed = true;
            pressed = [];
            return;
        }
        pressed = hit is ShelfItem found && store.Selected.Contains(found.Id) ? [.. store.Selection]
            : hit is ShelfItem one ? [one] : [.. group.Items];
    }

    void SurfaceTapped(object sender, TappedRoutedEventArgs e)
    {
        if (consumed)
        {
            consumed = false;
            return;
        }
        if (ItemAt(e.GetPosition(surface)) is not ShelfItem hit) return;
        // With one picked, a plain click picks more.
        if (store.Selected.Count != 0) store.ToggleSelection(hit.Id);
        else if (hit.Kind == ShelfItem.Kinds.Video) store.OnPreview?.Invoke(hit);
    }

    void SurfaceDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        var hit = ItemAt(e.GetPosition(surface));
        if (hit is ShelfItem { Kind: ShelfItem.Kinds.Video }) return;
        ShelfItem? target = hit ?? (pressed.Count > 0 ? pressed[0] : null);
        if (target is not ShelfItem first) return;
        onceUp = () => Notes.MarkerEditor.Open(store.Item(first.Id) ?? first, store);
        if (!held) LetGo();
    }

    /// <summary>True from a press on the pictures until the button is up.</summary>
    bool held;
    /// <summary>
    /// What a double-click opens. It comes with the second press, and the shelf takes the keyboard as
    /// the button goes up: a window opened before that would be left without it.
    /// </summary>
    Action? onceUp;

    void LetGo()
    {
        var open = onceUp;
        (held, onceUp) = (false, null);
        if (open is not null) App.Current!.Queue.TryEnqueue(() => open());
    }

    /// <summary>Right click: the menu, the way to do the same without dragging.</summary>
    void Menu(UIElement sender, ContextRequestedEventArgs e)
    {
        if (group.Items.Length == 0) return;
        var placed = e.TryGetPosition(surface, out var point);
        var hit = placed ? ItemAt(point) : null;
        e.Handled = true;
        ItemMenu.Show(hit is not ShelfItem one ? [.. group.Items] : store.Selected.Contains(one.Id) ? [.. store.Selection] : [one], store, surface, placed ? point : null);
    }

    async void Starting(UIElement sender, DragStartingEventArgs e)
    {
        Trail.Note($"[shelf] A drag starts with {pressed.Count} items");
        // A drop target can inspect the offer while Windows is still opening the
        // files. Advertise the format now, then supply only the verified files.
        e.Data.RequestedOperation = DataPackageOperation.Copy;
        e.AllowedOperations = DataPackageOperation.Copy;
        var ready = new TaskCompletionSource<List<IStorageItem>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        e.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var pending = request.GetDeferral();
            try
            {
                if (await ready.Task.ConfigureAwait(false) is { } files) request.SetData(files);
            }
            finally { pending.Complete(); }
        });
        var deferral = e.GetDeferral();
        try { ready.TrySetResult(await Begin(e)); }
        catch (Exception error)
        {
            Trail.Note($"[shelf] The drag could not start: {error.Message}");
            e.Cancel = true;
            store.Show("Not ready yet. Try again in a moment.");
        }
        finally
        {
            ready.TrySetResult(null);
            deferral.Complete();
        }
    }

    /// <summary>Hands the files to the drag: the dressed-up picture when there is one, with a preview for each.</summary>
    async Task<List<IStorageItem>?> Begin(DragStartingEventArgs e)
    {
        if (pressed.Count == 0)
        {
            e.Cancel = true;
            return null;
        }
        // Let the background renderer finish. Never block the window making a second copy.
        var requested = pressed;
        await store.WaitForExports(requested);
        var handed = new List<(ShelfItem Item, string File)>();
        foreach (var entry in requested)
            if (store.Item(entry.Id) is ShelfItem item && store.FileFor(item) is string file) handed.Add((item, file));
        var files = new List<IStorageItem>();
        foreach (var (_, file) in handed) files.Add(await StorageFile.GetFileFromPathAsync(file));
        var held = await DragPreview.Lift(handed.Select(h => h.Item).ToList(), this, store, pressPoint);
        // An edit, new privacy cover or removal while Windows opened the files invalidates the drag.
        if (pressed != requested || handed.Count != requested.Count || handed.Any(h => store.FileFor(h.Item) != h.File))
        {
            store.Show("Not ready yet. Try again in a moment.");
            e.Cancel = true;
            return null;
        }
        pressed = handed.Select(h => h.Item).ToList();
        lifts = held;
        if (DragPreview.Held(lifts) is { } picture) e.DragUI.SetContentFromSoftwareBitmap(picture.Image, picture.Anchor);
        store.Dragging = pressed.Select(i => i.Id).ToHashSet();
        return files;
    }

    void Dropped(UIElement sender, DropCompletedEventArgs e)
    {
        Trail.Note($"[shelf] The drag ended: {e.DropResult}");
        store.Dragging = new HashSet<Guid>();
        var dragged = pressed;
        pressed = [];
        ClearHover();
        Platform.Native.GetCursorPos(out var at);
        var spot = new Point(at.X, at.Y);
        // A drop that nothing accepted is no use.
        if (e.DropResult == DataPackageOperation.None)
        {
            DragPreview.Return(lifts, dragged.Take(lifts.Count).Select(i => panel.PlaceOf(i.Id)).ToList(), spot);
            return;
        }
        // A drop back onto the shelf is not a use.
        if (panel.ContainsCursor()) return;
        Setting.Set(dragged.Count > 1 ? Setting.DraggedSet : Setting.DraggedOne, true);
        var ids = dragged.Select(i => i.Id).ToHashSet();
        store.Selected = store.Selected.Where(id => !ids.Contains(id)).ToList();
        store.DidDragOut(dragged, Capture.WindowProbe.AppAt(spot));
    }

    public Rect? CellFrameInSurface(Guid id) => FrameOf(id, surface);

    internal const double FallbackSize = 52;
}
