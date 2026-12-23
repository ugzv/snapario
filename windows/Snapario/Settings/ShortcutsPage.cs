using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;

namespace Snapario.Settings;

/// <summary>The shortcuts page: the system-wide keys to change, and the keys that work while selecting and on the shelf.</summary>
static class ShortcutsPage
{
    public static UIElement Build()
    {
        var page = new PageView("Shortcuts");

        var screenshots = new Section("Screenshots");
        foreach (var action in new[] { ShortcutAction.Capture, ShortcutAction.CaptureLong, ShortcutAction.CaptureScreen, ShortcutAction.CaptureAgain })
            screenshots.Add(new ShortcutRow(action).Root);
        screenshots.AddNote("Click a shortcut, then type the new keys.");
        page.Add(screenshots.Root);

        var video = new Section("Video");
        video.Add(new ShortcutRow(ShortcutAction.Record).Root);
        video.Add(new ShortcutRow(ShortcutAction.RecordScreen).Root);
        page.Add(video.Root);

        var shelf = new Section("Shelf");
        foreach (var action in new[] { ShortcutAction.ToggleShelf, ShortcutAction.AddNotes, ShortcutAction.CopyLatest })
            shelf.Add(new ShortcutRow(action).Root);
        var restore = Form.Push("Use Standard Shortcuts", HotKeys.Shared.RestoreStandard);
        restore.HorizontalAlignment = HorizontalAlignment.Right;
        void Enable() => restore.IsEnabled = HotKeys.Shared.HasChanges;
        Enable();
        Form.WhileShown(restore, () => HotKeys.Shared.Changed += Enable, () => HotKeys.Shared.Changed -= Enable);
        shelf.AddBelow(restore);
        page.Add(shelf.Root);

        // What the Mac holds with ⌘, ⇧ and ⌥ is held here with Ctrl, Shift and Alt.
        page.Add(Facts("While selecting",
            ("Pick a window", "Hold Space"),
            ("Capture a scrolling page", "S"),
            ("Expand or shrink the selection", "Scroll or ↑ ↓"),
            ("Drag without snapping", "Hold Ctrl"),
            ("Move an area while dragging", "Hold Space"),
            ("Select multiple areas", "Shift+click"),
            ("Mark an item in its window", "Alt+click")));
        page.Add(Facts("On the shelf",
            ("Quick Preview", "Point and press Space"),
            ("Edit a picture", "Double-click"),
            ("Select multiple items", "Ctrl+click")));
        return page;
    }

    /// <summary>A card of what each gesture does, for the person to look up.</summary>
    static UIElement Facts(string header, params (string What, string How)[] facts)
    {
        var section = new Section(header);
        foreach (var (what, how) in facts)
        {
            var value = Form.Secondary(how, 14);
            section.Add(new RowView(what, null, value));
        }
        return section.Root;
    }
}
