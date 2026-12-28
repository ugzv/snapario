using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Snapario.Capture;
using Snapario.Core;
using Snapario.Platform;
using SkiaSharp;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI;
using static Snapario.Platform.Native;

namespace Snapario.Record;

/// <summary>Where a recording's place is, and which display it belongs to.</summary>
static class RecordingPlace
{
    /// <summary>The display the middle of the place is on, or the main one.</summary>
    public static Screen? ScreenOf(Core.Rect area)
    {
        var screens = Screen.All();
        var middle = new Core.Point(area.MidX, area.MidY);
        return screens.FirstOrDefault(s => s.Bounds.Contains(middle)) ?? screens.FirstOrDefault();
    }
}

/// <summary>
/// The small bar beside what is being recorded: start it, watch the time, stop it or throw it
/// away. Snapario's own windows are left out of recordings, so it never shows in one.
/// There is one window, kept hidden between recordings: it costs nothing to keep, and the app
/// never ends for want of a window.
/// </summary>
sealed class RecordingBar : Window
{
    static RecordingBar? shared;
    /// <summary>Deep enough to stand apart from the orange and carry white text.</summary>
    static readonly SKColor Red = new(219, 33, 43);
    /// <summary>Room for "Start Recording" on one line.</summary>
    const double MainWidth = 104;

    /// <summary>The space between the bar and the place it belongs to, in points.</summary>
    const double Gap = 12;

