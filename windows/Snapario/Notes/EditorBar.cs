using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SkiaSharp;
using Snapario.Core;
using Windows.UI;
using static Snapario.Platform.Native;
using Tools = Snapario.Notes.MarkupModel.Tools;

namespace Snapario.Notes;

/// <summary>What is done with the whole picture, apart from the tools used on it.</summary>
sealed class EditorActions : UserControl
{
    readonly Grid body = new();
    readonly MarkupModel model;
    readonly PictureZoom zoom;
    readonly Button undo, more, level, save, done;
    readonly MenuFlyoutItem copyText, clear;

    public EditorActions(MarkupModel model, PictureZoom zoom, Action close)
    {
        (this.model, this.zoom) = (model, zoom);
        Content = body;
        body.ColumnSpacing = 6;
        for (var i = 0; i < 6; i++)
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        undo = Chrome.Quiet(Shelf.Ui.Icon(Glyph.Undo), model.Undo);
        ToolTipService.SetToolTip(undo, "Undo (Ctrl+Z)");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(undo, "Undo");

        copyText = new MenuFlyoutItem { Text = "Copy Text" };
        copyText.Click += async (_, _) => await model.CopyText();
        clear = new MenuFlyoutItem { Text = "Remove All Marks" };
        clear.Click += (_, _) => model.Clear();
        var menu = new MenuFlyout();
        menu.Items.Add(copyText);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(clear);
        menu.Opening += (_, _) => Update();
        more = Chrome.Quiet(Shelf.Ui.Icon(Glyph.More), () => { });
        more.Flyout = menu;
        ToolTipService.SetToolTip(more, "More");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, "More");

        level = Chrome.Quiet("", () => zoom.ZoomTo(zoom.Home, animated: true));
        ToolTipService.SetToolTip(level, "Fit the whole picture (Ctrl+0)");

        save = Chrome.Quiet(Shelf.Ui.Icon(Glyph.Save), SaveAs);
        ToolTipService.SetToolTip(save, "Save as a file (Ctrl+S)");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(save, "Save As…");

        done = Chrome.Primary("Copy & Close", () => Finish(close));
        ToolTipService.SetToolTip(done, "Ctrl+Enter");

        var parts = new UIElement[] { undo, more, new Border(), level, save, done };
        for (var i = 0; i < parts.Length; i++)
        {
            Grid.SetColumn((FrameworkElement)parts[i], i);
            body.Children.Add(parts[i]);
        }
        Update();
    }

    /// <summary>Ends the picture and leaves it on the clipboard: the button, and Ctrl+Enter.</summary>
    public void Finish(Action close)
    {
        if (!IsEnabled) return;
        if (!Pending) model.CopyOnClose();
        close();
    }

    bool Pending => model.Store.Item(model.Item.Id)?.AwaitingCheck == true;

    bool saving;

    /// <summary>Asks where to save the finished picture, and saves it there: the button, and Ctrl+S.</summary>
    public async void SaveAs()
    {
        if (!IsEnabled || Pending || saving) return;
        saving = true;
        try { await PickAndSave(); }
        catch (System.Runtime.InteropServices.COMException) { App.Beep(); }
        finally { saving = false; }
    }

    async Task PickAndSave()
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedFileName = model.Store.Item(model.Item.Id)?.OutgoingName ?? model.Item.OutgoingName,
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.PicturesLibrary,
        };
        picker.FileTypeChoices.Add("PNG", [".png"]);
        picker.FileTypeChoices.Add("JPEG", [".jpg", ".jpeg"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, GetForegroundWindow());
        if ((await picker.PickSaveFileAsync())?.Path is { } path) await model.SaveAs(path);
    }

    public void Update()
    {
        var item = model.Store.Item(model.Item.Id);
        IsEnabled = !(model.Processing || model.Tool == Tools.Crop);
        undo.IsEnabled = model.CanUndo;
        var covered = model.Hidden.Covered().Length != 0;
        var blocked = item?.KeepsWordsIn != false || covered;
        copyText.IsEnabled = !blocked;
        ToolTipService.SetToolTip(copyText, blocked ? "Not while something in it is hidden" : "Copy text from the picture");
        clear.Text = covered ? "Remove All Marks and Show Hidden Areas" : "Remove All Marks";
        clear.IsEnabled = model.Markers.Count != 0 || covered;
        level.Visibility = zoom.Scale != zoom.Home ? Visibility.Visible : Visibility.Collapsed;
        level.Content = $"{(int)(zoom.Scale / zoom.Home * 100).Rounded()}%";
        save.IsEnabled = !Pending;
        var title = Pending ? "Close" : "Copy & Close";
        done.Content = title;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(done, title);
    }
}

