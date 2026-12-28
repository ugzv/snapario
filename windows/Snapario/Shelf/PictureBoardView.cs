using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Snapario.Notes;
using Snapario.Platform;
using Windows.System;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Snapario.Shelf;

/// <summary>
/// Several pictures as one, on a background, just as it will be shared: beside each other, or two
/// of them compared. It has the editor's layout, so what was learned there works here too.
/// </summary>
sealed class PictureBoardView
{
    readonly ShelfStore store;
    readonly Window window;
    readonly List<Guid> ids;
    PictureBoard.Modes mode;
    /// <summary>Nothing to say in a caption: the pictures may come from anywhere.</summary>
    CaptureFrame look = new(CaptureFrame.Backgrounds.Adaptive) { Footer = false };
    double divider = 0.5;
    /// <summary>The pictures put together, not on a background yet.</summary>
    Board? board;
    /// <summary>What is on screen: the board on its background.</summary>
    Stage? stage;
    bool saving;
    CancellationTokenSource? work;
    int drawing;

    sealed record Board(PictureBoard.Request Request, PictureBoard.Result? Result, PixelImage? Small);

    /// <param name="Place">Where on it the pictures are, in shares from the top left.</param>
    sealed record Stage(PictureBoard.Modes Mode, double Aspect, Rect Place);

