using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using SkiaSharp;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>What the selection on one screen asks of whoever opened it.</summary>
/// <param name="ChooseRecording">A picture or a video was chosen.</param>
/// <param name="ToggleMarking">The Mark button was pressed.</param>
/// <param name="ToggleScrolling">The Scroll button, or S.</param>
/// <param name="Marking">This screen's pick is now being marked.</param>
/// <param name="Picture">The same isolated window for hover, marking and capture.</param>
/// <param name="Done">It is over, with the pick and what was marked on it, or null when it was dropped.</param>
sealed record SelectionEvents(
    Action<bool> ChooseRecording,
    Action<bool> WindowMode,
    Action ToggleMarking,
    Action ToggleScrolling,
    Action ToggleVanishing,
    Action<SelectionView> Marking,
    Func<uint, Task<Shot?>> Picture,
    Action<Pick?, Marker[]> Done,
    Action<bool> Collect,
    Action FinishBatch);

/// <summary>
/// A window over one screen that takes the selection. It is a window of its own, made with
/// Win32 calls rather than WinUI, for what the selection needs of it: it is placed in desktop
/// pixels whatever the scales of the other displays are, which WinUI would resize when it crosses
/// from one to the next; it covers the taskbar; it gives the crosshair; and it is drawn with
/// per-pixel alpha from one SkiaSharp picture, so the frozen screen and the drawing on it are
/// one layer. It lives on the UI thread, and is left out of every screen capture.
/// </summary>
sealed class SelectionPanel : IDisposable
{
    const string ClassName = "SnaparioSelection";
    static readonly WndProc proc = Dispatch;
    static readonly Dictionary<IntPtr, SelectionPanel> panels = [];
    static bool registered;

    public Screen Screen { get; }
    public SelectionView View { get; }
    public IntPtr Handle { get; private set; }
    public bool IsClosed { get; private set; }

    readonly int width, height;
    IntPtr memory, bitmap, previousBitmap;
    SKSurface? surface;
    DispatcherQueueTimer? frames;
    bool dirty, tracking, leaving, rightDown;
    /// <summary>Still down from the shortcut that opened the selection, so not held for anything in it.</summary>
    bool ctrlSpent = Ctrl, shiftSpent = IsDown(VK_SHIFT);
    double leaveStart;
    const double LeaveTime = 0.3;

