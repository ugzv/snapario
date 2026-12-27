using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Platform;
using Snapario.Record;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// Snapario's own screenshot: click the thing under the pointer, drag out an area, or hold
/// Space and click a window. Because Snapario draws the selection, it knows exactly what was
/// captured.
///
/// The screen is frozen as the selection opens, and a picture is cut from that. With Alt held,
/// the Mark button or the setting, the pick stays up to be marked before it is copied.
/// </summary>
sealed class AreaCapture
{
    readonly ShelfStore store;
    readonly Shelf.ShelfPanel panel;
    readonly CaptureIntake intake;

    FrozenScreens? frozen;
    /// <summary>The selection now waiting for the screens to be frozen, if one is.</summary>
    Guid? freezing;
    /// <summary>The last thing captured, so it can be captured again.</summary>
    (Pick Pick, Screen Screen)? last;
    List<SelectionPanel> panels = [];
    /// <summary>The displays the selection now open covers.</summary>
    IReadOnlyList<Screen> screens = [];
    RecordingSession? session;
    /// <summary>True while the selection being made is for a recording.</summary>
    bool selectingForRecording;
    /// <summary>True while the Scroll button is on: what is picked is followed while it scrolls.</summary>
    bool scrolling;
    /// <summary>True when the selection opens with the Mark button on.</summary>
    bool startsMarking;
    /// <summary>The screenshot that is getting longer, or could, if one is.</summary>
    LongCapture? longer;
    /// <summary>The window that had the keyboard before the selection took it, to give it back.</summary>
    IntPtr before;
    DispatcherQueueTimer? watching;
    bool spaceWas;

    /// <summary>Called when a recording moves from one phase to the next, so the tray can show it.</summary>
    public event Action? RecordingChanged;
    /// <summary>Called when a recording the person meant to keep could not be saved.</summary>
    public event Action? RecordingFailed;

    /// <summary>From the moment the screen freezes until the capture or recording is over.</summary>
    public bool IsBusy => session is not null || !intake.Adding.IsCompleted || panels.Count > 0 || freezing is not null || longer?.IsBusy == true;
    /// <summary>True once there is a place to capture again.</summary>
    public bool CanRepeat => last is not null;
    /// <summary>The recording being set up or made, if any.</summary>
    public RecordingPhase? Phase => session?.Phase;
    internal ShelfStore Store => store;
    internal Shelf.ShelfPanel Panel => panel;

    public AreaCapture(ShelfStore store, Shelf.ShelfPanel panel)
    {
        this.store = store;
        this.panel = panel;
        intake = new CaptureIntake(store, panel);
    }

    /// <summary>True when a capture may start: none is under way. A long one ends with what it has.</summary>
    bool Ready()
    {
        if (panels.Count != 0 || freezing is not null) return false;
        longer?.LeaveOff();
        return true;
    }

    /// <summary>
    /// Picks an area or window to record, or the whole screen the pointer is on. With one
    /// already picked it starts that, and while recording it stops.
    /// </summary>
    public void ToggleRecording(bool wholeScreen = false)
    {
        if (session is { } running)
        {
            running.Advance();
            return;
        }
        if (!wholeScreen)
        {
            scrolling = false;
            Begin(forRecording: true);
            return;
        }
        var screen = Screen.UnderPointer() ?? Screen.All().FirstOrDefault();
        if (screen is null) return;
        if (panels.Count > 0)
        {
            Choose(recording: true);
            if (!selectingForRecording) return;
            Finish(new AreaPick(screen.Whole()), [], screen);
        }
        else
        {
            // A whole-screen request can arrive while the picker is still opening.
            freezing = null;
            if (!Ready()) return;
            before = GetForegroundWindow();
            Prepare(new AreaPick(screen.Whole()), screen);
        }
    }

    /// <summary>The shortcut for a scrolling page: the selection with Scroll on, or, once one is going, Done.</summary>
    public void BeginLong()
    {
        if (longer is { WasAsked: true, IsBusy: true } running)
        {
            _ = running.Done();
            return;
        }
        if (panels.Count > 0 || freezing is not null)
        {
            Choose(recording: false);
            ScrollNext(true);
            return;
        }
        Begin(forScrolling: true);
    }

