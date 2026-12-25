using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Win32;
using Snapario.Core;
using Snapario.Platform;
using Windows.Graphics;
using static Snapario.Platform.Native;

namespace Snapario.Shelf;

/// <summary>
/// The floating shelf window. It never takes focus, so the app you drop into stays active.
/// Places and sizes in this class are desktop pixels, and the content counts in points: a point
/// is as many pixels as the scale of the display the shelf is on.
/// </summary>
sealed class ShelfPanel
{
    readonly ShelfStore store;
    readonly ShelfActions actions;
    readonly ShelfLayout layout = new();
    Window? window;
    ShelfView? view;
    Animator.Job? motion, pendingFit;
    SetRow? hoveredRow;
    readonly DispatcherQueueTimer hoverWatch;

    /// <summary>How far from the pointer the window's corner lands.</summary>
    const double PointerGap = 6;
    /// <summary>The shelf rises this far as it fades in.</summary>
    const double Rise = 8;
    /// <summary>The space left between the shelf and the edge of the screen where it opens by itself.</summary>
    const double EdgeGap = 12;
    /// <summary>The Mac's glass sits inside a clear margin for its shadow. The Windows shelf's window is its glass.</summary>
    const double GlassInset = 0;
    const string SpotsKey = "shelfSpots";

    public ShelfPanel(ShelfStore store, ShelfActions actions)
    {
        this.store = store;
        this.actions = actions;
        Previewer = new ShelfPreview(this);
        hoverWatch = App.Current!.Queue.CreateTimer();
        hoverWatch.Interval = TimeSpan.FromMilliseconds(200);
        hoverWatch.Tick += (_, _) => CheckHover();
        // The strip under a framed picture names the app a capture came from, with its icon.
        CaptureStrip.SourceIcon.Apps ??= ProgramIcons.Shared;
        store.Changed += () => view?.Invalidate();
        // A display was unplugged, or the scale changed, with the shelf up.
        SystemEvents.DisplaySettingsChanged += (_, _) => App.Current!.Queue.TryEnqueue(FitScreen);
    }

    internal ShelfStore Store => store;
    internal ShelfActions Actions => actions;
    internal ShelfPreview Previewer { get; }

    /// <summary>True from <see cref="Show"/> until <see cref="Hide"/>, even while the fade-out is still running.</summary>
    public bool IsShown { get; private set; }
    /// <summary>
    /// True while the shelf is up because the person asked for it, with the shortcut or the icon.
    /// Such a shelf waits much longer before it leaves unused.
    /// </summary>
    public bool OpenedByHand { get; private set; }
    /// <summary>
    /// Where on the desktop, in pixels, the capture that just arrived was taken: the shelf opens
    /// beside it, not on top of it. Used once.
    /// </summary>
    public Core.Rect? JustCaptured { get; set; }
    /// <summary>Building the first row is expensive. Let the card lift before laying it out.</summary>
    internal Task FirstLift { get; set; } = Task.CompletedTask;
    /// <summary>Called when the shelf goes away.</summary>
    public event Action? Hidden;
    /// <summary>The pointer is on it, or it scrolls: the wait before it leaves starts over.</summary>
    public event Action? PointedAt;
    internal void RaisePointedAt() => PointedAt?.Invoke();

    /// <summary>True while the shelf is faded as a warning that it is about to leave.</summary>
    public bool IsFading { get; private set; }
    /// <summary>True while one of the shelf's menus is open.</summary>
    public bool MenuIsOpen { get; private set; }

    /// <summary>The row the pointer is on, which holds the shelf's hover.</summary>
    internal SetRow? HoveredRow
    {
        get => hoveredRow;
        set
        {
            var old = hoveredRow;
            hoveredRow = value;
            if (!ReferenceEquals(old, value)) old?.ClearHover();
            if (value is null) hoverWatch.Stop();
            else if (!hoverWatch.IsRunning) hoverWatch.Start();
        }
    }

    /// <summary>
    /// The picker, or a window that opens over the shelf, takes the pointer without the shelf being
    /// told. So while a row is hovered, look whether the pointer is still on the shelf.
    /// </summary>
    void CheckHover()
    {
        if (FrontIsOurs) Previewer.StopPointing();
        if (!MenuIsOpen && store.Dragging.Count == 0 && !HasPointer) HoveredRow = null;
    }