    public SelectionPanel(Screen screen, IReadOnlyList<WindowProbe.AppWindow> windows, PixelImage? still, SelectionState.Collection batch, SelectionEvents events)
    {
        Screen = screen;
        width = (int)screen.Bounds.Width;
        height = (int)screen.Bounds.Height;
        Register();
        const uint ex = (uint)(WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW);
        Handle = CreateWindowEx(ex, ClassName, null, unchecked((uint)WS_POPUP),
            (int)screen.Bounds.X, (int)screen.Bounds.Y, width, height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("The selection window could not be made.");
        ScreenShooter.Hide(Handle);
        try
        {
            MakeBitmap();
            View = new SelectionView(this, screen, windows, still, batch, events);
            frames = App.Current!.Queue.CreateTimer();
            frames.Interval = TimeSpan.FromMilliseconds(15);
            frames.Tick += (_, _) => Tick();
            panels[Handle] = this;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    static void Register()
    {
        if (registered) return;
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
            hInstance = GetModuleHandle(null),
            hCursor = LoadCursor(IntPtr.Zero, IDC_CROSS),
            lpszClassName = ClassName,
        };
        RegisterClassEx(ref wc);
        registered = true;
    }

    /// <summary>The picture the window shows, which Skia draws straight into.</summary>
    void MakeBitmap()
    {
        var screen = GetDC(IntPtr.Zero);
        try
        {
            memory = CreateCompatibleDC(screen);
            var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
            bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero) throw new InvalidOperationException("The selection's picture could not be made.");
            previousBitmap = SelectObject(memory, bitmap);
            if (previousBitmap == IntPtr.Zero) throw new InvalidOperationException("The selection's bitmap could not be selected.");
            // Windows wants the colours already multiplied by the alpha, as this is.
            surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, width * 4)
                ?? throw new InvalidOperationException("The selection's surface could not be made.");
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    // Showing

    /// <summary>Draws the first picture, then shows the window without taking the keyboard from anyone yet.</summary>
    public void Show()
    {
        Render();
        ShowWindow(Handle, SW_SHOWNOACTIVATE);
        // The screen dims in over the next moments.
        Invalidate();
    }

    /// <summary>Takes the keyboard.</summary>
    public void MakeKey() => TakeForeground(Handle);

    /// <summary>True while this window has the keyboard.</summary>
    public bool IsKey => GetForegroundWindow() == Handle;

    /// <summary>Ctrl is held for the selection.</summary>
    public bool CtrlHeld
    {
        get
        {
            var held = WasDown(VK_CONTROL);
            ctrlSpent &= held;
            return held && !ctrlSpent;
        }
    }

    public bool Contains(Point desktop) => Screen.Bounds.Contains(desktop);

    /// <summary>Asks for the next picture. Many changes within one frame make one picture.</summary>
    public void Invalidate()
    {
        if (IsClosed || leaving) return;
        dirty = true;
        if (frames is { IsRunning: false }) frames.Start();
    }

    void Tick()
    {
        if (IsClosed) return;
        if (leaving)
        {
            var t = (Clock.Now - leaveStart) / LeaveTime;
            if (t >= 1) { Dispose(); return; }
            Present((byte)Math.Round(255 * (1 - t)));
            return;
        }
        if (dirty || View.IsAnimating(Clock.Now))
        {
            dirty = false;
            Render();
        }
        else frames?.Stop();
    }

    void Render()
    {
        if (surface is null || IsClosed) return;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        View.Draw(canvas, Clock.Now);
        canvas.Flush();
        Present(255);
    }

    void Present(byte alpha)
    {
        var screen = GetDC(IntPtr.Zero);
        try
        {
            var place = new POINT { X = (int)Screen.Bounds.X, Y = (int)Screen.Bounds.Y };
            var size = new SIZE { cx = width, cy = height };
            var origin = new POINT();
            var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
            UpdateLayeredWindow(Handle, screen, ref place, ref size, memory, ref origin, 0, ref blend, ULW_ALPHA);
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    /// <summary>Takes no more clicks: they go to what is below.</summary>
    public void IgnoreMouse()
    {
        if (Handle == IntPtr.Zero) return;
        SetWindowLongPtr(Handle, GWL_EXSTYLE, GetWindowLongPtr(Handle, GWL_EXSTYLE) | WS_EX_TRANSPARENT);
        if (GetCapture() == Handle) ReleaseCapture();
    }

    [DllImport("user32.dll")] static extern IntPtr GetCapture();

    /// <summary>
    /// Goes once the picture is taken: at once, or fading under the card that lifts off it.
    /// </summary>
    public void Leave(bool fading)
    {
        if (IsClosed) return;
        if (!fading) { Dispose(); return; }
        // The card flies in a window made after this one, so it is above it.
        IgnoreMouse();
        leaving = true;
        leaveStart = Clock.Now;
        frames?.Start();
    }

    public void Dispose()
    {
        if (IsClosed) return;
        IsClosed = true;
        frames?.Stop();
        frames = null;
        var window = Handle;
        ShowWindow(window, SW_HIDE);
        // Not inside the window's own message, where a click may have brought it here.
        App.Current!.Queue.TryEnqueue(() =>
        {
            panels.Remove(window);
            DestroyWindow(window);
            surface?.Dispose();
            surface = null;
            if (previousBitmap != IntPtr.Zero) SelectObject(memory, previousBitmap);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            bitmap = memory = IntPtr.Zero;
        });
        Handle = IntPtr.Zero;
        View?.Close();
    }

    // Messages

    static IntPtr Dispatch(IntPtr hwnd, uint msg, IntPtr w, IntPtr l)
    {
        if (panels.TryGetValue(hwnd, out var panel) && !panel.IsClosed)
        {
            try
            {
                if (panel.Receive(msg, w, l) is IntPtr result) return result;
            }
            catch (Exception e)
            {
                // Nothing may unwind into Windows. A selection that went wrong is dropped, so the shortcut is not left dead.
                Debug.WriteLine($"Selection failed: {e}");
                panel.View.Abandon();
            }
        }
        return DefWindowProc(hwnd, msg, w, l);
    }

    IntPtr? Receive(uint msg, IntPtr w, IntPtr l)
    {
        // Use the keys that were down when the mouse moved, even if they have since come up.
        const int MK_CONTROL = 0x8, MK_SHIFT = 0x4;
        var (control, shift) = (((long)w & MK_CONTROL) != 0, ((long)w & MK_SHIFT) != 0);
        if (msg is WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONUP)
        {
            (ctrlSpent, shiftSpent) = (ctrlSpent && control, shiftSpent && shift);
            (control, shift) = (control && !ctrlSpent, shift && !shiftSpent);
        }
        switch (msg)
        {
            case WM_ERASEBKGND:
                return 1;
            case WM_SETCURSOR when (int)(l.ToInt64() & 0xFFFF) == HTCLIENT:
                SetCursor(LoadCursor(IntPtr.Zero, View.Cursor));
                return 1;
            case WM_MOUSEMOVE:
                if (!tracking)
                {
                    var track = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = Handle };
                    tracking = TrackMouseEvent(ref track);
                }
                View.MouseMoved(PointOf(l), control);
                // What it is over is only known now, after Windows has asked for the cursor.
                SetCursor(LoadCursor(IntPtr.Zero, View.Cursor));
                return Done();
            case WM_MOUSELEAVE:
                tracking = false;
                View.MouseExited();
                return Done();
            case WM_LBUTTONDOWN:
                SetCapture(Handle);
                View.MouseDown(PointOf(l), control, shift);
                return Done();
            case WM_LBUTTONUP:
                View.MouseUp(PointOf(l), control);
                if (GetCapture() == Handle) ReleaseCapture();
                return Done();
            case WM_RBUTTONDOWN:
                rightDown = true;
                SetCapture(Handle);
                return Done();
            case WM_RBUTTONUP:
                // Not as it goes down: the app below would get the rest of the click, and open its menu.
                if (!rightDown) return Done();
                rightDown = false;
                View.RightClicked();
                return Done();
            case WM_CAPTURECHANGED when l != Handle:
                rightDown = false;
                View.MouseLost();
                return Done();
            case WM_TABLET_QUERYSYSTEMGESTURESTATUS:
                // A pen or finger held still is drawing, not a right click. Nor is a quick stroke a flick.
                return 0x1 | 0x10000;
            case WM_IME_STARTCOMPOSITION:
                if (View.Caret is Point caret) SuggestAt(Handle, (int)(caret.X * Screen.Scale), (int)(caret.Y * Screen.Scale));
                return null;
            case WM_MOUSEWHEEL:
                View.Scroll((short)((w.ToInt64() >> 16) & 0xFFFF));
                return Done();
            case WM_KEYDOWN or WM_SYSKEYDOWN:
                View.KeyDown((int)w);
                return Done();
            case WM_KEYUP or WM_SYSKEYUP:
                View.KeyUp((int)w);
                return Done();
            case WM_CHAR:
                View.Typed((char)(int)w);
                return Done();
            case WM_SYSCOMMAND when ((int)w & 0xFFF0) == SC_KEYMENU:
                // Alt on its own would open a window menu, and there is none.
                return 0;
        }
        return null;
    }

    IntPtr Done()
    {
        Invalidate();
        return IntPtr.Zero;
    }

    /// <summary>A message's pointer place as points from this screen's top left.</summary>
    Point PointOf(IntPtr l)
    {
        var (x, y) = Split(l);
        return new Point(x / Screen.Scale, y / Screen.Scale);
    }
}
