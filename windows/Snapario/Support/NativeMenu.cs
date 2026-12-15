using System.Runtime.InteropServices;
using Snapario.Platform;

namespace Snapario;

/// <summary>
/// A menu as Windows draws it for the notification area, built anew each time it opens, so it
/// shows what can be done now. A header is a greyed line above its group.
/// </summary>
sealed class NativeMenu
{
    abstract record Entry;
    sealed record Item(string Title, string? Keys, bool Enabled, Action Run) : Entry;
    sealed record Header(string Title) : Entry;
    sealed record Separator : Entry;

    readonly List<Entry> entries = [];

    public NativeMenu Add(string title, Action run, Core.Shortcut? keys = null, bool enabled = true)
    {
        entries.Add(new Item(title, keys?.Label, enabled, run));
        return this;
    }

    public NativeMenu Section(string title)
    {
        if (entries.Count > 0) entries.Add(new Separator());
        entries.Add(new Header(title));
        return this;
    }

    public NativeMenu Line()
    {
        entries.Add(new Separator());
        return this;
    }

    /// <summary>Opens at the pointer and runs what was picked, after the menu has closed.</summary>
    public void Show()
    {
        var menu = CreatePopupMenu();
        var actions = new Dictionary<int, Action>();
        var id = 1;
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case Separator:
                    AppendMenu(menu, MF_SEPARATOR, 0, null);
                    break;
                case Header header:
                    AppendMenu(menu, MF_STRING | MF_DISABLED | MF_GRAYED, 0, header.Title);
                    break;
                case Item item:
                    // A tab puts the keys at the right edge, as Windows menus show them.
                    var text = "  " + item.Title.Replace("&", "&&") + (item.Keys is null ? "" : "\t" + item.Keys);
                    AppendMenu(menu, MF_STRING | (item.Enabled ? 0 : MF_GRAYED), (UIntPtr)id, text);
                    actions[id++] = item.Run;
                    break;
            }
        }
        Native.GetCursorPos(out var point);
        var owner = MessageWindow.Shared.Handle;
        // Without this the menu stays open when the person clicks elsewhere.
        Native.SetForegroundWindow(owner);
        var picked = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, point.X, point.Y, owner, IntPtr.Zero);
        Native.PostMessage(owner, 0, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);
        if (actions.TryGetValue(picked, out var run)) run();
    }

    const uint MF_STRING = 0, MF_GRAYED = 1, MF_DISABLED = 2, MF_SEPARATOR = 0x800;
    const uint TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 2, TPM_BOTTOMALIGN = 0x20;

    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
}