    readonly Grid root = new() { Padding = new Thickness(18, 8, 18, 18), RowSpacing = 14 };
    readonly Grid area = new() { MinHeight = 120 };
    readonly Button swap, copy;
    readonly TextBlock same = new() { Text = "They look the same.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    readonly LookRow looks;
    readonly List<LayoutButton> layouts = [];
    readonly Border plate = new()
    {
        CornerRadius = new CornerRadius(Fluent.Corner), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Center,
        BorderThickness = new Thickness(1), Shadow = new ThemeShadow(), Translation = new(0, 0, 12),
    };
    readonly Border divide = new() { Width = 1, Height = 26, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };

    // The picture. As a print: a small corner and a soft shadow, as in the editor, so a white one keeps its edge.
    readonly Grid print = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        CornerRadius = new CornerRadius(8), Shadow = new ThemeShadow(), Translation = new(0, 0, 16),
    };
    readonly Image whole = new() { Stretch = Stretch.Fill };
    /// <summary>Lies on the compared pictures: the first one, up to a line to drag.</summary>
    readonly Grid over = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Background = Ui.Black(0.001) };
    readonly Grid before = new();
    readonly Image first = new() { Stretch = Stretch.Fill };
    readonly TextBlock left = Name(), right = Name();
    readonly Grid handle = new() { Width = 30, HorizontalAlignment = HorizontalAlignment.Left };
    /// <summary>Lies unseen over the picture, so the arrow keys and a screen reader can move the line too.</summary>
    readonly Slider slider;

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

        swap = Chrome.Quiet("", () => { ids.Reverse(); Changed(); });
        AutomationProperties.SetAutomationId(swap, "boardSwap");
        copy = Chrome.Primary("Copy & Close", Save);
        AutomationProperties.SetAutomationId(copy, "boardCopy");
        ToolTipService.SetToolTip(copy, "Ctrl+Enter");
        copy.HorizontalAlignment = HorizontalAlignment.Right;
        swap.HorizontalAlignment = HorizontalAlignment.Left;
        var actions = new Grid { Children = { swap, same, copy } };

        looks = new LookRow(() => look, frame =>
        {
            var corners = look.Rounding != frame.Rounding;
            look = frame;
            looks!.Update();
            // Each picture has round corners of its own, so those are made again with the pictures.
            if (corners) Changed(); else _ = Dress(pause: true);
        }, () => board?.Small);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        if (ids.Count == 2)
        {
            row.Children.Add(Layout(PictureBoard.Modes.Wipe, Glyph.Compare));
            row.Children.Add(Layout(PictureBoard.Modes.Changes, Glyph.Changes));
            row.Children.Add(divide);
        }
        row.Children.Add(Layout(PictureBoard.Modes.Row, Glyph.Row));
        row.Children.Add(Layout(PictureBoard.Modes.Column, Glyph.Column));
        // Two in a grid are two side by side.
        if (ids.Count > 2) row.Children.Add(Layout(PictureBoard.Modes.Grid, Glyph.Grid));
        plate.Child = row;

        slider = new Slider { Minimum = 0, Maximum = 1, StepFrequency = 0.01, SmallChange = 0.02, LargeChange = 0.1, Value = divider, Opacity = 0, IsHitTestVisible = false, IsThumbToolTipEnabled = false };
        AutomationProperties.SetName(slider, "Before and after");
        AutomationProperties.SetAutomationId(slider, "boardSlider");
        BuildSlider();
        print.Children.Add(whole);
        print.Children.Add(over);

        for (var i = 0; i < 4; i++)
            root.RowDefinitions.Add(new RowDefinition { Height = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        foreach (var (view, at) in new (FrameworkElement, int)[] { (actions, 0), (area, 1), (looks, 2), (plate, 3) })
        {
            Grid.SetRow(view, at);
            root.Children.Add(view);
        }
        area.SizeChanged += (_, _) =>
        {
            Fit();
            _ = Dress(pause: true);
        };
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter || !Chrome.CtrlHeld) return;
            e.Handled = true;
            Save();
        };
        root.Loaded += (_, _) => Paint();
        root.ActualThemeChanged += (_, _) => Paint();
        window.Content = root;
        Chrome.ApplyTheme(window);
        window.Closed += (_, _) =>
        {
            work?.Cancel();
            drawing++;
        };

        var screen = Screen.UnderPointer() ?? Screen.All()[0];
        double width = Math.Min(940 * screen.Scale, screen.WorkArea.Width), height = Math.Min(720 * screen.Scale, screen.WorkArea.Height);
        window.Place(new Rect(screen.WorkArea.MidX - width / 2, screen.WorkArea.MidY - height / 2, width, height));
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            // Room for the ways to put them together, and a picture above them.
            presenter.PreferredMinimumWidth = (int)Math.Min(440 * screen.Scale, screen.WorkArea.Width);
            presenter.PreferredMinimumHeight = (int)Math.Min(440 * screen.Scale, screen.WorkArea.Height);
        }
        window.Activate();
        Chrome.MakeRoom(window);
        // The app lives in the tray, so Windows may not bring a new window to the front by itself.
        Native.SetForegroundWindow(window.Handle());
        Changed();
    }

    LayoutButton Layout(PictureBoard.Modes way, Glyph glyph)
    {
        var button = new LayoutButton(way.RawValue(), glyph, () => mode == way);
        button.Click += (_, _) =>
        {
            if (mode == way) return;
            mode = way;
            Changed();
        };
        layouts.Add(button);
        return button;
    }

    void Paint()
    {
        var dark = root.ActualTheme == ElementTheme.Dark;
        plate.Background = Fluent.Raised(dark);
        plate.BorderBrush = Fluent.Edge(dark);
        divide.Background = Chrome.Ink(root, 0.12);
        same.Foreground = Chrome.Ink(root, 0.77);
    }

    // MARK: Making the picture

    PictureBoard.Request? Request()
    {
        var items = ids.Select(store.Item).OfType<ShelfItem>().ToList();
        return items.Count == ids.Count && PictureBoard.Available(items) ? new(items, mode, look.Rounding) : null;
    }

    /// <summary>The pictures or how they are put together changed.</summary>
    void Changed()
    {
        work?.Cancel();
        Update();
        if (Request() is not { } current)
        {
            board = null;
            Show(Message("Pictures unavailable", "Give it a moment, or select them again on the shelf."));
            return;
        }
        if (stage?.Mode != mode) Show(new ProgressRing { IsActive = true, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        _ = Render(current, work = new CancellationTokenSource());
    }

    async Task Render(PictureBoard.Request current, CancellationTokenSource cancel)
    {
        Board made;
        try
        {
            made = await Task.Run(() =>
            {
                var result = PictureBoard.Render(current, cancel.Token);
                var sample = result?.Colors ?? result?.Image;
                return new Board(current, result, sample?.Scaled(Math.Min(1, 480.0 / Math.Max(sample.Width, sample.Height))));
            }, cancel.Token);
        }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested) return;
        board = made;
        Update();
        looks.Update();
        if (made.Result is null) Show(Message("Couldn’t read a picture"));
        else await Dress();
    }

    /// <summary>The board as the shelf will have it, to be drawn the way everything on the shelf is.</summary>
    ShelfItem Dressed(PictureBoard.Result result)
    {
        var item = new ShelfItem("", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now, pixelWidth: result.Image.Width, pixelHeight: result.Image.Height);
        // Each picture's corners are rounded already.
        item.Frame = look with { Rounding = null };
        return item;
    }

    /// <summary>Puts the board on its background. With <paramref name="pause"/> a moment after the last change, to keep up with a slider.</summary>
    async Task Dress(bool pause = false)
    {
        var mine = ++drawing;
        if (pause) await Task.Delay(65);
        // One that is being saved is about to close, and is not drawn or focused again on its way out.
        if (mine != drawing || saving || board is not { Result: { } result } on || area.ActualWidth <= 0) return;
        var item = Dressed(result);
        var pixels = (int)(Math.Max(area.ActualWidth, area.ActualHeight) * (root.XamlRoot?.RasterizationScale ?? 1));
        var options = await store.Exports.Presentation(item);
        var made = await Task.Run(() => Annotator.Stage(item, options, pixels, result.Image, result.Colors));
        if (mine != drawing || saving || made is not var (image, place)) return;
        stage = new Stage(on.Request.Mode, image.Width / (double)Math.Max(image.Height, 1), place);
        whole.Source = Bitmaps.From(image);
        var wipes = result.Before is not null;
        if (result.Before is { } picture)
        {
            first.Source = Bitmaps.From(picture);
            (left.Text, right.Text) = Names();
        }
        over.Visibility = wipes ? Visibility.Visible : Visibility.Collapsed;
        Show(print);
        Fit();
        // Someone going through the layouts with the keyboard stays there.
        if (wipes && !Chrome.IsOnButton(root.XamlRoot) && FocusManager.GetFocusedElement(root.XamlRoot) is not Slider) slider.Focus(FocusState.Programmatic);
    }

    /// <summary>The names go by when the pictures were taken, whichever is on the left.</summary>
    (string Left, string Right) Names()
    {
        var taken = ids.Select(store.Item).OfType<ShelfItem>().Select(i => i.CreatedAt).ToList();
        return taken.Count < 2 || taken[0] <= taken[1] ? ("Before", "After") : ("After", "Before");
    }

    // MARK: Showing it

    void Update()
    {
        foreach (var button in layouts) button.Update();
        var word = ids.Count == 2 ? "Swap" : "Reverse";
        swap.Content = Ui.Labelled(mode == PictureBoard.Modes.Column ? Glyph.SwapUp : Glyph.Swap, word);
        AutomationProperties.SetName(swap, word);
        copy.IsEnabled = !saving && board?.Result is not null && Request() is { } now && now.Equals(board.Request);
        swap.IsEnabled = looks.IsHitTestVisible = plate.IsHitTestVisible = !saving;
        Chrome.Refresh(swap);
        Chrome.Refresh(copy);
        // Any change shows by itself.
        same.Visibility = mode == PictureBoard.Modes.Changes && board?.Result?.Changes == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Show(UIElement view)
    {
        if (area.Children.Count == 1 && area.Children[0] == view) return;
        area.Children.Clear();
        area.Children.Add(view);
    }

    static StackPanel Message(string title, string? detail = null)
    {
        var panel = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380 };
        panel.Children.Add(Ui.Icon(Glyph.Picture, 32, Ui.Ink(0.5)));
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        if (detail is not null)
            panel.Children.Add(new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Ui.Ink(0.6) });
        return panel;
    }

    /// <summary>The picture fits the room, whole, with a margin for its shadow.</summary>
    void Fit()
    {
        if (stage is null) return;
        double roomWidth = Math.Max(area.ActualWidth - 24, 1), roomHeight = Math.Max(area.ActualHeight - 24, 1);
        print.Width = Math.Max(Math.Min(roomWidth, roomHeight * stage.Aspect), 1);
        print.Height = Math.Max(print.Width / stage.Aspect, 1);
        over.Margin = new Thickness(stage.Place.MinX * print.Width, stage.Place.MinY * print.Height, 0, 0);
        over.Width = stage.Place.Width * print.Width;
        over.Height = stage.Place.Height * print.Height;
        Wipe();
    }

    // MARK: The slider

    static TextBlock Name() => Ui.Text("", PictureBoard.TagSize, FontWeights.SemiBold, Ui.White());

    /// <summary>A word in a lower corner of a picture, dark so it reads on any of them.</summary>
    static Border Tag(TextBlock name, HorizontalAlignment side) => new()
    {
        Background = Ui.Black(0.66), CornerRadius = new CornerRadius(PictureBoard.TagRound), Margin = new Thickness(PictureBoard.TagMargin),
        Padding = new Thickness(PictureBoard.TagSides, 3, PictureBoard.TagSides, 4),
        HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom, Child = name,
    };

    void BuildSlider()
    {
        // Each name is on its own picture, so the line wipes it away with it.
        before.Children.Add(first);
        before.Children.Add(Tag(left, HorizontalAlignment.Left));
        handle.Children.Add(new Border { Background = Brand.OrangeBrush(), Width = 2, HorizontalAlignment = HorizontalAlignment.Center });
        var knob = new Border
        {
            Background = Brand.OrangeBrush(), CornerRadius = new CornerRadius(15), Height = 30,
            BorderBrush = Ui.White(), BorderThickness = new Thickness(1.5), Shadow = new ThemeShadow(), Translation = new(0, 0, 8),
            Child = Ui.Icon(Glyph.Sideways, 16, Ui.White()), VerticalAlignment = VerticalAlignment.Center,
        };
        handle.Children.Add(knob);
        slider.ValueChanged += (_, e) =>
        {
            divider = e.NewValue;
            Wipe();
        };
        slider.GotFocus += (_, _) => knob.BorderThickness = new Thickness(slider.FocusState == FocusState.Keyboard ? 3 : 1.5);
        slider.LostFocus += (_, _) => knob.BorderThickness = new Thickness(1.5);
        foreach (var part in new UIElement[] { Tag(right, HorizontalAlignment.Right), before, handle, slider }) over.Children.Add(part);
        over.PointerPressed += (_, e) =>
        {
            over.CapturePointer(e.Pointer);
            slider.Focus(FocusState.Pointer);
            Drag(e);
            // Else Windows takes the focus off the line again, and the arrow keys do nothing.
            e.Handled = true;
        };
        over.PointerMoved += (_, e) => { if (e.GetCurrentPoint(over).Properties.IsLeftButtonPressed) Drag(e); };
        over.PointerReleased += (_, e) => over.ReleasePointerCapture(e.Pointer);
    }

    void Drag(PointerRoutedEventArgs e)
    {
        divider = Math.Clamp(e.GetCurrentPoint(over).Position.X / Math.Max(1, over.ActualWidth), 0, 1);
        Wipe();
        slider.Value = divider;
    }

    /// <summary>The first picture shows left of the line, which is drawn where the two meet.</summary>
    void Wipe()
    {
        if (double.IsNaN(over.Width)) return;
        var x = divider * over.Width;
        before.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, x, over.Height) };
        handle.Translation = new((float)(x - handle.Width / 2), 0, 0);
    }

    // MARK: Copying

    /// <summary>
    /// Keeps the picture on the shelf, copies it and closes. Two compared go there with their background in
    /// the picture: made again from the picture alone, it would take its colours from the line or the outlines.
    /// </summary>
    async void Save()
    {
        if (saving || !copy.IsEnabled || board is not { Result: { } result, Request: var snapshot }) return;
        saving = true;
        Update();
        var shape = Dressed(result);
        var (share, unit, names) = (divider, result.Image.Width / Math.Max(over.Width, 1), Names());
        var options = await store.Exports.Presentation(shape);
        var (data, size) = await Task.Run(() =>
        {
            var made = snapshot.Mode == PictureBoard.Modes.Wipe ? PictureBoard.Split(result, share, unit, names.Left, names.Right) : result.Image;
            if (made is not null && result.Colors is not null) made = Annotator.Stage(shape, options, example: made, colors: result.Colors)?.Image;
            return (made?.Encoded(ImageFormat.Png) is { } png ? Density.Tagged(png, result.PerMetre) : null, (made?.Width ?? 0, made?.Height ?? 0));
        });
        saving = false;
        var name = snapshot.Mode switch
        {
            PictureBoard.Modes.Wipe => "Before and After",
            PictureBoard.Modes.Changes => "Changes",
            _ => "Combined",
        };
        if (!(Request() is { } now && now.Equals(snapshot)) || store.Disk.Keep(data, size.Item1, size.Item2, name) is not ShelfItem kept)
        {
            Update();
            _ = Dress();
            await NoteViews.Alert(root, "Couldn’t save this picture", "Try again, or select them again on the shelf.");
            return;
        }
        kept.Guarded = snapshot.Items.Any(i => i.KeepsWordsIn);
        kept.Title = name;
        kept.SetID = Guid.NewGuid();
        kept.Frame = result.Colors is null ? shape.Frame : new CaptureFrame { Footer = false };
        store.Add(kept);
        store.Selected = [];
        store.CopyFinishedPicture(kept.Id);
        window.Close();
    }
}

