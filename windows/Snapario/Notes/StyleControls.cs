using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Windows.UI;

namespace Snapario.Notes;

/// <summary>
/// The finer choices behind a background. Each one starts on what Snapario works out for the
/// picture, and goes back to that with one click. It reads and writes the frame through
/// <paramref name="get"/> and <paramref name="set"/>; call <see cref="Update"/> when the frame changed.
/// <paramref name="isDefault"/> is for captures to come, and not one picture.
/// </summary>
sealed class StyleControls : StackPanel
{
    delegate void Edit(ref CaptureFrame frame);

    readonly Func<CaptureFrame> get;
    readonly Action<CaptureFrame> set;
    readonly bool isDefault;
    readonly StyleLibrary library = App.Current!.Store.Styles;
    /// <summary>True while the controls are being set to the frame, which is no change of it.</summary>
    bool updating;

    readonly ComboBox shape = new() { MinWidth = 120 };
    readonly StackPanel size = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    readonly NumberBox width = Dimension("Width");
    readonly NumberBox height = Dimension("Height");
    readonly ToggleSwitch strip = new() { OnContent = "", OffContent = "", MinWidth = 0 };
    readonly StackPanel colored = new() { Spacing = 14 };
    readonly Button color = new() { Padding = new Thickness(0), MinHeight = 0, MinWidth = 0 };
    readonly Border swatch = new() { Width = 40, Height = 22, CornerRadius = new CornerRadius(5) };
    readonly ColorPicker picker = new() { IsAlphaEnabled = false, IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false, IsHexInputVisible = true };
    readonly FrameworkElement colorRow;
    readonly List<Slide> slides = [];
    readonly Slide flow, blur;
    readonly DropDownButton watermark = new();
    readonly ComboBox position = new() { MinWidth = 120 };
    readonly FrameworkElement positionRow;
    readonly Button preset;
    readonly List<Border> lines = [];

    delegate void SlideWrite(ref CaptureFrame frame, double? value);

    sealed record Slide(Grid Row, Slider Slider, Button Reset, Func<CaptureFrame, double?> Read, Func<CaptureFrame, double> Fallback);

    public StyleControls(Func<CaptureFrame> get, Action<CaptureFrame> set, bool isDefault = false)
    {
        (this.get, this.set, this.isDefault) = (get, set, isDefault);
        Spacing = 14;
        NoteViews.Persimmon(this);

        foreach (var canvas in Enum.GetValues<CaptureFrame.Canvases>()) shape.Items.Add(Label(canvas));
        shape.SelectionChanged += (_, _) =>
        {
            if (updating || shape.SelectedIndex < 0) return;
            var wanted = Enum.GetValues<CaptureFrame.Canvases>()[shape.SelectedIndex];
            Change((ref CaptureFrame f) =>
            {
                f.Canvas = wanted;
                if (wanted == CaptureFrame.Canvases.Custom && f.CustomSize is null) f.CustomSize = new Size(1200, 900);
            });
        };
        Children.Add(Row("Shape", shape));

        width.ValueChanged += (_, a) => Dimensions(a.NewValue, null);
        height.ValueChanged += (_, a) => Dimensions(null, a.NewValue);
        size.Children.Add(width);
        size.Children.Add(Words("×"));
        size.Children.Add(height);
        size.Children.Add(Words("px"));
        ToolTipService.SetToolTip(size, $"Each side can be {CaptureFrame.MinimumSide} to {CaptureFrame.MaximumSide} pixels");
        Children.Add(size);

        // On for new captures leaves Snapario to drop the strip where it has no room.
        strip.Toggled += (_, _) =>
        {
            if (updating) return;
            var on = strip.IsOn;
            Change((ref CaptureFrame f) => f.Footer = on ? (isDefault && Setting.On(Setting.ContextStrip) ? null : true) : false);
        };
        Children.Add(Row("Caption", strip));

        colorRow = Row("Color", color);
        swatch.BorderThickness = new Thickness(1);
        color.Content = swatch;
        color.Flyout = new Flyout { Content = picker };
        picker.ColorChanged += (_, a) =>
        {
            if (updating) return;
            var c = a.NewColor;
            Change((ref CaptureFrame f) => f.Color = (uint)c.R << 16 | (uint)c.G << 8 | c.B);
        };
        colored.Children.Add(Rule());
        colored.Children.Add(colorRow);
        colored.Children.Add(AddSlide("Padding", f => f.InsetShare, (ref CaptureFrame f, double? v) => f.InsetShare = v, _ => 0.1, 0, 0.5).Row);
        colored.Children.Add(AddSlide("Corners", f => f.Rounding, (ref CaptureFrame f, double? v) => f.Rounding = v, f => f.Radius(1), 0, 0.5).Row);
        colored.Children.Add(AddSlide("Shadow", f => f.ShadowStrength, (ref CaptureFrame f, double? v) => f.ShadowStrength = v, _ => CaptureFrame.DefaultShadowStrength, 0, 1).Row);
        flow = AddSlide("Flow", f => f.PatternStrength, (ref CaptureFrame f, double? v) => f.PatternStrength = v, _ => CaptureFrame.DefaultPatternStrength, 0, 1);
        blur = AddSlide("Blur", f => f.Blur, (ref CaptureFrame f, double? v) => f.Blur = v, _ => 0, 0, 0.065);
        colored.Children.Add(flow.Row);
        colored.Children.Add(blur.Row);
        Children.Add(colored);

        Children.Add(Rule());
        Children.Add(Row("Watermark", watermark));
        watermark.Flyout = Logos();
        foreach (var each in Enum.GetValues<CaptureFrame.Positions>()) position.Items.Add(Label(each));
        position.SelectionChanged += (_, _) =>
        {
            if (updating || position.SelectedIndex < 0) return;
            var wanted = Enum.GetValues<CaptureFrame.Positions>()[position.SelectedIndex];
            Change((ref CaptureFrame f) => f.Position = wanted);
        };
        positionRow = Row("Position", position);
        Children.Add(positionRow);

        Children.Add(Rule());
        preset = Chrome.Subtle("Save as Preset…", SavePreset);
        preset.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(preset);

        ActualThemeChanged += (_, _) => Lines();
        // The library can change from another thread, as an import finishes.
        void Changed() => DispatcherQueue.TryEnqueue(Update);
        Loaded += (_, _) => { library.Changed += Changed; Lines(); Update(); };
        Unloaded += (_, _) => library.Changed -= Changed;
        Update();
    }

