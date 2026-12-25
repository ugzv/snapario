using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// A key and the modifier keys held with it.
///
/// On the Mac this is a key code and AppKit's modifier flags. Here the key code is a Windows
/// virtual-key code (what <c>RegisterHotKey</c> takes), and the modifiers are the four Windows
/// has: Ctrl, Alt, Shift and the Windows key.
/// </summary>
public record struct Shortcut
{
    public const int PrintScreen = 0x2C;

    /// <summary>A Windows virtual-key code: '0' to '9' and 'A' to 'Z' are their own capitals' codes, F1 is 0x70.</summary>
    [JsonRequired]
    public int KeyCode { get; init; }
    /// <summary>The key as a menu writes it: a lower-case letter, a digit, or a function key's character.</summary>
    [JsonRequired]
    public string Key { get; init; }
    [JsonRequired]
    [JsonConverter(typeof(OptionSetConverter<ModifierKeys>))]
    public ModifierKeys Modifiers { get; init; }

    /// <summary>
    /// The same bits <c>RegisterHotKey</c> takes (MOD_ALT, MOD_CONTROL, MOD_SHIFT and MOD_WIN),
    /// so a shortcut's modifiers go to Windows as they are.
    /// </summary>
    [Flags]
    public enum ModifierKeys : uint
    {
        None = 0,
        Alt = 1,
        Control = 2,
        Shift = 4,
        Windows = 8,
    }

    /// <summary>The four modifiers in a key event's flags, without repeat, caps lock and the like.</summary>
    public static ModifierKeys ModifiersFrom(uint flags) =>
        (ModifierKeys)(flags & (uint)(ModifierKeys.Shift | ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows));

    /// <summary>As Windows writes them, in its order: "Ctrl+Alt+Shift+Win+".</summary>
    public static string ModifiersLabel(ModifierKeys modifiers) =>
        string.Concat(new[]
        {
            (ModifierKeys.Control, "Ctrl+"), (ModifierKeys.Alt, "Alt+"), (ModifierKeys.Shift, "Shift+"), (ModifierKeys.Windows, "Win+"),
        }.Where(m => (modifiers & m.Item1) != 0).Select(m => m.Item2));

    public Shortcut(int keyCode, string key, ModifierKeys modifiers)
    {
        KeyCode = keyCode;
        Key = key;
        Modifiers = modifiers;
    }

    /// <summary>
    /// The shortcut a key press makes. <paramref name="typing"/> is what the key types with no modifier held,
    /// and <paramref name="flags"/> may carry other bits, such as repeat, which are left out.
    /// </summary>
    public Shortcut(int keyCode, string typing, uint flags)
        : this(keyCode, Named.TryGetValue(keyCode, out var named) ? named.Key : typing.ToLowerInvariant(), ModifiersFrom(flags))
    {
    }

    /// <summary>As Windows writes it, such as "Ctrl+Shift+3" or "Alt+F5".</summary>
    [JsonIgnore]
    public readonly string Label =>
        ModifiersLabel(Modifiers) + (Named.TryGetValue(KeyCode, out var named) ? named.Label : Key.ToUpperInvariant());