    /// <summary>
    /// True when the pointer is really on the shelf, with no other window over it there. WinUI
    /// repeats the last place it knew each time the shelf draws anew, also once the pointer has left.
    /// </summary>
    internal bool HasPointer
    {
        get
        {
            if (window is null || !ContainsCursor()) return false;
            GetCursorPos(out var at);
            // A tip or a menu is a window of its own, which the shelf owns.
            return GetAncestor(WindowFromPoint(at), 3 /* GA_ROOTOWNER */) == window.Handle();
        }
    }

    /// <summary>True while a window of Snapario's other than the shelf is in front.</summary>
    internal bool FrontIsOurs
    {
        get
        {
            var front = GetForegroundWindow();
            GetWindowThreadProcessId(front, out var owner);
            return owner == Environment.ProcessId && front != window?.Handle();
        }
    }

    bool scrolling;
    /// <summary>
    /// A heading can slide past the pointer and stop on a picture in the same row. No pointer move
    /// tells us where the scroll ended.
    /// </summary>
    internal bool Scrolling
    {
        get => scrolling;
        set
        {
            if (scrolling == value) return;
            scrolling = value;
            if (value) HoveredRow?.ClearHover();
            else HoveredRow?.UpdateHoverFromCursor();
        }
    }

    // MARK: Places

    /// <summary>The window, in desktop pixels.</summary>
    internal Core.Rect Frame
    {
        get
        {
            if (window is null) return Core.Rect.Zero;
            var at = window.AppWindow.Position;
            var size = window.AppWindow.Size;
            return new Core.Rect(at.X, at.Y, size.Width, size.Height);
        }
    }

    /// <summary>The display the shelf is on.</summary>
    internal Screen? Screen => window is null ? null : Platform.Screen.Of(window.Handle());

    static Screen PointerScreen => Platform.Screen.UnderPointer() ?? Platform.Screen.All()[0];

    static Core.Point Pointer
    {
        get
        {
            GetCursorPos(out var point);
            return new Core.Point(point.X, point.Y);
        }
    }

    /// <summary>True while the shelf is up on a display other than the one being worked on.</summary>
    bool IsElsewhere => IsShown && Screen is { } on && on.Handle != PointerScreen.Handle;

    static bool ButtonHeld => GetAsyncKeyState(0x01) < 0 || GetAsyncKeyState(0x02) < 0;

    internal bool ContainsCursor() => IsShown && Frame.Contains(Pointer);

    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

    // WinUI draws inside the window frame. Even without a title bar, Windows can leave a border.
    static PointInt32 ContentOrigin(Window window)
    {
        POINT at = default;
        return ClientToScreen(window.Handle(), ref at) ? new PointInt32(at.X, at.Y) : window.AppWindow.Position;
    }

    /// <summary>The pointer's place in <paramref name="element"/>, in points.</summary>
    internal Windows.Foundation.Point? CursorIn(FrameworkElement element)
    {
        if (window is null || view is null || element.XamlRoot is null) return null;
        var scale = Math.Max(window.Scale(), 0.5);
        var at = ContentOrigin(window);
        var pointer = Pointer;
        var inRoot = new Windows.Foundation.Point((pointer.X - at.X) / scale, (pointer.Y - at.Y) / scale);
        try { return element.TransformToVisual(view.Root).Inverse.TransformPoint(inRoot); }
        catch (Exception) { return null; }
    }

    /// <summary>Where an item's picture is on the desktop, in pixels, when the shelf is up and shows it.</summary>
    internal Core.Rect? PlaceOf(Guid id)
    {
        if (!IsShown || window is null || view is null || view.CellFrame(id) is not Core.Rect cell) return null;
        var scale = window.Scale();
        var at = ContentOrigin(window);
        return new Core.Rect(at.X + cell.X * scale, at.Y + cell.Y * scale, cell.Width * scale, cell.Height * scale);
    }

    // MARK: Remembered places

    static string Key(Screen screen) => $"{(int)screen.Points.Width}x{(int)screen.Points.Height}";

