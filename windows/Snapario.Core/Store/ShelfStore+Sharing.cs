using System.Globalization;

namespace Snapario.Core;

/// <summary>Handing items to other apps: by drag, by the clipboard, and as text.</summary>
public sealed partial class ShelfStore
{
    /// <summary>
    /// The file to give another app for this item: the dressed-up picture when there is one.
    /// Null when something on it is hidden and the covered picture could not be made.
    /// </summary>
    public string? FileFor(ShelfItem item) => Item(item.Id) is ShelfItem current ? Exports.FileFor(current) : null;

    /// <summary>Wait only for the pictures being shared. Another edit can replace a render while we wait.</summary>
    public async Task WaitForExports(IReadOnlyList<ShelfItem> picked)
    {
        foreach (var requested in picked)
            if (Item(requested.Id) is ShelfItem item && item.AwaitingCheck != true && Exports.Lacks(item))
                RefreshExport(item.Id);
        while (true)
        {
            var pending = picked.Select(i => Item(i.Id) is ShelfItem item ? Exports.Pending(item) : null)
                .FirstOrDefault(t => t is not null);
            if (pending is null) return;
            try { await pending; }
            catch { return; } // FileFor refuses unfinished pictures.
        }
    }

    int lastCopy;

    /// <summary>Puts the files on the clipboard, the non-drag way to use a set.</summary>
    public void Copy(IReadOnlyList<ShelfItem> picked) => ui.Track(CopyAsync(picked, ++lastCopy));

    async Task CopyAsync(IReadOnlyList<ShelfItem> picked, int request)
    {
        var revision = Clipboard.Revision;
        var held = Clipboard.Holds && !Clipboard.ForAgent ? Clipboard.Item : null;
        await WaitForExports(picked);
        // A new copy takes priority. Finishing the capture already on the clipboard is the same copy.
        var refreshed = held is not null && held == Clipboard.Item && Clipboard.Holds && !Clipboard.ForAgent;
        if (request != lastCopy || (Clipboard.Revision != revision && !refreshed)) return;
        var files = picked.Select(i => (i.Id, File: FileFor(i))).Where(f => f.File is not null).ToList();
        if (files.Count == 0)
        {
            Show("Not ready yet. Try again in a moment.");
            return;
        }
        if (files.Count < picked.Count) Show($"Copied {files.Count} of {picked.Count}. The rest aren’t ready yet.");
        var ids = picked.Select(i => i.Id).ToHashSet();
        if (picked.Count == 1 && Item(files[0].Id) is ShelfItem one && 
            (Exports.HasExport(one.Id) || Path.GetExtension(files[0].File!).Equals(".png", StringComparison.OrdinalIgnoreCase)))
        {
            // Says so on the picture itself, and goes in as a picture where files are not taken.
            if (!PutOnClipboard(one, files[0].File!)) return;
        }
        else if (!platform.Board.SetFiles(files.Select(f => f.File!).ToList()))
        {
            Show("The clipboard is busy. Try copying again.");
            return;
        }
        Selected = selected.Where(id => !ids.Contains(id)).ToList();
        MarkUsed(files.Select(f => f.Id).ToList());
        if (picked.Count > 1 && files.Count == picked.Count) Show($"{files.Count} copied.");
    }

    /// <summary>
    /// Call after items were dropped into another app, <paramref name="app"/> by its program's file
    /// name. Marks them used, and when they carry notes, puts the notes on the clipboard so one
    /// paste adds them next to the pictures.
    /// </summary>
    public void DidDragOut(IReadOnlyList<ShelfItem> picked, string? app = null)
    {
        var current = picked.Select(i => Item(i.Id)).Where(i => i is not null).Select(i => i!.Value).ToList();
        if (current.Any(i => (i.Markers ?? []).Any(m => m.Note.Length != 0)))
        {
            Show(platform.Board.SetText(Details(current))
                ? "Press Ctrl+V to add your notes as text." : "The clipboard is busy. Notes weren’t copied.");
        }
        MarkUsed(picked.Select(i => i.Id).ToList(), app: app);
    }