    static NumberBox Dimension(string name) => new()
    {
        Width = 84,
        Minimum = 0,
        Maximum = 9999,
        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
        NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter { FractionDigits = 0, IsGrouped = false },
        PlaceholderText = name,
    };

    static Microsoft.UI.Xaml.Controls.TextBlock Words(string text) => new()
    {
        Text = text,
        VerticalAlignment = VerticalAlignment.Center,
        FontSize = 13,
    };

    static string Label(CaptureFrame.Canvases canvas) => canvas switch
    {
        CaptureFrame.Canvases.Original => "Original",
        CaptureFrame.Canvases.Square => "1:1",
        CaptureFrame.Canvases.Portrait => "4:5",
        CaptureFrame.Canvases.Wide => "16:9",
        CaptureFrame.Canvases.Story => "9:16",
        _ => "Custom",
    };

    static string Label(CaptureFrame.Positions position) => position switch
    {
        CaptureFrame.Positions.TopLeft => "Top left",
        CaptureFrame.Positions.TopRight => "Top right",
        CaptureFrame.Positions.BottomLeft => "Bottom left",
        _ => "Bottom right",
    };

    /// <summary>A line between groups.</summary>
    Border Rule()
    {
        var line = new Border { Height = 1 };
        lines.Add(line);
        return line;
    }

    void Lines()
    {
        foreach (var line in lines) line.Background = Chrome.Ink(this, 0.12);
        swatch.BorderBrush = Chrome.Ink(this, 0.2);
    }

