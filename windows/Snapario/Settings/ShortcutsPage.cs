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
        foreach (var action in new[] { ShortcutAction.Capture, ShortcutAction.CaptureToMark, ShortcutAction.CaptureLong, ShortcutAction.CaptureScreen, ShortcutAction.CaptureAgain })
            screenshots.Add(new ShortcutRow(action).Root);
        var note = screenshots.AddNote("");
        page.Add(screenshots.Root);

        var video = new Section("Video");
        video.Add(new ShortcutRow(ShortcutAction.Record).Root);
        video.Add(new ShortcutRow(ShortcutAction.RecordScreen).Root);
        page.Add(video.Root);

        var shelf = new Section("Shelf");
        foreach (var action in new[] { ShortcutAction.ToggleShelf, ShortcutAction.AddNotes, ShortcutAction.CopyLatest })
            shelf.Add(new ShortcutRow(action).Root);
        var restore = Form.Push("Reset Shortcuts", HotKeys.Shared.RestoreStandard);
        restore.HorizontalAlignment = HorizontalAlignment.Right;
        void Show()
        {
            restore.IsEnabled = HotKeys.Shared.HasChanges;
            var tabs = Enum.GetValues<ShortcutAction>().Any(a => HotKeys.Shared.ShortcutFor(a)?.SwitchesTabs == true);
            note.Text = "Click keys to change them." + (tabs ? " While Snapario has Ctrl and a number, it won’t switch browser tabs." : "");
        }
        Show();
        Form.WhileShown(restore, () => HotKeys.Shared.Changed += Show, () => HotKeys.Shared.Changed -= Show);
        shelf.AddBelow(restore);
        page.Add(shelf.Root);

        // What the Mac holds with ⌘, ⇧ and ⌥ is held here with Ctrl, Shift and Alt.
        page.Add(Facts("While selecting",
            ("Whole window", "Hold Space"),
            ("Select more or less", "Scroll or ↑ ↓"),
            ("Several at once", "Shift+click"),
            ("Mark it", "Alt+click"),
            ("Long page", "S"),
            ("Move the area while dragging", "Hold Space"),
            ("Drag without snapping", "Hold Ctrl")));
        page.Add(Facts("On the shelf",
            ("Look closer", "Point and press Space"),
            ("Edit", "Double-click"),
            ("Select several", "Ctrl+click")));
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
