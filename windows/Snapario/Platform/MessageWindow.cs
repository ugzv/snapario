using System.Runtime.InteropServices;
using static Snapario.Platform.Native;

namespace Snapario.Platform;

/// <summary>
/// A window nobody sees, which Windows sends system-wide shortcuts and clipboard changes to. It
/// lives on the UI thread, whose message loop WinUI already runs.
/// </summary>
sealed class MessageWindow : IDisposable
{
    public static MessageWindow Shared => shared ??= new MessageWindow();
    static MessageWindow? shared;

    public IntPtr Handle { get; }
    public event Action<int>? HotKey;
    public event Action? ClipboardChanged;
    /// <summary>The screen was locked: a quiet moment to restart for an update.</summary>
    public event Action? Locked;
    /// <summary>Raw input asked for elsewhere: what the mouse, keys and touchpad do in any app.</summary>
    public event Action<IntPtr>? Input;

    // Kept alive here: Windows calls it for as long as the window lives.
    readonly WndProc proc;

    MessageWindow()
    {
        proc = Receive;
        var instance = GetModuleHandle(null);
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
            hInstance = instance,
            lpszClassName = "SnaparioMessages",
        };
        RegisterClassEx(ref wc);
        // A message-only window gets no broadcasts, so this one is an ordinary window that never shows.
        Handle = CreateWindowEx(WS_EX_TOOLWINDOW_U, wc.lpszClassName, null, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        WTSRegisterSessionNotification(Handle, 0);
        AddClipboardFormatListener(Handle);
    }

    IntPtr Receive(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_INPUT:
                Input?.Invoke(lParam);
                // Windows cleans up after it there.
                break;
            case WM_HOTKEY:
                HotKey?.Invoke(wParam.ToInt32());
                return IntPtr.Zero;
            case WM_CLIPBOARDUPDATE:
                ClipboardChanged?.Invoke();
                return IntPtr.Zero;
            case WM_WTSSESSION_CHANGE when wParam.ToInt32() == WTS_SESSION_LOCK:
                Locked?.Invoke();
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    const uint WM_INPUT = 0x00FF, WM_WTSSESSION_CHANGE = 0x02B1, WS_EX_TOOLWINDOW_U = 0x80;
    const int WTS_SESSION_LOCK = 7;

    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd, uint flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);

    public void Dispose()
    {
        WTSUnRegisterSessionNotification(Handle);
        DestroyWindow(Handle);
    }
}
