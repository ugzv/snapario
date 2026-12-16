using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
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

    /// <summary>Places the window at a desktop rect, in pixels.</summary>
    public static void Place(this Window window, Core.Rect desktop) =>
        window.AppWindow.MoveAndResize(new RectInt32((int)desktop.X, (int)desktop.Y, (int)Math.Ceiling(desktop.Width), (int)Math.Ceiling(desktop.Height)));

    /// <summary>The window's scale: how many pixels one of its points takes on its display.</summary>
    public static double Scale(this Window window) => GetDpiForWindow(window.Handle()) / 96.0;

    /// <summary>Shows it without taking the keyboard from the app in front.</summary>
    public static void ShowQuietly(this Window window) => window.AppWindow.Show(activateWindow: false);
}
