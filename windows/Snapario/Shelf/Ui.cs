using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Windows.UI;
using FontWeight = Windows.UI.Text.FontWeight;

namespace Snapario.Shelf;

/// <summary>Small helpers for building the shelf's views in code.</summary>
static class Ui
{
    /// <summary>True while the shelf draws on a dark theme. Set by the shelf's view.</summary>
    public static bool Dark { get; set { field = value; Contrasted = Contrast.On; } }
    /// <summary>True while the shelf draws in a contrast theme's own colours. Read when <see cref="Dark"/> is set.</summary>
    public static bool Contrasted { get; private set; }
    /// <summary>How many pixels one point takes on the screen the shelf is on.</summary>
    public static double Scale = 1;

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

    public static TextBlock Text(string text, double size = 12, FontWeight? weight = null, Brush? color = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = color ?? Ink(0.9),
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// An icon, sharp on the screen it is shown on. Without a colour it takes that of whatever it sits
    /// in, as text does. Its size is 16 beside words and on a small button, 20 above a word, and 12 on a picture.
    /// <paramref name="bold"/> is for a bar of tools.
    /// </summary>
    public static PathIcon Icon(Glyph glyph, double size = 16, Brush? color = null, bool bold = false)
    {
        var icon = new PathIcon { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (color is not null) icon.Foreground = color;
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        double drawn = 0;
        XamlRoot? root = null;
        void Draw()
        {
            var scale = icon.XamlRoot?.RasterizationScale ?? 1;
            if (scale == drawn) return;
            drawn = scale;
            icon.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Core.Icons.Data(glyph, size, scale, bold));
        }
        // The window may move to a screen of another scale.
        void Changed(XamlRoot sender, XamlRootChangedEventArgs args) => Draw();
        icon.Loaded += (_, _) =>
        {
            Draw();
            if (root is not null) root.Changed -= Changed;
            root = icon.XamlRoot;
            if (root is not null) root.Changed += Changed;
        };
        icon.Unloaded += (_, _) =>
        {
            if (icon.IsLoaded || root is null) return;
            root.Changed -= Changed;
            root = null;
        };
        return icon;
    }

    /// <summary>An icon and a word side by side, for a pill.</summary>
    public static StackPanel Labelled(Glyph glyph, string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Icon(glyph));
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
