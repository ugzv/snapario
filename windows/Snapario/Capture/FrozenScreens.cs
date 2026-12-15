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
    readonly Dictionary<uint, Shot> windows = [];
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

        var displays = screens.Select(screen => (Id: screen.DisplayId(), Shot: Task.Run(() => Safe(() => ScreenShooter.Display(screen))))).ToList();
        var picked = likely.Select(handle => (Id: Hwnd.Id(handle), Shot: Task.Run(() => Safe(() => ScreenShooter.Window(handle))))).ToList();
        foreach (var display in displays) if (await display.Shot is { } shot) frozen.screens[display.Id] = shot;
        foreach (var window in picked) if (await window.Shot is { } shot) frozen.windows[window.Id] = shot;
        Debug.WriteLine($"Froze {frozen.screens.Count} screens and {frozen.windows.Count} windows in {started.ElapsedMilliseconds} ms");
        return frozen;
    }

    /// <summary>A picture that cannot be taken is none, and never stops the others.</summary>
    static Shot? Safe(Func<Shot?> take)
    {
        try { return take(); }
        catch (Exception) { return null; }
    }

    public Shot? Of(Screen screen) => screens.GetValueOrDefault(screen.DisplayId());

    public PixelImage? Image(Screen screen) => Of(screen)?.Image;

    /// <summary>One window by itself, dropping what is still being taken of any not in <paramref name="keeping"/>.</summary>
    public Task<Shot?> Picture(uint id, IReadOnlySet<uint> keeping)
    {
        pending = pending.Where(p => p.Key == id || keeping.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        return Picture(id);
    }

    public async Task<Shot?> Picture(uint id)
    {
        if (windows.TryGetValue(id, out var shot)) return shot;
        if (!Sources.TryGetValue(id, out var source)) return null;
        if (pending.TryGetValue(id, out var task)) return await task;
        task = Task.Run(() =>
        {
            // A popup may have closed, or an app moved, since the freeze.
            if (WindowProbe.Bounds(source.Handle) != source.Bounds) return null;
            return Safe(() => ScreenShooter.Window(source.Handle));
        });
        pending[id] = task;
        return await task;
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
                if (await Picture(window.Id) is { } whole) return Taken.From(whole, window.Bounds, window.Id);
                // A vanished menu can still be recovered from the frozen display.
                if (!(Sources.TryGetValue(window.Id, out var gone) && !gone.IsOrdinary)) return null;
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
        Shot? cut = null;
        if (source is uint id && Sources.TryGetValue(id, out var from))
            cut = (await Picture(id))?.Portion(place, from.Bounds);
        cut ??= Of(screen)?.Cut(rect);
        return cut is null ? null : Taken.From(cut.Isolated(frame), place, frame: frame);
    }
}