    /// <summary>
    /// Where the person last dragged the shelf to on a display of this size, as shares of its work
    /// area from the top left. A shelf that was put somewhere by hand comes back there. Each size
    /// of display keeps its own: a place picked on a wide monitor means nothing on a laptop.
    /// </summary>
    static Core.Point? SavedSpot(Screen screen) =>
        Setting.Get<Dictionary<string, double[]>>(SpotsKey) is { } spots && spots.TryGetValue(Key(screen), out var pair) && pair.Length == 2
            ? new Core.Point(pair[0], pair[1]) : null;

    public static bool HasSavedSpot => Setting.Get<Dictionary<string, double[]>>(SpotsKey) is { Count: > 0 };

    public static void ForgetSpot() => Setting.Set<Dictionary<string, double[]>>(SpotsKey, null);

    /// <summary>Where the shelf's top left was when a drag on its grabber began.</summary>
    Core.Point? handMoveFrom;

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    /// <summary>Call when a press on the shelf's grabber should move the shelf. Returns when the hand lets go.</summary>
    internal void BeginHandMove()
    {
        if (window is null) return;
        motion?.Cancel();
        if (view is not null) view.Root.Opacity = 1;
        var at = window.AppWindow.Position;
        handMoveFrom = new Core.Point(at.X, at.Y);
        ReleaseCapture();
        // The same as pressing a title bar: Windows moves the window until the button is let go.
        SendMessage(window.Handle(), 0x00A1 /* WM_NCLBUTTONDOWN */, new IntPtr(2) /* HTCAPTION */, IntPtr.Zero);
        RememberSpotIfMovedByHand();
        anchoredBottom = false;
        if (Screen is { } screen && (Ui.Scale != screen.Scale || layout.Small != ShelfLayout.IsSmall(screen)
            || layout.ScreenHeight != screen.WorkArea.Height / screen.Scale)) FitScreen();
    }

    /// <summary>Remembers the place once the shelf has really been dragged somewhere. Growing or shrinking keeps one edge where it is, so that never counts as a move.</summary>
    void RememberSpotIfMovedByHand()
    {
        if (handMoveFrom is not { } from || window is null || Screen is not { } screen) return;
        var frame = Frame;
        if (double.Hypot(frame.X - from.X, frame.Y - from.Y) <= 4 * screen.Scale) return;
        var area = screen.WorkArea;
        var spots = Setting.Get<Dictionary<string, double[]>>(SpotsKey) ?? [];
        spots[Key(screen)] = [(frame.X - area.X) / area.Width, (frame.Y - area.Y) / area.Height];
        Setting.Set(SpotsKey, spots);
    }

    // MARK: Building

    void Ensure(Screen screen)
    {
        if (window is not null) return;
        // Build restored rows at the target scale the first time. Tearing down a just
        // attached tree can cancel every thumbnail before the shelf reaches the screen.
        SetLayout(screen);
        var made = new Window { Title = "Snapario" };
        window = made;
        var host = new Canvas();
        made.Content = host;
        made.SystemBackdrop = new ShelfBackdrop();
        made.MakeFloating(onTop: true, resizable: false, takesFocus: false);
        made.Round(Fluent.Corner);
        view = new ShelfView(store, layout, actions, this, Hide);
        host.Children.Add(view.Root);
        // Measured with no limit by the canvas, so the size is what the content asks for.
        view.Root.SizeChanged += (_, e) => Fit(new Windows.Foundation.Size(e.NewSize.Width, e.NewSize.Height));
        view.Root.Opacity = 0;
    }

    /// <summary>The size the content last asked for, in points.</summary>
    Windows.Foundation.Size contentSize;
    /// <summary>A little longer than the content's own animations run.</summary>
    const double Settle = 0.3;
    /// <summary>True for a shelf that sits on the bottom edge, which keeps that edge as it grows.</summary>
    bool anchoredBottom;

    bool SetLayout(Screen screen)
    {
        var wasSmall = layout.Small;
        var scaleChanged = Ui.Scale != screen.Scale;
        layout.Small = ShelfLayout.IsSmall(screen);
        layout.ScreenHeight = screen.WorkArea.Height / screen.Scale;
        Ui.Scale = screen.Scale;
        return wasSmall != layout.Small || scaleChanged;
    }

