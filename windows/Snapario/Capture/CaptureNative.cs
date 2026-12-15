using System.Runtime.InteropServices;

namespace Snapario.Capture;

/// <summary>The Win32 calls the capture needs beyond <see cref="Platform.Native"/>.</summary>
static partial class CaptureNative
{
    public const uint WM_ERASEBKGND = 0x0014, WM_SETCURSOR = 0x0020, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102,
        WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105, WM_SYSCOMMAND = 0x0112, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201,
        WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_MOUSEWHEEL = 0x020A, WM_CAPTURECHANGED = 0x0215, WM_MOUSELEAVE = 0x02A3,
        WM_NCHITTEST = 0x0084, WM_DESTROY = 0x0002;
    public const int SC_KEYMENU = 0xF100, HTCLIENT = 1;
    public const int VK_BACK = 0x08, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_ESCAPE = 0x1B,
        VK_SPACE = 0x20, VK_END = 0x23, VK_HOME = 0x24, VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28,
        VK_DELETE = 0x2E, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LSHIFT = 0xA0, VK_RMENU = 0xA5;
    public static readonly IntPtr IDC_ARROW = new(32512), IDC_IBEAM = new(32513), IDC_CROSS = new(32515);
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
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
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

    public static bool Shift => IsDown(VK_SHIFT);
    public static bool Ctrl => IsDown(VK_CONTROL);
    public static bool Alt => IsDown(VK_MENU);

    /// <summary>The low and high 16 bits of a message's parameter as signed numbers, as a pointer's place is sent.</summary>
    public static (int Low, int High) Split(IntPtr value)
    {
        var bits = (long)value;
        return ((short)(bits & 0xFFFF), (short)((bits >> 16) & 0xFFFF));
    }

    /// <summary>
    /// Brings a window of this app to the front with the keyboard, which Windows allows only to
    /// the app that last had input. A shortcut's own message counts, and borrowing the input
    /// of the window in front covers the rest.
    /// </summary>
    public static void TakeForeground(IntPtr hwnd)
    {
        var front = Platform.Native.GetForegroundWindow();
        var frontThread = front == IntPtr.Zero ? 0 : Platform.Native.GetWindowThreadProcessId(front, out _);
        var mine = GetCurrentThreadId();
        var attached = frontThread != 0 && frontThread != mine && AttachThreadInput(mine, frontThread, true);
        try
        {
            Platform.Native.SetWindowPos(hwnd, Platform.Native.HWND_TOPMOST, 0, 0, 0, 0,
                Platform.Native.SWP_NOMOVE | Platform.Native.SWP_NOSIZE | Platform.Native.SWP_NOACTIVATE);
            BringWindowToTop(hwnd);
            Platform.Native.SetForegroundWindow(hwnd);
            SetFocus(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(mine, frontThread, false);
        }
    }
}

/// <summary>A window's handle as the 32 bits that name it, which is what the shelf keeps.</summary>
static class Hwnd
{
    public static uint Id(IntPtr handle) => unchecked((uint)handle.ToInt64());
    public static IntPtr Of(uint id) => new(unchecked((int)id));
}
