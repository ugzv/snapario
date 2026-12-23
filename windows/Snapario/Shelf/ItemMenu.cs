using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>The button for one level of hiding, wherever it shows. It always offers the opposite of what the picture shows.</summary>
readonly record struct PrivacyToggle(string Title, string Glyph)
{
    public PrivacyToggle(bool hiding, PrivacyLevel level = PrivacyLevel.Details)
        : this($"{(hiding ? "Show" : "Hide")} {ItemMenu.Title(level)}",
            level == PrivacyLevel.People ? ShelfGlyphs.Person : hiding ? ShelfGlyphs.Eye : ShelfGlyphs.EyeHidden) { }
}

/// <summary>The right-click menu of one item or a whole set: the way to do things without dragging.</summary>
static class ItemMenu
{
    /// <summary>Opens the window that chooses a background for pictures. The editor's port sets it.</summary>
    public static Action<IReadOnlyList<ShelfItem>, ShelfStore>? OpenLooks { get; set; }

    /// <summary>Opens the menu for these items, below <paramref name="anchor"/> or at the pointer when there is none.</summary>
    public static void Show(IReadOnlyList<ShelfItem> items, ShelfStore store, FrameworkElement? anchor, Windows.Foundation.Point? at = null) =>
        App.Current!.Panel.OpenMenu(Of(items, store), anchor, at);

    public static string Title(PrivacyLevel level) => level == PrivacyLevel.People ? "Other People’s Names" : "Private Details";

    /// <summary>Only files Snapario owns go to the Recycle Bin.</summary>
    public static string? RemovalSummary(IEnumerable<ShelfItem> items)
    {
        var count = items.Count(i => i.OwnsFile);
        return count == 0 ? null : count == 1 ? "Moves 1 file to the Recycle Bin" : $"Moves {count} files to the Recycle Bin";
    }

    static MenuFlyoutItem Action(string title, string glyph, Action run, string? subtitle = null, string? shortcut = null)
    {
        var entry = new MenuFlyoutItem { Text = title };
        if (glyph.Length != 0) entry.Icon = new FontIcon { Glyph = glyph, FontFamily = Ui.Icons };
        if (subtitle is not null) ToolTipService.SetToolTip(entry, subtitle);
        var right = shortcut ?? subtitle;
        if (right is not null) entry.KeyboardAcceleratorTextOverride = right;
        entry.Click += (_, _) => run();
        return entry;
    }

    static ToggleMenuFlyoutItem Choice(string title, bool on, Action run)
    {
        var entry = new ToggleMenuFlyoutItem { Text = title, IsChecked = on };
        entry.Click += (_, _) => run();
        return entry;
    }