    /// <summary>Measure the shelf at the new display scale before placing it.</summary>
    void Adopt(Screen screen)
    {
        view!.GiveListItsHeight();
        // A sharper display needs new previews, even when both screens have the same layout.
        if (SetLayout(screen)) view.Rebuild();
        else view.Refresh();
        view.Root.Measure(new Windows.Foundation.Size(layout.Width, double.PositiveInfinity));
        contentSize = view.Root.DesiredSize;
    }

    /// <summary>Size the client area to the shelf, keeping the right and bottom margins inside the window.</summary>
    Core.Size PixelSize(Screen screen)
    {
        var app = window!.AppWindow;
        var outer = app.Size;
        var client = app.ClientSize;
        var ratio = screen.Scale / window.Scale();
        var borderX = client.Width > 0 ? Math.Max(0, outer.Width - client.Width) : 0;
        var borderY = client.Height > 0 ? Math.Max(0, outer.Height - client.Height) : 0;
        return new(Math.Ceiling(contentSize.Width * screen.Scale + borderX * ratio),
                   Math.Ceiling(contentSize.Height * screen.Scale + borderY * ratio));
    }

    void FitScreen()
    {
        if (!IsShown || window is null) return;
        var screen = Screen ?? PointerScreen;
        Adopt(screen);
        var frame = Frame;
        Place(Clamped(new Core.Point(frame.X, frame.Y), PixelSize(screen)));
    }

    /// <summary>
    /// Keeps the window the size of the content. It grows at once, to give the content room, and
    /// shrinks only after it has settled.
    /// </summary>
    void Fit(Windows.Foundation.Size size)
    {
        contentSize = size;
        if (window is null) return;
        pendingFit?.Cancel();
        // The list gives way to what came up under it, and asks for this again. Moving the window
        // up instead would slide another picture under the pointer.
        if (ContainsCursor() && Overflow() is > 0 and var over && view!.TakeFromList(over)) return;
        if (!IsShown || size.Width * Ui.Scale > Frame.Width || size.Height * Ui.Scale > Frame.Height) ApplyContentSize();
        else pendingFit = Animator.After(Settle, ApplyContentSize);
    }

    /// <summary>How much of what the content just grew by does not fit under the shelf, in points.</summary>
    double Overflow()
    {
        var screen = Screen ?? PointerScreen;
        var frame = Frame;
        var height = PixelSize(screen).Height;
        var bottom = screen.WorkArea.MaxY - (anchoredBottom ? EdgeGap * screen.Scale : 0);
        return Math.Min(height - frame.Height, frame.Y + height - bottom) / screen.Scale;
    }

    /// <summary>Resizes to the content while keeping the top edge in place, or the bottom one for a shelf that sits on it.</summary>
    void ApplyContentSize()
    {
        if (window is null || contentSize.Width <= 0 || contentSize.Height <= 0) return;
        var screen = Screen ?? PointerScreen;
        var size = PixelSize(screen);
        var frame = Frame;
        if (size.Width == frame.Width && size.Height == frame.Height) return;
        // A shelf resting against the screen's right edge stays there as its width changes.
        var edge = screen.WorkArea.MaxX;
        var atRightEdge = Math.Abs(frame.MaxX - edge) < 2 || Math.Abs(frame.MaxX - (edge - EdgeGap * screen.Scale)) < 2;
        var left = atRightEdge ? frame.MaxX - size.Width : frame.X;
        // A toast can expire as the pointer reaches the toolbar. Don't slide another
        // control under the pointer. The next update can use the bottom edge again.
        var top = anchoredBottom && !ContainsCursor() ? screen.WorkArea.MaxY - EdgeGap * screen.Scale - size.Height : frame.Y;
        Place(Clamped(new Core.Point(left, top), size));
    }

    /// <summary>The frame for a top-left corner and size, pushed back inside the display it is on.</summary>
    Core.Rect Clamped(Core.Point topLeft, Core.Size size)
    {
        var screens = Platform.Screen.All();
        var screen = screens.FirstOrDefault(s => s.Bounds.Contains(topLeft))
            ?? screens.FirstOrDefault(s => s.Bounds.Contains(Pointer)) ?? screens[0];
        var area = screen.WorkArea;
        var x = Math.Max(area.MinX, Math.Min(topLeft.X, area.MaxX - size.Width));
        var top = Math.Max(area.MinY, Math.Min(topLeft.Y, area.MaxY - size.Height));
        return new Core.Rect(x, top, size.Width, size.Height);
    }