    public void Begin(bool forRecording = false, bool forScrolling = false, bool forMarking = false)
    {
        // Already picking: Ctrl+Shift+3 and Ctrl+Shift+4 switch between a picture and a video.
        if (panels.Count > 0 || freezing is not null)
        {
            Choose(forRecording);
            if (forMarking) MarkNext();
            return;
        }
        if (!Ready()) return;
        (selectingForRecording, scrolling, startsMarking) = (forRecording, forScrolling, forMarking);
        var turn = Guid.NewGuid();
        freezing = turn;
        before = GetForegroundWindow();
        screens = Screen.All();
        var covered = screens;
        // Keep the windows in the same order as the frozen display, even if a different app opens.
        var windows = WindowProbe.AppWindows(popups: true);
        // Asking for a name can take a moment, so not while pointing.
        _ = Task.Run(() => windows.ForEach(w => WindowProbe.AppName(w.Path)));

        _ = Freeze();

        async Task Freeze()
        {
            FrozenScreens taken;
            try { taken = await FrozenScreens.Take(windows, covered); }
            catch (Exception e)
            {
                Debug.WriteLine($"Freezing failed: {e}");
                taken = new FrozenScreens(windows);
            }
            if (freezing != turn) return;
            freezing = null;
            frozen = taken;
            Show(windows);
        }
    }

    void Show(IReadOnlyList<WindowProbe.AppWindow> windows)
    {
        var batch = new SelectionState.Collection();
        try
        {
            // Keep each panel as it is made, so failure on a later display releases all of them.
            foreach (var screen in screens)
                panels.Add(new SelectionPanel(screen, windows, frozen?.Image(screen), batch, Events(screen)));
            foreach (var each in panels)
            {
                each.View.State.SetScrolling(scrolling);
                each.View.State.MarkFirst = !startsMarking && Setting.Get<bool>(Setting.MarkFirst);
            }
            Choose(selectingForRecording);
            if (startsMarking) MarkNext();
            GetCursorPos(out var at);
            var pointer = new Point(at.X, at.Y);
            foreach (var each in panels)
            {
                each.View.Opened(each.Contains(pointer) ? each.Screen.ToPoints(pointer) : null);
                each.Show();
            }
            (panels.FirstOrDefault(p => p.Contains(pointer)) ?? panels.FirstOrDefault())?.MakeKey();
            foreach (var each in panels) each.View.PlaceBar();
            foreach (var each in panels) LookAt(each);
            Watch();
            if (panels.Count > 0) ScrollReader.Warm(panels[0].Screen.Bounds);
        }
        catch (Exception e)
        {
            // A selection that cannot open must not leave the shortcut dead.
            Trail.Note($"[capture] The selection could not open: {e}");
            foreach (var made in panels) made.Dispose();
            panels = [];
            frozen = null;
            selectingForRecording = false;
            GiveBackKeyboard();
            App.Beep();
        }
    }

    /// <summary>
    /// Finds the things on a screen's frozen picture, to point at and to snap to, a window at
    /// a time. What arrives first is used first; until then the overlay knows only the windows.
    /// </summary>
    void LookAt(SelectionPanel each)
    {
        if (frozen?.Image(each.Screen) is not { } image) return;
        var view = each.View;
        var size = each.Screen.Points;
        var windows = view.Windows.Select(w => each.Screen.ToPoints(w.Bounds)).ToList();
        var parts = ScreenBoxes.Parts(new Rect(Point.Zero, size), windows);
        _ = Look();

        async Task Look()
        {
            try
            {
                var running = parts.Select(part => Task.Run(() => ScreenBoxes.Find(image, size, part))).ToList();
                while (running.Count > 0)
                {
                    var done = await Task.WhenAny(running);
                    running.Remove(done);
                    if (each.IsClosed) return;
                    view.Boxes = [.. view.Boxes, .. await done];
                }
                var read = await ScreenBoxes.Read(view.Boxes, image, size, windows);
                if (each.IsClosed) return;
                view.Boxes = read;
                // Every button has its own edges by the time it is clicked, or the click looks for them.
                var sharp = await Task.Run(() => ThingShape.Sharpen(read, image, size, () => each.IsClosed));
                if (each.IsClosed) return;
                view.Boxes = sharp;
                view.KnowsEdges = true;
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or OutOfMemoryException)
            {
                Debug.WriteLine($"Looking at the screen failed: {e}");
            }
        }
    }

