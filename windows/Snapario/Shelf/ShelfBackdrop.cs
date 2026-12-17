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
        var fallback = dark ? Color.FromArgb(255, 20, 28, 46) : Color.FromArgb(255, 220, 228, 240);
        if (controller is not null)
        {
            controller.FallbackColor = fallback;
            controller.TintColor = dark ? Color.FromArgb(255, 14, 23, 43) : Color.FromArgb(255, 247, 250, 255);
            controller.TintOpacity = dark ? 0.36f : 0.35f;
            controller.LuminosityOpacity = dark ? 0.60f : 0.65f;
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

    public static Brush Surface() => Ui.Dark
        ? Wash(0.65, 1,
            (0, Ui.Rgb(141, 197, 255, 0.26)),
            (0.36, Ui.Rgb(19, 34, 61, 0.38)),
            (0.72, Ui.Rgb(102, 83, 171, 0.19)),
            (1, Ui.Rgb(69, 158, 200, 0.23)))
        : Wash(0.65, 1,
            (0, Ui.White(0.55)),
            (0.32, Ui.Rgb(137, 187, 255, 0.15)),
            (0.68, Ui.Rgb(183, 166, 242, 0.18)),
            (1, Ui.Rgb(135, 206, 245, 0.21)));

    public static Brush Rim() => Wash(0.55, 1,
        (0, Ui.White(Ui.Dark ? 0.66 : 0.98)), (0.36, Ui.White(Ui.Dark ? 0.21 : 0.56)),
        (0.74, Ui.White(Ui.Dark ? 0.08 : 0.24)), (1, Ui.White(Ui.Dark ? 0.38 : 0.88)));

    public static Brush Pane() => Ui.Dark
        ? Wash(0.28, 1, (0, Ui.Rgb(186, 218, 255, 0.18)), (1, Ui.Rgb(139, 158, 213, 0.055)))
        : Wash(0.28, 1, (0, Ui.White(0.53)), (1, Ui.White(0.27)));

    public static Brush Button(bool hover) => Wash(0, 1,
        (0, Ui.White((Ui.Dark ? 0.28 : 0.77) + (hover ? 0.18 : 0))),
        (1, Ui.White((Ui.Dark ? 0.07 : 0.31) + (hover ? 0.21 : 0))));

    // The light follows the hand across the rim without tinting the screenshots.
    public static Border Reflection(Grid root)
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
            if (Capture.Calm.On) { edge.Opacity = 0; return; }
            highlight.Center = highlight.GradientOrigin = e.GetCurrentPoint(root).Position;
            edge.Opacity = 1;
        };
        root.PointerExited += (_, _) => edge.Opacity = 0;
        return edge;
    }
}