/// <summary>One way to put the pictures together, lit solid while in use, like the editor's tools.</summary>
sealed class LayoutButton : Button
{
    readonly Border face = new() { Width = 86, Height = 46, CornerRadius = new CornerRadius(Fluent.ControlCorner), BackgroundTransition = NoteViews.HoverFade };
    readonly TextBlock title = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
    readonly PathIcon glyph;
    readonly Func<bool> selected;
    bool hovering;

    public LayoutButton(string name, Glyph drawn, Func<bool> selected)
    {
        this.selected = selected;
        title.Text = name;
        glyph = Ui.Icon(drawn, 20, bold: true);
        face.Child = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { new Grid { Height = 20, Children = { glyph } }, title } };
        Content = face;
        Template = NoteViews.Plain.Value;
        Padding = new Thickness(0);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BorderThickness = new Thickness(0);
        HighContrastAdjustment = ElementHighContrastAdjustment.None;
        PointerEntered += (_, _) => { hovering = true; Update(); };
        PointerExited += (_, _) => { hovering = false; Update(); };
        ActualThemeChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
        AutomationProperties.SetAutomationId(this, "board " + name);
        AutomationProperties.SetName(this, name);
    }

    public void Update()
    {
        var on = selected();
        title.Foreground = glyph.Foreground = on ? Chrome.OnAccent : Chrome.Ink(this, 0.9);
        title.FontWeight = on ? FontWeights.SemiBold : FontWeights.Medium;
        face.Background = on ? Chrome.Accent() : Chrome.Ink(this, hovering ? 0.08 : 0);
        AutomationProperties.SetItemStatus(this, on ? "selected" : "");
    }
}