    public void CopyDetails(IReadOnlyList<ShelfItem> picked)
    {
        Show(platform.Board.SetText(Details(picked)) ? "Notes and source copied." : "The clipboard is busy. Try copying again.");
    }

    /// <summary>
    /// The same information as text, for pasting next to the pictures: what each one shows,
    /// where it came from, and the notes on it. With <paramref name="file"/>, each entry also
    /// names the file to read, for an agent that fetches the shelf itself.
    /// </summary>
    public static string Details(
        IEnumerable<ShelfItem> picked, Func<ShelfItem, IReadOnlyList<KeyFrame>>? frames = null, Func<ShelfItem, string?>? file = null,
        Func<string, IReadOnlyList<string>>? parts = null)
    {
        return string.Join("\n", picked.Select((item, index) =>
        {
            var lines = new List<string> { $"{index + 1}. " + item.OutgoingTitle };
            if (file is not null)
            {
                var made = file(item);
                lines.Add("   File: " + (made ?? "unavailable for sharing"));
                var split = made is null ? [] : parts?.Invoke(made) ?? [];
                if (split.Count != 0) lines.Add("   A long page, too tall to read in one look. From the top, in parts:");
                for (var part = 0; part < split.Count; part++) lines.Add($"   Part {part + 1} of {split.Count}: {split[part]}");
            }
            // For the agent, which may be working in that very folder.
            if (file is not null && item.Project is string project && !item.KeepsWordsIn
                && project.ToLowerInvariant() != item.SourceHost?.ToLowerInvariant()) lines.Add($"   Project: {project}");
            var number = 0;
            foreach (var frame in frames?.Invoke(item) ?? [])
            {
                number++;
                // Frames written without their times are still told apart by their order.
                lines.Add(frame.Seconds < 0
                    ? $"   Frame {number}: {frame.File}"
                    : $"   Frame at {frame.Seconds.ToString("0.0", CultureInfo.InvariantCulture)} s: {frame.File}");
            }
            var notes = item.Markers ?? [];
            for (var n = 0; n < notes.Length; n++)
                if (SwiftSupport.TrimBlanks(notes[n].Note).Length != 0) lines.Add($"   {(item.ShowsNumbers ? $"({n + 1})" : "-")} {notes[n].Note}");
            return string.Join("\n", lines);
        }));
    }

    /// <summary>Puts the moments of a recording on the clipboard as pictures.</summary>
    public void CopyKeyFrames(Guid id)
    {
        if (Item(id) is not ShelfItem item || item.Kind != ShelfItem.Kinds.Video) return;
        Show("Picking the best moments…");
        ui.Track(KeyFramesAsync(id, item));
    }