/// <summary>
/// The tools, with one line above them that belongs to the tool in use: what to do, and the few
/// choices it has.
/// </summary>
sealed class EditorBar : UserControl
{
    readonly StackPanel body = new() { Spacing = 12 };
    readonly MarkupModel model;
    readonly Microsoft.UI.Xaml.Controls.TextBlock message = Line();
    readonly Microsoft.UI.Xaml.Controls.TextBlock hint = Line();
    readonly Grid line = new() { ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel hinted = new() { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly LookRow looks;
    readonly Button highlight, color, numbers, remove, cover, cancel, crop;
    readonly Ellipse ink = new() { Width = 11, Height = 11, StrokeThickness = 1, Stroke = new SolidColorBrush(Colors.White) };
    /// <summary>The colors to mark with, which take the place of the hint.</summary>
    readonly StackPanel colors = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
    readonly List<(int? Color, Ellipse Ring, Ellipse Dot)> swatches = [];
    readonly Microsoft.UI.Xaml.Controls.TextBlock numbersTitle, highlightTitle;
    readonly Dictionary<PrivacyLevel, (Button Button, Microsoft.UI.Xaml.Controls.TextBlock Title)> hides = [];
    readonly List<ToolButton> tools = [];
    readonly Border plate = new()
    {
        CornerRadius = new CornerRadius(Fluent.Corner), Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Center,
        BorderThickness = new Thickness(1), Shadow = new ThemeShadow(), Translation = new(0, 0, 12),
    };
    readonly Border divider = new() { Width = 1, Height = 26, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };

    public EditorBar(MarkupModel model)
    {
        this.model = model;
        Content = body;
        Padding = new Thickness(16, 0, 16, 0);

        looks = new LookRow(() => model.Look, frame => model.Look = frame, () => model.Small);

        (highlight, highlightTitle) = Pill(Glyph.Highlighter, "Highlight", model.ToggleHighlight, () => model.Highlights);
        var colorTitle = new Microsoft.UI.Xaml.Controls.TextBlock { Text = "Color", VerticalAlignment = VerticalAlignment.Center };
        color = Chrome.Pill(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Children = { ink, colorTitle } },
            () => model.ChoosingColor = true);
        ToolTipService.SetToolTip(color, "Choose the color of the marks");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(color, "Color");
        colors.Children.Add(Swatch(null, "Auto"));
        foreach (var (value, name) in Marker.Palette.Zip(MarkPills.Colors)) colors.Children.Add(Swatch(value, name));
        (cover, _) = Pill(Glyph.Cover, "Just Cover", model.ToggleErase, tinted: () => !model.Erases);
        (numbers, numbersTitle) = Pill(Glyph.Number, "Numbers", model.ToggleNumbers, () => model.ShowsNumbers);
        (remove, _) = Pill(Glyph.Trash, "Remove", () =>
        {
            if (model.Open is { } open) model.Remove(open);
        });
        ToolTipService.SetToolTip(remove, "Remove this mark and its note");
        foreach (var level in PrivacyLevels.Each.Where(PrivateDetails.CanFind))
        {
            var kind = level;
            var (button, title) = Pill(level == PrivacyLevel.People ? Glyph.Person : Glyph.Lock, "", () => model.ToggleHiding(kind),
                tinted: () => Hiding(kind) > 0);
            hides[level] = (button, title);
        }
        (cancel, _) = Pill(null, "Cancel", model.EndCrop);
        (crop, _) = Pill(null, "Crop", model.SaveCrop, lit: () => model.Crop is not null);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(crop, "saveCrop");

        foreach (var button in new[] { highlight, color, numbers, remove, cancel, crop }) hinted.Children.Add(button);
        foreach (var (button, _) in hides.Values) hinted.Children.Add(button);
        hinted.Children.Add(cover);

        // The same with pills or without, so the picture above never shifts.
        var upper = new Grid { MinHeight = Chrome.PillHeight, HorizontalAlignment = HorizontalAlignment.Center };
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(hinted, 1);
        line.Children.Add(hint);
        line.Children.Add(hinted);
        upper.Children.Add(message);
        upper.Children.Add(looks);
        upper.Children.Add(line);
        upper.Children.Add(colors);
        body.Children.Add(upper);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var tool in MarkPills.Shared.Append(Tools.Crop))
            row.Children.Add(Tool(tool));
        row.Children.Add(divider);
        row.Children.Add(Tool(Tools.Background));
        plate.Child = row;
        body.Children.Add(plate);

        ActualThemeChanged += (_, _) => Look();
        Loaded += (_, _) => Look();
        Look();
        Update();
    }