    /// <summary>A name on the left and its control on the right, so the controls line up.</summary>
    static Grid Row(string label, FrameworkElement control)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = Words(label);
        Grid.SetColumn(control, 1);
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(name);
        row.Children.Add(control);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, label);
        return row;
    }

    /// <summary>Changes the frame as it is now, and hands it on.</summary>
    void Change(Edit edit)
    {
        var frame = get();
        edit(ref frame);
        set(frame);
    }

    void Dimensions(double? wide, double? high)
    {
        if (updating) return;
        Change((ref CaptureFrame f) =>
        {
            if (f.CustomSize is not { } current) return;
            double Clamped(double value) => Math.Max(0, Math.Min(double.IsNaN(value) ? 0 : value, 9999));
            f.CustomSize = new Size(wide is { } w ? Clamped(w) : current.Width, high is { } h ? Clamped(h) : current.Height);
        });
    }

    MenuFlyout Logos()
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            var logos = library.Assets.Where(a => a.Logo).ToList();
            menu.Items.Add(Entry("None", () => Change((ref CaptureFrame f) => f.Watermark = null)));
            foreach (var logo in logos) menu.Items.Add(Entry(logo.Name, () => Change((ref CaptureFrame f) => f.Watermark = logo.Id)));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(Entry("Import Logo…", ImportLogo));
            if (logos.FirstOrDefault(l => l.Id == get().Watermark) is { } current)
            {
                menu.Items.Add(Entry($"Remove “{current.Name}”", () =>
                {
                    Change((ref CaptureFrame f) => f.Watermark = null);
                    library.RemoveAsset(current);
                }));
            }
        };
        return menu;
    }

    static MenuFlyoutItem Entry(string text, Action click)
    {
        var item = new MenuFlyoutItem { Text = text };
        item.Click += (_, _) => click();
        return item;
    }

    async void ImportLogo()
    {
        if (await NoteViews.PickPicture() is not { } path) return;
        if (await library.Load(path, logo: true) is Guid id) Change((ref CaptureFrame f) => f.Watermark = id);
        else await NoteViews.ReportLibrary(this, library);
    }

    async void SavePreset()
    {
        if (XamlRoot is null) return;
        var name = new Microsoft.UI.Xaml.Controls.TextBox { PlaceholderText = "Name" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Save as Preset",
            Content = new StackPanel { Spacing = 12, Children = { Words("It joins the backgrounds you can pick for any picture."), name } },
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = name.Text.Trim().Length != 0;
        if (await NoteViews.Ask(dialog) != ContentDialogResult.Primary) return;
        library.Save(get(), name.Text);
        await NoteViews.ReportLibrary(this, library);
    }

    /// <summary>Shows the frame as it is now.</summary>
    public void Update()
    {
        var frame = get();
        var background = frame.Background;
        updating = true;
        try
        {
            var canvas = frame.Canvas ?? CaptureFrame.Canvases.Original;
            shape.SelectedIndex = Array.IndexOf(Enum.GetValues<CaptureFrame.Canvases>(), canvas);
            size.Visibility = canvas == CaptureFrame.Canvases.Custom ? Visibility.Visible : Visibility.Collapsed;
            if (frame.CustomSize is { } custom)
            {
                if (width.Value != custom.Width) width.Value = custom.Width;
                if (height.Value != custom.Height) height.Value = custom.Height;
            }
            strip.IsOn = frame.Footer ?? Setting.On(Setting.ContextStrip);
            colored.Visibility = background != CaptureFrame.Backgrounds.Clean ? Visibility.Visible : Visibility.Collapsed;
            colorRow.Visibility = background == CaptureFrame.Backgrounds.Solid ? Visibility.Visible : Visibility.Collapsed;
            var rgb = frame.Color ?? 0xff632d;
            var shown = Color.FromArgb(255, (byte)(rgb >> 16 & 255), (byte)(rgb >> 8 & 255), (byte)(rgb & 255));
            swatch.Background = new SolidColorBrush(shown);
            if (picker.Color != shown) picker.Color = shown;
            foreach (var slide in slides)
            {
                var own = slide.Read(frame);
                slide.Slider.Value = own ?? slide.Fallback(frame);
                slide.Reset.Opacity = own is null ? 0 : 1;
                slide.Reset.IsEnabled = own is not null;
            }
            flow.Row.Visibility = background is CaptureFrame.Backgrounds.Adaptive or CaptureFrame.Backgrounds.Studio ? Visibility.Visible : Visibility.Collapsed;
            blur.Row.Visibility = background is CaptureFrame.Backgrounds.Desktop or CaptureFrame.Backgrounds.Custom ? Visibility.Visible : Visibility.Collapsed;
            var logos = library.Assets.Where(a => a.Logo).ToList();
            watermark.Content = frame.Watermark is Guid id ? logos.FirstOrDefault(l => l.Id == id)?.Name ?? "Saved with this picture" : "None";
            positionRow.Visibility = frame.Watermark is null ? Visibility.Collapsed : Visibility.Visible;
            position.SelectedIndex = Array.IndexOf(Enum.GetValues<CaptureFrame.Positions>(), frame.Position ?? CaptureFrame.Positions.BottomRight);
            preset.IsEnabled = !(canvas == CaptureFrame.Canvases.Custom && frame.LayoutFor(new Size(1, 1)) is null);
            Chrome.Refresh(preset);
        }
        finally { updating = false; }
    }

    /// <summary>A name, a slider and a way back to what Snapario chooses.</summary>
    Slide AddSlide(string label, Func<CaptureFrame, double?> read, SlideWrite write, Func<CaptureFrame, double> fallback, double low, double high)
    {
        var slider = new Slider { Minimum = low, Maximum = high, StepFrequency = (high - low) / 200, VerticalAlignment = VerticalAlignment.Center };
        var reset = Chrome.Subtle(NoteViews.Icon("\uE777", 12), () => Change((ref CaptureFrame f) => write(ref f, null)));
        ToolTipService.SetToolTip(reset, "Let Snapario choose");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(reset, "Reset " + label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, a) =>
        {
            if (updating) return;
            Change((ref CaptureFrame f) => write(ref f, a.NewValue));
        };
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(reset, 2);
        row.Children.Add(Words(label));
        row.Children.Add(slider);
        row.Children.Add(reset);
        var slide = new Slide(row, slider, reset, read, fallback);
        slides.Add(slide);
        return slide;
    }
}
