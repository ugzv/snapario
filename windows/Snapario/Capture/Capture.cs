using Snapario.Core;
using Snapario.Platform;
using Snapario.Shelf;

namespace Snapario.Capture;

/// <summary>What the person picked in the overlay.</summary>
abstract record Pick
{
    /// <summary>Where it is, in desktop pixels.</summary>
    public Rect Place(Screen screen) => this switch
    {
        AreaPick area => Pixels(screen.ToDesktop(area.Rect)),
        WindowPick window => window.Bounds,
        _ => Rect.Null,
    };

    /// <summary>The window whose own picture supplies the pixels, or null for the screen's.</summary>
    public uint? Source() => this switch { WindowPick window => window.Id, AreaPick area => area.Window, _ => null };

    /// <summary>A box of whole pixels: each edge rounded to the nearest one.</summary>
    public static Rect Pixels(Rect rect)
    {
        double x0 = rect.MinX.Rounded(), y0 = rect.MinY.Rounded();
        return new Rect(x0, y0, rect.MaxX.Rounded() - x0, rect.MaxY.Rounded() - y0);
    }
}

/// <summary>
/// An area in the screen's own points, counted from its top left. Only an obstructed element
/// needs a window to supply its pixels.
/// </summary>
sealed record AreaPick(Rect Rect, CaptureFrame? Frame = null, uint? Window = null) : Pick;

/// <summary>One window, with its bounds in desktop pixels.</summary>
sealed record WindowPick(uint Id, Rect Bounds) : Pick;

/// <summary>A picture just taken, with what the shelf wants to know about it. A video's is <see cref="Record.Recording"/>.</summary>
/// <param name="Scale">Its pixels to a point.</param>
/// <param name="Area">Where on the desktop it was taken, in pixels.</param>
/// <param name="Source">The app that supplied these pixels, or null for a bare desktop.</param>
/// <param name="WindowId">The window that was picked, if one was: with the area, what it takes to capture the same place again.</param>
sealed record Taken(PixelImage Image, double Scale, Rect Area, CapturedWindow? Source, uint? WindowId = null, CaptureFrame? Frame = null)
{
    /// <summary>What was marked while capturing.</summary>
    public Marker[] Marks { get; init; } = [];
    /// <summary>What was hidden while capturing.</summary>
    public HiddenArea[] Hidden { get; init; } = [];
    /// <summary>Whether they carry numbers.</summary>
    public Numbering? Numbering { get; init; }
    /// <summary>Set on a picture that grew by scrolling.</summary>
    public Growth? Longer { get; init; }
    public Guid? Batch { get; init; }
    public PickHistory.Choice? Correction { get; init; }
    /// <summary>How the selection it came from was let go, if it came from one.</summary>
    public Release? Release { get; init; }
    /// <summary>That selection, which stays on screen until the picture has lifted off it.</summary>
    public SelectionPanel? Selection { get; init; }

    public static Taken From(Shot shot, Rect area, CapturedWindow? source, uint? windowId = null, CaptureFrame? frame = null) =>
        new(shot.Image, shot.Scale, area, source, windowId, frame);

    public ShelfCapture ToShelf() => new(Image, Scale, Area, WindowId, Marks, Frame, Batch, Longer?.Png, Numbering, Hidden);

    /// <summary>What a picture grown by scrolling brings with it.</summary>
    /// <param name="Png">It already packed.</param>
    /// <param name="Replaces">The short screenshot it grew from, if that one is on the shelf.</param>
    /// <param name="Small">The small picture of it, shown beside the page, and where.</param>
    public sealed record Growth(byte[] Png, Task<Guid?>? Replaces, PixelImage? Small, Rect Place);
}

static class ScreenExtensions
{
    /// <summary>What the shelf and the picks call a display.</summary>
    public static uint DisplayId(this Screen screen) => Hwnd.Id(screen.Handle);

    /// <summary>The whole display, in its own points.</summary>
    public static Rect Whole(this Screen screen) => new(Point.Zero, screen.Points);

    /// <summary>The display a place on the desktop belongs to: the one holding its middle, or else the nearest.</summary>
    public static Screen? Holding(this IReadOnlyList<Screen> screens, Rect desktop)
    {
        var middle = desktop.Center;
        return screens.FirstOrDefault(s => s.Bounds.Contains(middle))
            ?? screens.OrderBy(s => Distance(s.Bounds, middle)).FirstOrDefault();
    }

    static double Distance(Rect rect, Point point)
    {
        var dx = Math.Max(0, Math.Max(rect.MinX - point.X, point.X - rect.MaxX));
        var dy = Math.Max(0, Math.Max(rect.MinY - point.Y, point.Y - rect.MaxY));
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
