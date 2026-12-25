using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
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
    /// <summary>The screen was locked or went dark: a quiet moment to restart for an update.</summary>
    public event Action? Unseen;
    /// <summary>Windows is about to end the app, to sign out or shut down: starts what must be finished first.</summary>
    public Func<Task>? Ending { get; set; }
    Task finishing = Task.CompletedTask;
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
        var display = DisplayState;
        power = RegisterPowerSettingNotification(Handle, ref display, 0);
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
                Unseen?.Invoke();
                return IntPtr.Zero;
            // The setting's name takes 16 bytes and its size 4. Its value is 0 when the screen is off.
            case WM_POWERBROADCAST when wParam.ToInt32() == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero
                && Marshal.PtrToStructure<Guid>(lParam) == DisplayState:
                if (Marshal.ReadByte(lParam, 20) == 0) Unseen?.Invoke();
                return 1;
            case WM_QUERYENDSESSION:
                finishing = Ending?.Invoke() ?? Task.CompletedTask;
                // Windows shows these words while it waits, and ends an app without them after five seconds.
                if (!finishing.IsCompleted) ShutdownBlockReasonCreate(Handle, "Saving your recording");
                return 1;
            case WM_ENDSESSION:
                // The app is gone once this returns. When it is 0 somebody called the sign-out off.
                if (wParam != IntPtr.Zero) WaitUntilFinished();
                ShutdownBlockReasonDestroy(Handle);
                return IntPtr.Zero;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>Holds the message, while this thread goes on with the work it waits for.</summary>
    void WaitUntilFinished()
    {
        if (finishing.IsCompleted) return;
        var queue = DispatcherQueue.GetForCurrentThread();
        var done = new DispatcherExitDeferral();
        _ = finishing.ContinueWith(_ => queue.TryEnqueue(done.Complete), TaskScheduler.Default);
        queue.RunEventLoop(DispatcherRunOptions.None, done);
    }

    const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool ShutdownBlockReasonCreate(IntPtr hwnd, string reason);
    [DllImport("user32.dll")] static extern bool ShutdownBlockReasonDestroy(IntPtr hwnd);

    const uint WM_INPUT = 0x00FF, WM_WTSSESSION_CHANGE = 0x02B1, WS_EX_TOOLWINDOW_U = 0x80;
    const int WTS_SESSION_LOCK = 7;
    const uint WM_POWERBROADCAST = 0x0218;
    const int PBT_POWERSETTINGCHANGE = 0x8013;
    /// <summary>GUID_CONSOLE_DISPLAY_STATE.</summary>
    static readonly Guid DisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");
    readonly IntPtr power;

    [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient, ref Guid setting, uint flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr hwnd, uint flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr hwnd);

    public void Dispose()
    {
        WTSUnRegisterSessionNotification(Handle);
        UnregisterPowerSettingNotification(power);
        DestroyWindow(Handle);
    }
}
