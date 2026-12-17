using Snapario.Core;
using Snapario.Platform;
using static Snapario.Platform.Native;
using Modifiers = Snapario.Core.Shortcut.ModifierKeys;

namespace Snapario;

static class ShortcutTitles
{
    /// <summary>What it does, as Settings lists it.</summary>
    public static string Title(this ShortcutAction action) => action switch
    {
        ShortcutAction.Capture => "Capture an area or window",
        ShortcutAction.CaptureScreen => "Capture the whole screen",
        ShortcutAction.CaptureAgain => "Capture the last area or window again",
        ShortcutAction.Record => "Select, start or stop recording",
        ShortcutAction.RecordScreen => "Record the whole screen",
        ShortcutAction.ToggleShelf => "Show or hide the shelf",
        ShortcutAction.AddNotes => "Add notes to the latest picture",
        _ => "Copy the newest unused set",
    };

    /// <summary>" (Ctrl+Shift+3)" for a tooltip, or nothing when the shortcut is off.</summary>
    public static string InBrackets(this Shortcut? shortcut) => shortcut is Shortcut s ? $" ({s.Label})" : "";
}

/// <summary>
/// The system-wide shortcuts: what the person chose, registered with Windows. A change takes
/// effect at once. While Settings listens, shortcuts go to the field instead of running actions.
/// </summary>
sealed class HotKeys
{
    public static HotKeys Shared { get; } = new();

    /// <summary>The action new keys are being typed for, and why the last keys were refused.</summary>
    public ShortcutAction? Listening { get; private set; }
    public string? Refusal { get; private set; }
    /// <summary>Actions whose keys another program holds.</summary>
    public IReadOnlySet<ShortcutAction> Unavailable { get; private set; } = new HashSet<ShortcutAction>();
    /// <summary>Called whenever any of the above, or a choice, changed.</summary>
    public event Action? Changed;

    Dictionary<string, string> saved = Setting.Get<Dictionary<string, string>>(Setting.Shortcuts) ?? [];
    Dictionary<ShortcutAction, Action> handlers = [];
    readonly Dictionary<int, Action> registered = [];

    HotKeys() => MessageWindow.Shared.HotKey += id => { if (registered.TryGetValue(id, out var run)) run(); };

    public Shortcut? ShortcutFor(ShortcutAction action) => action.ShortcutIn(saved);
    public bool HasChanges => saved.Count > 0;

    /// <summary>Actions whose keys Windows also uses for its own screenshots.</summary>
    public bool TakenByWindows(ShortcutAction action) =>
        ShortcutFor(action) is Shortcut s && ShortcutExtensions.SystemScreenshots.Contains(s);

    /// <summary>Registers every chosen shortcut, each to run its handler.</summary>
    public void Start(Dictionary<ShortcutAction, Action> handlers)
    {
        this.handlers = handlers;
        Register();
    }

    public void Set(Shortcut? shortcut, ShortcutAction action) => Save(action.Saving(shortcut, saved));

    public void RestoreStandard() => Save([]);

    void Save(Dictionary<string, string> choices)
    {
        saved = choices;
        Setting.Set(Setting.Shortcuts, saved.Count == 0 ? null : saved);
        Register();
    }

    void Register()
    {
        foreach (var id in registered.Keys) UnregisterHotKey(MessageWindow.Shared.Handle, id);
        registered.Clear();
        var failed = new HashSet<ShortcutAction>();
        if (Listening is not null)
        {
            // Print Screen can bypass WinUI key-down events. Ask Windows to send these
            // combinations to the recorder only while a shortcut field is active.
            foreach (var flags in new[] { Modifiers.Control, Modifiers.Shift, Modifiers.Control | Modifiers.Shift })
            {
                var id = 0x100 + (int)flags;
                if (RegisterHotKey(MessageWindow.Shared.Handle, id, (uint)flags | MOD_NOREPEAT, Shortcut.PrintScreen))
                    registered[id] = () => Take(Shortcut.PrintScreen, "", flags);
            }
        }
        else
        {
            foreach (var action in Enum.GetValues<ShortcutAction>())
            {
                if (!handlers.TryGetValue(action, out var handler) || ShortcutFor(action) is not Shortcut shortcut) continue;
                var id = (int)action + 1;
                // No repeat: holding the keys down starts one capture, not one for each repeat.
                if (RegisterHotKey(MessageWindow.Shared.Handle, id, (uint)shortcut.Modifiers | MOD_NOREPEAT, (uint)shortcut.KeyCode))
                    registered[id] = handler;
                else
                    failed.Add(action);
            }
        }
        Unavailable = failed;
        Changed?.Invoke();
    }

    // Typing new keys

    /// <summary>
    /// Takes the next keys typed in Settings as <paramref name="action"/>'s shortcut. Delete turns it off,
    /// and Escape, or leaving Settings, keeps it as it was.
    /// </summary>
    public void Listen(ShortcutAction action)
    {
        StopListening();
        Listening = action;
        Register();
    }

    public void StopListening()
    {
        if (Listening is null) return;
        (Listening, Refusal) = (null, null);
        Register();
    }

    const int Escape = 0x1B, Back = 0x08, Delete = 0x2E;

    /// <summary>A key pressed in Settings while listening. <paramref name="typing"/> is what it types with no modifier.</summary>
    public void Take(int keyCode, string typing, Shortcut.ModifierKeys modifiers)
    {
        if (Listening is not ShortcutAction action) return;
        // A modifier on its own is not a shortcut yet.
        if (keyCode is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5) return;
        var pressed = new Shortcut(keyCode, typing, modifiers);
        if (modifiers == Shortcut.ModifierKeys.None && keyCode == Escape)
        {
            StopListening();
        }
        else if (modifiers == Shortcut.ModifierKeys.None && keyCode is Back or Delete)
        {
            Set(null, action);
            StopListening();
        }
        else if (!pressed.WorksEverywhere)
        {
            Refusal = "Hold Ctrl, Alt or the Windows key with the key.";
            Changed?.Invoke();
        }
        else if (action.Other(pressed, saved) is ShortcutAction other)
        {
            Refusal = $"{pressed.Label} is set for “{other.Title()}”.";
            Changed?.Invoke();
        }
        else
        {
            Listening = null;
            Refusal = null;
            Set(pressed, action);
        }
    }
}
