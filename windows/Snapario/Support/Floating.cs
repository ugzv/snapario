using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Snapario.Capture;
using Snapario.Platform;
using Windows.Graphics;
using static Snapario.Platform.Native;

namespace Snapario;

/// <summary>
/// Makes a WinUI window one of Snapario's floating ones, as an NSPanel is on a Mac: no frame or
/// title bar, no taskbar button, above other windows, and left out of every screen capture.
/// Places and sizes are desktop pixels.
/// </summary>
static class Floating
{
    public static IntPtr Handle(this Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    public static void MakeFloating(this Window window, bool onTop = true, bool resizable = false, bool takesFocus = true)
    {
        var hwnd = window.Handle();
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(hasBorder: resizable, hasTitleBar: false);
            presenter.IsResizable = resizable;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = onTop;
        }
        window.AppWindow.IsShownInSwitchers = false;
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW;
        if (!takesFocus) ex |= WS_EX_NOACTIVATE;
        if (!resizable)
        {
            // The presenter can leave a raised edge. It eats into the shelf and recording controls.
            const long caption = 0x00C00000, thickFrame = 0x00040000;
            const long windowEdge = 0x100, clientEdge = 0x200, staticEdge = 0x20000;
            SetWindowLongPtr(hwnd, GWL_STYLE, GetWindowLongPtr(hwnd, GWL_STYLE) & ~(caption | thickFrame));
            ex &= ~(windowEdge | clientEdge | staticEdge);
        }
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, ex & ~WS_EX_APPWINDOW);
        const uint frameChanged = 0x20;
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, frameChanged | SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOMOVE | SWP_NOSIZE);
        ScreenShooter.Hide(hwnd);
    }

    /// <summary>
    /// Rounds the window's corners by so many points, or fully with none given. A frameless tool
    /// window can stay square even with the Windows 11 corner preference, so the window itself is
    /// clipped: the backdrop and the clickable area then follow the same curve.
    /// </summary>
    public static void Round(this Window window, double? corner = null)
    {
        window.AppWindow.Changed += (_, change) =>
        {
            if (!change.DidSizeChange) return;
            var size = window.AppWindow.Size;
            var across = corner is double points ? (int)Math.Round(2 * points * window.Scale()) : size.Height;
            var region = CreateRoundRectRgn(0, 0, size.Width + 1, size.Height + 1, across, across);
            // Windows takes ownership only on success.
            if (region != IntPtr.Zero && SetWindowRgn(window.Handle(), region, true) == 0) DeleteObject(region);
        };
    }

    /// <summary>Places the window at a desktop rect, in pixels.</summary>
    public static void Place(this Window window, Core.Rect desktop)
    {
        // Windows sizes a window anew as it moves to a screen with another scale, so it goes there first.
        if (Platform.Screen.All().Holding(desktop) is { } home && home.Scale != window.Scale())
            window.AppWindow.Move(new PointInt32((int)desktop.X, (int)desktop.Y));
        window.AppWindow.MoveAndResize(new RectInt32((int)desktop.X, (int)desktop.Y, (int)Math.Ceiling(desktop.Width), (int)Math.Ceiling(desktop.Height)));
    }

    /// <summary>The window's scale: how many pixels one of its points takes on its display.</summary>
    public static double Scale(this Window window) => GetDpiForWindow(window.Handle()) / 96.0;

    /// <summary>
    /// A new window is a black box under a white title bar until its first frame, which on a slow
    /// PC takes a while. This keeps it out of sight until then. Call it before the window is shown.
    /// </summary>
    public static void HideUntilDrawn(this Window window)
    {
        void Hide(int hidden) => DwmSetWindowAttribute(window.Handle(), DWMWA_CLOAK, ref hidden, sizeof(int));
        Hide(1);
        var frames = 0;
        void Drawn(object? sender, object args)
        {
            // It is asked for before the frame is drawn, so the third time round the first is out.
            if (window.Content is not FrameworkElement { IsLoaded: true } || ++frames < 3) return;
            CompositionTarget.Rendering -= Drawn;
            Hide(0);
        }
        CompositionTarget.Rendering += Drawn;
        window.WhenClosed(() => CompositionTarget.Rendering -= Drawn);
    }

    /// <summary>
    /// Does this once the window closes. A handler on Closed that stays there and refers to the window
    /// keeps it, and all that is in it, in memory for good: use this one, which goes when it has run.
    /// </summary>
    public static void WhenClosed(this Window window, Action then)
    {
        void Gone(object sender, WindowEventArgs e)
        {
            window.Closed -= Gone;
            then();
        }
        window.Closed += Gone;
    }

    /// <summary>Shows it without taking the keyboard from the app in front.</summary>
    public static void ShowQuietly(this Window window) => window.AppWindow.Show(activateWindow: false);
}
