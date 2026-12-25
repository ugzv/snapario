using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FontWeight = Windows.UI.Text.FontWeight;
using IconPath = Microsoft.UI.Xaml.Shapes.Path;

namespace Snapario.Shelf;

/// <summary>The same keys select the Fluent glyph in a menu and the drawing on the shelf.</summary>
static class ShelfGlyphs
{
    public const string Close = "", Camera = "", Video = "", More = "", Play = "";
    public const string Check = "", Edit = "", Copy = "", Folder = "", Refresh = "";
    public const string Pin = "", Unpin = "", Eye = "", EyeHidden = "", Person = "";
    public const string Download = "", Sparkle = "\uE735", Pictures = "", Stack = "\uE81E", Compare = "\uE90C";
    public const string Combine = "", Terminal = "", Open = "", Swap = "", Arrows = "";
    public const string File = "", Photo = "", Library = "", Clear = "\uE894", Palette = "\uE790", Select = "\uE762";

    // Drawn on a 16-point square. Keep the line weights and the centres of the controls
    // consistent even on a PC with a different version of the system icon font.
    public static string? Drawing(string glyph) => glyph switch
    {
        Close => "M4 4 L12 12 M12 4 L4 12",
        Arrows => "M2 8 H14 M5 5 L2 8 L5 11 M11 5 L14 8 L11 11",
        Clear => "M1.5 3.5 H14.5 M1.5 8 H6 M1.5 12.5 H5 M9 8 L14 13 M14 8 L9 13",
        Camera => "M3.3 4.5 H4.6 L5.55 3.1 Q5.85 2.6 6.5 2.6 H9.5 Q10.15 2.6 10.45 3.1 L11.4 4.5 H12.7 Q14.6 4.5 14.6 6.4 V11.5 Q14.6 13.4 12.7 13.4 H3.3 Q1.4 13.4 1.4 11.5 V6.4 Q1.4 4.5 3.3 4.5 Z M10.45 8.9 A2.45 2.45 0 1 1 5.55 8.9 A2.45 2.45 0 1 1 10.45 8.9 Z M12.45 6.6 H12.5",
        Video => "M3.4 3.75 H8.4 Q10.4 3.75 10.4 5.75 V10.25 Q10.4 12.25 8.4 12.25 H3.4 Q1.4 12.25 1.4 10.25 V5.75 Q1.4 3.75 3.4 3.75 Z M10.4 6.75 L13.75 4.4 Q14.6 3.85 14.6 4.9 V11.1 Q14.6 12.15 13.75 11.6 L10.4 9.25",
        More => "M3.5 8 H3.55 M8 8 H8.05 M12.45 8 H12.5",
        Play => "M4 3 Q4 1.9 5 2.5 L13 7.3 Q14 8 13 8.7 L5 13.5 Q4 14.1 4 13 Z",
        Check => "M2.8 8.3 L6.3 11.8 L13.4 4.2",
        Edit => "M2 14 L2.9 10.5 L11.15 2.25 Q12.35 1.05 13.55 2.25 L13.75 2.45 Q14.95 3.65 13.75 4.85 L5.5 13.1 Z M9.8 3.6 L12.4 6.2",
        Eye => "M1.1 8 Q3.8 3.3 8 3.3 Q12.2 3.3 14.9 8 Q12.2 12.7 8 12.7 Q3.8 12.7 1.1 8 Z M10 8 A2 2 0 1 1 6 8 A2 2 0 1 1 10 8 Z",
        EyeHidden => "M2.1 2.1 L13.9 13.9 M3.65 5 Q2.2 6.1 1.1 8 Q4 13.2 9.55 12.45 M6.55 3.5 Q11.9 2.7 14.9 8 Q14.25 9.45 12.85 10.5 M6 7.8 Q5.95 10.1 8.25 10",
        Refresh => "M13.45 7 A5.55 5.55 0 1 0 12.95 10.5 M13.5 3.25 V7 H9.8",
        Sparkle => "M6.5 3.5 Q7.1 8.4 11.9 9 Q7.1 9.6 6.5 14.5 Q5.9 9.6 1.1 9 Q5.9 8.4 6.5 3.5 Z M12.5 1.5 V5.7 M10.4 3.6 H14.6",
        Palette => "M8 1.7 A6.3 6.3 0 1 0 8 14.3 Q9.7 14.3 9.4 12.7 Q9 10.9 10.8 10.9 H12.3 Q14.3 10.9 14.3 8.4 Q14 1.7 8 1.7 Z M4.9 8.4 H4.95 M6 5.3 H6.05 M9.4 4.7 H9.45 M11.5 7.2 H11.55",
        Pin => "M9 1.5 L14.5 7 M10 2.5 L6.2 5.5 L3.2 5.7 L10.3 12.8 L10.5 9.8 L13.5 6 M6.7 9.3 L1.8 14.2",
        Download => "M8 1.8 V10 M4.7 6.7 L8 10 L11.3 6.7 M2.3 10.7 V12.3 Q2.3 14 4 14 H12 Q13.7 14 13.7 12.3 V10.7",
        Pictures or Photo => "M3.4 2.5 H12.6 Q14.5 2.5 14.5 4.4 V11.6 Q14.5 13.5 12.6 13.5 H3.4 Q1.5 13.5 1.5 11.6 V4.4 Q1.5 2.5 3.4 2.5 Z M1.9 12.7 L6.2 8.4 L9 11.2 L11.2 9 L14.2 12 M10.8 5.8 A0.6 0.6 0 1 1 9.6 5.8 A0.6 0.6 0 1 1 10.8 5.8 Z",
        Compare => "M3.5 2.5 H12.5 Q14.5 2.5 14.5 4.5 V11.5 Q14.5 13.5 12.5 13.5 H3.5 Q1.5 13.5 1.5 11.5 V4.5 Q1.5 2.5 3.5 2.5 Z M8 2.5 V13.5",
        Stack => "M8 1.5 L14.4 4.9 L8 8.3 L1.6 4.9 Z M1.6 8 L8 11.4 L14.4 8 M1.6 11.1 L8 14.5 L14.4 11.1",
        _ => null,
    };
}

