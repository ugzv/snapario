using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Snapario.Core;
using Snapario.Platform;
using Snapario.Record;
using Snapario.Shelf;
using Windows.UI;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// The strip beside a screenshot that is getting longer: Done at the top, and under it the
/// picture so far and one line on what to do next. Snapario's own windows are left out of what is
/// captured, so it never shows in it. There is one window, kept hidden between captures.
/// </summary>
sealed class LongCaptureStrip : Window
{
    static LongCaptureStrip? shared;

    /// <summary>The strip and the small picture in it, and the space to the page, in points.</summary>
    const double Wide = 140, Across = 100, Gap = 8;
    /// <summary>What is above and below the picture: the margins, the buttons and the words.</summary>
    const double Around = 8 + 34 + 8 + 28 + 8 + 8 + 54 + 8;

    LongCapture? capture;
    readonly StackPanel body = new() { Padding = new Thickness(8), Spacing = 8, Width = Wide, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Button done, cancel, scroll;
    readonly TextBlock scrollWords = new() { FontSize = 12 };
    readonly FontIcon doneKey = new() { Glyph = "\uE751", FontSize = 12, Opacity = 0.75 };
    readonly Image picture = new() { Width = Across, Stretch = Stretch.Fill };
    readonly Border frame;
    readonly TextBlock message = new() { FontSize = 12, TextWrapping = TextWrapping.WrapWholeWords, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) };
    readonly ProgressRing ring = new() { Width = 18, Height = 18, IsActive = false, Visibility = Visibility.Collapsed };
    readonly Grid buttons = new() { Height = 34, ColumnSpacing = 4 };
    WriteableBitmap? bitmap;
    /// <summary>Its top left in desktop pixels, and the pixels to a point there.</summary>
    Core.Point corner;
    double scale = 1;

    public static LongCaptureStrip Show(Core.Rect area, LongCapture capture)
    {
        shared ??= new LongCaptureStrip();
        shared.Attach(area, capture);
        return shared;
    }

    /// <summary>How many times its width the small picture may be high beside this place.</summary>
    public static double Room(Core.Rect area)
    {
        var screen = RecordingPlace.ScreenOf(area);
        return screen is null ? 1 : Math.Max(0.4, (Height(area, screen) - Around) / Across);
    }

    static double Height(Core.Rect area, Screen screen) =>
        Math.Min(Math.Min(Math.Max(area.Height / screen.Scale + 24, 320), 620), screen.WorkArea.Height / screen.Scale);