    SelectionEvents Events(Screen screen) => new(
        ChooseRecording: recording => Choose(recording),
        WindowMode: on =>
        {
            foreach (var each in panels.ToList()) each.View.SetWindowMode(on);
        },
        ToggleMarking: () =>
        {
            foreach (var each in panels) each.View.State.ToggleMarking();
            // A long picture is not marked while it is taken.
            if (scrolling) ScrollNext(false);
            Refresh();
        },
        ToggleScrolling: () =>
        {
            // The bar covers what is under the pointer, so its button is about whole pages.
            var lit = panels.Select(p => p.View.State.Target).FirstOrDefault(t => t is not null);
            ScrollNext(!scrolling, whole: lit is null || lit.Window is not null);
        },
        ToggleVanishing: () =>
        {
            var on = panels.FirstOrDefault()?.View.State.VanishNext != true;
            foreach (var each in panels) each.View.State.VanishNext = on;
            Refresh();
        },
        Marking: view => KeepOnly(view),
        Picture: async id =>
        {
            if (frozen is not { } current) return null;
            // Hold only the current preview and windows in the batch.
            var picks = panels.FirstOrDefault()?.View.State.Batch.Picks.Items ?? [];
            return await current.Picture(id, picks.Select(p => p.Source?.Id).OfType<uint>().ToHashSet());
        },
        Done: (pick, marks) => Finish(pick, marks, screen),
        Collect: on => Collect(on, screen),
        FinishBatch: () => SaveBatch(screen));

    /// <summary>Turns the Mark button on, unless something is being marked or gathered already.</summary>
    void MarkNext()
    {
        startsMarking = true;
        if (panels.Any(p => p.View.State.Marking is not null || p.View.State.Batch.Collecting)) return;
        if (scrolling) ScrollNext(false);
        foreach (var each in panels.ToList())
        {
            each.View.State.MarkChosen = true;
            each.View.SetWindowMode(false);
        }
        Refresh();
    }

    void Refresh()
    {
        foreach (var each in panels) each.Invalidate();
    }

    void Collect(bool on, Screen screen)
    {
        if (selectingForRecording || panels.FirstOrDefault()?.View.State.Batch is not { } batch
            || frozen?.Image(screen) is null || batch.Picks.Items.Count != 0)
        {
            App.Beep();
            return;
        }
        if (on) ScrollNext(false);
        batch.Collecting = on;
        foreach (var each in panels)
        {
            (each.View.State.MarkChosen, each.View.State.VanishNext) = (false, false);
            each.View.SetWindowMode(false);
        }
        Refresh();
    }

    /// <summary>
    /// What is to be hidden in a pick, as it had vanished before. What was taken off a window is gone from
    /// the frozen screen itself.
    /// </summary>
    static async Task<HiddenArea[]> Vanished(SelectionView? view, Pick pick, Screen screen, FrozenScreens? from)
    {
        if (view?.Vanish is not { } gone) return [];
        await gone.Work;
        from?.Replace(gone.Image, screen);
        return gone.Hidden(screen.ToPoints(pick.Place(screen)), pick.Source(), whole: pick is WindowPick);
    }