    RecordingSession? session;
    IntPtr keyboardOwner;
    Core.Rect area;
    readonly Border content = new() { Padding = new Thickness(SelectionBar.Padding), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly DispatcherQueueTimer clockTimer;
    TextBlock? clock;
    Button? start;
    Core.Size lastSize;
    bool placedAgain;

    /// <summary>Puts the bar up beside <paramref name="area"/> (desktop pixels), ready to start.</summary>
    public static void Present(Core.Rect area, RecordingSession session, IntPtr keyboard)
    {
        shared ??= new RecordingBar();
        shared.Attach(area, session, keyboard);
    }

    /// <summary>Shows the session's phase again, as it changed.</summary>
    public static void Refresh(RecordingSession session)
    {
        if (shared?.session == session) shared.Build();
    }

    public static void Dismiss(RecordingSession session)
    {
        if (shared?.session == session) shared.Detach();
    }

    RecordingBar()
    {
        // What Alt+Tab and a screen reader call it.
        Title = "Recording";
        this.MakeFloating(takesFocus: true);
        SystemBackdrop = new DesktopAcrylicBackdrop();
        this.Round(SelectionBar.Corner);
        var root = new Grid { RequestedTheme = ElementTheme.Dark, Background = new SolidColorBrush(Color.FromArgb(232, 26, 27, 31)) };
        root.Children.Add(content);
        root.Children.Add(Fluent.Outline(dark: true, SelectionBar.Corner));
        // Return starts; Escape leaves, and only before recording: it never throws away.
        root.KeyDown += OnKeyDown;
        // A Return still held from picking the place must not start it: the button would take each repeat.
        root.PreviewKeyDown += (_, e) => e.Handled = e.Key == VirtualKey.Enter && e.KeyStatus.WasKeyDown;
        Content = root;
        content.SizeChanged += (_, _) => FitContent();
        clockTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        clockTimer.Interval = TimeSpan.FromMilliseconds(500);
        clockTimer.Tick += (_, _) => UpdateClock();
    }

    void Attach(Core.Rect area, RecordingSession session, IntPtr keyboard)
    {
        this.area = area;
        this.session = session;
        keyboardOwner = keyboard;
        lastSize = Core.Size.Zero;
        placedAgain = false;
        Build();
        this.ShowQuietly();
        MakeActive(true);
    }

    void Detach()
    {
        clockTimer.Stop();
        MakeActive(false);
        session = null;
        clock = null;
        start = null;
        content.Child = null;
        AppWindow.Hide();
    }

    /// <summary>
    /// Before recording the bar takes the keyboard, so Return and Escape work. Once it is recording
    /// it must not: the app being recorded keeps its keys, and the buttons still answer clicks.
    /// </summary>
    void MakeActive(bool active)
    {
        var hwnd = this.Handle();
        var style = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, active ? style & ~WS_EX_NOACTIVATE : style | WS_EX_NOACTIVATE);
        if (!active)
        {
            // NOACTIVATE only affects future clicks. Return the keys now, unless the
            // person already switched apps while the recorder was getting ready.
            if (GetForegroundWindow() == hwnd && IsWindow(keyboardOwner)) SetForegroundWindow(keyboardOwner);
            keyboardOwner = IntPtr.Zero;
            return;
        }
        Activate();
        start?.Focus(FocusState.Programmatic);
    }

    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (session is null) return;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                e.Handled = true;
                session.Start();
                break;
            case VirtualKey.Escape when session.Phase == RecordingPhase.Ready:
                e.Handled = true;
                session.Cancel();
                break;
        }
    }

    // What it shows

    void Build()
    {
        if (session is null) return;
        clock = null;
        start = null;
        // The place a bar belongs depends on the phase, so it is worked out again.
        lastSize = Core.Size.Zero;
        clockTimer.Stop();
        bool starting = session.Starting, saving = session.Phase == RecordingPhase.Saving;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = SelectionBar.Gap };
        if (session.Phase == RecordingPhase.Ready)
        {
            start = Choice(new(starting ? "Starting…" : "Start Recording", Glyph.Record, starting ? null : "Enter", false, session.Start, Red, Main: true, Busy: starting), MainWidth, "recordStart");
            // Return then works at once, as the bar opens: the button is what holds the keyboard.
            start.Loaded += (sender, _) => ((Button)sender).Focus(FocusState.Programmatic);
            row.Children.Add(start);
            row.Children.Add(Choice(new("Cancel", Glyph.Close, "Esc", false, session.Cancel, Enabled: !starting, Boxed: true)));
        }
        else
        {
            row.Children.Add(Time(running: !saving));
            row.Children.Add(Choice(new(saving ? "Saving…" : "Stop & Save", Glyph.Stop, saving ? null : HotKeys.Shared.ShortcutFor(ShortcutAction.Record)?.Label,
                false, session.Stop, Red, Main: true, Busy: saving), MainWidth, "recordStop"));
            var discard = Choice(new("Discard", Glyph.Trash, null, false, session.Cancel, Enabled: !saving, Boxed: true));
            ToolTipService.SetToolTip(discard, "Discard without saving");
            row.Children.Add(discard);
            UpdateClock();
            if (!saving) clockTimer.Start();
        }
        // From Start on the keyboard belongs to what is being recorded.
        if (starting || session.Phase != RecordingPhase.Ready) MakeActive(false);
        content.Child = row;
        // Its buttons have their full size only once they are loaded: a first guess now, then again.
        // On screen it waits for them, or the window would cut off what it still shows.
        row.Loaded += (_, _) => FitContent();
        if (!AppWindow.IsVisible) FitContent();
    }

    /// <summary>
    /// Sizes the window to what the bar holds. The content is measured with all the room it could
    /// want: laid out in the window, it is never larger than the window, so a window sized from that
    /// would never grow.
    /// </summary>
    void FitContent()
    {
        content.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        Fit(new Core.Size(content.DesiredSize.Width, content.DesiredSize.Height));
    }

    void UpdateClock()
    {
        if (clock is null || session is null) return;
        var over = session.Phase == RecordingPhase.Saving;
        var text = AsClock(over ? session.Recorded : DateTimeOffset.Now - (session.Since ?? DateTimeOffset.Now));
        if (clock.Text == text) return;
        clock.Text = text;
        AutomationProperties.SetName(clock, $"{(over ? "Recorded" : "Recording")} {text}");
    }

    /// <summary>As a running clock shows it, such as "1:05".</summary>
    public static string AsClock(TimeSpan time)
    {
        var seconds = (int)Math.Max(time.TotalSeconds, 0);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    /// <summary>The running time is what says it has started. It stands still once it is over.</summary>
    StackPanel Time(bool running)
    {
        Ellipse Dot(Color color) => new() { Width = 10, Height = 10, Fill = new SolidColorBrush(color) };
        var dot = new Grid { VerticalAlignment = VerticalAlignment.Center };
        if (running)
        {
            // It pulses over a still one, so it never fades away.
            var red = Color.FromArgb(255, 255, 69, 58);
            var pulsing = Dot(red);
            Pulse(pulsing);
            dot.Children.Add(Dot(red with { A = 178 }));
            dot.Children.Add(pulsing);
        }
        else dot.Children.Add(Dot(Color.FromArgb(102, 255, 255, 255)));
        clock = new TextBlock
        {
            FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center,
        };
        // Digits all as wide as each other, so the time does not jitter as it counts.
        Typography.SetNumeralAlignment(clock, FontNumeralAlignment.Tabular);
        var time = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center, Children = { dot, clock } };
        return new StackPanel { Width = 84, Children = { new Grid { Height = SelectionBar.CellHeight, Children = { time } } } };
    }

    /// <summary>The dot breathes while it records, as the Mac's pulses.</summary>
    static void Pulse(UIElement dot)
    {
        var fade = new DoubleAnimation
        {
            From = 1,
            To = 0.35,
            Duration = new Duration(TimeSpan.FromMilliseconds(800)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        };
        Storyboard.SetTarget(fade, dot);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var board = new Storyboard();
        board.Children.Add(fade);
        ((FrameworkElement)dot).Loaded += (_, _) => board.Begin();
    }

    // Buttons

    /// <summary>A button with no states of its own: what is drawn in it is all there is.</summary>
    static readonly Lazy<ControlTemplate> Plain = new(() => (ControlTemplate)XamlReader.Load(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <ContentPresenter Content="{TemplateBinding Content}" Background="Transparent" />
        </ControlTemplate>
        """));

    /// <summary>A button of the picker's bar, drawn by it, as one of Windows' own: it takes the keyboard and has a name.</summary>
    /// <param name="id">What the click-through check finds it by, when that is not its title.</param>
    static Button Choice(SelectionBar.Choice choice, double width = SelectionBar.CellWidth, string? id = null)
    {
        const double height = SelectionBar.CellHeight;
        var picture = new Image { Width = width, Height = height, Stretch = Stretch.Fill };
        var face = new Grid { Width = width, Height = height, Children = { picture } };
        if (choice.Busy)
            face.Children.Add(new ProgressRing
            {
                Width = SelectionBar.IconSize, Height = SelectionBar.IconSize, IsActive = true, Foreground = new SolidColorBrush(Colors.White),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, SelectionBar.IconMiddle(choice) - SelectionBar.IconSize / 2, 0, 0),
            });
        var button = new Button
        {
            Content = face, Width = width, Height = height, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12), Template = Plain.Value, IsEnabled = choice.Enabled && !choice.Busy,
        };
        AutomationProperties.SetName(button, choice.Title);
        AutomationProperties.SetAutomationId(button, id ?? choice.Title);

        double lit = 0;
        var down = false;
        Shelf.Animator.Job? lighting = null;
        void Draw()
        {
            if (button.XamlRoot?.RasterizationScale is not double scale) return;
            picture.Source = Shelf.Bitmaps.From(PixelImage.Draw((int)Math.Round(width * scale), (int)Math.Round(height * scale), canvas =>
            {
                canvas.Scale((float)scale);
                SelectionBar.DrawChoice(canvas, choice, new Core.Rect(0, 0, width, height), lit, down);
            }));
        }
        void Light(double to)
        {
            lighting?.Cancel();
            var from = lit;
            lighting = Shelf.Animator.Run(0.12, t =>
            {
                lit = from + (to - from) * t;
                Draw();
            });
        }
        void Press(bool pressed)
        {
            down = pressed;
            Draw();
        }
        XamlRoot? root = null;
        // The window may move to a screen of another scale.
        void Changed(XamlRoot sender, XamlRootChangedEventArgs args) => Draw();
        button.Loaded += (_, _) =>
        {
            Draw();
            root = button.XamlRoot;
            root.Changed += Changed;
        };
        button.Unloaded += (_, _) =>
        {
            lighting?.Cancel();
            if (root is not null) root.Changed -= Changed;
        };
        button.PointerEntered += (_, _) => Light(1);
        button.PointerExited += (_, _) =>
        {
            down = false;
            Light(0);
        };
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Press(true)), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => Press(false)), true);
        button.Click += (_, _) => choice.Click();
        return button;
    }

    // Where it goes

    /// <summary>
    /// Before recording, on the place itself, in the middle. Once recording, out of the way: below
    /// it, or above it, or else inside its bottom edge. Always on the screen the place is on.
    /// <paramref name="points"/> is the bar's size in points.
    /// </summary>
    void Fit(Core.Size points)
    {
        if (session is null || points.Width <= 0 || points.Height <= 0) return;
        if (points == lastSize && placedAgain) return;
        lastSize = points;
        var screen = RecordingPlace.ScreenOf(area);
        if (screen is null) return;
        double w = Math.Ceiling(points.Width * screen.Scale), h = Math.Ceiling(points.Height * screen.Scale);
        var room = screen.WorkArea;
        var gap = Gap * screen.Scale;
        double y;
        if (session.Phase == RecordingPhase.Ready)
        {
            y = Math.Min(Math.Max(area.MidY - h / 2, room.MinY), room.MaxY - h);
        }
        else
        {
            var below = area.MaxY + gap;
            var above = area.MinY - gap - h;
            y = below + h <= room.MaxY ? below
                : above >= room.MinY ? above
                : Math.Min(area.MaxY, room.MaxY) - 16 * screen.Scale - h;
        }
        var x = Math.Min(Math.Max(area.MidX - w / 2, room.MinX), room.MaxX - w);
        var frame = new Core.Rect(x, y, w, h);
        this.Place(frame);
        // Moving to a display with another scale makes Windows resize the window for it: once more, now that it is there.
        if (!placedAgain)
        {
            placedAgain = true;
            DispatcherQueue.TryEnqueue(() => { if (session is not null) this.Place(frame); });
        }
    }
}

/// <summary>A red line round the picked place: dashed while it waits, solid while it records.</summary>
sealed class RecordingOutline : IDisposable
{
    readonly LayeredWindow layer = new();
    readonly Core.Rect frame;
    readonly double scale;

    readonly SKColor color;

    public RecordingOutline(Core.Rect area, SKColor? color = null)
    {
        this.color = color ?? new SKColor(255, 59, 48);
        var screen = RecordingPlace.ScreenOf(area);
        scale = screen?.Scale ?? 1;
        var grown = area.Inset(-3 * scale);
        // A whole screen's line is drawn just inside it, where it can be seen.
        frame = screen is null ? grown : grown.Intersection(screen.Bounds);
        Draw(dashed: true);
    }

    public void Draw(bool dashed)
    {
        int width = (int)Math.Ceiling(frame.Width), height = (int)Math.Ceiling(frame.Height);
        if (frame.IsEmpty || width <= 0 || height <= 0) return;
        var line = (float)(2.5 * scale);
        var image = PixelImage.Draw(width, height, canvas =>
        {
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = line,
                Color = color,
                IsAntialias = true,
            };
            if (dashed) paint.PathEffect = SKPathEffect.CreateDash([(float)(8 * scale), (float)(6 * scale)], 0);
            // The line is drawn just inside the edge, as the Mac's strokeBorder is.
            var inset = line / 2;
            canvas.DrawRoundRect(new SKRect(inset, inset, width - inset, height - inset), (float)(6 * scale), (float)(6 * scale), paint);
        });
        layer.Show(image, (int)frame.X, (int)frame.Y);
    }

    public void Dispose() => layer.Dispose();
}