    /// <summary>The newest making of key frames. Each waits for the one before. Quitting does not
    /// wait: what is missing is made at the next start.</summary>
    internal Task Framing { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Makes the key frames of a recording in the background, where the agent server reads them. It
    /// cannot make them itself.
    /// </summary>
    void MakeFrames(ShelfItem item)
    {
        if (item.Kind != ShelfItem.Kinds.Video || item.Source != ShelfItem.Sources.Snapario || Directory.Exists(disk.FramesFor(item.Id))) return;
        Framing = MakeFramesAsync(item, Framing);
    }

    async Task MakeFramesAsync(ShelfItem item, Task before)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var made = disk.NewExportFolder(item.Id);
        try
        {
            var frames = await Task.Run(() => platform.Frames.Write(item.Url, made)).ConfigureAwait(false);
            await ui.Switch();
            var folder = disk.FramesFor(item.Id);
            // Moved in whole, so an agent never reads half of them. The recording may have left meanwhile.
            if (frames.Count == 0 || Item(item.Id) is null || Directory.Exists(folder)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
            Directory.Move(made, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { DeleteFolder(made); }
    }

    async Task KeyFramesAsync(Guid id, ShelfItem item)
    {
        await ui.Yield();
        await Framing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        // The ones made when the recording was saved, or else new ones.
        IReadOnlyList<KeyFrame> frames = KeyFrames.Read(disk.FramesFor(id));
        if (frames.Count == 0) frames = await platform.Frames.Write(item.Url, disk.NewExportFolder(id)).ConfigureAwait(false);
        await ui.Switch();
        if (frames.Count == 0)
        {
            Show("Couldn’t get pictures from this video.");
            return;
        }
        if (!platform.Board.SetFiles(frames.Select(f => f.File).ToList()))
        {
            Show("The clipboard is busy. Try copying again.");
            return;
        }
        MarkUsed([id]);
        Show(frames.Count == 1 ? "1 picture copied." : $"{frames.Count} pictures copied.");
    }

    // MARK: The dressed-up pictures

    /// <summary>
    /// Makes the dressed-up pictures these items still lack, ahead of a drag. Each one is a
    /// full-size picture drawn and written out, so only pictures about to be used get one: the
    /// sets in the main list, and a row once the pointer is on it.
    /// </summary>
    public void PrepareExports(IEnumerable<ShelfItem> picked)
    {
        foreach (var item in picked.ToArray())
            if (Exports.Lacks(item)) RefreshExport(item.Id);
    }

    public void PrepareCurrentExports()
    {
        var now = DateTimeOffset.Now;
        PrepareExports(Sets.Where(s => Grouper.IsCurrent(s, now)).SelectMany(s => s.Items));
    }

    /// <summary>Call after an export option changed: every dressed-up picture is now out of date.</summary>
    public void RefreshAllExports()
    {
        foreach (var id in Exports.ForgetAll()) RefreshExport(id);
        PrepareCurrentExports();
    }

    /// <summary>Remakes an item's dressed-up picture after its markers or context changed.</summary>
    public void RefreshExport(Guid id)
    {
        if (Item(id) is not ShelfItem item || item.Kind != ShelfItem.Kinds.Image) return;
        Exports.Remake(item, (made, desktop) =>
        {
            if (desktop is Guid wallpaper && item.DesktopImage is null) Record(id, (ref ShelfItem i) => i.DesktopImage = wallpaper);
            ExportMade(made, id);
            if (restyling != id || made is null) return;
            Restyled = (id, made);
            Touch();
        });
    }

    /// <summary>
    /// The clipboard should hold the picture as it is now: with its notes and context. It is
    /// replaced when the user just noted this picture, or while it still holds this same
    /// capture and nothing else was copied since.
    /// </summary>
    void ExportMade(string? made, Guid id)
    {
        var stillOurs = Clipboard.Item == id && Clipboard.Holds;
        if (Item(id) is not ShelfItem current || current.AwaitingCheck == true) return;
        var asked = TakeCopyRequest(id, out var message);
        var file = Annotator.HasAdditions(current, Exports.Options) ? made : Exports.Plain(current);
        if (awaitingFolder.Remove(id, out var folder)) ui.Track(SaveScreenshot(file is null ? null : Disk.Exact(file), folder));
        if (stillOurs && Clipboard.ForAgent && !asked)
        {
            CopyForAgent(id, refreshing: true);
            return;
        }
        if (file is not null && (asked || stillOurs))
        {
            if (PutOnClipboard(current, file) && message is not null) Show(message);
        }
        else if (made is null && stillOurs && current.KeepsWordsIn)
        {
            // What is on the clipboard still shows what was just hidden.
            Show(platform.Board.Clear() ? "Couldn’t hide private details, so the clipboard was cleared."
                : "The clipboard is busy. What you copied still shows private details.");
        }
        else if (made is null && asked)
        {
            Show("Couldn’t copy the edited picture.");
        }
    }

    // One copy per capture, once its privacy check and first export finish.
    readonly Dictionary<Guid, string> awaitingFolder = [];
    readonly HashSet<string> recentCopies = new(StringComparer.OrdinalIgnoreCase);

    async Task SaveScreenshot(string? file, string folder)
    {
        var tracking = ScreenshotCopies.Periods.Contains(settings.GetInt(SettingKeys.CopyDays)) ? Copies : null;
        var saved = await Task.Run(() => ShelfDisk.SaveCopy(file, folder, tracking, path => ui.Post(() => IgnoreCopy(path))));
        if (saved) return;
        await ui.Switch();
        Show("On the shelf, but not in your folder. Check it in Settings → Capture.");
    }

    // A watcher can report the move after the save returns.
    async void IgnoreCopy(string path)
    {
        recentCopies.Add(path);
        await Task.Delay(TimeSpan.FromSeconds(10));
        await ui.Switch();
        recentCopies.Remove(path);
    }

    // MARK: The clipboard

    /// <summary>
    /// Puts the finished picture on the clipboard, since marking a picture up is nearly always
    /// followed by sending it. Waits for the picture when it is still being made.
    /// </summary>
    public void CopyFinishedPicture(Guid id, string message = "Picture copied.")
    {
        if (Item(id) is not ShelfItem item || item.AwaitingCheck == true) return;
        if (!Annotator.HasAdditions(item, Exports.Options))
        {
            if (Exports.Plain(item) is string file) PutOnClipboard(item, file);
            return;
        }
        awaitingClipboard = (id, Clipboard.Revision, message);
        if (!Exports.IsRemaking(id)) RefreshExport(id);
    }

    /// <summary>
    /// For chat clients that accept a paste instead of an MCP request. A later export refresh
    /// must not accidentally add the presentation layers back.
    /// </summary>
    public void CopyForAgent(Guid id, bool refreshing = false)
    {
        if (Item(id) is not ShelfItem item || !item.IsReadyPicture) return;
        var board = platform.Board;
        // Retire the previous capture before rendering. Its in-flight refresh would otherwise
        // win the race with this explicit clipboard request.
        if (!refreshing) awaitingClipboard = null;
        if (!refreshing || item.KeepsWordsIn) board.Clear();
        var revision = Clipboard.Revision;
        var folder = disk.NewExportFolder(id);
        ui.Track(CopyForAgentAsync(item, id, refreshing, revision, folder));
    }

    async Task CopyForAgentAsync(ShelfItem item, Guid id, bool refreshing, long revision, string folder)
    {
        await ui.Yield();
        var file = await Task.Run(() => Annotator.Export(item, Annotator.Options.Agent, folder)).ConfigureAwait(false);
        await ui.Switch();
        if (revision != Clipboard.Revision || Item(id) is not ShelfItem current || current.Url != item.Url
            || current.AwaitingCheck == true || !current.Covered.SequenceEqual(item.Covered) || current.KeepsWordsIn != item.KeepsWordsIn
            || !(current.Markers ?? []).SequenceEqual(item.Markers ?? []) || file is null)
        {
            DeleteFolder(folder);
            if (!refreshing) Show("Couldn’t copy the picture. Try again.");
            return;
        }
        if (PutOnClipboard(item, file, forAgent: true) && !refreshing) Show("Copied for your agent.");
    }

    /// <summary>Puts an item on the clipboard. A paste of it counts as a use, like a drag.</summary>
    public bool PutOnClipboard(ShelfItem item, string file, bool forAgent = false, byte[]? png = null)
    {
        var id = item.Id;
        // The shelf never comes to the front, so the app in front is the one that pasted.
        if (Clipboard.Put(file, id, forAgent, () => MarkUsed([id], app: platform.Front.Current()?.Id), png, Disk.Exact(file))) return true;
        Show("Couldn’t copy the picture. Try again from the shelf.");
        return false;
    }

    /// <summary>Call before quitting: the system then asks for what is on the clipboard, which is no paste.</summary>
    public void StopWatchingPaste() => Clipboard.StopWatching();
}