    void SaveBatch(Screen screen)
    {
        if (panels.FirstOrDefault()?.View.State.Batch.Picks.Items is not { Count: > 0 } picks || frozen is not { } current)
        {
            App.Beep();
            return;
        }
        _ = Save(picks.ToList(), current);

        async Task Save(List<FrozenPicks.Pick> chosen, FrozenScreens from)
        {
            var batch = Guid.NewGuid();
            var captures = new List<Taken>();
            foreach (var pick in chosen)
            {
                if (screens.FirstOrDefault(s => s.DisplayId() == pick.Screen) is not { } display)
                {
                    App.Beep();
                    return;
                }
                Pick selection = pick.Source is FrozenPicks.Source.Window window && from.Sources.TryGetValue(window.Id, out var source)
                    ? new WindowPick(window.Id, source.Bounds)
                    : new AreaPick(pick.Rect, pick.Frame, pick.Source?.Id);
                var hidden = await Vanished(panels.FirstOrDefault(p => p.View.State.Display == pick.Screen)?.View, selection, display, from);
                if (await from.Resolve(selection, display) is not { } resolved)
                {
                    App.Beep();
                    return;
                }
                captures.Add(resolved with { Batch = batch, Correction = pick.Correction, Hidden = hidden });
            }
            // Keep the selection editable on failure. Never save a batch that was canceled or
            // changed while a window was loading.
            var now = panels.FirstOrDefault()?.View.State.Batch.Picks.Items;
            if (frozen != from || now is null || !now.SequenceEqual(chosen)) return;
            Finish(null, [], screen);
            foreach (var capture in captures) Deliver(capture, asked: false, ground: null);
        }
    }

    /// <summary>Turns the Scroll button on or off.</summary>
    void ScrollNext(bool on, bool whole = true)
    {
        if (on && (selectingForRecording || panels.Any(p => p.View.State.Marking is not null || p.View.State.Batch.Collecting))) return;
        scrolling = on;
        foreach (var each in panels.ToList())
        {
            each.View.State.SetScrolling(on, whole);
            if (on) each.View.SeesLive();
            each.View.SetWindowMode(false);
        }
    }

    /// <summary>Sets whether what is being picked will be captured or recorded.</summary>
    void Choose(bool recording)
    {
        // Marks are for a picture, and by then the pick is made.
        if (recording && session is not null) return;
        if (panels.Any(p => p.View.State.Marking is not null || p.View.State.Batch.Collecting)) return;
        selectingForRecording = recording;
        if (recording && scrolling) ScrollNext(false);
        foreach (var each in panels.ToList()) each.View.SetRecording(recording);
    }

    /// <summary>Once a pick is being marked the other screens are let go, so a click there cannot start a second one.</summary>
    void KeepOnly(SelectionView view)
    {
        foreach (var each in panels.Where(p => p.View != view).ToList()) each.Dispose();
        panels.RemoveAll(p => p.View != view);
    }

    /// <summary>Captures the whole screen the pointer is on, with no selection step.</summary>
    public void CaptureScreen()
    {
        if (!Ready() || (Screen.UnderPointer() ?? Screen.All().FirstOrDefault()) is not { } screen) return;
        _ = Capture(new AreaPick(screen.Whole()), screen);
    }

    /// <summary>Captures the same area or window as last time.</summary>
    public void RepeatLast()
    {
        if (!Ready()) return;
        if (last is not { } again)
        {
            App.Beep();
            return;
        }
        _ = Capture(again.Pick, again.Screen);
    }

    /// <summary>
    /// Captures a place captured earlier: <paramref name="area"/> in desktop pixels, and the
    /// window that was picked then, if one was. A window is followed to where it is now; one
    /// that has closed falls back to the area it filled.
    /// </summary>
    public void RepeatCapture(Rect area, uint? window, CaptureFrame? frame)
    {
        if (window is uint id && WindowProbe.Bounds(Hwnd.Of(id)) is Rect bounds
            && (Screen.Of(Hwnd.Of(id)) ?? Screen.All().FirstOrDefault()) is { } home)
        {
            last = (new WindowPick(id, bounds), home);
        }
        else
        {
            if (Screen.All().Holding(area) is not { } screen)
            {
                App.Beep();
                return;
            }
            last = (new AreaPick(screen.ToPoints(area), frame), screen);
        }
        RepeatLast();
    }

