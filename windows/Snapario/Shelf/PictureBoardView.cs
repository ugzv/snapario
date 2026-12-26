using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Snapario.Core;
using Snapario.Platform;
using Windows.Graphics;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Snapario.Shelf;

/// <summary>Pictures put side by side, stacked, in a grid, wiped over one another or compared for changes: one picture to save to the shelf.</summary>
sealed class PictureBoardView
{
    readonly ShelfStore store;
    readonly Window window;
    List<Guid> ids;
    PictureBoard.Modes mode;
    int gap = 24;
    PictureBoard.Papers paper = PictureBoard.Papers.Dark;
    double divider = 0.5;
    PictureBoard.Request? rendered;
    PictureBoard.Result? result;
    bool saving, failed;
    CancellationTokenSource? work;

    readonly Grid area = new();
    readonly Grid bar = new() { ColumnSpacing = 12 };
    /// <summary>Lies unseen over the picture, so the arrow keys and a screen reader can move the line too.</summary>
    Slider? slider;
    readonly SelectorBar modes = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly Grid root = new() { Padding = new Thickness(20), RowSpacing = 16 };
    Grid? holder;
    Image? whole;
    Grid? before;
    Grid? handle;
    ImageSourceHolder? pictures;

    /// <summary>The two bitmaps the wipe draws, so they are made once for each render.</summary>
    sealed record ImageSourceHolder(ImageSource Whole, ImageSource? Before, double Aspect);

    public static void Open(IReadOnlyList<ShelfItem> items, ShelfStore store, bool compare)
    {
        if (!PictureBoard.Available(items)) return;
        _ = new PictureBoardView(store, items.Select(i => i.Id).ToList(), compare ? PictureBoard.Modes.Wipe : PictureBoard.Modes.Row);
    }

    PictureBoardView(ShelfStore store, List<Guid> ids, PictureBoard.Modes mode)
    {
        this.store = store;
        this.ids = ids;
        this.mode = mode;
        window = new Window { Title = "Compare & Combine" };

        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var style in Enum.GetValues<PictureBoard.Modes>())
        {
            if (ids.Count != 2 && style is PictureBoard.Modes.Wipe or PictureBoard.Modes.Changes) continue;
            modes.Items.Add(new SelectorBarItem { Text = style.RawValue(), Tag = style, IsSelected = style == mode });
        }
        modes.SelectionChanged += (sender, _) =>
        {
            if (sender.SelectedItem?.Tag is PictureBoard.Modes picked && picked != this.mode) { this.mode = picked; Changed(); }
        };
        Grid.SetRow(area, 1);
        Grid.SetRow(bar, 2);
        root.Children.Add(modes);
        root.Children.Add(area);
        root.Children.Add(bar);
        area.SizeChanged += (_, _) => Fit();
        window.Content = root;
        Chrome.ApplyTheme(window);
        window.Closed += (_, _) => work?.Cancel();

