using System.Runtime.InteropServices;
using System.Text;

namespace Snapario.ClickCheck;

/// <summary>The Win32 calls the check needs to see Snapario's own windows, which UI Automation can't read.</summary>
static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);

    public static bool OwnsPoint(int process, Point point) =>
        GetWindowThreadProcessId(WindowFromPoint(point), out var owner) != 0 && owner == process;

    // MARK: Moving the pointer

    /// <summary>
    /// Moves the pointer as a mouse does: as input, which apps see as a move while a button is
    /// down. FlaUI only sets the cursor's position, and WinUI does not take that for a drag.
    /// </summary>
    public static void MovePointer(int x, int y)
    {
        var (left, top) = (GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN));
        var (width, height) = (GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        var move = new Input
        {
            Type = INPUT_MOUSE,
            Mouse = new MouseInput
            {
                Dx = (int)Math.Round((x - left) * 65535.0 / Math.Max(1, width - 1)),
                Dy = (int)Math.Round((y - top) * 65535.0 / Math.Max(1, height - 1)),
                Flags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
            },
        };
        SendInput(1, [move], Marshal.SizeOf<Input>());
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }

    /// <summary>The mouse kind of input: the largest of the union, so the size is the one SendInput expects.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Type; public MouseInput Mouse; }

    const uint INPUT_MOUSE = 0, MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_VIRTUALDESK = 0x4000, MOUSEEVENTF_ABSOLUTE = 0x8000;
    const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;

    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    public static string Title(IntPtr hwnd)
    {
        var text = new StringBuilder(256);
        GetWindowText(hwnd, text, text.Capacity);
        return text.ToString();
    }

    [DllImport("user32.dll")] static extern IntPtr GetOpenClipboardWindow();

    /// <summary>Who has the clipboard open, for a copy that could not be made.</summary>
    public static string ClipboardHolder()
    {
        var hwnd = GetOpenClipboardWindow();
        if (hwnd == IntPtr.Zero) return "nobody";
        GetWindowThreadProcessId(hwnd, out var process);
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        string program;
        try { program = System.Diagnostics.Process.GetProcessById((int)process).ProcessName; }
        catch (ArgumentException) { program = $"process {process}"; }
        return $"{program} (window {name})";
    }

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);

    public static bool Above(IntPtr first, IntPtr second)
    {
        var above = false;
        EnumWindows((window, _) =>
        {
            if (window == first) above = true;
            return window != second;
        }, IntPtr.Zero);
        return above;
    }

    /// <summary>The visible windows of one process, optionally filtered by class.</summary>
    public static List<IntPtr> Windows(int process, string? className = null)
    {
        var found = new List<IntPtr>();
        var name = new StringBuilder(256);
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var owner);
            if (owner == process && IsWindowVisible(hwnd))
            {
                if (className is null) { found.Add(hwnd); return true; }
                name.Clear();
                GetClassName(hwnd, name, name.Capacity);
                if (name.ToString() == className) found.Add(hwnd);
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static Rectangle Bounds(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;

    /// <summary>A window's place without the invisible border Windows 10 and 11 put round it for resizing.</summary>
    public static Rectangle VisibleBounds(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var r, Marshal.SizeOf<RECT>()) == 0
            ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom)
            : Bounds(hwnd);
}
