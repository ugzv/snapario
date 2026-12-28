using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Snapario;

/// <summary>What makes Snapario look like Snapario.</summary>
static class Brand
{
    /// <summary>The same persimmon as the app icon and the dot in the logo.</summary>
    public static readonly Color Orange = OrangeColor(1);
    public static Color OrangeColor(double opacity) => Color.FromArgb((byte)(opacity * 255), 255, 84, 36);
    public static SolidColorBrush OrangeBrush(double opacity = 1) => new(OrangeColor(opacity));

    /// <summary>Marks what is on in orange, as on the Mac, where Windows would use its own accent. A contrast theme keeps its colours.</summary>
    public static void Accent(ResourceDictionary app)
    {
        foreach (var shade in new[] { "", "Light1", "Light2", "Light3", "Dark1", "Dark2", "Dark3" })
            app["SystemAccentColor" + shade] = Orange;
        if (Contrast.On) return;
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            app["ToggleSwitchKnobFillOn" + state] = new SolidColorBrush(Colors.White);
    }

    public static Image AppIcon(double size)
    {
        var image = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Snapario.png");
        if (File.Exists(path)) image.Source = new BitmapImage(new Uri(path)) { DecodePixelWidth = (int)(size * 2) };
        AutomationProperties.SetAccessibilityView(image, AccessibilityView.Raw);
        return image;
    }

    static readonly Lazy<Core.PixelImage?> lockup = new(() => Read("Lockup.png")), lockupDarkInk = new(() => Read("LockupDarkInk.png"));

    /// <summary>The logo for a caption, in dark ink or in white. Asked for off the UI thread.</summary>
    public static Core.PixelImage? Lockup(bool darkInk) => (darkInk ? lockupDarkInk : lockup).Value;

