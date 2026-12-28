using System.Runtime.InteropServices;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>A picture of a screen or a window, and how many of its pixels make a point.</summary>
sealed record Shot(PixelImage Image, double Scale, double? CornerRadius = null)
{
    /// <summary>
    /// A window shot may come from a different display density. Never stretch a changed window to
    /// fit an old selection. Both rects are desktop pixels.
    /// </summary>
    public Shot? Portion(Rect area, Rect window)
    {
        if (!window.Contains(area) || !Fits(window)) return null;
        var part = Image.Cropping(new Rect(area.MinX - window.MinX, area.MinY - window.MinY, area.Width, area.Height));
        return part is null ? null : new Shot(part, Scale);
    }

    /// <summary>Whether it is as large as a window with these bounds, in desktop pixels.</summary>
    public bool Fits(Rect window) => Math.Abs(window.Width - Image.Width) <= 1 && Math.Abs(window.Height - Image.Height) <= 1;

    public Shot Isolated(CaptureFrame? frame)
    {
        if (frame?.SelectionCutout(Image) is not var (image, radius)) return this;
        return new Shot(image, Scale, radius / Scale);
    }
}

/// <summary>
/// Takes the pictures: part of the desktop, or one window by itself. Snapario's own windows ask
/// Windows to leave them out of every capture (<see cref="Hide"/>), so the shelf and the overlay
/// never show in a picture.
/// </summary>
static class ScreenShooter
{
    /// <summary>Keeps one of Snapario's windows out of every screen capture, its own included.</summary>
    public static void Hide(IntPtr window)
    {
        if (!ShowsOwnWindows) SetWindowDisplayAffinity(window, WDA_EXCLUDEFROMCAPTURE);
    }

    /// <summary>
    /// True under a scripted check (SNAPARIO_CHECK), whose pictures of the desktop must show the
    /// shelf and the selection. Snapario's own captures and recordings may then show them too,
    /// so a check of those sets SNAPARIO_REAL_CAPTURE=1 as well.
    /// </summary>
    static readonly bool ShowsOwnWindows = Environment.GetEnvironmentVariable("SNAPARIO_CHECK") is { Length: > 0 }
        && Environment.GetEnvironmentVariable("SNAPARIO_REAL_CAPTURE") != "1";

    /// <summary>Part or all of one display as it looks now, without the pointer.</summary>
    public static Task<Shot?> Display(Screen screen, Rect? area = null) =>
        Take(() => Grab(area ?? screen.Bounds) is PixelImage image ? new Shot(image, screen.Scale) : null);

    static readonly HashSet<IntPtr> printing = [];

    /// <summary>
    /// PrintWindow asks the other app to paint. It may never return. Keep at most one call
    /// outstanding for a window, even if the person starts another capture.
    /// </summary>
    public static Task<Shot?> Window(IntPtr window, Rect? expected = null) => Take(() =>
    {
        lock (printing) if (!printing.Add(window)) return null;
        try
        {
            if (expected is Rect bounds && WindowProbe.Bounds(window) != bounds) return null;
            return Print(window);
        }
        finally { lock (printing) printing.Remove(window); }
    });

    static async Task<Shot?> Take(Func<Shot?> shoot)
    {
        var task = Task.Run(() =>
        {
            try { return shoot(); }
            catch (Exception e)
            {
                Trail.Note($"[capture] Could not take a picture: {e.Message}");
                return null;
            }
        });
        try { return await task.WaitAsync(TimeSpan.FromMilliseconds(800)); }
        catch (TimeoutException)
        {
            Trail.Note("[capture] A picture did not arrive in time");
            return null;
        }
    }

    /// <summary>Part of the desktop, in desktop pixels, at the scale of the display it is on.</summary>
    static PixelImage? Grab(Rect desktop)
    {
        var r = desktop.Integral();
        int w = (int)r.Width, h = (int)r.Height;
        if (w <= 0 || h <= 0) return null;
        var screen = GetDC(IntPtr.Zero);
        try
        {
            return Draw(screen, w, h, dc => BitBlt(dc, 0, 0, w, h, screen, (int)r.X, (int)r.Y, SRCCOPY | CAPTUREBLT));
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>
    /// One window by itself: nothing in front of it, no shadow, and clear corners where Windows 11
    /// rounds them.
    /// </summary>
    static Shot? Print(IntPtr window)
    {
        // A minimized window has only a stub of its title bar to give.
        if (!IsWindow(window) || IsIconic(window) || !GetWindowRect(window, out var outer)) return null;
        var frame = WindowProbe.Frame(window);
        var screen = Screen.Of(window);
        var scale = screen?.Scale ?? 1;
        var dc = GetDC(IntPtr.Zero);
        PixelImage? whole;
        try
        {
            // An older app that knows nothing of display scales paints at its own size, and Windows
            // stretches it on screen. Taken as it paints, it would fill only a part of its picture.
            var own = GetDpiForWindow(window) / (96 * scale);
            int width = own is > 0 and < 1 ? (int)Math.Round(outer.Width * own) : outer.Width, height = own is > 0 and < 1 ? (int)Math.Round(outer.Height * own) : outer.Height;
            whole = Draw(dc, width, height, target => PrintWindow(window, target, PW_RENDERFULLCONTENT));
            if (width != outer.Width) whole = whole?.Resized(outer.Width, outer.Height);
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
        // The outer rect holds the invisible borders Windows resizes by. The frame is what shows.
        var image = whole?.Cropping(new Rect(frame.X - outer.Left, frame.Y - outer.Top, frame.Width, frame.Height));
        if (image is null) return null;
        var radius = WindowProbe.CornerRadius(window);
        return new Shot(radius > 0 ? ClearCorners(image, radius * scale) : image, scale, radius > 0 ? radius : null);
    }

    static unsafe PixelImage? Draw(IntPtr reference, int w, int h, Func<IntPtr, bool> paint)
    {
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // Rows from the top.
            biPlanes = 1,
            biBitCount = 32,
        };
        var dc = CreateCompatibleDC(reference);
        var bitmap = CreateDIBSection(reference, ref header, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero) { DeleteDC(dc); return null; }
        var old = SelectObject(dc, bitmap);
        try
        {
            if (bits == IntPtr.Zero || !paint(dc)) return null;
            return PixelImage.FromBgrx(w, h, new ReadOnlySpan<byte>((void*)bits, checked(w * h * 4)));
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }

    /// <summary>Makes the pixels outside rounded corners of this radius see-through, softly at the edge.</summary>
    static PixelImage ClearCorners(PixelImage image, double radius)
    {
        var pixels = (byte[])image.Pixels.Clone();
        int w = image.Width, h = image.Height, r = (int)Math.Ceiling(radius);
        for (var y = 0; y < Math.Min(r, h); y++)
        {
            for (var x = 0; x < Math.Min(r, w); x++)
            {
                // How far the pixel's middle is outside the arc, in pixels.
                var dx = radius - (x + 0.5);
                var dy = radius - (y + 0.5);
                var outside = Math.Sqrt(dx * dx + dy * dy) - radius;
                if (outside <= -0.5) continue;
                var keep = Math.Clamp(0.5 - outside, 0, 1);
                foreach (var (px, py) in new[] { (x, y), (w - 1 - x, y), (x, h - 1 - y), (w - 1 - x, h - 1 - y) })
                {
                    var i = (py * w + px) * 4;
                    for (var c = 0; c < 4; c++) pixels[i + c] = (byte)Math.Round(pixels[i + c] * keep);
                }
            }
        }
        return new PixelImage(w, h, pixels);
    }
}
