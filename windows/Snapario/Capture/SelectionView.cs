using SkiaSharp;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// Takes the pointer and keyboard for the selection and records it in <see cref="State"/>;
/// <see cref="SelectionOverlay"/> draws from that. The panel hands it what Windows sends.
/// </summary>
sealed class SelectionView
{
    public SelectionState State { get; } = new();
    /// <summary>Other apps' windows, menus and popovers, front to back.</summary>
    public IReadOnlyList<WindowProbe.AppWindow> Windows { get; }
    /// <summary>The ones that have not vanished.</summary>
    IReadOnlyList<WindowProbe.AppWindow> Open =>
        Vanish?.Closed is { Count: > 0 } closed ? Windows.Where(w => !closed.Contains(Hwnd.Id(w.Handle))).ToList() : Windows;
    public SelectionPanel Panel { get; }
    public Screen Screen { get; }
    /// <summary>The frozen screen, which is what the things are found on.</summary>
    public PixelImage? FrozenImage { get; private set; }
    /// <summary>The boxes have the true edges of what they are round.</summary>
    public bool KnowsEdges { get; set; }

    /// <summary>
    /// What was seen on this screen's frozen picture, in the overlay's points. It arrives a
    /// moment after the overlay opens.
    /// </summary>
    public List<ScreenBox> Boxes
    {
        get => boxes;
        set
        {
            boxes = value;
            See();
        }
    }

    void See()
    {
        targets = new SmartSelect.Targets(Vanish is { } gone ? boxes.Where(b => !gone.IsGone(b.Rect)).ToList() : boxes);
        if (closed) return;
        if (State.Area is not null) UpdateDrag(); else UpdateHover();
        Panel.Invalidate();
    }

    /// <summary>Once something has vanished.</summary>
    public SelectionVanish? Vanish { get; private set; }
    /// <summary>The screen without it, as it is drawn, and the picture that was made from.</summary>
    (PixelImage From, SKImage Image)? without;

    /// <summary>A drag smaller than this is a slip of the hand: a click, and a mark on one spot.</summary>
    public const double MinSide = 4;

    sealed class Drag(Point press)
    {
        public readonly Point Press = press;
        /// <summary>The first corner, which Space moves.</summary>
        public Point Anchor = press;
        /// <summary>Where the pointer last was.</summary>
        public Point Corner = press;
        public bool Snapping;
    }

    readonly SelectionEvents events;
    readonly SelectionBar bar = new();
    readonly SelectionOverlay overlay;
    readonly SKImage? still;
    List<ScreenBox> boxes = [];
    /// <summary>The ones that have not vanished, worked out once for drags to catch on.</summary>
    SmartSelect.Targets targets = new([]);
    Drag? drag;
    bool closed, finished, shownSettled, leftDown, barPressed, entered, barAtTop, abandoned;
    SmartSelect.Pace pace;
    /// <summary>Where the hand has stopped during a drag, so the frame shows what a release would take.</summary>
    Point? restedAt;
    readonly Pause waiting = new();
    /// <summary>The card last looked for, as looking again at every move is slow.</summary>
    (Rect Near, (Rect Rect, double Radius)? Found)? card;
    /// <summary>While Space moves a drag, where the pointer last was.</summary>
    Point? movingFrom;
    /// <summary>The window a click would take part of, or all of.</summary>
    WindowProbe.AppWindow? hovered;
    SmartSelect.Cursor cursor;
    readonly HashSet<uint> requestedScopes = [];
    readonly Dictionary<uint, string> scopes = [];
    public PickHistory.Choice? AcceptedCorrection { get; private set; }
    double scrolled;
    /// <summary>The touchpad's last small step and when it came, and the largest of the steps so far.</summary>
    double turned, turnedAt, fastest;
    /// <summary>The pick being marked, once made, and what is marked on it.</summary>
    Pick? picked;
    SelectionMarking? marking;
    bool barHidden = true;
    /// <summary>How far above the bottom of the screen the bar goes, clear of the taskbar.</summary>
    readonly double barBottom;

    Rect Bounds => Screen.Whole();

    public SelectionView(SelectionPanel panel, Screen screen, IReadOnlyList<WindowProbe.AppWindow> windows, PixelImage? image,
        SelectionState.Collection batch, SelectionEvents events)
    {
        Panel = panel;
        Screen = screen;
        Windows = windows;
        FrozenImage = image;
        this.events = events;
        State.Display = screen.DisplayId();
        State.Batch = batch;
        barBottom = Math.Max(0, screen.Bounds.MaxY - screen.WorkArea.MaxY) / screen.Scale + 16;
        still = image?.ToSkImage();
        overlay = new SelectionOverlay(State, screen, still, Seen, panel.Invalidate);
        LayoutBar();
    }

    /// <summary>What the cursor looks like here: the crosshair, the arrow where the bar is, and over a mark how it moves.</summary>
    public IntPtr Cursor => State.OverBar ? IDC_ARROW
        : marking is null ? IDC_CROSS
        : marking.Field is { } note && State.Pointer is Point at && note.Holds(at) ? IDC_IBEAM : marking.Cursor;

