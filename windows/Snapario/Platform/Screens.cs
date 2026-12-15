using Snapario.Core;
using static Snapario.Platform.Native;

namespace Snapario.Platform;

/// <summary>
/// One display. Windows counts every display in real pixels on one shared desktop, and each has a
/// scale of its own. The rules that pick things on a screen count in points, as on a Mac: a
/// point is <see cref="Scale"/> pixels of this display.
/// </summary>
sealed record Screen(IntPtr Handle, string Name, Rect Bounds, Rect WorkArea, double Scale, bool IsPrimary)
{
    /// <summary>The display's size in points.</summary>
    public Size Points => new(Bounds.Width / Scale, Bounds.Height / Scale);

    /// <summary>A place on the desktop, in pixels, as points from this display's top left.</summary>
    public Rect ToPoints(Rect desktop) =>
        new((desktop.X - Bounds.X) / Scale, (desktop.Y - Bounds.Y) / Scale, desktop.Width / Scale, desktop.Height / Scale);

    public Point ToPoints(Point desktop) => new((desktop.X - Bounds.X) / Scale, (desktop.Y - Bounds.Y) / Scale);

    /// <summary>Points from this display's top left as a place on the desktop, in pixels.</summary>
    public Rect ToDesktop(Rect points) =>
        new(Bounds.X + points.X * Scale, Bounds.Y + points.Y * Scale, points.Width * Scale, points.Height * Scale);

    public static IReadOnlyList<Screen> All()
    {
        var screens = new List<Screen>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            if (Describe(monitor) is Screen screen) screens.Add(screen);
            return true;
        }, IntPtr.Zero);
        // The primary display first, as NSScreen.screens has the main one first.
        return screens.OrderByDescending(s => s.IsPrimary).ToList();
    }

    /// <summary>The display the pointer is on.</summary>
    public static Screen? UnderPointer()
    {
        GetCursorPos(out var point);
        return Describe(MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST));
    }

    public static Screen? Of(IntPtr window) => Describe(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST));

    static Screen? Describe(IntPtr monitor)
    {
        var info = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        // 0 is the effective DPI, the one the person chose in Settings.
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        return new Screen(monitor, info.szDevice, info.rcMonitor.ToRect(), info.rcWork.ToRect(), scale,
            (info.dwFlags & MONITORINFOF_PRIMARY) != 0);
    }
}