    /// <summary>
    /// True when it can start something in every app without getting in the way of typing:
    /// Ctrl, Alt or the Windows key is held, or it is a function key or Print Screen.
    /// </summary>
    [JsonIgnore]
    public readonly bool WorksEverywhere =>
        (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0
        || FunctionKeys.Contains(KeyCode) || KeyCode == PrintScreen;

    /// <summary>True for Print Screen with nothing held, which Windows 11 opens the Snipping Tool with.</summary>
    [JsonIgnore]
    public readonly bool IsPrintScreenAlone => KeyCode == PrintScreen && Modifiers == ModifierKeys.None;

    /// <summary>
    /// Whether Print Screen opens the Snipping Tool, from Windows' own setting. Nobody has to have
    /// touched that setting: with none saved it is on since Windows 11 22H2, and off before.
    /// </summary>
    public static bool PrintScreenOpensSnippingTool(int? setting, int windowsBuild) =>
        setting is int chosen ? chosen != 0 : windowsBuild >= 22621;

    /// <summary>True for Ctrl and a digit from 1 to 9, which picks a tab in browsers and many other apps.</summary>
    [JsonIgnore]
    public readonly bool SwitchesTabs =>
        Modifiers == ModifierKeys.Control && SwiftSupport.Count(Key) == 1 && Key[0] >= '1' && Key[0] <= '9';

    // A shortcut is its key and modifiers. The written key follows the keyboard layout.
    public readonly bool Equals(Shortcut other) => KeyCode == other.KeyCode && Modifiers == other.Modifiers;
    public override readonly int GetHashCode() => HashCode.Combine(KeyCode, Modifiers);

    /// <summary>Keys that type nothing, or nothing a label can show: what a menu needs and what a label says.</summary>
    static readonly Dictionary<int, (string Key, string Label)> Named = MakeNamed();

    static Dictionary<int, (string Key, string Label)> MakeNamed()
    {
        var keys = new Dictionary<int, (string Key, string Label)>
        {
            [0x20] = (" ", "Space"), [0x0D] = ("\r", "Enter"), [0x09] = ("\t", "Tab"), [0x08] = ("\u0008", "Backspace"),
            [0x2E] = ("", "Delete"), [PrintScreen] = ("", "Print Screen"),
            [0x25] = ("", "←"), [0x27] = ("", "→"), [0x28] = ("", "↓"), [0x26] = ("", "↑"),
            [0x24] = ("", "Home"), [0x23] = ("", "End"), [0x21] = ("", "Page Up"), [0x22] = ("", "Page Down"),
        };
        for (var index = 0; index < 24; index++)
            keys[0x70 + index] = (((char)(0xF704 + index)).ToString(), $"F{index + 1}");
        return keys;
    }

    /// <summary>F1 to F24, in order.</summary>
    static readonly HashSet<int> FunctionKeys = Enumerable.Range(0x70, 24).ToHashSet();
}

/// <summary>
/// What a system-wide shortcut starts. Each has standard keys, which the person may change.
///
/// The standard keys are the Mac's moved to Windows. Ctrl alone is not used for the digit ones:
/// Ctrl+1 to Ctrl+9 pick a tab in every browser, and a system-wide shortcut would take them.
/// Ctrl+Alt+letter is avoided too, since Windows reads it as AltGr on many keyboards (Polish
/// types ą, ć and ś that way). So:
/// <list type="bullet">
/// <item>capture (picture of an area): Ctrl+Shift+3, as the Mac's ⌘3</item>
/// <item>captureScreen (whole screen): Ctrl+Shift+Alt+3, as ⇧⌘3</item>
/// <item>captureAgain (same place as last time): Ctrl+Shift+2, since Ctrl+Shift+Alt+3 is taken. ⌥⌘3 has no neighbour here that Windows leaves free</item>
/// <item>captureToMark (an area, marked before it is copied): Ctrl+Shift+6, the last of the row. The Mac's is ⌃⌘3</item>
/// <item>captureLong (a page, followed while it scrolls): Ctrl+Shift+5, the next number. The Mac's is ⌃⌥3</item>
/// <item>record (video of an area): Ctrl+Shift+4, as ⌘4</item>
/// <item>recordScreen (whole screen): Ctrl+Shift+Alt+4, as ⇧⌘4</item>
/// <item>toggleShelf, addNotes, copyLatest: Ctrl+Shift+Alt+S, A and C, as ⌃⌥S, A and C</item>
/// </list>
/// None of them is one of Windows' own screenshot keys: see <see cref="ShortcutExtensions.SystemScreenshots"/>.
/// Some programs use the same keys inside themselves (Excel takes Ctrl+Shift+3 and 4 for formats),
/// and a global shortcut wins over them: such a person changes it in Settings.
/// </summary>
public enum ShortcutAction
{
    Capture, CaptureScreen, CaptureAgain, CaptureToMark, CaptureLong, Record, RecordScreen, ToggleShelf, AddNotes, CopyLatest,
}

public static class ShortcutActions
{
    const Shortcut.ModifierKeys Ctrl = Shortcut.ModifierKeys.Control;
    const Shortcut.ModifierKeys Alt = Shortcut.ModifierKeys.Alt;
    const Shortcut.ModifierKeys Shift = Shortcut.ModifierKeys.Shift;

    /// <summary>The name an action is saved under: its Swift raw value, so saved choices read the same.</summary>
    public static string RawValue(this ShortcutAction action) => action switch
    {
        ShortcutAction.Capture => "capture",
        ShortcutAction.CaptureScreen => "captureScreen",
        ShortcutAction.CaptureAgain => "captureAgain",
        ShortcutAction.CaptureToMark => "captureToMark",
        ShortcutAction.CaptureLong => "captureLong",
        ShortcutAction.Record => "record",
        ShortcutAction.RecordScreen => "recordScreen",
        ShortcutAction.ToggleShelf => "toggleShelf",
        ShortcutAction.AddNotes => "addNotes",
        _ => "copyLatest",
    };