    // Setting up

    /// <summary>Knows what is held as the selection opens: Alt, and Space for a window.</summary>
    public void Opened(Point? pointer)
    {
        State.OptionHeld = Alt;
        if (IsDown(VK_SPACE)) events.WindowMode(true);
        if (pointer is Point point) PointerMoved(point);
        PlaceBar();
    }

    public void Close()
    {
        closed = true;
        waiting.Cancel();
        marking?.Close();
        overlay.Close();
        still?.Dispose();
        without?.Image.Dispose();
    }

    /// <summary>Something went wrong here: the selection is dropped, so it never stays on screen.</summary>
    public void Abandon()
    {
        if (abandoned) return;
        abandoned = true;
        events.Done(null, []);
    }

    /// <summary>A video has to see the screen live, so the frozen one is put aside for it.</summary>
    public void SetRecording(bool recording)
    {
        State.Recording = recording;
        if (recording) SeesLive();
        UpdateHover();
        PlaceBar();
        Panel.Invalidate();
    }

    /// <summary>What vanished is still there on the live screen.</summary>
    public void SeesLive()
    {
        State.VanishNext = false;
        Vanish?.Clear();
    }

    public void SetWindowMode(bool on)
    {
        if (State.Marking is not null) return;
        State.WindowMode = on;
        EndDrag();
        UpdateHover();
        PlaceBar();
        Panel.Invalidate();
    }

    public bool IsAnimating(double now) => overlay.IsAnimating(now) || marking?.IsAnimating(now) == true || bar.IsAnimating(now);