    /// <summary>Puts the window there, and once more when Windows changed its size on the way for the scale of the display.</summary>
    void Place(Core.Rect pixels)
    {
        if (window is null) return;
        window.Place(pixels);
        App.Current!.Queue.TryEnqueue(() =>
        {
            if (window is null) return;
            var size = window.AppWindow.Size;
            if (size.Width != (int)Math.Ceiling(pixels.Width) || size.Height != (int)Math.Ceiling(pixels.Height)) window.Place(pixels);
        });
    }

    // MARK: Showing and hiding

    /// <summary>
    /// Shows the shelf. One that is already up stays where it is, unless it was left on a display
    /// you have since moved away from: then it comes over, when no button is held.
    ///
    /// Asked for with the shortcut or the icon, it lands beside the pointer, where your hand
    /// already is. When it opens by itself because something arrived, it keeps out of the way:
    /// where you last dragged it, or else beside the area just captured, or else in the corner
    /// by the tray, bottom right above the taskbar.
    /// </summary>
    public void Show(bool byHand = false)
    {
        var captured = JustCaptured;
        JustCaptured = null;
        if (IsShown && !(IsElsewhere && (byHand || !ButtonHeld))) return;
        // A picture may have been edited or replaced while the shelf was away.
        ThumbnailCache.Shared.FilesMayHaveChanged();
        var screen = PointerScreen;
        Ensure(screen);
        // One opened by hand keeps its long wait when it only changes displays.
        OpenedByHand = byHand || (IsShown && OpenedByHand);
        IsShown = true;
        UsageCount.Shown();
        IsFading = false;
        handMoveFrom = null;
        motion?.Cancel();
        var pointer = Pointer;
        var area = screen.WorkArea;
        Adopt(screen);
        view!.Run(true);
        var size = PixelSize(screen);
        var rise = Rise * screen.Scale;
        Core.Rect target;
        anchoredBottom = false;
        if (!byHand && SavedSpot(screen) is { } spot)
            target = Clamped(new Core.Point(area.X + spot.X * area.Width, area.Y + spot.Y * area.Height), size);
        else if (layout.Small)
            target = Corner(area, size, screen.Scale);
        else if (byHand)
            target = Clamped(new Core.Point(pointer.X + PointerGap * screen.Scale, pointer.Y + PointerGap * screen.Scale), size);
        else if (captured is { } shot && Beside(shot, pointer, area, size) is { } beside)
            target = beside;
        else
            target = Corner(area, size, screen.Scale);
        var start = anchoredBottom ? target.Offset(rise, 0) : target.Offset(0, rise);

        var root = view.Root;
        root.Opacity = 0;
        var animated = !Capture.Calm.On;
        var moving = window!;
        moving.Place(animated ? start : target);
        moving.ShowQuietly();
        Place(animated ? start : target);
        if (!animated)
        {
            root.Opacity = 1;
            return;
        }
        var last = moving.AppWindow.Position;
        var rising = true;
        motion = Animator.Run(0.2, t =>
        {
            var eased = Ease.Out(t);
            root.Opacity = eased;
            // A new row or a change of display can move the shelf during the fade. Don't undo it.
            if (!rising) return;
            var next = new PointInt32((int)Math.Round(start.X + (target.X - start.X) * eased), (int)Math.Round(start.Y + (target.Y - start.Y) * eased));
            if (next.X == last.X && next.Y == last.Y) return;
            var current = moving.AppWindow.Position;
            rising = current.X == last.X && current.Y == last.Y;
            if (rising) moving.AppWindow.Move(last = next);
        });
    }

    /// <summary>The corner by the tray: bottom right, above the taskbar.</summary>
    Core.Rect Corner(Core.Rect area, Core.Size size, double scale)
    {
        anchoredBottom = true;
        var gap = EdgeGap * scale;
        return new Core.Rect(area.MaxX - size.Width - gap, area.MaxY - size.Height - gap, size.Width, size.Height);
    }

