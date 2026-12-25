using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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

        undo = Chrome.Quiet(NoteViews.Icon(""), model.Undo);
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
        more = Chrome.Quiet(NoteViews.Icon(""), () => { });
        more.Flyout = menu;
        ToolTipService.SetToolTip(more, "More");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, "More");

        level = Chrome.Quiet("", () => zoom.ZoomTo(zoom.Home, animated: true));
        ToolTipService.SetToolTip(level, "Fit the whole picture (Ctrl+0)");

        save = Chrome.Quiet(NoteViews.Icon(""), SaveAs);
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
    readonly Button highlight, numbers, remove, cancel, crop;
    readonly Microsoft.UI.Xaml.Controls.TextBlock numbersTitle, highlightTitle;
    readonly Dictionary<PrivacyLevel, (Button Button, Microsoft.UI.Xaml.Controls.TextBlock Title)> hides = [];
    readonly List<ToolButton> tools = [];
    readonly Border glass = new()
    {
        CornerRadius = new CornerRadius(22), Padding = new Thickness(5), HorizontalAlignment = HorizontalAlignment.Center,
        BorderThickness = new Thickness(1), Shadow = new ThemeShadow(), Translation = new(0, 0, 12),
    };
    readonly Border divider = new() { Width = 1, Height = 26, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };

    public EditorBar(MarkupModel model)
    {
        this.model = model;
        Content = body;
        Padding = new Thickness(16, 0, 16, 0);

        looks = new LookRow(() => model.Look, frame => model.Look = frame, () => model.Small);

        (highlight, highlightTitle) = Pill("", "Highlight", model.ToggleHighlight, () => model.Highlights);
        (numbers, numbersTitle) = Pill("#", "Numbers", model.ToggleNumbers, () => model.ShowsNumbers);
        (remove, _) = Pill("", "Remove", () =>
        {
            if (model.Open is { } open) model.Remove(open);
        });
        ToolTipService.SetToolTip(remove, "Remove this mark and its note");
        foreach (var level in PrivacyLevels.Each.Where(PrivateDetails.CanFind))
        {
            var kind = level;
            var (button, title) = Pill(level == PrivacyLevel.People ? "" : "", "", () => model.ToggleHiding(kind),
                tinted: () => Hiding(kind) > 0);
            hides[level] = (button, title);
        }
        (cancel, _) = Pill(null, "Cancel", model.EndCrop);
        (crop, _) = Pill(null, "Crop", model.SaveCrop, lit: () => model.Crop is not null);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(crop, "saveCrop");

        foreach (var button in new[] { highlight, numbers, remove, cancel, crop }) hinted.Children.Add(button);
        foreach (var (button, _) in hides.Values) hinted.Children.Add(button);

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
        body.Children.Add(upper);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var tool in new[] { Tools.Mark, Tools.Arrow, Tools.Hide, Tools.Crop })
            row.Children.Add(Tool(tool));
        row.Children.Add(divider);
        row.Children.Add(Tool(Tools.Background));
        glass.Child = row;
        body.Children.Add(glass);

        ActualThemeChanged += (_, _) => Look();
        Loaded += (_, _) => Look();
        Look();
        Update();
    }

    static Microsoft.UI.Xaml.Controls.TextBlock Line() => new()
    {
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>The glass the tools sit on, and the grey of the words above them.</summary>
    void Look()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        glass.Background = Contrast.On ? Chrome.Frost(this) : new AcrylicBrush
        {
            TintColor = dark ? Color.FromArgb(255, 36, 36, 36) : Colors.White,
            TintOpacity = 0.32,
            FallbackColor = dark ? Color.FromArgb(245, 45, 45, 45) : Color.FromArgb(210, 248, 252, 255),
        };
        glass.BorderBrush = Chrome.Rim(this);
        divider.Background = Chrome.Ink(this, 0.12);
        message.Foreground = hint.Foreground = Chrome.Ink(this, 0.77);
    }

    int Hiding(PrivacyLevel level) => model.Hidden.At(level, onlyFound: true).Covered().Length;

    static (Button Button, Microsoft.UI.Xaml.Controls.TextBlock Title) Pill(string? glyph, string text, Action click, Func<bool>? tinted = null, Func<bool>? lit = null)
    {
        var title = new Microsoft.UI.Xaml.Controls.TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        if (glyph is not null)
        {
            // A short word stands in for a glyph, as the number sign does.
            UIElement icon = glyph.Length == 1 && glyph[0] < 0x100
                ? new Microsoft.UI.Xaml.Controls.TextBlock { Text = glyph, FontWeight = Microsoft.UI.Text.FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center }
                : NoteViews.Icon(glyph, 12);
            content.Children.Add(icon);
        }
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
        Tools.Mark => "Click or drag over anything, and type what you want to say.",
        Tools.Arrow => "Click where it should point, and type what you want to say.",
        Tools.Hide => "Click or drag over anything to hide it.",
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
        var choices = words is null && !background;
        line.Visibility = choices ? Visibility.Visible : Visibility.Collapsed;
        if (background) looks.Update();
        if (!choices) return;

        hint.Text = Hint();
        var open = model.Open;
        var marking = model.Marks;
        highlight.Visibility = marking && (open is { } o ? o.IsBox : model.Tool == Tools.Mark) ? Visibility.Visible : Visibility.Collapsed;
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
        foreach (var button in new[] { highlight, numbers, remove, cancel, crop }) Chrome.Refresh(button);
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
    readonly Border face = new() { Height = 46, CornerRadius = new CornerRadius(16), BackgroundTransition = NoteViews.HoverFade };
    readonly Grid icon = new() { Height = 19 };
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
    readonly FrameworkElement glyph;
    bool hovering;

    public ToolButton(MarkupModel model, Tools tool)
    {
        (this.model, this.tool) = (model, tool);
        title.Text = Title(tool);
        face.Width = tool == Tools.Background ? 82 : 62;
        glyph = Glyph(tool);
        icon.Children.Add(glyph);
        if (tool == Tools.Background)
        {
            // The background on screen right now stands for the choice of one.
            swatch = new LookSwatch(26, 18, 5) { BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
            icon.Children.Add(swatch);
        }
        var stack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { icon, title } };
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
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(this, tool == Tools.Crop ? "crop" : "editor " + Title(tool));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, Title(tool));
        ActualThemeChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
    }

    static string Title(Tools tool) => tool switch
    {
        Tools.Mark => "Mark",
        Tools.Arrow => "Arrow",
        Tools.Hide => "Hide",
        Tools.Crop => "Crop",
        _ => "Background",
    };

    static string Help(Tools tool) => tool switch
    {
        Tools.Mark => "Point something out and write a note",
        Tools.Arrow => "Point an arrow at something",
        Tools.Hide => "Hide private details, or anything else",
        Tools.Crop => "Keep a part as a new picture",
        _ => "Change what the picture sits on",
    };

    static FrameworkElement Glyph(Tools tool)
    {
        switch (tool)
        {
            case Tools.Arrow:
                var arrow = NoteViews.Icon("", 18);
                arrow.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
                arrow.RenderTransform = new RotateTransform { Angle = -45 };
                return arrow;
            case Tools.Hide:
                // An eye with a line through it, which leans as in the shelf's menu.
                var eye = new Grid { Width = 20, Height = 19 };
                eye.Children.Add(NoteViews.Icon("", 18));
                eye.Children.Add(new Microsoft.UI.Xaml.Shapes.Line
                {
                    X1 = 2, Y1 = 2, X2 = 18, Y2 = 17,
                    StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                });
                return eye;
            case Tools.Crop: return NoteViews.Icon("", 18);
            case Tools.Background: return NoteViews.Icon("", 18);
            default: return NoteViews.Icon("", 18);
        }
    }

    public void Update()
    {
        var selected = model.Tool == tool;
        var covered = tool == Tools.Hide ? model.Hidden.Covered().Length : 0;
        var foreground = selected ? Chrome.OnAccent : Chrome.Ink(this, 0.9);
        title.Foreground = foreground;
        title.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium;
        face.Background = selected ? Chrome.Accent() : Chrome.Ink(this, hovering ? 0.08 : 0);
        glyph.SetForeground(foreground);
        if (glyph is Grid slashed)
        {
            foreach (var line in slashed.Children.OfType<Microsoft.UI.Xaml.Shapes.Line>()) line.Stroke = foreground;
        }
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

static class Foregrounds
{
    /// <summary>Sets the colour of an icon, or of what is drawn in a grid of them.</summary>
    public static void SetForeground(this FrameworkElement element, Brush brush)
    {
        switch (element)
        {
            case Microsoft.UI.Xaml.Controls.FontIcon icon: icon.Foreground = brush; break;
            case Grid grid:
                foreach (var child in grid.Children.OfType<Microsoft.UI.Xaml.Controls.FontIcon>()) child.Foreground = brush;
                break;
        }
    }
}