    Button Swatch(int? value, string name)
    {
        var ring = new Ellipse { Width = 22, Height = 22, StrokeThickness = 1.5 };
        var dot = new Ellipse { Width = 16, Height = 16 };
        var content = new Grid { Width = 22, Height = 22, Children = { ring, dot } };
        if (value is int fixedColor) dot.Fill = Brush(NoteLayout.ColorOf(fixedColor));
        else content.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = "A", FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        var button = Chrome.Subtle(content, () =>
        {
            model.Choose(value);
            model.ChoosingColor = false;
        });
        // The keyboard stays in the note being typed.
        button.AllowFocusOnInteraction = false;
        ToolTipService.SetToolTip(button, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "Color " + name);
        swatches.Add((value, ring, dot));
        return button;
    }

    static SolidColorBrush Brush(SKColor c) => new(Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue));

    static Microsoft.UI.Xaml.Controls.TextBlock Line() => new()
    {
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>The plate the tools sit on, and the grey of the words above them.</summary>
    void Look()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        plate.Background = Fluent.Raised(dark);
        plate.BorderBrush = Fluent.Edge(dark);
        divider.Background = Chrome.Ink(this, 0.12);
        message.Foreground = hint.Foreground = Chrome.Ink(this, 0.77);
    }

    int Hiding(PrivacyLevel level) => model.Hidden.At(level, onlyFound: true).Covered().Length;

    static (Button Button, Microsoft.UI.Xaml.Controls.TextBlock Title) Pill(Glyph? glyph, string text, Action click, Func<bool>? tinted = null, Func<bool>? lit = null)
    {
        var title = new Microsoft.UI.Xaml.Controls.TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (glyph is { } drawn) content.Children.Add(Shelf.Ui.Icon(drawn));
        content.Children.Add(title);
        var button = Chrome.Pill(content, click, lit, tinted);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        return (button, title);
    }

    /// <summary>A tool is a mode, so the one in use is lit solid, like a switch that is on.</summary>
    ToolButton Tool(Tools tool)
    {
        var button = new ToolButton(model, tool);
        tools.Add(button);
        return button;
    }

    /// <summary>A sentence that replaces the tool's own while something else is going on.</summary>
    string? Message()
    {
        if (model.Processing) return model.Tool == Tools.Crop ? "Cropping…" : "Reading text…";
        return model.Tool == Tools.Background ? null : model.Store.Toast;
    }

    string Hint() => model.Editing is not null ? "Type a note, or click the next thing." : model.Tool switch
    {
        Tools.Mark => "Click or drag over anything, then type.",
        Tools.Arrow => "Click where it should point, then type.",
        Tools.Pencil => "Draw, or click a thing to circle it.",
        Tools.Hide => MarkPills.VanishHint(model.Erases),
        Tools.Crop => model.Crop is null ? "Click or drag over the part to keep." : "The original stays on the shelf.",
        _ => "",
    };

    /// <summary>Shows the model as it is now.</summary>
    public void Update()
    {
        IsEnabled = !model.Processing;
        foreach (var tool in tools) tool.Update();
        var words = Message();
        var background = model.Tool == Tools.Background && words is null;
        message.Text = words ?? "";
        message.Visibility = words is not null ? Visibility.Visible : Visibility.Collapsed;
        looks.Visibility = background ? Visibility.Visible : Visibility.Collapsed;
        var choosing = words is null && !background && model.ChoosingColor;
        var choices = words is null && !background && !choosing;
        line.Visibility = choices ? Visibility.Visible : Visibility.Collapsed;
        colors.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (value, ring, dot) in swatches)
        {
            ring.Stroke = model.Ink == value ? Chrome.Ink(this, 0.9) : null;
            if (value is null) dot.Fill = Brush(model.Clearest);
        }
        if (background) looks.Update();
        if (!choices) return;

        hint.Text = Hint();
        var open = model.Open;
        var marking = model.Marks;
        highlight.Visibility = marking && (open is { } o ? o.IsBox : model.Tool == Tools.Mark) ? Visibility.Visible : Visibility.Collapsed;
        color.Visibility = marking ? Visibility.Visible : Visibility.Collapsed;
        ink.Fill = Brush(model.Ink is int own ? NoteLayout.ColorOf(own) : model.Clearest);
        cover.Visibility = model.Tool == Tools.Hide ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(cover, model.Erases ? "Show that something was hidden" : "Leave no trace, as if it was never there");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(cover, model.Erases ? "Off" : "On");
        numbers.Visibility = marking && model.Markers.Count != 0 ? Visibility.Visible : Visibility.Collapsed;
        remove.Visibility = marking && open is not null ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(highlight, model.Highlights ? "Draw a box around things" : "Color things in, like a marker pen");
        ToolTipService.SetToolTip(numbers, model.ShowsNumbers ? "Leave out the numbers" : "Number the marks");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(highlight, model.Highlights ? "On" : "Off");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(numbers, model.ShowsNumbers ? "On" : "Off");
        foreach (var (level, (button, title)) in hides)
        {
            var count = Hiding(level);
            button.Visibility = model.Tool == Tools.Hide ? Visibility.Visible : Visibility.Collapsed;
            title.Text = (level == PrivacyLevel.People ? "Names" : "Private Details") + (count > 0 ? $" · {count}" : "");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title.Text);
            ToolTipService.SetToolTip(button, $"{(count > 0 ? "Show" : "Hide")} {(level == PrivacyLevel.People ? "Other People’s Names" : "Private Details")}");
            Chrome.Refresh(button);
        }
        cancel.Visibility = crop.Visibility = model.Tool == Tools.Crop ? Visibility.Visible : Visibility.Collapsed;
        crop.IsEnabled = model.Crop is not null;
        foreach (var button in new[] { highlight, color, numbers, remove, cover, cancel, crop }) Chrome.Refresh(button);
    }

    /// <summary>The Enter key of the Crop pill, when it has a crop to keep.</summary>
    public bool Confirm()
    {
        if (model.Tool != Tools.Crop || model.Crop is null || model.Processing) return false;
        model.SaveCrop();
        return true;
    }
}