    public void Draw(SKCanvas canvas, double now)
    {
        // The frozen screen lies underneath everything. Where it is not drawn the window is
        // made almost clear, but not quite: Windows sends clicks through what has no alpha at all.
        if (overlay.Still is { } shown && !State.Recording)
            canvas.DrawImage(shown, new SKRect(0, 0, (float)Screen.Bounds.Width, (float)Screen.Bounds.Height));
        else
            canvas.Clear(new SKColor(0, 0, 0, 1));
        canvas.Save();
        canvas.Scale((float)Screen.Scale);
        var fade = overlay.Fade(now);
        if (fade < 1)
        {
            using var dimmer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * fade)) };
            canvas.SaveLayer(dimmer);
        }
        overlay.Draw(canvas, now);
        marking?.Draw(canvas, now);
        if (fade < 1) canvas.Restore();
        LayoutBar();
        if (State.Marking is not null || !barHidden) bar.Draw(canvas);
        canvas.Restore();
    }

    // The bar

    /// <summary>The bar is on the screen the pointer is on, and out of the way of a drag.</summary>
    public void PlaceBar()
    {
        if (State.Marking is not null) return;
        // Tracking can exit while the shelf disappears under the live picker.
        var here = State.Pointer is not null || (State.Recording && PointerIsHere);
        barHidden = !here || State.Area is not null;
        LayoutBar();
        State.Bar = barHidden ? null : bar.Frame;
    }

    bool PointerIsHere
    {
        get
        {
            GetCursorPos(out var at);
            return Screen.Bounds.Contains(new Point(at.X, at.Y));
        }
    }

    void LayoutBar(bool gliding = false)
    {
        if (State.Marking is { } session && marking is not null)
            bar.Place(SelectionBar.Marking(session, marking, CopyMarked, () => events.Done(null, [])), SelectionBar.Line(session, marking),
                Screen.Points, barBottom, barAtTop, gliding);
        else
            bar.Place(SelectionBar.Picking(State, events, () => Take(new AreaPick(Screen.Whole()))), null, Screen.Points, barBottom, atTop: false);
        if (!Trail.Watched) return;
        var line = "[bar] " + string.Join("|", bar.Buttons.Select(b =>
            $"{b.Title},{(int)(Screen.Bounds.X + b.Middle.X * Screen.Scale)},{(int)(Screen.Bounds.Y + b.Middle.Y * Screen.Scale)}"));
        if (line != noted) Trail.Note(noted = line);
    }
    string? noted;

    /// <summary>Moves the bar to the other end of the screen when it lies on <paramref name="mark"/>, if it is clear there.</summary>
    void KeepBarOff(Rect mark)
    {
        if (!bar.FrameAt(Screen.Points, barBottom, barAtTop).Intersects(mark) || bar.FrameAt(Screen.Points, barBottom, !barAtTop).Intersects(mark)) return;
        barAtTop = !barAtTop;
        LayoutBar(gliding: true);
    }

    /// <summary>The click-through check presses a choice of the bar by its name.</summary>
    public bool Press(string choice) => bar.Click(choice);

    // Pointing

    /// <summary>The pointer is at <paramref name="point"/>, in the overlay's points, or on another screen.</summary>
    public void PointerMoved(Point? point)
    {
        if (State.Marking is not null || Settling) return;
        State.Pointer = point;
        State.OverBar = point is Point p && bar.Holds(p);
        UpdateHover();
        PlaceBar();
    }

    /// <summary>The button is up and the frame is on its way to what is taken. Only Escape counts now.</summary>
    bool Settling => finished || (State.Area is not null && drag is null);

    Rect? WindowUnder(Point point)
    {
        foreach (var window in Open)
        {
            if (Local(window.Bounds).Contains(point)) return Local(window.Bounds);
        }
        return null;
    }

    /// <summary>A place on the desktop in this screen's points.</summary>
    Rect Local(Rect desktop) => Screen.ToPoints(desktop);

    /// <summary>Works out what a click would take where the pointer is.</summary>
    void UpdateHover(int step = 0)
    {
        var before = State.Target?.Itself;
        if (State.Marking is not null || drag is not null || State.OverBar || State.Pointer is not Point point)
        {
            State.Target = null;
            return;
        }
        var at = Screen.ToDesktop(new Rect(point, Size.Zero)).Origin;
        hovered = Open.FirstOrDefault(w => w.Bounds.Contains(at));
        Rect? window = hovered is null ? null : Local(hovered.Bounds).Intersection(Bounds);
        List<ScreenBox> levels = State.WindowMode
            ? window is Rect whole ? [new ScreenBox(whole, ScreenBox.Kinds.Surface)] : []
            : SmartSelect.Levels(point, targets.Boxes, window);
        int? preference = null;
        var scrolls = State.ScrollChosen && window is not null;
        // The wheel still goes to a part of it.
        if (scrolls && State.ScrollsWhole) preference = levels.Count - 1;
        else if (!State.Recording && !State.WindowMode && hovered is { IsOrdinary: true } front
            && Open.FirstOrDefault(w => w.ProcessId == front.ProcessId && w.IsOrdinary)?.Handle == front.Handle)
        {
            var process = front.ProcessId;
            if (requestedScopes.Add(process)) _ = LoadScope(process);
            preference = SelectionLearning.Preferred(levels, scopes.GetValueOrDefault(process));
        }
        if (cursor.Index(levels, step, preference) is not int index)
        {
            State.Target = null;
            return;
        }
        Rect? column = null;
        if (scrolls)
        {
            var followed = SmartSelect.Column(index, levels, targets.Boxes);
            // Levels too small to follow all show the same one, so a step goes past them.
            while (step != 0 && before is Rect shown && followed.Rect.IsClose(shown, 1) && cursor.Index(levels, step, preference) is int next && next != index)
            {
                index = next;
                followed = SmartSelect.Column(index, levels, targets.Boxes);
            }
            index = followed.Level;
            if (index < levels.Count - 1) column = followed.Rect;
        }
        var all = window is not null && index == levels.Count - 1;
        var candidate = (column ?? SmartSelect.Cut(index, levels)).Intersection(Bounds);
        var kind = levels[index].Kind;
        var found = !all && column is null && !levels[index].IsExact && (kind is ScreenBox.Kinds.Picture or ScreenBox.Kinds.Surface) ? CardBounds(candidate, window) : null;
        var rect = found?.Rect ?? candidate;
        FrozenPicks.Source? source = null;
        if (hovered is not null && !State.Recording)
        {
            var id = Hwnd.Id(hovered.Handle);
            if (all)
            {
                source = new FrozenPicks.Source.Window(id);
            }
            else if (!hovered.IsOrdinary || Open.TakeWhile(w => w.Handle != hovered.Handle).Any(w => Local(w.Bounds).Intersects(rect)))
            {
                // Keep the frozen screen for unobstructed content, including transient hover states.
                source = new FrozenPicks.Source.Element(id);
            }
        }
        State.Target = new SelectionState.Pointed(
            rect, column is null ? found?.Radius ?? levels[index].CornerRadius : 0,
            all && hovered is not null ? new SelectionState.Window(Hwnd.Id(hovered.Handle), WindowProbe.AppName(hovered.Path), hovered.Path) : null,
            source, source is null || hovered is null ? null : Local(hovered.Bounds),
            column is null ? CaptureFrame.Selection(levels[index]) : null,
            cursor.Adjusted && window is not null ? PickHistory.Choice.Make(levels, index) : null,
            !State.ScrollChosen && preference == index, step != 0) { IsColumn = column is not null };
        // What is lit is what a click takes, so with Alt that is the window round it.
        if (State.PointsNext && !all && hovered is not null && window is Rect around)
        {
            var id = Hwnd.Id(hovered.Handle);
            State.Target = new SelectionState.Pointed(around, null, new SelectionState.Window(id, WindowProbe.AppName(hovered.Path), hovered.Path),
                new FrozenPicks.Source.Window(id), Local(hovered.Bounds), null, null, false, step != 0) { Points = (rect, State.Target.CornerRadius) };
        }
        State.Thing = Things.Of(levels[index]);
        State.HasLevels = levels.Count > 1;
    }

    async Task LoadScope(uint process)
    {
        var key = await SelectionLearning.Scope(process);
        if (closed || key is null) return;
        scopes[process] = key;
        if (cursor.Adjusted) return;
        UpdateHover();
        Panel.Invalidate();
    }

    (Rect Rect, double Radius)? CardBounds(Rect near, Rect? within)
    {
        if (State.Recording || FrozenImage is null) return null;
        // The pixels stay frozen for this whole pick. A pointer crossing one photo can
        // otherwise copy and scan millions of pixels on every mouse move.
        if (card?.Near != near) card = (near, SmartSelect.Card(near, FrozenImage, Bounds.Size));
        if (card?.Found is not { } found) return null;
        return (within ?? Bounds).Contains(found.Rect) ? found : null;
    }

    /// <summary>One level larger, or smaller.</summary>
    void Step(int by)
    {
        if (marking is not null) marking.Step(by);
        else if (!State.WindowMode) UpdateHover(by);
    }

    // Pointer events

    public void MouseMoved(Point point, bool control)
    {
        if (!entered)
        {
            // The keyboard goes with the pointer from one display to the next.
            entered = true;
            if (!Panel.IsKey && !finished) Panel.MakeKey();
        }
        if (barPressed) return;
        if (leftDown)
        {
            Dragged(point, control);
            return;
        }
        bar.Hover(point);
        if (State.Marking is null)
        {
            PointerMoved(point);
            return;
        }
        State.Pointer = point;
        State.OverBar = bar.Holds(point);
        if (State.OverBar) marking?.Left(); else marking?.Moved(point, snapping: Snaps(control));
    }

    public void MouseExited()
    {
        entered = false;
        bar.Hover(null);
        marking?.Left();
        PointerMoved(null);
    }

    public void Scroll(int delta)
    {
        // The wheel rolled away is larger. A wheel gives a notch at a time, and a touchpad many small steps.
        if (Math.Abs(delta) < 120)
        {
            // Once the fingers lift, a touchpad goes on by itself, ever slower. That is not asked for.
            if (Clock.Now - turnedAt > 0.15 || Math.Sign(delta) != Math.Sign(turned)) (fastest, scrolled) = (0, 0);
            (turned, turnedAt) = (delta, Clock.Now);
            fastest = Math.Max(fastest, Math.Abs(delta));
            if (Math.Abs(delta) < fastest * 0.5) return;
        }
        if (Math.Sign(delta) != Math.Sign(scrolled)) scrolled = 0;
        scrolled += delta;
        if (Math.Abs(scrolled) >= 120)
        {
            Step(scrolled > 0 ? 1 : -1);
            scrolled = 0;
        }
    }

    /// <summary>Ctrl held lets an edge go anywhere.</summary>
    static bool Snaps(bool control) => !control && Setting.On(Setting.SnapEdges);

    public void MouseDown(Point point, bool control, bool shift)
    {
        State.OptionHeld = Alt;
        if (!finished && (State.Marking is not null || !barHidden) && bar.Press(point))
        {
            barPressed = true;
            return;
        }
        if (State.Marking is not null)
        {
            leftDown = true;
            marking?.Pressed(point, Snaps(control));
            return;
        }
        if (Settling) return;
        if (shift && !State.Recording && !State.Batch.Collecting)
        {
            events.Collect(true);
            if (!State.Batch.Collecting) return;
        }
        if (State.Batch.Collecting && FrozenImage is null)
        {
            App.Beep();
            return;
        }
        // A script's click has had no move before it.
        PointerMoved(point);
        if (State.WindowMode)
        {
            if (State.Target is not null) Click();
            return;
        }
        leftDown = true;
        drag = new Drag(point) { Snapping = Snaps(control) };
        pace = new SmartSelect.Pace(point, Clock.Now);
    }

    void Dragged(Point point, bool control)
    {
        if (State.Marking is not null)
        {
            marking?.Dragged(point, Snaps(control));
            return;
        }
        if (drag is not { } d) return;
        if (State.Area is null && point.DistanceTo(d.Press) < MinSide) return;
        if (movingFrom is Point last)
        {
            d.Anchor = new Point(d.Anchor.X + point.X - last.X, d.Anchor.Y + point.Y - last.Y);
            movingFrom = point;
        }
        pace.Move(point, Clock.Now);
        d.Corner = point;
        d.Snapping = Snaps(control);
        State.Target = null;
        State.Pointer = point;
        if (restedAt is Point rested && point.DistanceTo(rested) > 3) restedAt = null;
        UpdateDrag();
        PlaceBar();
        Wait(140, () =>
        {
            if (drag is null || movingFrom is not null) return;
            restedAt = point;
            UpdateDrag();
        });
    }

    /// <summary>Runs <paramref name="then"/> after a wait, unless something else has since taken its place.</summary>
    void Wait(int milliseconds, Action then) => waiting.Then(milliseconds, () =>
    {
        if (closed) return;
        then();
        Panel.Invalidate();
    });

    /// <summary>Keeps the frame under the hand, or on the clean fit it has caught on or come to rest near.</summary>
    void UpdateDrag()
    {
        if (drag is not { } d) return;
        // A whole desktop pixel can be a fraction of a point. Round only in Pick.Pixels.
        var raw = Rect.FromCorners(d.Anchor, d.Corner).Intersection(Bounds);
        var wasSettled = shownSettled;
        shownSettled = false;
        if (movingFrom is not null || !d.Snapping)
        {
            State.Suggestion = null;
            State.Drag(raw, null, wasSettled);
            return;
        }
        var crop = CropOf(d);
        var catches = (State.Fit is not null || pace.IsSlow) && SmartSelect.Catches(crop, d.Corner, State.Fit is not null);
        State.Suggestion = crop.Suggestion;
        if (restedAt is not null || catches)
        {
            var (rect, fit) = Settled(crop, d);
            shownSettled = true;
            State.Drag(rect, fit, true);
        }
        else
        {
            State.Drag(raw, null, wasSettled);
        }
    }

    SmartSelect.Crop CropOf(Drag d) => SmartSelect.CropFor(d.Anchor, d.Corner, targets, WindowUnder(d.Press), Bounds);

    /// <summary>
    /// The part of a page that is followed when <paramref name="area"/> is drawn, or the area as it is for any
    /// other picture. Ctrl keeps it as it was drawn, as far as it can be followed.
    /// </summary>
    Rect Followed(Rect area, Drag d)
    {
        if (!State.ScrollChosen || State.Recording || area.Width < MinSide || area.Height < MinSide) return area;
        var window = WindowUnder(d.Press)?.Intersection(Bounds);
        return SmartSelect.Followed(area, window ?? Bounds, d.Snapping && window is not null);
    }

    /// <summary>What a release would take, with the outline of the card that is, if it is one.</summary>
    (Rect Rect, SelectionState.CaughtFit? Fit) Settled(SmartSelect.Crop crop, Drag d)
    {
        var (rect, fit) = Fitted(crop, d);
        var page = Followed(rect, d);
        return page == rect ? (rect, fit) : (page, new SelectionState.CaughtFit(page));
    }

    (Rect Rect, SelectionState.CaughtFit? Fit) Fitted(SmartSelect.Crop crop, Drag d)
    {
        if (CardBounds(crop.Rect, WindowUnder(d.Press)) is { } found)
            return (found.Rect, new SelectionState.CaughtFit(found.Rect, found.Radius));
        return (crop.Rect.Intersection(Bounds), crop.Held is Rect held ? new SelectionState.CaughtFit(held) : null);
    }

    void EndDrag()
    {
        waiting.Cancel();
        drag = null;
        movingFrom = null;
        restedAt = null;
        shownSettled = false;
        State.Drag(null);
    }

    public void MouseUp(Point point, bool control)
    {
        if (barPressed)
        {
            barPressed = false;
            bar.Release(point);
            return;
        }
        leftDown = false;
        if (State.Marking is not null)
        {
            marking?.Released(point, Snaps(control));
            return;
        }
        if (State.WindowMode || drag is null) return;
        State.OptionHeld = Alt;
        // On a quick release Windows can combine or skip the last mouse moves.
        if (drag.Corner != point || drag.Snapping != Snaps(control)) Dragged(point, control);
        waiting.Cancel();
        if (State.Area is not Rect shown || drag is not { } d)
        {
            drag = null;
            UpdateHover();
            Click();
            return;
        }
        // A quick drag is let go before its frame has settled.
        if (movingFrom is null && d.Snapping)
        {
            var (rect, fit) = Settled(CropOf(d), d);
            State.Drag(rect, fit, true);
        }
        else if (State.Area is Rect drawn && Followed(drawn, d) is var page && page != drawn)
        {
            State.Drag(page, new SelectionState.CaughtFit(page), true);
        }
        var area = State.Area ?? shown;
        drag = null;
        movingFrom = null;
        restedAt = null;
        State.Suggestion = null;
        if (State.Batch.Collecting)
        {
            if (area.Width >= MinSide && area.Height >= MinSide) State.Batch.Picks.Toggle(State.Display, area);
            EndDrag();
            PointerMoved(point);
            return;
        }
        if (State.VanishNext)
        {
            var under = Open.FirstOrDefault(w => Local(w.Bounds).Contains(area));
            EndDrag();
            State.VanishNext = false;
            if (CanVanish && area.Width >= MinSide && area.Height >= MinSide)
            {
                var drawn = area.SharesOf(Bounds.Size);
                VanishIt(new(d.Snapping ? HideSpot.Area(drawn, FrozenImage!) : drawn, Window: under is null ? null : Hwnd.Id(under.Handle)));
            }
            PointerMoved(point);
            return;
        }
        // A drag back to almost nothing is no pick, and nothing to mark.
        if (area.Width >= MinSide && area.Height >= MinSide)
        {
            // What is taken is seen first, so a frame that still had some way to go gets there.
            if (shown.IsClose(area, 3) || Calm.On)
            {
                Take(new AreaPick(area));
                return;
            }
            Wait(170, () => Take(new AreaPick(area)));
        }
        else if (State.Recording)
        {
            EndDrag();
            PointerMoved(point);
        }
        else
        {
            events.Done(null, []);
        }
    }

    public void RightClicked()
    {
        // By then there is work to lose. Escape and Discard say what they do.
        if (State.Marking is not null) return;
        waiting.Cancel();
        events.Done(null, []);
    }

    /// <summary>Windows took the mouse, for its lock screen or a prompt, so the button coming up is never heard of.</summary>
    public void MouseLost()
    {
        barPressed = false;
        if (!leftDown) return;
        leftDown = false;
        if (State.Marking is not null) marking?.Dropped();
        else if (drag is not null) RightClicked();
    }

    /// <summary>Where the next letter of a note goes, if one is being typed.</summary>
    public Point? Caret => marking?.Field?.Caret;

    // Picking

    /// <summary>Hands the pick over, or holds it to be marked first, starting with <paramref name="thing"/> if given.</summary>
    public void Take(Pick pick, SelectionState.Mark? thing = null)
    {
        if (!State.MarksNext)
        {
            events.Done(pick, []);
            return;
        }
        switch (pick)
        {
            case AreaPick area:
                Mark(pick, area.Rect, thing?.Rect);
                break;
            case WindowPick window:
                Mark(pick, Local(window.Bounds), thing?.Rect);
                _ = LoadWindowPicture(window.Id);
                break;
        }
        if (thing is not null) marking?.Add(thing);
    }

    /// <summary>A picked window's own things, without whatever was in front of it.</summary>
    async Task LoadWindowPicture(uint id)
    {
        try
        {
            if ((await events.Picture(id))?.Image is not { } picture || State.Marking is not { } marked || closed) return;
            marked.Picture = picture;
            marking?.Look(picture);
            Panel.Invalidate();
            var rect = marked.Rect;
            var found = await Task.Run(() => ScreenBoxes.Find(picture, rect.Size));
            var read = await ScreenBoxes.Read(found, picture, rect.Size);
            var sharp = await Task.Run(() => ThingShape.Sharpen(read, picture, rect.Size));
            if (closed || marking is null) return;
            marking.See(sharp.Select(b => b.Offset(rect.MinX, rect.MinY)).ToList());
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or OperationCanceledException) { }
    }

    void Mark(Pick pick, Rect rect, Rect? clearOf)
    {
        picked = pick;
        State.Target = null;
        State.Drag(null);
        State.Marking = new SelectionState.MarkSession(rect, Screen.Scale);
        var seen = targets.Boxes.Where(b => rect.Inset(-3, -3).Contains(b.Rect)).ToList();
        marking = new SelectionMarking(State, this, seen, CopyMarked, KeepBarOff);
        var part = FrozenImage?.Cropping(Pick.Pixels(new Rect(rect.X * Screen.Scale, rect.Y * Screen.Scale, rect.Width * Screen.Scale, rect.Height * Screen.Scale)));
        marking.Look(part);
        if (part is not null) _ = Sharpen(marking, part, rect, seen);
        if (Vanish is { } gone)
        {
            // Shown as it was until the marking has made its own.
            var shown = State.Vanished.Covered is var (cleared, _)
                ? cleared.Cropping(Pick.Pixels(new Rect(rect.X * Screen.Scale, rect.Y * Screen.Scale, rect.Width * Screen.Scale, rect.Height * Screen.Scale))) : null;
            marking.Keep(gone.Hidden(rect, pick.Source(), whole: pick is WindowPick), shown);
        }
        events.Marking(this);
        // Along the far side from what is pointed at, or else along the bottom unless the pick reaches down there.
        barAtTop = clearOf is Rect thing ? thing.MidY > Bounds.Height / 2 : rect.MaxY > Bounds.Height - barBottom - SelectionBar.MarkingHeight;
        barHidden = false;
        LayoutBar();
    }

    /// <summary>Gives the things that can be marked their true edges, a moment later.</summary>
    async Task Sharpen(SelectionMarking marked, PixelImage part, Rect rect, List<ScreenBox> seen)
    {
        var sharp = await Task.Run(() => ThingShape.Sharpen(seen.Select(b => b.Offset(-rect.MinX, -rect.MinY)).ToList(), part, rect.Size));
        // The picture of a picked window has things of its own.
        if (closed || !ReferenceEquals(marked.Image, part)) return;
        marked.See(sharp.Select(b => b.Offset(rect.MinX, rect.MinY)).ToList());
    }

    public void CopyMarked()
    {
        if (picked is null || State.Marking is not { } marked) return;
        marking?.Finish();
        events.Done(picked, marked.Marks.Select(mark => mark.ToMarker(marked.Rect)).ToArray());
    }

    /// <summary>
    /// A click without a drag takes what is highlighted. With Alt it points at it: the window around
    /// it is taken, with the thing marked and its note ready to type.
    /// </summary>
    void Click()
    {
        if (State.Target is not { } target)
        {
            if (!State.Batch.Collecting && !State.Recording) events.Done(null, []);
            return;
        }
        if (State.VanishNext)
        {
            VanishLit();
            return;
        }
        if (State.Batch.Collecting)
        {
            State.Batch.Picks.Toggle(State.Display, target.Rect, target.CornerRadius, target.Frame, target.Source, target.Correction);
            if (target.Source is { } source && State.Batch.Picks.Items.Any(p => p.Source?.Id == source.Id)) _ = events.Picture(source.Id);
            return;
        }
        if (!State.MarksNext) AcceptedCorrection = target.Correction;
        if (target.Window?.Id is uint id && hovered is not null && Hwnd.Id(hovered.Handle) == id && (hovered.IsOrdinary || !State.Recording))
            Take(new WindowPick(id, hovered.Bounds), target.Points is { } part ? new SelectionState.Mark(part.Rect, part.CornerRadius) : null);
        else
            Take(new AreaPick(EdgesOf(target), target.Frame, target.Source?.Id));
    }

    /// <summary>
    /// Follows what is lit at once. With nothing lit it is chosen next, as after the button, which is itself
    /// in the way of what was pointed at.
    /// </summary>
    void ScrollLit()
    {
        var lit = State.Target is not null;
        if (!lit || !State.ScrollChosen) events.ToggleScrolling();
        if (lit && State.ScrollChosen && State.Target is not null) Click();
    }

    /// <summary>The true edges of what is clicked, also when the click came before they were all known.</summary>
    Rect EdgesOf(SelectionState.Pointed target)
    {
        if (KnowsEdges || target.Window is not null || target.IsColumn || FrozenImage is null) return target.Rect;
        var pixels = new Size(FrozenImage.Width, FrozenImage.Height);
        var shape = ThingShape.Whole(target.Rect.SharesOf(Bounds.Size).ScaledTo(pixels), FrozenImage, 3 * pixels.Width / Math.Max(Bounds.Width, 1));
        return shape?.Rect.SharesOf(pixels).ScaledTo(Bounds.Size) ?? target.Rect;
    }

    // Vanishing

    /// <summary>
    /// Makes what is lit vanish. A window goes when another can be seen behind it, or else what is at the
    /// pointer in it.
    /// </summary>
    public void VanishLit()
    {
        if (!CanVanish || State.Target is not { } target || State.Pointer is not Point point)
        {
            App.Beep();
            return;
        }
        State.VanishNext = false;
        uint? id = hovered is null ? null : Hwnd.Id(hovered.Handle);
        if (target.Window is not null && target.Points is null && hovered is not null)
        {
            var next = Open.SkipWhile(w => w.Handle != hovered.Handle).Skip(1).FirstOrDefault(w => Local(w.Bounds).Contains(target.Rect));
            if (next is not null || !hovered.IsOrdinary)
                VanishIt(new(target.Rect.SharesOf(Bounds.Size), Closes: id, Behind: next is null ? null : (Hwnd.Id(next.Handle), Local(next.Bounds))));
            else if (HideSpot.Area(point, targets.Boxes, Bounds.Size, FrozenImage!) is Rect found)
                VanishIt(new(found, Window: id));
            else App.Beep();
            return;
        }
        var part = target.Points is { } points ? target with { Rect = points.Rect, Window = null, Points = null } : target;
        VanishIt(new(EdgesOf(part).SharesOf(Bounds.Size), Window: id, Behind: hovered is { IsOrdinary: true } ? (id!.Value, Local(hovered.Bounds)) : null));
    }

    /// <summary>Only from a screen that stands still, and one picture at a time.</summary>
    bool CanVanish => FrozenImage is not null && drag is null && State.Marking is null && !State.Recording && !State.ScrollChosen && !State.Batch.Collecting;

    void VanishIt(SelectionVanish.Thing thing)
    {
        if (FrozenImage is null) return;
        Vanish ??= new SelectionVanish(State, Bounds.Size, Screen.Scale, FrozenImage, events.Picture, () =>
        {
            if (closed || finished || State.Marking is not null || Vanish is null) return;
            if (!ReferenceEquals(FrozenImage, Vanish.Image)) (FrozenImage, card) = (Vanish.Image, null);
            var now = State.Vanished.Covered?.Picture;
            if (!ReferenceEquals(now, without?.From))
            {
                var old = without;
                without = now is null ? null : (now, now.ToSkImage());
                overlay.Still = without?.Image ?? still;
                old?.Image.Dispose();
            }
            See();
        });
        cursor = new SmartSelect.Cursor();
        Vanish.Add(thing);
    }

    /// <summary>A window's own picture, without what vanished from it.</summary>
    async Task<Shot?> Seen(uint id)
    {
        if (await events.Picture(id) is not { } shot) return null;
        if (Vanish is null || Windows.FirstOrDefault(w => Hwnd.Id(w.Handle) == id) is not { } window) return shot;
        var hidden = Vanish.Hidden(Local(window.Bounds), id, whole: true);
        if (hidden.Length == 0) return shot;
        return await Task.Run(() => Redactor.Hiding(hidden, shot.Image)) is { } made ? shot with { Image = made } : shot;
    }

    /// <summary>
    /// It is over. What is on screen stays until the picture has lifted off it, and takes no
    /// more input. <paramref name="area"/> is in desktop pixels.
    /// </summary>
    public Shelf.Release Finish(Rect area)
    {
        finished = true;
        Panel.IgnoreMouse();
        barHidden = true;
        var rect = Local(area);
        var hand = State.Pointer ?? new Point(rect.MaxX, rect.MaxY);
        var scale = Screen.Scale;
        List<Rect> Pixels(List<Rect> found) => found.Select(t => new Rect(t.MinX * scale, t.MinY * scale, t.Width * scale, t.Height * scale)).ToList();
        return new Shelf.Release(
            new Point((hand.X - rect.MinX) * scale, (hand.Y - rect.MinY) * scale),
            Pixels(SmartSelect.Things(rect, targets.Boxes)),
            (State.Fit?.CornerRadius ?? State.Target?.OutlineRadius ?? 0) * scale,
            Pixels(SmartSelect.Lines(rect, targets.Boxes)));
    }

    // Keys

    static bool IsModifier(int key) => key is VK_SHIFT or VK_CONTROL or VK_MENU or (>= VK_LSHIFT and <= VK_RMENU) or VK_LWIN or VK_RWIN;

    /// <summary>A modifier went down or up.</summary>
    void FlagsChanged()
    {
        // The next Ctrl shortcut is for the app below, which gets the keys back as this goes.
        if (finished && WasDown(VK_CONTROL)) Panel.Dispose();
        if (Settling) return;
        if (State.OptionHeld != Alt)
        {
            State.OptionHeld = Alt;
            UpdateHover();
            Panel.Invalidate();
        }
        if (State.Area is null || drag is not { } d) return;
        var snapping = Snaps(Panel.CtrlHeld);
        if (d.Snapping == snapping) return;
        d.Snapping = snapping;
        UpdateDrag();
    }

    public void KeyDown(int key)
    {
        if (IsModifier(key))
        {
            FlagsChanged();
            return;
        }
        var ctrl = WasDown(VK_CONTROL);
        var undoes = key == VK_BACK || (ctrl && key == 'Z');
        // Ctrl+Enter copies at once, also while a note is being typed.
        if (State.Marking is not null && !finished && key == VK_RETURN && ctrl)
        {
            CopyMarked();
            return;
        }
        if (finished)
        {
            Panel.Dispose();
        }
        else if (key == VK_ESCAPE)
        {
            waiting.Cancel();
            // Escape in a note leaves the note, not the picture.
            if (marking?.Field is not null) marking.Key(key);
            else events.Done(null, []);
        }
        else if (marking?.Field is not null)
        {
            marking.Key(key);
        }
        else if (Settling)
        {
            return;
        }
        else if (State.Recording && key == VK_RETURN && drag is null)
        {
            Click();
        }
        else if (State.Batch.Collecting && key == VK_RETURN)
        {
            events.FinishBatch();
        }
        else if (State.Batch.Collecting && undoes)
        {
            State.Batch.Picks.Undo();
        }
        else if (State.Marking is not null)
        {
            if (key == VK_RETURN) CopyMarked();
            else if (undoes) marking?.Undo();
            else if (key == VK_TAB) marking?.NextShape(back: WasDown(VK_SHIFT));
            else if (key == 'V' && !ctrl) marking?.VanishPointed();
        }
        else if (key == 'S' && !ctrl && !State.Recording && !State.Batch.Collecting && drag is null)
        {
            ScrollLit();
        }
        else if (key == 'V' && !ctrl)
        {
            VanishLit();
        }
        else if (undoes && drag is null)
        {
            Vanish?.Undo();
        }
        else if (key == VK_SPACE)
        {
            // Pressed during a drag it moves the area, as it does in Windows' own pickers. Repeats
            // count: Space may have gone down before the screen was frozen.
            if (State.Area is not null) movingFrom ??= State.Pointer;
            else if (!State.WindowMode) events.WindowMode(true);
        }
        else if (key == VK_UP) Step(1);
        else if (key == VK_DOWN) Step(-1);
    }

    public void KeyUp(int key)
    {
        if (IsModifier(key))
        {
            FlagsChanged();
            return;
        }
        if (key != VK_SPACE || State.Marking is not null) return;
        if (movingFrom is not null) movingFrom = null;
        else events.WindowMode(false);
    }

    /// <summary>A character typed, for the note being written.</summary>
    public void Typed(char character) => marking?.Type(character);
}
