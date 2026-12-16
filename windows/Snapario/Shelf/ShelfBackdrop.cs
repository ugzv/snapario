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
            controller = new DesktopAcrylicController();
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
        var tint = dark ? Color.FromArgb(255, 32, 32, 34) : Color.FromArgb(255, 239, 239, 240);
        if (controller is not null)
        {
            controller.TintColor = controller.FallbackColor = tint;
            controller.TintOpacity = 0.72f;
        }
        else if (root is Panel host) host.Background = new SolidColorBrush(tint);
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