/// <summary>One tool of the bar: an icon over its name, lit solid while it is in use.</summary>
sealed class ToolButton : Button
{
    readonly MarkupModel model;
    readonly Tools tool;
    readonly Border face = new() { Height = 46, CornerRadius = new CornerRadius(Fluent.ControlCorner), BackgroundTransition = NoteViews.HoverFade };
    readonly Grid icon = new() { Height = 20 };
    readonly Border count = new()
    {
        MinWidth = 15,
        MinHeight = 15,
        CornerRadius = new CornerRadius(7.5),
        Padding = new Thickness(4, 0, 4, 0),
        Margin = new Thickness(3),
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed,
    };
    readonly Microsoft.UI.Xaml.Controls.TextBlock number = new() { FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Microsoft.UI.Xaml.Controls.TextBlock title = new() { FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly LookSwatch? swatch;
    readonly PathIcon glyph;
    bool hovering;

    public ToolButton(MarkupModel model, Tools tool)
    {
        (this.model, this.tool) = (model, tool);
        title.Text = tool.Title();
        face.Width = tool == Tools.Background ? 82 : 62;
        glyph = Shelf.Ui.Icon(tool.Glyph(), 20, bold: true);
        icon.Children.Add(glyph);
        if (tool == Tools.Background)
        {
            // The background on screen right now stands for the choice of one.
            swatch = new LookSwatch(26, 18, 5) { BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
            icon.Children.Add(swatch);
        }
        var stack = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { icon, title } };
        count.Child = number;
        face.Child = new Grid { Children = { stack, count } };
        Content = face;
        Template = NoteViews.Plain.Value;
        Padding = new Thickness(0);
        Background = new SolidColorBrush(Colors.Transparent);
        BorderThickness = new Thickness(0);
        // The keyboard stays in the note being typed.
        AllowFocusOnInteraction = false;
        HighContrastAdjustment = ElementHighContrastAdjustment.None;
        Click += (_, _) =>
        {
            hovering = false;
            model.Tool = tool;
        };
        PointerEntered += (_, _) => { hovering = true; Update(); };
        PointerExited += (_, _) => { hovering = false; Update(); };
        ToolTipService.SetToolTip(this, Help(tool));
        // Only Crop is clicked by the check, and the shelf has a "hide" of its own.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(this, tool == Tools.Crop ? "crop" : "editor " + tool.Title());
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, tool.Title());
        ActualThemeChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
    }

    static string Help(Tools tool) => tool switch
    {
        Tools.Mark => "Point something out and write a note",
        Tools.Arrow => "Point an arrow at something",
        Tools.Pencil => "Draw by hand",
        Tools.Hide => "Make private details, or anything else, vanish",
        Tools.Crop => "Keep a part as a new picture",
        _ => "Change what the picture sits on",
    };

    public void Update()
    {
        var selected = model.Tool == tool;
        var covered = tool == Tools.Hide ? model.Hidden.Covered().Length : 0;
        var foreground = selected ? Chrome.OnAccent : Chrome.Ink(this, 0.9);
        title.Foreground = foreground;
        title.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium;
        face.Background = selected ? Chrome.Accent() : Chrome.Ink(this, hovering ? 0.08 : 0);
        glyph.Foreground = foreground;
        if (swatch is not null)
        {
            var own = model.Look.Background != CaptureFrame.Backgrounds.Clean;
            swatch.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
            glyph.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
            swatch.BorderBrush = new SolidColorBrush(Color.FromArgb((byte)((selected ? 0.9 : 0.35) * 255), 255, 255, 255));
            if (own) swatch.Update(model.Look, model.Small);
        }
        count.Visibility = covered > 0 ? Visibility.Visible : Visibility.Collapsed;
        number.Text = covered.ToString();
        number.Foreground = foreground;
        count.Background = selected ? new SolidColorBrush(Color.FromArgb(64, 255, 255, 255)) : Chrome.Ink(this, 0.1);
        IsEnabled = tool is Tools.Crop or Tools.Background ? model.Store.Item(model.Item.Id)?.AwaitingCheck != true : true;
        Opacity = IsEnabled ? 1 : 0.4;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(this, selected ? "selected" : "");
    }
}
