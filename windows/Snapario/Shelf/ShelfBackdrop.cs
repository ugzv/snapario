using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Snapario.Shelf;

/// <summary>
/// Acrylic that stays acrylic. The shelf never takes focus, so the window is always inactive,
/// and Windows' own acrylic turns to a flat colour in a window that is. This keeps it frosted.
/// </summary>
sealed class ShelfBackdrop : SystemBackdrop
{
    DesktopAcrylicController? controller;
    SystemBackdropConfiguration? configuration;
    FrameworkElement? root;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        configuration = new SystemBackdropConfiguration { IsInputActive = true };
        root = xamlRoot.Content as FrameworkElement;
        if (DesktopAcrylicController.IsSupported())
        {
            controller = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Thin };
            controller.AddSystemBackdropTarget(target);
            controller.SetSystemBackdropConfiguration(configuration);
        }
        if (root is null) return;
        Theme();
        root.ActualThemeChanged += Changed;
    }

    void Changed(FrameworkElement sender, object args) => Theme();

    void Theme()
    {
        if (configuration is null || root is null) return;
        var dark = root.ActualTheme == ElementTheme.Dark;
        configuration.Theme = dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
        configuration.IsHighContrast = Contrast.On;
        if (Contrast.On) configuration.HighContrastBackgroundColor = Contrast.Window.Color;
        var fallback = Contrast.On ? Contrast.Window.Color : dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 220, 228, 240);
        if (controller is not null)
        {
            controller.FallbackColor = fallback;
            controller.TintColor = dark ? Color.FromArgb(255, 26, 26, 26) : Color.FromArgb(255, 247, 250, 255);
            controller.TintOpacity = dark ? 0.46f : 0.35f;
            controller.LuminosityOpacity = dark ? 0.72f : 0.65f;
        }
        else if (root is Panel host) host.Background = new SolidColorBrush(fallback);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        base.OnTargetDisconnected(disconnectedTarget);
        if (root is not null) root.ActualThemeChanged -= Changed;
        controller?.RemoveSystemBackdropTarget(disconnectedTarget);
        controller?.Dispose();
        controller = null;
        configuration = null;
        root = null;
    }
}

/// <summary>Light on the glass. The edges stay visible even when Windows disables acrylic.</summary>
static class Glass
{
    public const double Corner = 22;

    static LinearGradientBrush Wash(double x, double y, params (double at, SolidColorBrush brush)[] stops)
    {
        var fill = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(x, y) };
        foreach (var (at, brush) in stops) fill.GradientStops.Add(new GradientStop { Offset = at, Color = brush.Color });
        return fill;
    }

    public static Brush Surface() => Ui.Contrasted ? Contrast.Window : Ui.Dark
        ? Chrome.DarkGlass(0.065, 0.005)
        : Wash(0.65, 1,
            (0, Ui.White(0.55)),
            (0.32, Ui.Rgb(137, 187, 255, 0.15)),
            (0.68, Ui.Rgb(183, 166, 242, 0.18)),
            (1, Ui.Rgb(135, 206, 245, 0.21)));

    public static Brush Rim() => Ui.Contrasted ? Contrast.Text : Ui.Dark
        ? Chrome.DarkGlass(0.21, 0.075)
        : Wash(0.55, 1, (0, Ui.White(0.98)), (0.36, Ui.White(0.56)), (0.74, Ui.White(0.24)), (1, Ui.White(0.88)));

    public static Brush Pane() => Ui.Contrasted ? Contrast.Face : Ui.Dark
        ? Chrome.DarkGlass(0.075, 0.04)
        : Wash(0.28, 1, (0, Ui.White(0.53)), (1, Ui.White(0.27)));

    public static Brush Button(bool hover) => Ui.Contrasted ? Contrast.Face : Ui.Dark
        ? Chrome.DarkGlass(hover ? 0.22 : 0.13, hover ? 0.13 : 0.055)
        : Wash(0, 1, (0, Ui.White(hover ? 0.95 : 0.77)), (1, Ui.White(hover ? 0.52 : 0.31)));

    // The light follows the hand across the rim without tinting the screenshots.
    public static Border Reflection(Grid root, Func<bool> hasPointer)
    {
        var highlight = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute, RadiusX = 105, RadiusY = 105,
            GradientStops =
            {
                new GradientStop { Color = Ui.White(0.9).Color },
                new GradientStop { Offset = 1, Color = Ui.White(0).Color },
            },
        };
        var edge = new Border
        {
            CornerRadius = new CornerRadius(Corner), BorderThickness = new Thickness(2),
            BorderBrush = highlight, IsHitTestVisible = false, Opacity = 0,
        };
        root.PointerMoved += (_, e) =>
        {
            if (Capture.Calm.On || Ui.Contrasted || !hasPointer()) { edge.Opacity = 0; return; }
            highlight.Center = highlight.GradientOrigin = e.GetCurrentPoint(root).Position;
            edge.Opacity = Ui.Dark ? 0.35 : 1;
        };
        root.PointerExited += (_, _) => edge.Opacity = 0;
        return edge;
    }
}
