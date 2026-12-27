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
    /// <summary>The windows on screen, front to back.</summary>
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
        // The colours of a menu come from the display, so only now.
        foreach (var id in frozen.windows.Keys.ToList()) frozen.windows[id] = frozen.AsSeen(frozen.windows[id], id);
        Debug.WriteLine($"Froze {frozen.screens.Count} screens in {started.ElapsedMilliseconds} ms");
        return frozen;
    }

    /// <summary>Shows what was behind something that has vanished.</summary>
    public void Replace(PixelImage image, Screen screen)
    {
        if (Of(screen) is { } shot) screens[screen.DisplayId()] = shot with { Image = image };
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
        return pending[id] = AsSeen(ScreenShooter.Window(source.Handle, source.Bounds), id);
    }

    /// <summary>
    /// A menu, a popup or a floating panel in the colours it had on screen. They are made of
    /// acrylic, which is flat in a picture without what is behind it.
    /// </summary>
    async Task<Shot?> AsSeen(Task<Shot?> taking, uint id)
    {
        if (await taking is not { } shot) return null;
        if (!Sources.TryGetValue(id, out var window) || window.IsOrdinary || !shot.Fits(window.Bounds)
            || Screen.All().FirstOrDefault(s => s.Bounds.Contains(window.Bounds.Center)) is not { } display
            || Of(display) is not { } screen || !screen.Fits(display.Bounds)) return shot;
        var corner = display.Bounds.Origin;
        var covers = Sources.Values.TakeWhile(w => w.Handle != window.Handle).Select(w => w.Bounds.Offset(-corner.X, -corner.Y)).ToList();
        var origin = new Point(window.Bounds.X - corner.X, window.Bounds.Y - corner.Y);
        return shot with { Image = await Task.Run(() => shot.Image.Coloured(screen.Image, origin, covers)) };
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
                    return Taken.From(whole, window.Bounds, WindowProbe.Of(picked, window.Bounds, Sources.Values), window.Id);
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
                source = window.Id;
                break;
            case AreaPick area:
                (rect, frame, source) = (area.Rect, area.Frame, area.Window);
                break;
            default:
                return null;
        }
        if (rect.IsEmpty) return null;
        var place = Pick.Pixels(screen.ToDesktop(rect));
        var from = source is uint id ? Sources.GetValueOrDefault(id) : null;
        if (from is not null && (await Picture(source!.Value))?.Portion(place, from.Bounds) is Shot part)
            return Taken.From(part.Isolated(frame), place, WindowProbe.Of(from, place, Sources.Values), frame: frame);
        // Use the very same pixel edges as the preview and Capture Again, even at 125% DPI.
        var cut = Of(screen)?.Portion(place, screen.Bounds);
        // A menu that has closed since still names its own app, not the one it lay over.
        var shown = from is { IsOrdinary: false } ? WindowProbe.Of(from, place, Sources.Values) : WindowProbe.Under(place, Sources.Values);
        return cut is null ? null : Taken.From(cut.Isolated(frame), place, shown, frame: frame);
    }
}
