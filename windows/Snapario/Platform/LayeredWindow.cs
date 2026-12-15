using System.Runtime.InteropServices;
using Snapario.Core;
using static Snapario.Platform.Native;

namespace Snapario.Platform;

/// <summary>
/// A see-through window over everything, drawn from a picture with its own alpha: the flash of
/// a capture, a picture flying to the shelf, the frame round a recording. Clicks go through it,
/// it never takes the keyboard, and it is left out of screen captures. Use it from the UI thread.
/// </summary>
sealed class LayeredWindow : IDisposable
{
    static readonly WndProc proc = (h, m, w, l) => DefWindowProc(h, m, w, l);
    static bool registered;
    public IntPtr Handle { get; }

    public LayeredWindow()
    {
        var instance = GetModuleHandle(null);
        if (!registered)
        {
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
                hInstance = instance,
                lpszClassName = "SnaparioLayer",
            };
            RegisterClassEx(ref wc);
            registered = true;
        }
        const uint ex = 0x80000 /* layered */ | 0x20 /* transparent */ | 0x8 /* topmost */ | 0x80 /* tool */ | 0x08000000 /* no activate */;
        Handle = CreateWindowEx(ex, "SnaparioLayer", null, 0x80000000 /* popup */, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        SetWindowDisplayAffinity(Handle, WDA_EXCLUDEFROMCAPTURE);
    }

    /// <summary>Shows <paramref name="image"/> (premultiplied, as PixelImage is) at <paramref name="x"/>, <paramref name="y"/> on the desktop, in pixels, at this opacity.</summary>
    public void Show(PixelImage image, int x, int y, double opacity = 1)
    {
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = image.Width,
            biHeight = -image.Height,
            biPlanes = 1,
            biBitCount = 32,
        };
        var bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(dc, bitmap);
        try
        {
            var bgra = (byte[])image.Pixels.Clone();
            for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
            Marshal.Copy(bgra, 0, bits, bgra.Length);
            var size = new SIZE { cx = image.Width, cy = image.Height };
            var place = new POINT { X = x, Y = y };
            var origin = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = (byte)Math.Clamp(opacity * 255, 0, 255), AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref place, ref size, dc, ref origin, 0, ref blend, 2 /* ULW_ALPHA */);
            ShowWindow(Handle, 4 /* no activate */);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public void Hide() => ShowWindow(Handle, 0);

    public void Dispose() => DestroyWindow(Handle);

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref POINT place, ref SIZE size, IntPtr src, ref POINT origin, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
}
