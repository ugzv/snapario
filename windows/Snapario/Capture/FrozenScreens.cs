using System.Diagnostics;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// What was on screen as the selection opened, so a tooltip, a hover state or a moment of motion
/// is still there when the pick is made. What was not taken then is taken after the pick.
/// </summary>
sealed class FrozenScreens
{
    public Dictionary<uint, WindowProbe.AppWindow> Sources { get; }
    readonly Dictionary<uint, Shot> screens = [];
    /// <summary>
    /// Windows picked whole: at first the one under the pointer and the front one, which are the
    /// ones that can be showing something passing.
    /// </summary>
    readonly Dictionary<uint, Task<Shot?>> windows = [];
    Dictionary<uint, Task<Shot?>> pending = [];

    /// <summary>With nothing taken yet.</summary>
    public FrozenScreens(IEnumerable<WindowProbe.AppWindow>? windows = null)
    {
        Sources = [];
        foreach (var window in windows ?? []) Sources[Hwnd.Id(window.Handle)] = window;
    }

    /// <summary>
    /// Takes every screen, and the windows most likely to be picked, before the overlay covers
    /// them and the app below sees the pointer leave. Taken on other threads, as a window that
    /// does not answer holds up only its own picture.
    /// </summary>
    public static async Task<FrozenScreens> Take(IReadOnlyList<WindowProbe.AppWindow> windows, IReadOnlyList<Screen> screens)
    {
        var started = Stopwatch.StartNew();
        var frozen = new FrozenScreens(windows);
        GetCursorPos(out var pointer);
        var at = new Point(pointer.X, pointer.Y);
        var likely = new HashSet<IntPtr>();
        if (windows.FirstOrDefault(w => w.Bounds.Contains(at)) is { } under) likely.Add(under.Handle);
        if (windows.FirstOrDefault() is { } front) likely.Add(front.Handle);

        var displays = screens.Select(screen => (Id: screen.DisplayId(), Shot: ScreenShooter.Display(screen))).ToList();
        // A slow app must not hold up the picker or cost it the frozen display.
        foreach (var handle in likely) frozen.windows[Hwnd.Id(handle)] = ScreenShooter.Window(handle);
        foreach (var display in displays) if (await display.Shot is { } shot) frozen.screens[display.Id] = shot;
        Debug.WriteLine($"Froze {frozen.screens.Count} screens in {started.ElapsedMilliseconds} ms");
        return frozen;
    }

    public Shot? Of(Screen screen) => screens.GetValueOrDefault(screen.DisplayId());

    public PixelImage? Image(Screen screen) => Of(screen)?.Image;

    /// <summary>One window by itself, dropping what is still being taken of any not in <paramref name="keeping"/>.</summary>
    public Task<Shot?> Picture(uint id, IReadOnlySet<uint> keeping)
    {
        pending = pending.Where(p => p.Key == id || keeping.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        return Picture(id);
    }

    public Task<Shot?> Picture(uint id)
    {
        if (windows.TryGetValue(id, out var shot)) return shot;
        if (!Sources.TryGetValue(id, out var source)) return Task.FromResult<Shot?>(null);
        if (pending.TryGetValue(id, out var task)) return task;
        if (!WindowProbe.StillOpen(source.Handle, source.ProcessId)) return Task.FromResult<Shot?>(null);
        return pending[id] = ScreenShooter.Window(source.Handle, source.Bounds);
    }

    /// <summary>The picture a pick stands for, or null when it was not on screen.</summary>
    public async Task<Taken?> Resolve(Pick pick, Screen screen)
    {
        Rect rect;
        CaptureFrame? frame;
        uint? source;
        switch (pick)
        {
            case WindowPick window:
                if (!Sources.TryGetValue(window.Id, out var picked)) return null;
                if (await Picture(window.Id) is { } whole)
                    return Taken.From(whole, window.Bounds, WindowProbe.Describe(picked, Sources.Values), window.Id);
                // A visible window can still be recovered from the frozen display. Never
                // substitute another app's pixels for an obscured window.
                if (picked.IsOrdinary)
                {
                    if (Sources.Values.TakeWhile(w => w.Handle != picked.Handle).Any(w => w.Bounds.Intersects(window.Bounds))) return null;
                    return Of(screen)?.Portion(window.Bounds, screen.Bounds) is Shot visible
                        ? Taken.From(visible, window.Bounds, WindowProbe.Describe(picked, Sources.Values), window.Id) : null;
                }
                rect = screen.ToPoints(window.Bounds).Intersection(screen.Whole());
                frame = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive);
                source = null;
                break;
            case AreaPick area:
                (rect, frame, source) = (area.Rect, area.Frame, area.Window);
                break;
            default:
                return null;
        }
        if (rect.IsEmpty) return null;
        var place = Pick.Pixels(screen.ToDesktop(rect));
        if (source is uint id && Sources.TryGetValue(id, out var from)
            && (await Picture(id))?.Portion(place, from.Bounds) is Shot part)
            return Taken.From(part.Isolated(frame), place, WindowProbe.Describe(from, Sources.Values), frame: frame);
        // Use the very same pixel edges as the preview and Capture Again, even at 125% DPI.
        var cut = Of(screen)?.Portion(place, screen.Bounds);
        return cut is null ? null : Taken.From(cut.Isolated(frame), place, WindowProbe.Under(place, Sources.Values), frame: frame);
    }
}
