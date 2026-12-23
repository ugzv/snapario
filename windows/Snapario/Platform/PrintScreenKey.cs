using System.Runtime.InteropServices;
using Microsoft.Win32;
using Snapario.Core;
using static Snapario.Platform.Native;

namespace Snapario.Platform;

/// <summary>
/// The Print Screen key on its own. Windows 11 opens the Snipping Tool with it, and then no other
/// program gets the key, even one that registered it. Snapario turns that Windows setting off
/// when the person chooses the key for a shortcut, and on again when they stop using it.
/// The setting is in Windows under Accessibility, Keyboard.
/// </summary>
static class PrintScreenKey
{
    const string Key = @"Control Panel\Keyboard", Value = "PrintScreenKeyForSnippingEnabled";

    public static bool OpensSnippingTool
    {
        get
        {
            using var keyboard = Registry.CurrentUser.OpenSubKey(Key);
            return Shortcut.PrintScreenOpensSnippingTool(keyboard?.GetValue(Value) as int?, Environment.OSVersion.Version.Build);
        }
    }

    public static void Take()
    {
        if (!OpensSnippingTool) return;
        Setting.Set(Setting.TookPrintScreen, (bool?)true);
        Write(0);
    }

    /// <summary>Does nothing unless Snapario took the key.</summary>
    public static void GiveBack()
    {
        if (!Setting.Has(Setting.TookPrintScreen)) return;
        Setting.Set(Setting.TookPrintScreen, (bool?)null);
        Write(1);
    }

    static void Write(int value)
    {
        try
        {
            using var keyboard = Registry.CurrentUser.CreateSubKey(Key);
            keyboard.SetValue(Value, value, RegistryValueKind.DWord);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return; }
        // Windows reads the setting again only when told. A window that hangs is not waited for.
        SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, Key, SMTO_ABORTIFHUNG, 500, out _);
    }

    // Typing it in Settings

    static readonly HookProc hookProc = Hook;
    static IntPtr hook;
    static Action<Shortcut.ModifierKeys>? pressed;

    /// <summary>
    /// Until <see cref="StopListening"/>, sends every Print Screen press to <paramref name="pressed"/>
    /// and to nothing else. Without this the key opens the Snipping Tool, and WinUI doesn't report it.
    /// </summary>
    public static void Listen(Action<Shortcut.ModifierKeys> pressed)
    {
        PrintScreenKey.pressed = pressed;
        if (hook == IntPtr.Zero) hook = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, GetModuleHandle(null), 0);
    }

    public static void StopListening()
    {
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        (hook, pressed) = (IntPtr.Zero, null);
    }

    static IntPtr Hook(int code, IntPtr message, IntPtr data)
    {
        // The key code is the first field of what Windows passes.
        if (code < 0 || Marshal.ReadInt32(data) != Shortcut.PrintScreen) return CallNextHookEx(hook, code, message, data);
        if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            var modifiers = Shortcut.ModifierKeys.None;
            if (Held(0x11)) modifiers |= Shortcut.ModifierKeys.Control;
            if (Held(0x12)) modifiers |= Shortcut.ModifierKeys.Alt;
            if (Held(0x10)) modifiers |= Shortcut.ModifierKeys.Shift;
            if (Held(0x5B) || Held(0x5C)) modifiers |= Shortcut.ModifierKeys.Windows;
            // Windows waits for this answer, so the work comes after it.
            var tell = pressed;
            App.Current?.Queue.TryEnqueue(() => tell?.Invoke(modifiers));
        }
        return 1;
    }

    static bool Held(int key) => GetAsyncKeyState(key) < 0;

    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    const uint WM_SETTINGCHANGE = 0x001A, SMTO_ABORTIFHUNG = 2;
    static readonly IntPtr HWND_BROADCAST = 0xFFFF;

    delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam, uint flags, uint milliseconds, out IntPtr result);
}