    /// <summary>Puts away what the selection was, and gives the keyboard back to the app that had it.</summary>
    void Finish(Pick? pick, Marker[] marks, Screen screen)
    {
        if (panels.Count == 0) return;
        var chosen = panels.FirstOrDefault(p => p.Screen.DisplayId() == screen.DisplayId());
        var correction = chosen?.View.AcceptedCorrection;
        Numbering? numbering = marks.Length == 0 ? null : chosen?.View.State.Marking?.Numbers == true ? Numbering.Always : Numbering.Never;
        var view = chosen?.View;
        var marked = view?.State.Marking?.Hidden;
        var forRecording = selectingForRecording;
        var asked = scrolling && !forRecording;
        // What was picked stays in sight until its picture is there to lift off it. A page to
        // be scrolled has to be free at once.
        var staying = pick is null || forRecording || asked ? null : chosen;
        foreach (var each in panels.ToList()) if (each != staying) each.Dispose();
        panels = [];
        (selectingForRecording, scrolling) = (false, false);
        watching?.Stop();
        watching = null;
        // The pictures are large, so they are not held past the pick.
        var taken = frozen;
        frozen = null;
        if (pick is null)
        {
            GiveBackKeyboard();
            return;
        }
        if (forRecording)
        {
            Prepare(pick, screen);
            return;
        }
        var release = staying?.View.Finish(pick.Place(screen));
        if (asked) GiveBackKeyboard();
        _ = Resolve();

        async Task Resolve()
        {
            Taken? picture = null;
            PixelImage? ground = null;
            HiddenArea[] hidden = marked ?? [];
            try
            {
                var before = await Vanished(view, pick, screen, taken);
                hidden = marked ?? before;
                if (taken is not null)
                {
                    picture = await taken.Resolve(pick, screen);
                    // The place with its corners still on it, to be followed from.
                    if (pick is AreaPick) ground = taken.Of(screen)?.Portion(pick.Place(screen), screen.Bounds)?.Image;
                }
                // Windows can be too slow to freeze the screen in time. By now it may not be.
                picture ??= await Live(pick, screen);
            }
            catch (Exception e) when (e is InvalidOperationException or OutOfMemoryException)
            {
                Debug.WriteLine($"The picture could not be taken: {e}");
            }
            if (picture is null)
            {
                staying?.Leave(fading: false);
                GiveBackKeyboard();
                App.Beep();
                return;
            }
            try
            {
                Deliver(picture with { Marks = marks, Hidden = hidden, Numbering = numbering, Correction = correction, Release = release, Selection = staying },
                    asked, ground);
            }
            catch (Exception e)
            {
                // Whatever went wrong, the frozen screen must not stay over the desktop.
                CrashLog.Write(e);
                staying?.Leave(fading: false);
                App.Beep();
            }
        }
    }

    async Task Capture(Pick pick, Screen screen)
    {
        try
        {
            if (await Live(pick, screen) is { } taken) Deliver(taken, asked: false, ground: null);
            else App.Beep();
        }
        catch (Exception e) when (e is InvalidOperationException or OutOfMemoryException)
        {
            Debug.WriteLine($"The picture could not be taken: {e}");
        }
    }

    /// <summary>What is there now, not when the screen was frozen.</summary>
    static async Task<Taken?> Live(Pick pick, Screen screen)
    {
        var place = pick.Place(screen);
        switch (pick)
        {
            case AreaPick area:
                var under = WindowProbe.Under(place);
                var image = await ScreenShooter.Display(screen, place);
                return image is null ? null : Taken.From(image.Isolated(area.Frame), place, under, frame: area.Frame);
            case WindowPick window:
                var source = WindowProbe.Window(Hwnd.Of(window.Id));
                var shot = await ScreenShooter.Window(Hwnd.Of(window.Id));
                return shot is null ? null : Taken.From(shot, place, source, window.Id);
        }
        return null;
    }

    /// <summary>
    /// Puts a picture just taken on the shelf, and watches whether the page under it is scrolled.
    /// With <paramref name="asked"/> it is held back, and only the long picture is kept.
    /// </summary>
    void Deliver(Taken taken, bool asked, PixelImage? ground)
    {
        var home = Screen.All().Holding(taken.Area);
        if (home is not null)
            last = (taken.WindowId is uint id ? new WindowPick(id, taken.Area) : new AreaPick(home.ToPoints(taken.Area), taken.Frame), home);
        Debug.WriteLine($"Captured {taken.Image.Width}x{taken.Image.Height}{(taken.WindowId is null ? "" : " (window)")} with {taken.Marks.Length} marks");
        Task<Guid?>? shelved = null;
        var follows = LongCapture.Fits(taken, asked);
        longer?.LeaveOff();
        longer = follows
            ? LongCapture.After(taken, ground ?? taken.Image, asked,
                onDone: made => Keep(taken, made, shelved),
                onShort: () => _ = intake.Keep(taken with { Release = null, Selection = null }))
            : null;
        if (!asked || longer is null)
        {
            if (asked) App.Beep();
            shelved = intake.Keep(taken);
        }
        GiveBackKeyboard();
    }