/// <summary>Small helpers for building the shelf's views in code.</summary>
static class Ui
{
    /// <summary>True while the shelf draws on a dark theme. Set by the shelf's view.</summary>
    public static bool Dark { get; set { field = value; Contrasted = Contrast.On; } }
    /// <summary>True while the shelf draws in a contrast theme's own colours. Read when <see cref="Dark"/> is set.</summary>
    public static bool Contrasted { get; private set; }
    /// <summary>How many pixels one point takes on the screen the shelf is on.</summary>
    public static double Scale = 1;

    public static readonly FontFamily Icons = new("Segoe Fluent Icons");

    /// <summary>The text colour of the current theme at an opacity: the Mac's .primary.opacity().</summary>
    public static SolidColorBrush Ink(double opacity)
    {
        if (Contrasted) return Contrast.Ink(opacity);
        var level = Dark ? (byte)255 : (byte)0;
        return new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), level, level, level));
    }

    public static SolidColorBrush Rgb(byte r, byte g, byte b, double opacity = 1) =>
        new(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), r, g, b));

    public static SolidColorBrush White(double opacity = 1) => Rgb(255, 255, 255, opacity);
    public static SolidColorBrush Black(double opacity = 1) => Rgb(0, 0, 0, opacity);

    /// <summary>A shelf drawing, scaled as a vector at the display's resolution.</summary>
    public static FrameworkElement Art(string glyph, double size, Brush? color = null)
    {
        if (ShelfGlyphs.Drawing(glyph) is not string drawing) return Glyph(glyph, size, color);
        var path = (IconPath)XamlReader.Load($"""
            <Path xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  Width="16" Height="16" Data="{drawing}" Stretch="None"
                  StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" />
            """);
        path.Stroke = color ?? Ink(1);
        path.StrokeThickness = glyph switch
        {
            ShelfGlyphs.More => 2.5,
            ShelfGlyphs.Close or ShelfGlyphs.Check => 1.8,
            _ => 1.45,
        };
        if (glyph is ShelfGlyphs.Play or ShelfGlyphs.Sparkle) path.Fill = path.Stroke;
        return new Viewbox
        {
            Width = size, Height = size, Child = path,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
    }

    public static TextBlock Text(string text, double size = 12, FontWeight? weight = null, Brush? color = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = color ?? Ink(0.9),
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static FontIcon Glyph(string glyph, double size, Brush? color = null) => new()
    {
        Glyph = glyph,
        FontFamily = Icons,
        FontSize = size,
        Foreground = color ?? Ink(0.9),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>An icon that takes the colour of whatever it sits in, as text does.</summary>
    public static FontIcon Inheriting(string glyph, double size) => new()
    {
        Glyph = glyph,
        FontFamily = Icons,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>An icon and a word side by side, for a pill.</summary>
    public static StackPanel Labelled(string glyph, string text, double size = 12)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(glyph is ShelfGlyphs.Stack or ShelfGlyphs.Compare or ShelfGlyphs.Clear
            ? Art(glyph, size + 1, Ink(0.65)) : Inheriting(glyph, size - 1));
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    public static string Plural(int count, string one, string many) => count == 1 ? one : many;

    /// <summary>The time a button takes to light up under the pointer, or none when Windows has animations off.</summary>
    public static ScalarTransition? HoverFade => Capture.Calm.On ? null : new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) };

    /// <summary>Cuts a view to a rounded shape, as the Mac's clipShape does. Stays right as the view changes size.</summary>
    public static void RoundClip(FrameworkElement view, double radius)
    {
        void Apply()
        {
            if (view.ActualWidth <= 0 || view.ActualHeight <= 0) return;
            var visual = ElementCompositionPreview.GetElementVisual(view);
            var geometry = visual.Compositor.CreateRoundedRectangleGeometry();
            geometry.Size = new Vector2((float)view.ActualWidth, (float)view.ActualHeight);
            geometry.CornerRadius = new Vector2((float)radius);
            visual.Clip = visual.Compositor.CreateGeometricClip(geometry);
        }
        view.SizeChanged += (_, _) => Apply();
        Apply();
    }

    /// <summary>
    /// A button with no look of its own: whatever is drawn in it stays as it is, and the content
    /// reacts to the pointer through <paramref name="hover"/>.
    /// </summary>
    public static Button Plain(object content, Action click, Action<bool>? hover = null)
    {
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(0),
            MinHeight = 0,
            MinWidth = 0,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            Template = PlainTemplate.Value,
            IsTabStop = false,
        };
        button.Click += (_, _) => click();
        if (hover is not null)
        {
            button.PointerEntered += (_, _) => hover(true);
            button.PointerExited += (_, _) => hover(false);
            button.PointerCanceled += (_, _) => hover(false);
            // A click ends with this too, and leaves the pointer where it was.
            button.PointerCaptureLost += (_, _) => hover(button.IsPointerOver);
        }
        return button;
    }

    static readonly Lazy<ControlTemplate> PlainTemplate = new(() => (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
        """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <ContentPresenter Background="{TemplateBinding Background}" CornerRadius="{TemplateBinding CornerRadius}"
            Padding="{TemplateBinding Padding}" Content="{TemplateBinding Content}"
            HorizontalContentAlignment="Center" VerticalContentAlignment="Center" />
        </ControlTemplate>
        """));

    // The two kinds of rectangle, point and size, are Snapario.Core's everywhere in the shelf.
    public static Windows.Foundation.Rect ToXaml(Core.Rect r) => new(r.X, r.Y, r.Width, r.Height);
    public static Core.Rect ToCore(Windows.Foundation.Rect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>The rect of <paramref name="view"/> as seen from <paramref name="from"/>, in points.</summary>
    public static Core.Rect Bounds(FrameworkElement view, UIElement from) =>
        ToCore(view.TransformToVisual(from).TransformBounds(new Windows.Foundation.Rect(0, 0, view.ActualWidth, view.ActualHeight)));

    public static string Clock(double seconds)
    {
        var whole = (int)Math.Floor(Math.Max(seconds, 0));
        return whole >= 3600 ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}" : $"{whole / 60}:{whole % 60:00}";
    }
}