        var screen = Screen.UnderPointer() ?? Screen.All()[0];
        double width = Math.Min(940 * screen.Scale, screen.WorkArea.Width), height = Math.Min(680 * screen.Scale, screen.WorkArea.Height);
        window.Place(new Rect(screen.WorkArea.MidX - width / 2, screen.WorkArea.MidY - height / 2, width, height));
        window.Activate();
        Chrome.MakeRoom(window);
        // The app lives in the tray, so Windows may not bring a new window to the front by itself.
        Native.SetForegroundWindow(window.Handle());
        Changed();
    }

    PictureBoard.Request? Request()
    {
        var items = ids.Select(store.Item).ToList();
        if (items.Any(i => i is null)) return null;
        var found = items.Select(i => i!.Value).ToList();
        if (!PictureBoard.Available(found)) return null;
        return new PictureBoard.Request(found, mode, gap, paper);
    }

    /// <summary>Something that shows or asks for a new picture changed.</summary>
    void Changed()
    {
        work?.Cancel();
        result = null;
        rendered = null;
        pictures = null;
        ShowBar();
        ShowArea();
        if (Request() is not { } current) return;
        var cancel = work = new CancellationTokenSource();
        _ = Render(current, cancel);
    }

    async Task Render(PictureBoard.Request current, CancellationTokenSource cancel)
    {
        PictureBoard.Result? value;
        try { value = await Task.Run(() => PictureBoard.Render(current, cancel.Token), cancel.Token); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested || Request() is not { } now || !now.Equals(current)) return;
        result = value;
        rendered = current;
        if (value is not null)
            pictures = new ImageSourceHolder(Bitmaps.From(value.Image), value.Before is null ? null : Bitmaps.From(value.Before), value.Image.Width / (double)Math.Max(value.Image.Height, 1));
        ShowBar();
        ShowArea();
    }

    static StackPanel Message(Glyph glyph, string title, string? detail = null)
    {
        var panel = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 };
        panel.Children.Add(Ui.Icon(glyph, 32, Ui.Ink(0.5)));
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        if (detail is not null)
            panel.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Ui.Ink(0.6) });
        return panel;
    }

    void ShowArea()
    {
        area.Children.Clear();
        holder = null;
        slider = null;
        if (Request() is null)
            area.Children.Add(Message(Glyph.Picture, "Pictures unavailable",
                "Give it a moment, or select them again on the shelf."));
        else if (rendered is null)
            area.Children.Add(new ProgressRing { IsActive = true, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        else if (rendered is { } made && result is not null && pictures is not null)
            Picture(made.Items, pictures);
        else
            area.Children.Add(Message(Glyph.Picture, "Couldn’t read a picture"));
    }

    void Picture(IReadOnlyList<ShelfItem> shownItems, ImageSourceHolder images)
    {
        whole = new Image { Source = images.Whole, Stretch = Stretch.Fill };
        // As a print: a small corner and a soft shadow, as in the editor, so a white one keeps its edge.
        holder = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(8), Shadow = new ThemeShadow(), Translation = new(0, 0, 16),
        };
        holder.Children.Add(whole);
        if (images.Before is not null)
        {
            // The names go by when the pictures were taken, whichever is on the left. Each is on its
            // own picture, so the line wipes it away with it.
            var olderFirst = shownItems[0].CreatedAt <= shownItems[1].CreatedAt;
            holder.Children.Add(Tag(olderFirst ? "After" : "Before", HorizontalAlignment.Right));
            before = new Grid();
            before.Children.Add(new Image { Source = images.Before, Stretch = Stretch.Fill });
            before.Children.Add(Tag(olderFirst ? "Before" : "After", HorizontalAlignment.Left));
            handle = new Grid { Width = 30, HorizontalAlignment = HorizontalAlignment.Left };
            handle.Children.Add(new Border { Background = Brand.OrangeBrush(), Width = 2, HorizontalAlignment = HorizontalAlignment.Center });
            var knob = new Border
            {
                Background = Brand.OrangeBrush(), CornerRadius = new CornerRadius(15), Height = 30,
                BorderBrush = Ui.White(), BorderThickness = new Thickness(1.5), Shadow = new ThemeShadow(), Translation = new(0, 0, 8),
                Child = Ui.Icon(Glyph.Sideways, 16, Ui.White()), VerticalAlignment = VerticalAlignment.Center,
            };
            handle.Children.Add(knob);
            slider = new Slider { Minimum = 0, Maximum = 1, StepFrequency = 0.01, SmallChange = 0.02, LargeChange = 0.1, Value = divider, Opacity = 0, IsHitTestVisible = false };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, "Before and after");
            slider.ValueChanged += (_, e) =>
            {
                divider = e.NewValue;
                Wipe();
            };
            slider.GotFocus += (s, _) => knob.BorderThickness = new Thickness(((Slider)s).FocusState == FocusState.Keyboard ? 3 : 1.5);
            slider.LostFocus += (_, _) => knob.BorderThickness = new Thickness(1.5);
            // Someone going through the modes with the keyboard stays there.
            slider.Loaded += (s, _) =>
            {
                if (FocusManager.GetFocusedElement(root.XamlRoot) is not SelectorBarItem { FocusState: FocusState.Keyboard })
                    ((Slider)s).Focus(FocusState.Programmatic);
            };
            holder.Children.Add(before);
            holder.Children.Add(handle);
            holder.Children.Add(slider);
            holder.Background = Ui.Black(0.001);
            holder.PointerPressed += (s, e) => { holder!.CapturePointer(e.Pointer); slider?.Focus(FocusState.Pointer); Drag(e); };
            holder.PointerMoved += (s, e) => { if (e.GetCurrentPoint(holder).Properties.IsLeftButtonPressed) Drag(e); };
            holder.PointerReleased += (s, e) => holder!.ReleasePointerCapture(e.Pointer);
        }
        area.Children.Add(holder);
        Fit();
    }

    /// <summary>A word in a lower corner of a picture, dark so it reads on any of them.</summary>
    static Border Tag(string name, HorizontalAlignment side) => new()
    {
        Background = Ui.Black(0.66), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(12),
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom,
        Child = Ui.Text(name, 14, FontWeights.SemiBold, Ui.White()),
    };

    void Drag(PointerRoutedEventArgs e)
    {
        if (holder is null) return;
        divider = Math.Clamp(e.GetCurrentPoint(holder).Position.X / Math.Max(1, holder.ActualWidth), 0, 1);
        Wipe();
        if (slider is not null) slider.Value = divider;
    }

    /// <summary>The picture fits the room, whole, with a margin of 18.</summary>
    void Fit()
    {
        if (holder is null || pictures is null) return;
        var room = new Windows.Foundation.Size(Math.Max(area.ActualWidth - 36, 1), Math.Max(area.ActualHeight - 36, 1));
        var width = Math.Min(room.Width, room.Height * pictures.Aspect);
        holder.Width = Math.Max(width, 1);
        holder.Height = Math.Max(width / pictures.Aspect, 1);
        Wipe();
    }

    /// <summary>The first picture shows left of the divider, which is drawn where the two meet.</summary>
    void Wipe()
    {
        if (holder is null || before is null || handle is null) return;
        var x = divider * holder.Width;
        before.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, x, holder.Height) };
        handle.Translation = new((float)(x - handle.Width / 2), 0, 0);
    }

    // MARK: The controls under the picture

    void ShowBar()
    {
        bar.Children.Clear();
        bar.ColumnDefinitions.Clear();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var current = Request();
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        if (mode == PictureBoard.Modes.Changes)
        {
            left.Children.Add(Ui.Icon(Glyph.Dot, 12, Brand.OrangeBrush()));
            if (rendered is not null && result?.Changes is int count)
                left.Children.Add(new TextBlock
                {
                    Text = count == 0 ? "They look the same" : "What changed is orange",
                    VerticalAlignment = VerticalAlignment.Center,
                });
        }
        else if (mode != PictureBoard.Modes.Wipe)
        {
            var spacing = new ComboBox();
            foreach (var (name, value) in new[] { ("None", 0), ("Small", 12), ("Medium", 24), ("Large", 48) })
                spacing.Items.Add(new ComboBoxItem { Content = $"Spacing: {name}", Tag = value, IsSelected = value == gap });
            spacing.SelectionChanged += (_, _) =>
            {
                if (spacing.SelectedItem is ComboBoxItem { Tag: int picked } && picked != gap) { gap = picked; Changed(); }
            };
            var canvas = new ComboBox();
            foreach (var style in Enum.GetValues<PictureBoard.Papers>())
                canvas.Items.Add(new ComboBoxItem { Content = $"Background: {style.RawValue()}", Tag = style, IsSelected = style == paper });
            canvas.SelectionChanged += (_, _) =>
            {
                if (canvas.SelectedItem is ComboBoxItem { Tag: PictureBoard.Papers picked } && picked != paper) { paper = picked; Changed(); }
            };
            left.Children.Add(spacing);
            left.Children.Add(canvas);
        }
        var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        end.Children.Add(Chrome.Quiet(Ui.Labelled(Glyph.Swap, ids.Count == 2 ? "Swap" : "Reverse"), () =>
        {
            ids.Reverse();
            Changed();
        }));
        if (mode != PictureBoard.Modes.Wipe)
        {
            var save = Chrome.Primary("Save to Shelf", () => { if (current is { } c && result is { } r) Save(r, c); });
            save.IsEnabled = result is not null && rendered is not null && current is not null;
            Chrome.Refresh(save);
            end.Children.Add(save);
        }
        Grid.SetColumn(end, 1);
        bar.Children.Add(left);
        bar.Children.Add(end);
        // Nothing can be changed, or saved twice, while it is being saved.
        modes.IsEnabled = !saving;
        if (saving)
        {
            foreach (var control in left.Children.Concat(end.Children).OfType<Control>())
            {
                control.IsEnabled = false;
                if (control is Button button) Chrome.Refresh(button);
            }
        }
        if (failed)
        {
            failed = false;
            _ = Explain();
        }
    }

    async Task Explain()
    {
        var dialog = new ContentDialog
        {
            Title = "Couldn’t save this picture",
            Content = "Try again, or select them again on the shelf.",
            CloseButtonText = "OK",
            XamlRoot = root.XamlRoot,
        };
        await dialog.ShowAsync();
    }

    void Save(PictureBoard.Result made, PictureBoard.Request snapshot)
    {
        if (saving) return;
        saving = true;
        ShowBar();
        _ = Keep(made, snapshot);
    }

    async Task Keep(PictureBoard.Result made, PictureBoard.Request snapshot)
    {
        var data = await Task.Run(() => made.Image.Encoded(ImageFormat.Png) is { } png ? Density.Tagged(png, made.PerMetre) : null);
        saving = false;
        var name = mode == PictureBoard.Modes.Changes ? "Changes" : "Combined";
        if (!(Request() is { } now && now.Equals(snapshot)) || store.Disk.Keep(data, made.Image.Width, made.Image.Height, name) is not ShelfItem kept)
        {
            failed = true;
            ShowBar();
            return;
        }
        kept.Guarded = snapshot.Items.Any(i => i.KeepsWordsIn);
        kept.Title = name;
        kept.SetID = Guid.NewGuid();
        store.Add(kept);
        store.Selected = [];
        window.Close();
    }
}