    /// <summary>
    /// A place right next to a captured area that does not cover it: to its right or left,
    /// whichever fits on the screen and is nearer the pointer, or else below it. Null when the
    /// capture leaves no room, as a whole window or screen does.
    /// </summary>
    static Core.Rect? Beside(Core.Rect captured, Core.Point pointer, Core.Rect area, Core.Size size)
    {
        // The glass lines up with the capture's top.
        var top = Math.Max(captured.MinY - GlassInset, area.MinY);
        var below = Math.Min(Math.Max(pointer.X - size.Width / 2, area.MinX), area.MaxX - size.Width);
        // A side first, level with the capture's top: the pointer usually rests at a bottom
        // corner after a capture, and right under it is the one place it would be in the way.
        var sides = new[]
        {
            new Core.Rect(captured.MaxX, top, size.Width, size.Height),
            new Core.Rect(captured.MinX - size.Width, top, size.Width, size.Height),
        };
        var fits = sides.Where(area.Contains).ToList();
        if (fits.Count > 0)
            return fits[SwiftIndex(fits, (a, b) => Math.Abs(a.MidX - pointer.X) < Math.Abs(b.MidX - pointer.X))];
        var under = new Core.Rect(below, captured.MaxY, size.Width, size.Height);
        return area.Contains(under) ? under : null;
    }

    /// <summary>The first of the least, as Swift's min(by:).</summary>
    static int SwiftIndex(List<Core.Rect> list, Func<Core.Rect, Core.Rect, bool> less)
    {
        var best = 0;
        for (var i = 1; i < list.Count; i++) if (less(list[i], list[best])) best = i;
        return best;
    }

    /// <summary>Fades the shelf part of the way out, or brings it back.</summary>
    public void Fade(bool fading)
    {
        if (!IsShown || fading == IsFading || view is null) return;
        IsFading = fading;
        var root = view.Root;
        var from = root.Opacity;
        var to = fading ? 0.55 : 1;
        motion?.Cancel();
        motion = Animator.Run(fading ? 0.6 : 0.12, t => root.Opacity = from + (to - from) * Ease.InOut(t));
    }

    public void Hide()
    {
        if (!IsShown || view is null || window is null) return;
        HoveredRow = null;
        Scrolling = false;
        Previewer.StopPointing();
        Previewer.Close();
        Hidden?.Invoke();
        IsShown = false;
        IsFading = false;
        var root = view.Root;
        var from = root.Opacity;
        var gone = window;
        motion?.Cancel();
        motion = Animator.Run(0.14, t => root.Opacity = from * (1 - Ease.In(t)), () =>
        {
            // Shown again during the fade: leave it up.
            if (IsShown) return;
            gone.AppWindow.Hide();
            view?.Run(false);
        });
    }

    /// <summary>Hides the shelf in front of you. One that is up on another display comes over instead.</summary>
    public void Toggle()
    {
        if (IsShown && !IsElsewhere) Hide();
        else Show(byHand: true);
    }

    /// <summary>A large look at one item, as Space does on the shelf.</summary>
    public void Preview(ShelfItem item) => Previewer.Show(item, store);

    // MARK: Menus

    /// <summary>
    /// Opens a menu of the shelf's, at <paramref name="at"/> in <paramref name="anchor"/>, below the anchor, or at the
    /// pointer with neither. The shelf takes the keyboard while it is open, so that clicking
    /// anywhere else closes it, and gives it back to the app that had it.
    /// </summary>
    internal void OpenMenu(MenuFlyout menu, FrameworkElement? anchor, Windows.Foundation.Point? at = null)
    {
        Ensure(PointerScreen);
        if (window is null || view is null) return;
        var hwnd = window.Handle();
        var before = GetForegroundWindow();
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, ex & ~WS_EX_NOACTIVATE);
        SetForegroundWindow(hwnd);
        MenuIsOpen = true;
        menu.Closed += (_, _) =>
        {
            MenuIsOpen = false;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, GetWindowLongPtr(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE);
            // Not when the menu opened a window, or the person went elsewhere.
            if (GetForegroundWindow() == hwnd && before != hwnd && IsWindow(before)) SetForegroundWindow(before);
            // The wait starts over, as after any other use of the shelf.
            RaisePointedAt();
        };
        if (anchor is not null && at is { } point) menu.ShowAt(anchor, new FlyoutShowOptions { Position = point });
        else if (anchor is not null) menu.ShowAt(anchor);
        else menu.ShowAt(view.Root, new FlyoutShowOptions { Position = CursorIn(view.Root) ?? new Windows.Foundation.Point(0, 0) });
    }
}
