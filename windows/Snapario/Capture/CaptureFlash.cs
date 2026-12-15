using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// A short white flash over what was captured, the visual click of a shutter, for when no card
/// lifts off it. The window's own opacity is faded, so it does not stay white while the capture
/// is saved.
/// </summary>
static class CaptureFlash
{
    const string ClassName = "SnaparioFlash";
    const double Strength = 0.5;
    const double Duration = 0.35;
    static bool registered;
    static readonly WndProc proc = (h, m, w, l) => DefWindowProc(h, m, w, l);

    /// <summary>Flashes over <paramref name="area"/>, in desktop pixels.</summary>
    public static void Show(Rect area)
    {
        if (area.IsEmpty) return;
        if (!registered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
                hInstance = GetModuleHandle(null),
                hbrBackground = GetStockObject(0 /* WHITE_BRUSH */),
                lpszClassName = ClassName,
            };
            RegisterClassEx(ref wc);
            registered = true;
        }
        var box = area.Integral();
        // Layered, so its opacity can fade; transparent to clicks; never takes the keyboard.
        const uint ex = (uint)(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        var window = CreateWindowEx(ex, ClassName, null, unchecked((uint)WS_POPUP),
            (int)box.X, (int)box.Y, (int)box.Width, (int)box.Height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (window == IntPtr.Zero) return;
        ScreenShooter.Hide(window);
        SetLayeredWindowAttributes(window, 0, (byte)(255 * Strength), LWA_ALPHA);
        ShowWindow(window, SW_SHOWNOACTIVATE);

        var started = Clock.Now;
        var timer = App.Current!.Queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) =>
        {
            var t = (Clock.Now - started) / Duration;
            if (t >= 1)
            {
                timer.Stop();
                DestroyWindow(window);
                return;
            }
            SetLayeredWindowAttributes(window, 0, (byte)(255 * Strength * (1 - Easing.Out(t))), LWA_ALPHA);
        };
        timer.Start();
    }
}