    LongCaptureStrip()
    {
        Title = "Scrolling capture";
        this.MakeFloating(takesFocus: false);
        SystemBackdrop = new DesktopAcrylicBackdrop();
        var round = 2;
        DwmSetWindowAttribute(this.Handle(), DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        done = Chrome.Primary(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { new TextBlock { Text = "Done", VerticalAlignment = VerticalAlignment.Center }, doneKey },
        }, () => _ = capture?.Done());
        done.HorizontalAlignment = HorizontalAlignment.Stretch;
        done.MinHeight = 34;
        AutomationProperties.SetAutomationId(done, "longDone");
        AutomationProperties.SetName(done, "Done");
        cancel = Chrome.Quiet(new FontIcon { Glyph = "\uE711", FontSize = 11 }, () => capture?.Cancel());
        cancel.MinHeight = 34;
        AutomationProperties.SetAutomationId(cancel, "longCancel");
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(cancel, 1);
        buttons.Children.Add(done);
        buttons.Children.Add(cancel);

        frame = new Border { Width = Across, CornerRadius = new CornerRadius(5), Child = picture, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAutomationId(picture, "longPreview");
        AutomationProperties.SetAutomationId(message, "longMessage");
        scroll = Chrome.Quiet(scrollWords, () => capture?.ToggleScrolling());
        scroll.HorizontalAlignment = HorizontalAlignment.Stretch;
        scroll.MinHeight = 28;
        AutomationProperties.SetAutomationId(scroll, "longAuto");
        body.Children.Add(new Grid { Children = { buttons, ring } });
        body.Children.Add(scroll);
        body.Children.Add(frame);
        body.Children.Add(message);
        var root = new Grid { RequestedTheme = ElementTheme.Dark, Background = new SolidColorBrush(Color.FromArgb(232, 26, 27, 31)) };
        root.Children.Add(body);
        Content = root;
        body.SizeChanged += (_, _) => Fit();
        HideUntilDrawn();
    }

    /// <summary>A new window is a black box until its first frame, which on a slow PC takes a while.</summary>
    void HideUntilDrawn()
    {
        void Hide(int hidden) => DwmSetWindowAttribute(this.Handle(), DWMWA_CLOAK, ref hidden, sizeof(int));
        Hide(1);
        var frames = 0;
        void Drawn(object? sender, object args)
        {
            // It is asked for before the frame is drawn, so the third time round the first is out.
            if (!body.IsLoaded || ++frames < 3) return;
            CompositionTarget.Rendering -= Drawn;
            Hide(0);
        }
        CompositionTarget.Rendering += Drawn;
    }

    void Attach(Core.Rect area, LongCapture capture)
    {
        this.capture = capture;
        bitmap = null;
        picture.Source = null;
        frame.Visibility = Visibility.Collapsed;
        if (RecordingPlace.ScreenOf(area) is { } screen)
        {
            scale = screen.Scale;
            corner = Place(area, screen);
        }
        Update();
        Fit();
        this.ShowQuietly();
        // A window made for another display is resized by Windows as it gets there.
        DispatcherQueue.TryEnqueue(Fit);
    }

    /// <summary>
    /// To the right of the place, or the left where the right is full. A place as wide as the
    /// screen gets it inside, on the right. In desktop pixels.
    /// </summary>
    static Core.Point Place(Core.Rect area, Screen screen)
    {
        var room = screen.WorkArea;
        double width = Wide * screen.Scale, height = Height(area, screen) * screen.Scale, gap = Gap * screen.Scale;
        var y = Math.Max(room.MinY, Math.Min(area.MinY, room.MaxY - height));
        var sides = new[] { area.MaxX + gap, area.MinX - gap - width }
            .Where(x => x >= room.MinX && x + width <= room.MaxX).ToList();
        var shelf = App.Current!.Panel is { IsShown: true } panel ? panel.Frame : Core.Rect.Null;
        var clear = sides.Where(x => shelf.IsNull || !shelf.Intersects(new Core.Rect(x, y, width, height))).ToList();
        var at = clear.Count > 0 ? clear[0] : sides.Count > 0 ? sides[0] : Math.Min(area.MaxX, room.MaxX) - width - 16 * screen.Scale;
        return new Core.Point(at, y);
    }

    void Fit()
    {
        if (capture is null) return;
        body.Measure(new Windows.Foundation.Size(Wide, double.PositiveInfinity));
        if (body.DesiredSize.Height <= 0) return;
        this.Place(new Core.Rect(corner.X, corner.Y, Math.Ceiling(Wide * scale), Math.Ceiling(body.DesiredSize.Height * scale)));
    }

    /// <summary>Shows the capture as it is now.</summary>
    public void Update()
    {
        if (capture is not { } now) return;
        var saving = now.State == LongCapture.Phase.Saving;
        buttons.Opacity = saving ? 0 : 1;
        buttons.IsHitTestVisible = !saving;
        ring.IsActive = saving;
        ring.Visibility = saving ? Visibility.Visible : Visibility.Collapsed;
        doneKey.Visibility = now.TakesKeys ? Visibility.Visible : Visibility.Collapsed;
        // Nothing about scrolling by itself shows until it is turned on, but for the offer.
        scroll.Visibility = (LongCapture.StartsItself || now.OffersItself) && !saving ? Visibility.Visible : Visibility.Collapsed;
        scrollWords.Text = now.ScrollsItself ? "Pause" : now.OffersItself ? "Scroll for me" : "Auto-scroll";
        // The offer goes under the words, out of the way of what is being done.
        var place = now.OffersItself ? body.Children.Count - 1 : 1;
        var at = body.Children.IndexOf(scroll);
        if (at != place) body.Children.Move((uint)at, (uint)place);
        scroll.IsEnabled = now.State != LongCapture.Phase.Full;
        AutomationProperties.SetName(scroll, scrollWords.Text);
        var hint = now.WasAsked ? "Cancel" : "Keep only the short screenshot";
        ToolTipService.SetToolTip(cancel, hint);
        AutomationProperties.SetName(cancel, hint);
        if (now.Preview is { } small)
        {
            var fresh = bitmap is null || bitmap.PixelWidth != small.Width || bitmap.PixelHeight != small.Height;
            if (fresh) picture.Source = bitmap = new WriteableBitmap(small.Width, small.Height);
            Bitmaps.Update(bitmap!, small.CopyBgra);
            picture.Height = Math.Max(1, Across * small.Height / small.Width);
            frame.Visibility = Visibility.Visible;
            frame.Opacity = now.State == LongCapture.Phase.Lost ? 0.45 : 1;
        }
        var words = now.Message;
        if (message.Text != words) message.Text = words;
        Fit();
    }

    /// <summary>Where the small picture is, in desktop pixels, for the finished one to lift off from.</summary>
    public Core.Rect PicturePlace
    {
        get
        {
            if (frame.Visibility != Visibility.Visible || Content is not UIElement root) return Core.Rect.Null;
            var at = picture.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(0, 0));
            return new Core.Rect(corner.X + at.X * scale, corner.Y + at.Y * scale, Across * scale, picture.Height * scale);
        }
    }

    /// <summary>Goes, unless another capture has it by now.</summary>
    public void Leave(LongCapture from)
    {
        if (capture != from) return;
        capture = null;
        picture.Source = null;
        bitmap = null;
        AppWindow.Hide();
    }
}

/// <summary>Words over the top of the page, where the eyes are. It takes no clicks and is in no picture.</summary>
sealed class LongCaptureHint : IDisposable
{
    readonly LayeredWindow layer = new();

    public LongCaptureHint(Core.Rect area, string text, bool up = false)
    {
        // Out of the picture even under a check, as it lies on the very page being followed.
        SetWindowDisplayAffinity(layer.Handle, WDA_EXCLUDEFROMCAPTURE);
        var scale = RecordingPlace.ScreenOf(area)?.Scale ?? 1;
        var font = Drawing.Font(13, SkiaSharp.SKFontStyleWeight.Medium);
        var line = (up ? "↑  " : "↓  ") + text;
        double width = Drawing.Width(line, font) + 32, height = 34, room = 8;
        int pixelsWide = (int)Math.Ceiling((width + room * 2) * scale), pixelsHigh = (int)Math.Ceiling((height + room * 2) * scale);
        layer.Draw(pixelsWide, pixelsHigh, (int)(area.MidX - pixelsWide / 2.0), (int)(area.MinY + (12 - room) * scale), 1, canvas =>
        {
            canvas.Scale((float)scale);
            var capsule = new Core.Rect(room, room, width, height);
            Drawing.Capsule(canvas, capsule);
            Drawing.Text(canvas, line, capsule.MidX, Drawing.Middle(font, capsule.MinY, height), font, Drawing.White, centered: true);
        });
    }

    public void Dispose() => layer.Dispose();
}