    /// <summary>The long picture, in the place of the short one it grew from.</summary>
    void Keep(Taken first, LongCapture.Result made, Task<Guid?>? shelved)
    {
        _ = intake.Keep(first with
        {
            Image = made.Image,
            Area = new Rect(first.Area.X, first.Area.Y, made.Image.Width, made.Image.Height),
            Release = null,
            Selection = null,
            Frame = null,
            Longer = new Taken.Growth(made.Png, shelved, made.Small, made.Place),
        });
    }

    /// <summary>The app that had the keyboard before the selection has it again, as it never lost it on a Mac.</summary>
    void GiveBackKeyboard()
    {
        var window = before;
        before = IntPtr.Zero;
        if (window == IntPtr.Zero || panels.Count > 0 || !IsWindow(window) || GetForegroundWindow() == window) return;
        // Only while the selection still has it: not when the person has gone elsewhere since.
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var owner);
        if (front != IntPtr.Zero && owner != Environment.ProcessId) return;
        SetForegroundWindow(window);
    }

    // The keys, when the selection cannot have them

    /// <summary>
    /// If Windows would not give the selection the keyboard, Escape and Space are still heard, so
    /// it can always be left.
    /// </summary>
    void Watch()
    {
        watching?.Stop();
        spaceWas = false;
        watching = App.Current!.Queue.CreateTimer();
        watching.Interval = TimeSpan.FromMilliseconds(60);
        watching.Tick += (_, _) =>
        {
            if (panels.Count == 0 || panels.Any(p => p.IsKey)) return;
            if (IsDown(VK_ESCAPE) && panels.FirstOrDefault() is { } first)
            {
                Finish(null, [], first.Screen);
                return;
            }
            var space = IsDown(VK_SPACE);
            if (space == spaceWas) return;
            spaceWas = space;
            foreach (var each in panels.ToList()) each.View.SetWindowMode(space);
        };
        watching.Start();
    }

    // Recording

    /// <summary>Puts up the controls for a recording of what was picked.</summary>
    void Prepare(Pick pick, Screen screen)
    {
        var area = pick.Place(screen);
        CapturedWindow? window;
        IntPtr? handle = null;
        switch (pick)
        {
            case WindowPick picked:
                handle = Hwnd.Of(picked.Id);
                window = WindowProbe.Window(handle.Value);
                break;
            default:
                window = WindowProbe.Under(area);
                break;
        }
        RecordingSession? started = null;
        started = new RecordingSession(
            area, window, handle,
            onChange: () => RecordingChanged?.Invoke(),
            onEnd: (recording, kept) =>
            {
                if (session == started) session = null;
                if (recording is not null) intake.Keep(recording);
                else if (kept) RecordingFailed?.Invoke();
                RecordingChanged?.Invoke();
            });
        session = started;
        var keyboard = before;
        before = IntPtr.Zero;
        started.Present(keyboard);
    }

    /// <summary>The click-through check presses a choice of the selection's bar by its name, such as "Window" or "Cancel".</summary>
    public bool Press(string choice) => panels.Any(p => p.View.Press(choice));

    /// <summary>Puts away the recording being set up or made, without keeping it.</summary>
    public void CancelRecording() => session?.Cancel();

    /// <summary>
    /// Stops and keeps a recording under way, before the app quits, and waits until it is on the shelf's list.
    /// A long picture that was asked for is kept too.
    /// </summary>
    public async Task FinishRecording()
    {
        if (longer is { WasAsked: true, IsBusy: true } going) await going.Done();
        if (session is { } running) await running.Finish(keeping: true);
        await intake.Adding.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
    }
}
