using System.Runtime.InteropServices;

namespace Snapario.Capture;

/// <summary>The Win32 calls the capture needs beyond <see cref="Platform.Native"/>.</summary>
static partial class CaptureNative
{
    public const uint WM_ERASEBKGND = 0x0014, WM_SETCURSOR = 0x0020, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102,
        WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105, WM_SYSCOMMAND = 0x0112, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201,
        WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_MOUSEWHEEL = 0x020A, WM_CAPTURECHANGED = 0x0215, WM_MOUSELEAVE = 0x02A3,
        WM_NCHITTEST = 0x0084, WM_DESTROY = 0x0002, WM_IME_STARTCOMPOSITION = 0x010D, WM_TABLET_QUERYSYSTEMGESTURESTATUS = 0x02CC;
    public const int SC_KEYMENU = 0xF100, HTCLIENT = 1;
    public const int VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B,
        VK_SPACE = 0x20, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28,
        VK_DELETE = 0x2E, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LSHIFT = 0xA0, VK_RMENU = 0xA5;
    public static readonly IntPtr IDC_ARROW = new(32512), IDC_HAND = new(32649), IDC_IBEAM = new(32513), IDC_CROSS = new(32515),
        IDC_SIZENWSE = new(32642), IDC_SIZENESW = new(32643), IDC_SIZEALL = new(32646);
    public const uint TME_LEAVE = 2, ULW_ALPHA = 2, LWA_ALPHA = 2;
    public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct TRACKMOUSEEVENT
    {
        public int cbSize;
        public uint dwFlags;
        public IntPtr hwndTrack;
        public uint dwHoverTime;
    }

    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] public static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT track);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("gdi32.dll")] public static extern IntPtr GetStockObject(int index);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [DllImport("user32.dll")]
    public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref Platform.Native.POINT place, ref SIZE size, IntPtr src,
        ref Platform.Native.POINT origin, int key, ref BLENDFUNCTION blend, uint flags);

    /// <summary>Only the blend of what the window already shows: for a fade that needs no new picture.</summary>
    [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow")]
    public static extern bool UpdateLayeredWindowBlend(IntPtr hwnd, IntPtr dst, IntPtr place, IntPtr size, IntPtr src,
        IntPtr origin, int key, ref BLENDFUNCTION blend, uint flags);

    /// <summary>True while the key is down, whatever window has the keyboard.</summary>
    public static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public static bool Ctrl => IsDown(VK_CONTROL);
    public static bool Alt => IsDown(VK_MENU);
    /// <summary>Ctrl for a command on a letter. AltGr counts as Ctrl and Alt together, and types letters such as @.</summary>
    public static bool Command => WasDown(VK_CONTROL) && !WasDown(VK_MENU);

    /// <summary>
    /// True when the key was down as the key or click now being handled was made. On a busy PC that is
    /// a while ago, and a quick Ctrl+Z has long been let go.
    /// </summary>
    public static bool WasDown(int key) => GetKeyState(key) < 0;
    [DllImport("user32.dll")] static extern short GetKeyState(int key);

    [StructLayout(LayoutKind.Sequential)]
    struct COMPOSITIONFORM { public uint Style; public Platform.Native.POINT At; public Platform.Native.RECT Area; }

    [StructLayout(LayoutKind.Sequential)]
    struct CANDIDATEFORM { public uint Index, Style; public Platform.Native.POINT At; public Platform.Native.RECT Area; }

    [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr hwnd);
    [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr hwnd, IntPtr context);
    [DllImport("imm32.dll")] static extern bool ImmSetCompositionWindow(IntPtr context, ref COMPOSITIONFORM form);
    [DllImport("imm32.dll")] static extern bool ImmSetCandidateWindow(IntPtr context, ref CANDIDATEFORM form);

    /// <summary>Has what an Asian keyboard suggests show up at a place in the window, in its pixels.</summary>
    public static void SuggestAt(IntPtr hwnd, int x, int y)
    {
        const uint point = 2, candidate = 0x40;
        var context = ImmGetContext(hwnd);
        if (context == IntPtr.Zero) return;
        var at = new Platform.Native.POINT { X = x, Y = y };
        var words = new COMPOSITIONFORM { Style = point, At = at };
        ImmSetCompositionWindow(context, ref words);
        var choices = new CANDIDATEFORM { Style = candidate, At = at };
        ImmSetCandidateWindow(context, ref choices);
        ImmReleaseContext(hwnd, context);
    }

    /// <summary>The low and high 16 bits of a message's parameter as signed numbers, as a pointer's place is sent.</summary>
    public static (int Low, int High) Split(IntPtr value)
    {
        var bits = (long)value;
        return ((short)(bits & 0xFFFF), (short)((bits >> 16) & 0xFFFF));
    }

    /// <summary>
    /// The shortcut lets the picker ask for the keyboard. Keep input queues separate so a
    /// window that stops answering cannot freeze the picker. AreaCapture.Watch handles refusal.
    /// </summary>
    public static void TakeForeground(IntPtr hwnd)
    {
        Platform.Native.SetWindowPos(hwnd, Platform.Native.HWND_TOPMOST, 0, 0, 0, 0,
            Platform.Native.SWP_NOMOVE | Platform.Native.SWP_NOSIZE | Platform.Native.SWP_NOACTIVATE);
        BringWindowToTop(hwnd);
        Platform.Native.SetForegroundWindow(hwnd);
        SetFocus(hwnd);
    }
}

/// <summary>A window's handle as the 32 bits that name it, which is what the shelf keeps.</summary>
static class Hwnd
{
    public static uint Id(IntPtr handle) => unchecked((uint)handle.ToInt64());
    public static IntPtr Of(uint id) => new(unchecked((int)id));
}
