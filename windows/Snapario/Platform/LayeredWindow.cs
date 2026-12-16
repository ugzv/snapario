using System.Runtime.InteropServices;
using SkiaSharp;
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
        Capture.ScreenShooter.Hide(Handle);
    }

    /// <summary>Shows <paramref name="image"/> (premultiplied, as PixelImage is) at <paramref name="x"/>, <paramref name="y"/> on the desktop, in pixels, at this opacity.</summary>
    public void Show(PixelImage image, int x, int y, double opacity = 1)
    {
        using var source = image.ToSkImage();
        Draw(image.Width, image.Height, x, y, opacity, canvas => canvas.DrawImage(source, 0, 0));
    }

    /// <summary>Draw straight into Windows' top-down bitmap. No full-size copies or pixel swaps on the UI thread.</summary>
    public void Draw(int width, int height, int x, int y, double opacity, Action<SKCanvas> draw)
    {
        if (Handle == IntPtr.Zero || width <= 0 || height <= 0 || width > int.MaxValue / 4 / height) return;
        var screen = GetDC(IntPtr.Zero);
        if (screen == IntPtr.Zero) return;
        var dc = CreateCompatibleDC(screen);
        IntPtr bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            if (dc == IntPtr.Zero) return;
            var header = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32,
            };
            bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) return;
            old = SelectObject(dc, bitmap);
            if (old == IntPtr.Zero) return;
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, width * 4);
            if (surface is null) return;
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            draw(canvas);
            var size = new SIZE { cx = width, cy = height };
            var place = new POINT { X = x, Y = y };
            var origin = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = (byte)Math.Clamp(opacity * 255, 0, 255), AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref place, ref size, dc, ref origin, 0, ref blend, 2 /* ULW_ALPHA */);
            ShowWindow(Handle, 4 /* no activate */);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(dc, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (dc != IntPtr.Zero) DeleteDC(dc);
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