    static Core.PixelImage? Read(string name)
    {
        try { return Core.PixelImage.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>The solid colours of a contrast theme, which take the place of glass and tints while one is on.</summary>
static class Contrast
{
    public static bool On
    {
        get
        {
            var state = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
            return SystemParametersInfoW(0x0042 /* SPI_GETHIGHCONTRAST */, state.Size, ref state, 0) && (state.Flags & 1) != 0;
        }
    }

    public static SolidColorBrush Window => System(5);
    public static SolidColorBrush Text => System(8);
    public static SolidColorBrush Accent => System(13);
    public static SolidColorBrush OnAccent => System(14);
    public static SolidColorBrush Face => System(15);

    /// <summary>Words are never faint, and a faint fill is the plain face of a button.</summary>
    public static SolidColorBrush Ink(double opacity) => opacity >= 0.5 ? Text : opacity > 0 ? Face : new(Colors.Transparent);

    static SolidColorBrush System(int index)
    {
        // 0x00BBGGRR.
        var c = GetSysColor(index);
        return new(Color.FromArgb(255, (byte)c, (byte)(c >> 8), (byte)(c >> 16)));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HighContrast { public uint Size, Flags; public IntPtr Scheme; }

    [DllImport("user32.dll")] static extern uint GetSysColor(int index);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint size, ref HighContrast state, uint update);
}

/// <summary>
/// The surfaces, lines and buttons of Windows 11, in its own flat values. Colour is left to what is
/// selected, to the main action and to the pictures.
/// </summary>
static class Fluent
{
    /// <summary>Windows and cards, and the controls in them.</summary>
    public const double Corner = 8, ControlCorner = 4;

    static SolidColorBrush White(byte opacity, byte level = 255) => new(Color.FromArgb(opacity, level, level, level));
    static SolidColorBrush Black(byte opacity) => new(Color.FromArgb(opacity, 0, 0, 0));

    /// <summary>Behind everything, where there is no Mica.</summary>
    public static Brush Window(bool dark) => Contrast.On ? Contrast.Window : White(255, dark ? (byte)32 : (byte)243);
    /// <summary>What floats over a picture, such as the editor's tools.</summary>
    public static Brush Raised(bool dark) => Contrast.On ? Contrast.Face : White(255, dark ? (byte)44 : (byte)252);
    public static Brush Card(bool dark) => Contrast.On ? Contrast.Face : White(dark ? (byte)13 : (byte)179);
    public static Brush Edge(bool dark) => Contrast.On ? Contrast.Text : dark ? White(25) : Black(15);
    /// <summary>The hairline round a window without a frame, laid over what is in it.</summary>
    public static Border Outline(bool dark, double corner = Corner) => new()
    {
        CornerRadius = new CornerRadius(corner), BorderThickness = new Thickness(1), BorderBrush = Edge(dark), IsHitTestVisible = false,
    };
    /// <summary>A button with no face of its own until the pointer is on it.</summary>
    public static Brush Bare(bool dark, bool hovering, bool pressed = false) => Contrast.On ? Contrast.Face
        : !hovering ? new SolidColorBrush(Colors.Transparent) : dark ? White(pressed ? (byte)10 : (byte)15) : Black(pressed ? (byte)6 : (byte)9);

    public static Brush Button(bool dark, bool hovering, bool pressed) => Contrast.On ? Contrast.Face : dark
        ? White(pressed ? (byte)8 : hovering ? (byte)21 : (byte)15)
        : pressed ? White(77, 249) : hovering ? White(128, 249) : White(179);

    /// <summary>A hairline, a little stronger along the bottom in light and along the top in dark.</summary>
    public static Brush ButtonEdge(bool dark)
    {
        if (Contrast.On) return Contrast.Text;
        var edge = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(0, 3) };
        if (!dark) edge.RelativeTransform = new ScaleTransform { ScaleY = -1, CenterY = 0.5 };
        edge.GradientStops.Add(new GradientStop { Offset = 0.33, Color = dark ? White(24).Color : Black(41).Color });
        edge.GradientStops.Add(new GradientStop { Offset = 1, Color = dark ? White(18).Color : Black(15).Color });
        return edge;
    }
}

/// <summary>
/// The button looks of Snapario's own windows. Orange belongs to the one action that finishes the
/// job and to whatever is selected; every other button stays neutral and quiet. Each look reacts
/// to the pointer, and fades when the button cannot be used.
/// </summary>
static class Chrome
{
    /// <summary>
    /// What every ordinary window has: Mica up to its top edge, the app's icon, Ctrl+W to close it, and
    /// the theme's colours. The floating shelf has its own acrylic. <paramref name="titled"/> is false
    /// for a window that says its name in large.
    /// </summary>
    public static void ApplyTheme(Window window, bool titled = true)
    {
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Snapario.ico");
        if (File.Exists(icon)) window.AppWindow.SetIcon(icon);
        if (window.Content is not FrameworkElement content) return;
        if (!window.AppWindow.IsVisible) window.HideUntilDrawn();

        // Mica runs up behind the title bar, which Windows only does for one that is drawn here.
        var bar = new TitleBar();
        if (titled)
        {
            bar.Title = window.Title;
            if (File.Exists(icon)) bar.IconSource = new ImageIconSource { ImageSource = new BitmapImage(new Uri(icon)) };
        }
        window.Content = null;
        var root = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() } };
        Grid.SetRow(content, 1);
        root.Children.Add(bar);
        root.Children.Add(content);
        window.Content = root;
        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(bar);
        // Two faults in Windows' own title bar, which both ended the app. It redraws when its window loses the
        // front, and now and then failed at that while the window was being taken apart, so the window goes out of
        // sight first. And it never gives its drawings back unless told to: after some 150 windows there was no
        // room for more.
        window.WhenClosed(() =>
        {
            window.AppWindow.Hide();
            window.AppWindow.TitleBar.ResetToDefault();
            // What is in it refers back to the window, which would keep both in memory.
            window.Content = null;
        });

        root.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.W || !CtrlHeld) return;
            e.Handled = true;
            window.Close();
        };
        var handle = window.Handle();
        void Paint()
        {
            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            var dark = root.ActualTheme == ElementTheme.Dark ? 1 : 0;
            var mica = !Contrast.On && MicaController.IsSupported();
            window.SystemBackdrop = mica ? new MicaBackdrop() : null;
            root.Background = mica ? new SolidColorBrush(Colors.Transparent) : Fluent.Window(dark == 1);
            var buttons = window.AppWindow.TitleBar;
            buttons.PreferredTheme = dark == 1 ? Microsoft.UI.Windowing.TitleBarTheme.Dark : Microsoft.UI.Windowing.TitleBarTheme.Light;
            buttons.ButtonBackgroundColor = buttons.ButtonInactiveBackgroundColor = Contrast.On ? null : Colors.Transparent;
            Platform.Native.DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }
        root.Loaded += (_, _) => Paint();
        root.ActualThemeChanged += (_, _) => Paint();
    }

    /// <summary>A switch keeps this much room for a label after it. Without one, this puts the switch at the edge.</summary>
    public static readonly Thickness NoLabelGap = new(0, 0, -12, 0);

    static bool Held(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>Ctrl without Alt. The two together are AltGr, which types letters on many keyboards.</summary>
    public static bool CtrlHeld => Held(VirtualKey.Control) && !Held(VirtualKey.Menu);

    /// <summary>True when Tab has gone to a button. Space and Enter are then for that button.</summary>
    public static bool IsOnButton(XamlRoot? root) =>
        root is not null && FocusManager.GetFocusedElement(root) is ButtonBase { FocusState: FocusState.Keyboard };

    /// <summary>The one solid orange: the main action of a window, and whatever is selected.</summary>
    public static SolidColorBrush Accent(bool pressed = false, bool hovering = false) =>
        Contrast.On ? Contrast.Accent : Brand.OrangeBrush(pressed ? 0.8 : hovering ? 0.92 : 1);

    /// <summary>Words on <see cref="Accent"/>.</summary>
    public static SolidColorBrush OnAccent => Contrast.On ? Contrast.OnAccent : new(Colors.White);

    // The shelf floats above all windows. Keep the controls along the edges reachable.
    public static void MakeRoom(Window window)
    {
        var shelf = App.Current!.Panel;
        if (!shelf.IsShown) return;
        var at = window.AppWindow.Position;
        var size = window.AppWindow.Size;
        var frame = new Core.Rect(at.X, at.Y, size.Width, size.Height);
        var panel = shelf.Frame;
        if (!panel.Intersects(frame)) return;
        var gap = 12 * window.Scale();
        var beside = panel.MidX > frame.MidX ? frame.WithX(panel.MinX - gap - frame.Width) : frame.WithX(panel.MaxX + gap);
        if (Platform.Screen.Of(window.Handle())?.WorkArea.Contains(beside) == true) window.Place(beside);
        else shelf.Hide();
    }

    /// <summary>The text colour of the current theme, at an opacity: the Mac's .primary.opacity().</summary>
    public static SolidColorBrush Ink(FrameworkElement on, double opacity)
    {
        if (Contrast.On) return Contrast.Ink(opacity);
        var dark = on.ActualTheme == ElementTheme.Dark;
        var level = dark ? (byte)255 : (byte)0;
        return new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), level, level, level));
    }

    static bool IsDark(FrameworkElement on) => on.ActualTheme == ElementTheme.Dark;

    /// <summary>The standard button of Windows 11.</summary>
    public static Button Quiet(object content, Action click) => Make(content, click, (b, hovering, pressed) =>
    {
        b.Foreground = Ink(b, pressed ? 0.62 : 0.9);
        b.Background = Fluent.Button(IsDark(b), hovering, pressed);
        b.BorderBrush = Fluent.ButtonEdge(IsDark(b));
        b.BorderThickness = new Thickness(1);
    }, padding: new Thickness(11, 0, 11, 0), minHeight: 32, minWidth: 32, radius: Fluent.ControlCorner, takesFocus: false);

    /// <summary>The single main action of a window: Done, Apply, Save.</summary>
    public static Button Primary(object content, Action click) => Make(content, click, (b, hovering, pressed) =>
    {
        b.Foreground = OnAccent;
        b.Background = Accent(pressed, hovering);
    }, padding: new Thickness(12, 0, 12, 0), minHeight: 32, radius: Fluent.ControlCorner);

    public const double PillHeight = 22;

    /// <summary>
    /// The small round-ended button. The main one, or the one that is on, is orange. Where something
    /// else on screen is already solid orange, one that is on is only tinted.
    /// </summary>
    public static Button Pill(object content, Action click, Func<bool>? lit = null, Func<bool>? tinted = null) => Make(content, click, (b, hovering, pressed) =>
    {
        var on = lit?.Invoke() == true;
        var tint = tinted?.Invoke() == true;
        if (tint && Contrast.On) on = true;
        b.FontSize = 12;
        b.FontWeight = on || tint ? FontWeights.SemiBold : FontWeights.Medium;
        b.Foreground = on ? OnAccent : tint ? Brand.OrangeBrush() : Ink(b, hovering ? 0.9 : 0.55);
        b.Background = on ? Accent(pressed, hovering)
            : tint ? Brand.OrangeBrush(pressed ? 0.26 : hovering ? 0.2 : 0.14)
            : Ink(b, pressed ? 0.2 : hovering ? 0.16 : 0.07);
    }, padding: new Thickness(9, 0, 9, 0), minHeight: PillHeight, height: PillHeight, radius: PillHeight / 2, takesFocus: false);

    /// <summary>A text-only action that sits beside a heading: grey until the pointer is over it.</summary>
    public static Button Subtle(object content, Action click) => Make(content, click, (b, hovering, pressed) =>
    {
        b.Foreground = Ink(b, hovering || pressed ? 0.9 : 0.55);
        b.Background = new SolidColorBrush(Colors.Transparent);
    }, padding: new Thickness(0), minHeight: 0, radius: 0);

    /// <summary>Applies the look again, as after a lit or tinted state changed.</summary>
    public static void Refresh(Button button)
    {
        if (button.Tag is Action refresh) refresh();
    }

    /// <summary>
    /// A button template with no colour states of its own: the look above is all there is. It eases
    /// from one to the next, unless Windows has animations off.
    /// </summary>
    static ControlTemplate Plain => Capture.Calm.On ? still.Value : eased.Value;
    static readonly Lazy<ControlTemplate> still = new(() => Template(""));
    static readonly Lazy<ControlTemplate> eased = new(() => Template(
        """<ContentPresenter.BackgroundTransition><BrushTransition Duration="0:0:0.12" /></ContentPresenter.BackgroundTransition>"""));

    static ControlTemplate Template(string transition) => (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        $$"""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <ContentPresenter Background="{TemplateBinding Background}" Foreground="{TemplateBinding Foreground}"
            BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"
            CornerRadius="{TemplateBinding CornerRadius}" Padding="{TemplateBinding Padding}"
            Content="{TemplateBinding Content}" ContentTemplate="{TemplateBinding ContentTemplate}"
            HorizontalContentAlignment="Center" VerticalContentAlignment="Center"
            FontSize="{TemplateBinding FontSize}" FontWeight="{TemplateBinding FontWeight}">{{transition}}</ContentPresenter>
        </ControlTemplate>
        """);

    /// <param name="takesFocus">
    /// False leaves the keyboard where it is on a click, such as in the note being typed. Tab still
    /// reaches the button. A number being typed is only taken once its box loses the keyboard, so
    /// the buttons that save one take it.
    /// </param>
    static Button Make(object content, Action click, Action<Button, bool, bool> look, Thickness padding,
        double minHeight, double minWidth = 0, double radius = 8, double height = double.NaN, bool takesFocus = true)
    {
        var button = new Button
        {
            Content = content,
            Padding = padding,
            MinHeight = minHeight,
            MinWidth = minWidth,
            Height = height,
            CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(0),
            AllowFocusOnInteraction = takesFocus,
            // Its colours come from the contrast theme already: Windows would put a patch behind the words.
            HighContrastAdjustment = ElementHighContrastAdjustment.None,
        };
        bool hovering = false, pressed = false;
        void Apply()
        {
            look(button, hovering, pressed);
            button.Opacity = button.IsEnabled ? 1 : 0.4;
        }
        button.Tag = (Action)Apply;
        button.Click += (_, _) => click();
        button.PointerEntered += (_, _) => { hovering = true; Apply(); };
        button.PointerExited += (_, _) => { hovering = pressed = false; Apply(); };
        button.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { pressed = true; Apply(); }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { pressed = false; Apply(); }), true);
        button.IsEnabledChanged += (_, _) => Apply();
        button.ActualThemeChanged += (_, _) => Apply();
        button.Loaded += (_, _) => Apply();
        // WinUI's own template swaps in its colours on hover and press, which would undo these.
        button.Template = Plain;
        Apply();
        return button;
    }
}