    /// <summary>3 makes a picture, 4 a video, 5 a long picture and 6 one to mark; Alt as well takes the whole screen.</summary>
    public static Shortcut Standard(this ShortcutAction action) => action switch
    {
        ShortcutAction.Capture => new Shortcut('3', "3", Ctrl | Shift),
        ShortcutAction.CaptureScreen => new Shortcut('3', "3", Ctrl | Shift | Alt),
        ShortcutAction.CaptureAgain => new Shortcut('2', "2", Ctrl | Shift),
        ShortcutAction.CaptureToMark => new Shortcut('6', "6", Ctrl | Shift),
        ShortcutAction.CaptureLong => new Shortcut('5', "5", Ctrl | Shift),
        ShortcutAction.Record => new Shortcut('4', "4", Ctrl | Shift),
        ShortcutAction.RecordScreen => new Shortcut('4', "4", Ctrl | Shift | Alt),
        ShortcutAction.ToggleShelf => new Shortcut('S', "s", Ctrl | Shift | Alt),
        ShortcutAction.AddNotes => new Shortcut('A', "a", Ctrl | Shift | Alt),
        _ => new Shortcut('C', "c", Ctrl | Shift | Alt),
    };

    /// <summary>
    /// Its keys in what was saved: the person's choice, none when they turned it off, or the
    /// standard keys when they never changed it or the entry cannot be read.
    /// </summary>
    public static Shortcut? ShortcutIn(this ShortcutAction action, IReadOnlyDictionary<string, string> saved)
    {
        if (!saved.TryGetValue(action.RawValue(), out var entry)) return action.Standard();
        if (entry.Length == 0) return null;
        try
        {
            return JsonSerializer.Deserialize<Shortcut>(entry, Json.Options);
        }
        catch (JsonException)
        {
            return action.Standard();
        }
    }

    /// <summary>
    /// <paramref name="saved"/> with this action's keys set to <paramref name="shortcut"/>, or turned off for null. Standard keys
    /// are not written, so a later change to the standard reaches everyone who kept it.
    /// </summary>
    public static Dictionary<string, string> Saving(this ShortcutAction action, Shortcut? shortcut, IReadOnlyDictionary<string, string> saved)
    {
        var result = saved.ToDictionary(p => p.Key, p => p.Value);
        if (shortcut is Shortcut s && s == action.Standard()) result.Remove(action.RawValue());
        else if (shortcut is Shortcut chosen) result[action.RawValue()] = JsonSerializer.Serialize(chosen, Json.Options);
        else result[action.RawValue()] = "";
        return result;
    }

    /// <summary>The other action that already uses <paramref name="shortcut"/>, if any.</summary>
    public static ShortcutAction? Other(this ShortcutAction action, Shortcut shortcut, IReadOnlyDictionary<string, string> saved)
    {
        foreach (var other in Enum.GetValues<ShortcutAction>())
            if (other != action && other.ShortcutIn(saved) == shortcut) return other;
        return null;
    }
}

public static class ShortcutExtensions
{
    /// <summary>
    /// The keys Windows keeps for its own screenshots and screen recording: Win+Shift+S,
    /// Win+Print Screen, Alt+Print Screen, and the Game Bar's Win+Alt+R, Win+Alt+Print Screen
    /// and Win+G. The Mac reads its own list from a settings file, but Windows keeps these fixed.
    /// Print Screen alone is not here, since Windows lets go of it:
    /// see <see cref="Shortcut.PrintScreenOpensSnippingTool"/>.
    /// </summary>
    public static IReadOnlyList<Shortcut> SystemScreenshots { get; } =
    [
        new Shortcut(Shortcut.PrintScreen, "", Shortcut.ModifierKeys.Alt),
        new Shortcut(Shortcut.PrintScreen, "", Shortcut.ModifierKeys.Windows),
        new Shortcut(0x53, "", Shortcut.ModifierKeys.Windows | Shortcut.ModifierKeys.Shift),
        new Shortcut(0x52, "", Shortcut.ModifierKeys.Windows | Shortcut.ModifierKeys.Alt),
        new Shortcut(Shortcut.PrintScreen, "", Shortcut.ModifierKeys.Windows | Shortcut.ModifierKeys.Alt),
        new Shortcut(0x47, "", Shortcut.ModifierKeys.Windows),
    ];
}