    /// <summary>What can be done with these items: one picture, or a whole set.</summary>
    public static MenuFlyout Of(IReadOnlyList<ShelfItem> items, ShelfStore store)
    {
        var menu = new MenuFlyout { ShouldConstrainToRootBounds = false };
        menu.Items.Add(Action(items.Count > 1 ? $"Copy {items.Count} Items" : "Copy", ShelfGlyphs.Copy, () => store.Copy(items)));
        if (items.Count > 0 && items.All(i => i.IsReadyPicture))
        {
            menu.Items.Add(Action("Next Background", ShelfGlyphs.Sparkle, () => store.NextBackground(items.Select(i => i.Id).ToList())));
            if (OpenLooks is { } looks) menu.Items.Add(Action("Choose Background…", ShelfGlyphs.Pictures, () => looks(items, store)));
        }
        if (PictureBoard.Available(items))
        {
            if (items.Count == 2)
                menu.Items.Add(Action("Compare Pictures…", ShelfGlyphs.Compare, () => PictureBoardView.Open(items, store, compare: true)));
            menu.Items.Add(Action("Combine Pictures…", ShelfGlyphs.Combine, () => PictureBoardView.Open(items, store, compare: false)));
        }
        menu.Items.Add(Action("Copy Details", ShelfGlyphs.File, () => store.CopyDetails(items.Select(i => store.Item(i.Id) ?? i).ToList())));
        ShelfSet? set = items.Count == 0 ? null : store.Sets.Cast<ShelfSet?>().FirstOrDefault(s => s!.Value.Items.Any(i => i.Id == items[0].Id));
        if (set is ShelfSet owner)
            menu.Items.Add(Action(owner.IsPinned ? "Unpin Set" : "Pin Set", owner.IsPinned ? ShelfGlyphs.Unpin : ShelfGlyphs.Pin, () => store.Pin(owner)));
        if (set is ShelfSet group && items.All(i => i.Source.IsCapture()))
        {
            if (group.Items[0].SetID is not null)
                menu.Items.Add(Action("Group Automatically", ShelfGlyphs.Compare, () => store.Group(group.Items, together: false)));
            if (store.Sets.LastOrDefault(s => Grouper.SuggestsMerge(s.Items, group.Items)) is { Items.Length: > 0 } earlier)
            {
                var name = earlier.Items[^1].SourceHost ?? earlier.Items[^1].SourceApp ?? "earlier set";
                menu.Items.Add(Action($"Merge with {name} ({earlier.Items.Length})", ShelfGlyphs.Stack,
                    () => store.Group([.. earlier.Items, .. group.Items], together: true)));
            }
        }
        var current = items.Select(i => store.Item(i.Id)).Where(i => i is not null).Select(i => i!.Value).ToList();
        if (ProjectChoice(current, store) is { } project) menu.Items.Add(project);
        if (items.Count == 1 && store.Item(items[0].Id) is ShelfItem item)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            if (item.Kind == ShelfItem.Kinds.Image)
            {
                if (item.IsReadyPicture)
                {
                    menu.Items.Add(Action("Quick Preview", ShelfGlyphs.Eye, () => store.OnPreview?.Invoke(item), shortcut: "Space"));
                    menu.Items.Add(Action("Copy for Agent", ShelfGlyphs.Terminal, () => store.CopyForAgent(item.Id)));
                }
                menu.Items.Add(Action("Edit Picture…", ShelfGlyphs.Edit, () => Notes.MarkerEditor.Open(item, store)));
                foreach (var level in PrivacyLevels.Each.Where(PrivateDetails.CanFind))
                {
                    var privacy = new PrivacyToggle(item.PrivacyStep(level) == ShelfItem.PrivacySteps.Show, level);
                    menu.Items.Add(Action(privacy.Title, privacy.Glyph, () => store.TogglePrivateDetails(item.Id, level)));
                }
            }
            if (item.Kind == ShelfItem.Kinds.Video)
                menu.Items.Add(Action("Copy Key Frames", ShelfGlyphs.Photo, () => store.CopyKeyFrames(item.Id)));
            if (item.CapturedArea is not null)
                menu.Items.Add(Action("Capture Again", ShelfGlyphs.Refresh, () => store.OnCaptureAgain?.Invoke(item)));
            if (item.Source == ShelfItem.Sources.Snapario && item.Kind == ShelfItem.Kinds.Image && HideRule.SourceOf(item) is { } origin)
                menu.Items.Add(HideAlways(origin.Source, origin.Name, item, store));
            var open = Action(item.Kind == ShelfItem.Kinds.Image ? "Open Original" : "Open", ShelfGlyphs.Open, () => Launch(item.Url),
                subtitle: item.KeepsWordsIn ? "Opens without privacy covers" : null);
            open.KeyboardAcceleratorTextOverride = "";
            menu.Items.Add(open);
        }
        var reveal = Action("Show in Explorer", ShelfGlyphs.Folder, () => ShowInExplorer(items.Select(i => i.Url)),
            subtitle: items.Any(i => i.KeepsWordsIn) ? "Shows original files without privacy covers" : null);
        reveal.KeyboardAcceleratorTextOverride = "";
        menu.Items.Add(reveal);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Action("Remove from Shelf", ShelfGlyphs.Close, () => store.Remove(items.Select(i => i.Id).ToList()), subtitle: RemovalSummary(items)));
        return menu;
    }

    /// <summary>Which project these are from, and the way to say otherwise.</summary>
    static MenuFlyoutSubItem? ProjectChoice(IReadOnlyList<ShelfItem> items, ShelfStore store)
    {
        if (items.Count == 0) return null;
        var all = store.Projects.Select(p => p.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        var ids = items.Select(i => i.Id).ToList();
        // The project every one of them is in, or null when they differ or are in none.
        var common = items.Select(i => i.Project).Distinct().Count() == 1 ? items[0].Project : null;
        var none = items.All(i => i.Project is null);

        MenuFlyoutItemBase Pick(string name) => Choice(name, name == common, () => store.Move(ids, name));

        // Those already on the shelf are the likely ones, so they come first.
        var near = store.Items.ProjectCounts().Select(c => c.Name).ToList();
        var others = all.Where(n => !near.Contains(n)).Select(Pick).ToList();
        var entries = near.Select(Pick).ToList();
        if (near.Count == 0) entries = others;
        else if (others.Count != 0)
        {
            var other = new MenuFlyoutSubItem { Text = "Other" };
            foreach (var entry in others) other.Items.Add(entry);
            entries.Add(other);
        }
        var sites = items.Select(i => i.SourceHost?.ToLowerInvariant()).Distinct().ToList();
        var site = sites.Count == 1 && sites[0] is string host && !Project.IsLocal(host) ? host : null;
        entries.Add(new MenuFlyoutSeparator());
        entries.Add(Action("New Project…", "", () => NewProject(ids, site, store)));
        entries.Add(Choice("No Project", none, () => store.Move(ids, null)));
        if (common is not null && site is not null)
        {
            var given = store.Sites.GetValueOrDefault(site) == common;
            entries.Add(new MenuFlyoutSeparator());
            entries.Add(Choice($"Always for {site}", given, () => store.AlwaysPlace(site, given ? null : common)));
        }
        var parent = new MenuFlyoutSubItem { Text = common is null ? "Project" : $"Project: {common}", Icon = new FontIcon { Glyph = ShelfGlyphs.Folder, FontFamily = Ui.Icons } };
        foreach (var entry in entries) parent.Items.Add(entry);
        return parent;
    }

    /// <summary>
    /// Asks for a name and puts the items under it, with no folder needed. One that is already a
    /// project's is that project.
    /// </summary>
    static void NewProject(IReadOnlyList<Guid> ids, string? site, ShelfStore store)
    {
        AskWindow.Show("New Project", "Name", "Create", site is null ? null : $"Always for {site}", (typed, always) =>
        {
            typed = typed.Trim();
            if (typed.Length == 0) return;
            var name = store.Projects.Select(p => p.Name).FirstOrDefault(n => string.Equals(n, typed, StringComparison.CurrentCultureIgnoreCase)) ?? typed;
            store.Move(ids, name);
            if (site is not null && always) store.AlwaysPlace(site, name);
        });
    }

    /// <summary>The choice to hide, in every capture from where this one came, as it is taken.</summary>
    static MenuFlyoutSubItem HideAlways(HideRule.Sources source, string name, ShelfItem item, ShelfStore store)
    {
        var on = store.HideRules.FirstOrDefault(r => r.Source == source).Levels;
        var parent = new MenuFlyoutSubItem { Text = $"Always Hide on {name}", Icon = new FontIcon { Glyph = ShelfGlyphs.EyeHidden, FontFamily = Ui.Icons } };
        // One this PC cannot find is offered only to switch it off.
        foreach (var level in PrivacyLevels.Each.Where(l => PrivateDetails.CanFind(l) || on.Contains(l)))
        {
            var enabled = on.Contains(level);
            parent.Items.Add(Choice(Title(level), enabled, () => store.SetRule(level, !enabled, source, name, item.Id)));
        }
        return parent;
    }

    // MARK: Files

    public static void Launch(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// <summary>Opens Explorer with the files selected, one window for each folder.</summary>
    public static void ShowInExplorer(IEnumerable<string> paths)
    {
        foreach (var folder in paths.GroupBy(p => Path.GetDirectoryName(p) ?? ""))
        {
            var files = folder.ToList();
            if (!Select(folder.Key, files) && files.Count > 0)
                Launch(Directory.Exists(folder.Key) ? folder.Key : files[0]);
        }
    }

    static bool Select(string folder, List<string> files)
    {
        var items = new List<IntPtr>();
        var parent = IntPtr.Zero;
        try
        {
            if (SHParseDisplayName(folder, IntPtr.Zero, out parent, 0, out _) != 0) return false;
            foreach (var file in files)
            {
                if (SHParseDisplayName(file, IntPtr.Zero, out var absolute, 0, out _) != 0) continue;
                // The shell wants each file's id relative to its folder: the last piece of its full one.
                items.Add(absolute);
            }
            if (items.Count == 0) return false;
            var relative = items.Select(ILFindLastID).ToArray();
            return SHOpenFolderAndSelectItems(parent, (uint)relative.Length, relative, 0) == 0;
        }
        finally
        {
            foreach (var item in items) Marshal.FreeCoTaskMem(item);
            if (parent != IntPtr.Zero) Marshal.FreeCoTaskMem(parent);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl, uint attributes, out uint outAttributes);
    [DllImport("shell32.dll")]
    static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr[] items, uint flags);
    [DllImport("shell32.dll")]
    static extern IntPtr ILFindLastID(IntPtr pidl);
}
