using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Snapario.Core;
using Windows.System;
using Windows.UI.Core;

namespace Snapario.Settings;

/// <summary>
/// What a shortcut does, its keys, and a line on anything that stands in their way. A click makes
/// it take the next keys typed: the window it is in passes its key presses on through
/// <see cref="Attach"/>.
/// </summary>
sealed class ShortcutRow
{
    readonly ShortcutAction action;
    readonly RowView row;
    readonly Microsoft.UI.Xaml.Controls.Button field;
    readonly Border outline;

    public UIElement Root => row.Root;

    public ShortcutRow(ShortcutAction action, string? title = null, string? glyph = null)
    {
        this.action = action;
        field = new Microsoft.UI.Xaml.Controls.Button
        {
            MinWidth = 136,
            Padding = new Thickness(10, 4, 10, 5),
            CornerRadius = new CornerRadius(9),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        };
        field.Click += (_, _) => Toggle();
        field.LostFocus += (_, _) =>
        {
            // Clicking a different control must return all the shortcuts to Windows.
            if (HotKeys.Shared.Listening == action) HotKeys.Shared.StopListening();
        };
        AutomationProperties.SetName(field, title ?? action.Title());
        AutomationProperties.SetHelpText(field, "Click, then type the new keys");
        ToolTipService.SetToolTip(field, "Click to change");
        // The orange ring marks the one that is waiting for keys.
        outline = new Border { Child = field, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(11) };
        row = new RowView(title ?? action.Title(), null, outline, glyph);
        Refresh();
        Form.WhileShown(row.Root, () =>
        {
            HotKeys.Shared.Changed += Refresh;
            HeldChanged += Refresh;
            // The Snipping Tool's key can be switched in Windows' settings meanwhile.
            SettingsWindow.Reactivated += Refresh;
            Refresh();
        }, () =>
        {
            HotKeys.Shared.Changed -= Refresh;
            HeldChanged -= Refresh;
            SettingsWindow.Reactivated -= Refresh;
            if (HotKeys.Shared.Listening == action) HotKeys.Shared.StopListening();
        });
    }

    void Toggle()
    {
        var keys = HotKeys.Shared;
        if (keys.Listening == action) keys.StopListening();
        else
        {
            held = Shortcut.ModifierKeys.None;
            keys.Listen(action);
        }
    }

    void Refresh()
    {
        var keys = HotKeys.Shared;
        var listening = keys.Listening == action;
        var shortcut = keys.ShortcutFor(action);
        field.Content = listening ? (held == Shortcut.ModifierKeys.None ? "Type keys" : Shortcut.ModifiersLabel(held))
            : shortcut?.Label ?? "Off";
        outline.BorderBrush = listening ? Brand.OrangeBrush() : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        AutomationProperties.SetItemStatus(field, shortcut?.Label ?? "Off");
        row.SetHelp(Note(listening, shortcut));
    }

    string? Note(bool listening, Shortcut? shortcut)
    {
        var keys = HotKeys.Shared;
        if (listening) return keys.Refusal ?? "Delete turns it off. Esc keeps it.";
        if (keys.Unavailable.Contains(action)) return "Another program uses these keys. Click to choose others.";
        if (keys.TakenByWindows(action))
            return shortcut?.IsPrintScreenAlone == true ? "Windows opens the Snipping Tool with this key. To take it, set it again."
                : "Windows takes these keys for its own screenshots.";
        if (shortcut?.IsPrintScreenAlone == true && Setting.Has(Setting.TookPrintScreen))
            return "The Snipping Tool is still on Win+Shift+S.";
        return null;
    }

    // Typing the keys

    static Shortcut.ModifierKeys held;
    static event Action? HeldChanged;
    /// <summary>The key just taken, whose repeats and release are not for anything else.</summary>
    static VirtualKey taken = VirtualKey.None;

    /// <summary>Makes <paramref name="root"/> pass the keys typed in its window to the shortcut that waits for them.</summary>
    public static void Attach(UIElement root)
    {
        // Preview events come before the focused control sees the key, so a space or an Enter is a
        // shortcut then, not a click on the button that has the focus.
        root.PreviewKeyDown += KeyDown;
        root.PreviewKeyUp += KeyUp;
    }

    static void KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var keys = HotKeys.Shared;
        if (e.Key == taken && e.KeyStatus.WasKeyDown)
        {
            e.Handled = true;
            return;
        }
        if (keys.Listening is null) return;
        e.Handled = true;
        held = Modifiers();
        if (IsModifier(e.Key))
        {
            HeldChanged?.Invoke();
            return;
        }
        keys.Take((int)e.Key, Typing(e.Key), held);
        if (keys.Listening is null)
        {
            taken = e.Key;
            held = Shortcut.ModifierKeys.None;
        }
        HeldChanged?.Invoke();
    }

    static void KeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == taken)
        {
            taken = VirtualKey.None;
            e.Handled = true;
            return;
        }
        if (HotKeys.Shared.Listening is null) return;
        e.Handled = true;
        held = Modifiers();
        HeldChanged?.Invoke();
    }

    static bool IsModifier(VirtualKey key) => key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
        or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Menu or VirtualKey.LeftMenu
        or VirtualKey.RightMenu or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    static Shortcut.ModifierKeys Modifiers()
    {
        var modifiers = Shortcut.ModifierKeys.None;
        if (Down(VirtualKey.Control)) modifiers |= Shortcut.ModifierKeys.Control;
        if (Down(VirtualKey.Shift)) modifiers |= Shortcut.ModifierKeys.Shift;
        if (Down(VirtualKey.Menu)) modifiers |= Shortcut.ModifierKeys.Alt;
        if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows)) modifiers |= Shortcut.ModifierKeys.Windows;
        return modifiers;
    }

    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);

    /// <summary>What the key types with no modifier held, as the keyboard layout has it; its name when it types nothing.</summary>
    static string Typing(VirtualKey key)
    {
        // MAPVK_VK_TO_CHAR. The top bit marks a dead key, which still names a key.
        var character = MapVirtualKeyW((uint)key, 2) & 0x7FFFFFFF;
        return character > 32 ? ((char)character).ToString() : key.ToString();
    }
}
