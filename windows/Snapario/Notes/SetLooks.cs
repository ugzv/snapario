using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Snapario.Platform;
using Windows.System;
using static Snapario.Platform.Native;
using Tools = Snapario.Notes.MarkupModel.Tools;

namespace Snapario.Notes;

/// <summary>
/// One background for several pictures. Nothing changes on the shelf until it is applied. One
/// picture gets the editor instead, where its background can be changed along with the rest.
/// </summary>
sealed class SetLooks : Window
{
    static readonly List<SetLooks> open = [];
    /// <summary>True while one of these windows is open.</summary>
    public static bool HasOpen => open.Count > 0;

    readonly ShelfStore store;
    readonly Guid[] ids;
    CaptureFrame draft;
    PixelImage? thumbnail;
    readonly LookRow looks;
    readonly List<Dressed> shown = [];
    bool applying;

    /// <summary>Opens the window for these pictures, or the editor for one.</summary>
    public static void Open(IReadOnlyList<ShelfItem> items, ShelfStore store)
    {
        if (items.Count == 0) return;
        if (items.Count == 1)
        {
            MarkerEditor.Open(store.Item(items[0].Id) ?? items[0], store, Tools.Background);
            return;
        }
        open.Add(new SetLooks(store, items));
    }

    SetLooks(ShelfStore store, IReadOnlyList<ShelfItem> items)
    {
        this.store = store;
        ids = items.Select(i => i.Id).ToArray();
        draft = items[0].Frame ?? new CaptureFrame();
        Title = $"Background for {items.Count} Pictures";

        // Two or four share two columns. Three, and more than four, go three across, so a set of
        // three is all in view. A few pictures sit in the middle of the room, not at its top.
        var grid = new AdaptiveGrid(ids.Length == 3 || ids.Length > 4 ? 240 : 360, 230, 18) { Margin = new Thickness(20), VerticalAlignment = VerticalAlignment.Center };
        foreach (var id in ids)
        {
            if (store.Item(id) is not { } item) continue;
            var dressed = new Dressed(store, item);
            shown.Add(dressed);
            grid.Children.Add(dressed);
        }
        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        looks = new LookRow(() => draft, frame => { draft = frame; Refresh(); }, () => thumbnail);

        var cancel = Chrome.Quiet("Cancel", () => Close());
        var apply = Chrome.Primary("Apply to All", Apply);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(apply, "applyStyle");
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(20, 0, 20, 0),
            Children = { cancel, apply },
        };

        var root = new Grid { RowSpacing = 16, Padding = new Thickness(0, 0, 0, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Chrome.Wash(root);
        Grid.SetRow(scroll, 0);
        Grid.SetRow(looks, 1);
        Grid.SetRow(buttons, 2);
        root.Children.Add(scroll);
        root.Children.Add(looks);
        root.Children.Add(buttons);
        // Escape cancels and Enter applies, as the buttons do, unless Tab has gone to one of them.
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { e.Handled = true; Close(); }
            else if (e.Key == VirtualKey.Enter && e.OriginalSource is not Microsoft.UI.Xaml.Controls.TextBox && !Chrome.IsOnButton(root.XamlRoot)) { e.Handled = true; Apply(); }
        };
        Content = root;
        Chrome.ApplyTheme(this, backdrop: true);

        Closed += (_, _) => open.Remove(this);
        Place();
        Refresh();
        Activate();
        Chrome.MakeRoom(this);
        SetForegroundWindow(this.Handle());
        _ = LoadThumbnail();
    }

    async Task LoadThumbnail()
    {
        if (store.Item(ids[0])?.Url is not { } url) return;
        thumbnail = await Task.Run(() => Upright.Image(url, 320));
        Refresh();
    }

    /// <summary>Shows the draft on every picture and in the row.</summary>
    void Refresh()
    {
        foreach (var picture in shown) picture.Show(draft);
        looks.Update();
    }

    void Apply()
    {
        if (applying) return;
        applying = true;
        if (store.ApplyStyle(draft, ids))
        {
            Close();
            return;
        }
        applying = false;
        _ = NoteViews.Alert(looks, "Backgrounds", "Couldn’t change the background. Select the pictures again on the shelf.");
    }

    void Place()
    {
        var screen = Screen.UnderPointer() ?? Screen.All().FirstOrDefault();
        if (screen is null) return;
        var work = screen.WorkArea;
        AppWindow.Move(new Windows.Graphics.PointInt32((int)work.X + 80, (int)work.Y + 80));
        double w = Math.Min(920 * screen.Scale, work.Width - 40), h = Math.Min(640 * screen.Scale, work.Height - 80);
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32((int)w, (int)h));
        var outer = AppWindow.Size;
        AppWindow.Move(new Windows.Graphics.PointInt32(
            (int)(work.X + Math.Max((work.Width - outer.Width) / 2, 0)), (int)(work.Y + Math.Max((work.Height - outer.Height) / 2, 0))));
    }
}

/// <summary>One picture as it will look, notes and hidden parts included.</summary>
sealed class Dressed : Grid
{
    readonly ShelfStore store;
    readonly ShelfItem item;
    readonly Microsoft.UI.Xaml.Controls.Image image = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) };
    readonly ProgressRing waiting = new() { Width = 24, Height = 24, IsActive = true };
    int version;
    /// <summary>Only one picture at a time, even when a slider changes the whole grid.</summary>
    static readonly SemaphoreSlim one = new(1);

    public Dressed(ShelfStore store, ShelfItem item)
    {
        (this.store, this.item) = (store, item);
        Height = 230;
        Children.Add(waiting);
        Children.Add(image);
    }

    /// <summary>Draws the picture on this background, a moment after the last change.</summary>
    public async void Show(CaptureFrame draft)
    {
        var wanted = item;
        wanted.Frame = draft.Applying(item.Frame);
        var mine = ++version;
        try { await Task.Delay(65); }
        catch (TaskCanceledException) { return; }
        if (mine != version) return;
        var options = await store.Exports.Presentation(wanted);
        await one.WaitAsync();
        PixelImage? made;
        try
        {
            if (mine != version) return;
            // No more pixels than the tile shows, so it keeps up with a slider.
            var pixels = (int)(Math.Max(ActualWidth, 480) * (XamlRoot?.RasterizationScale ?? 2));
            made = await Task.Run(() => Annotator.Render(wanted, options, longSide: pixels)?.Image);
        }
        finally { one.Release(); }
        if (mine != version) return;
        image.Source = NoteViews.ToBitmap(made);
        waiting.IsActive = false;
        waiting.Visibility = Visibility.Collapsed;
    }
}

/// <summary>Lays children out as many to a row as fit, each at least <c>minimum</c> wide and all as wide as the room allows.</summary>
sealed class AdaptiveGrid(double minimum, double height, double spacing) : Panel
{
    int Columns(double width) => Math.Max(1, (int)Math.Floor((width + spacing) / (minimum + spacing)));

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        var width = double.IsInfinity(available.Width) ? minimum : available.Width;
        var columns = Columns(width);
        var cell = (width - (columns - 1) * spacing) / columns;
        foreach (var child in Children) child.Measure(new Windows.Foundation.Size(cell, height));
        var rows = (int)Math.Ceiling(Children.Count / (double)columns);
        return new Windows.Foundation.Size(width, Math.Max(rows * height + (rows - 1) * spacing, 0));
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        var columns = Columns(final.Width);
        var cell = (final.Width - (columns - 1) * spacing) / columns;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Windows.Foundation.Rect(i % columns * (cell + spacing), i / columns * (height + spacing), cell, height));
        }
        return final;
    }
}
