using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Snapario.Shelf;

/// <summary>
/// Acrylic that stays acrylic, in the colours Windows gives its own flyouts. The shelf never takes focus, so the window is always inactive,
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
            controller = new DesktopAcrylicController { Kind = DesktopAcrylicKind.Base };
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
        if (controller is null && root is Panel host) host.Background = Fluent.Window(dark);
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
