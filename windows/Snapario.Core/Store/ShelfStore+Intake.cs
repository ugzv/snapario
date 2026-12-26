namespace Snapario.Core;

/// <summary>Making items out of what arrives: captures, recordings, files and drops.</summary>
public sealed partial class ShelfStore
{
    Task lastSave = Task.CompletedTask;

    /// <summary>
    /// Saves a capture taken with Snapario's own shortcut, puts it on the clipboard, and adds it
    /// to the shelf. Returns the new item's id, or null if the file could not be written.
    ///
    /// <paramref name="window"/> is what the picture shows, as far as is known. With
    /// <paramref name="hold"/> it is not copied until it has been checked. Marks drawn while
    /// capturing do not close the set, since more captures for the same message may follow.
    /// </summary>
    public Task<Guid?> AddCaptureAsync(ShelfCapture capture, ShelfWindow? window, bool hold, string? screenshotFolder = null)
    {
        var marks = capture.Marks ?? [];
        // The last shot may still be encoding. Keep click order, and let a later copy win.
        var busy = capture.Batch is null && !platform.Board.Clear();
        var saving = SaveCapture(capture, window, hold, marks, lastSave, busy ? null : Clipboard.Revision, screenshotFolder);
        lastSave = ui.Track(saving);
        return saving;
    }

    async Task<Guid?> SaveCapture(ShelfCapture capture, ShelfWindow? window, bool hold, Marker[] marks,
        Task previous, long? revision, string? screenshotFolder)
    {
        await ui.Yield();
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var image = capture.Image;
        var title = ShelfItem.CaptureTitle(window?.Title, null, window?.AppName);
        var (png, saved) = await Task.Run(() =>
        {
            var bytes = capture.Png ?? image.CapturePng();
            return (bytes, disk.Keep(bytes, image.Width, image.Height, title is null ? null : Naming.FileName(title)));
        });
        await ui.Switch();
        // The Mac marks the file as Retina by a point size below its pixel size. A PNG written
        // here carries none: the capture's own scale stays with the item's area.
        if (saved is not ShelfItem item) return null;
        item.SourceApp = window?.AppName;
        item.SourceBundleID = window?.AppId;
        item.Title = title;
        item.CapturedArea = new Area(capture.Area);
        item.CapturedWindow = capture.WindowID;
        item.Frame = Styles.FrameFor(capture);
        item.Markers = marks.Length == 0 ? null : marks;
        item.Numbering = capture.Numbering;
        var hidden = capture.Hidden?.Length ?? 0;
        item.Hidden = hidden == 0 ? null : capture.Hidden;
        item.SetID = capture.Batch;

        if (hold)
        {
            item.AwaitingCheck = true;
            if (capture.Batch is null && revision is long pending && Clipboard.Revision == pending)
                awaitingClipboard = (item.Id, pending, null);
        }
        else if (capture.Batch is null && revision is long ready && Clipboard.Revision == ready)
        {
            // Only the finished picture will do where it was marked or parts of it were hidden, so
            // the clipboard waits empty until it is drawn. Otherwise paste can use the plain
            // picture until the dressed-up one replaces it (see ExportMade).
            if (marks.Length == 0 && hidden == 0) PutOnClipboard(item, item.Url, png: png);
            else awaitingClipboard = (item.Id, ready,
                marks.Length == 0 ? $"Copied with {(hidden == 1 ? "1 part" : $"{hidden} parts")} hidden."
                : marks.Length == 1 ? "Copied with 1 mark." : $"Copied with {marks.Length} marks.");
        }

        unread.Add(item.Id);
        if (!string.IsNullOrEmpty(screenshotFolder)) awaitingFolder[item.Id] = screenshotFolder;
        Add(item);
        if (revision is null) Show("On the shelf, but not copied. The clipboard is busy.");
        return item.Id;
    }

    /// <summary>Adds a recording to the shelf and copies its file. Returns the new item's id.</summary>
    public Guid AddRecording(ShelfRecording recording)
    {
        var item = new ShelfItem(
            recording.File, ShelfItem.Kinds.Video, ShelfItem.Sources.Snapario, DateTimeOffset.Now,
            sourceApp: recording.Window?.AppName, pixelWidth: (int)recording.Size.Width, pixelHeight: (int)recording.Size.Height,
            ownsFile: true)
        {
            SourceBundleID = recording.Window?.AppId,
            Title = ShelfItem.CaptureTitle(recording.Window?.Title, null, recording.Window?.AppName),
            Duration = recording.Seconds,
        };
        // A recording cannot be covered, so one a rule applies to is not copied by itself.
        if (!rules.MightCover(item.SourceBundleID, Browser.IsOne(item.SourceBundleID)))
        {
            item.Url = disk.Rename(recording.File, item.Title is string title ? Naming.FileName(title) : null);
            Show(platform.Board.SetFiles([item.Url]) ? "Video saved and copied."
                : "Video saved, not copied. The clipboard is busy.");
        }
        else
        {
            Show("Video saved, not copied. You always hide private details there.");
        }
        unread.Add(item.Id);
        Add(item);
        return item.Id;
    }

    /// <summary>Says that a recording came to nothing.</summary>
    public void ReportLostRecording() => Show("Couldn’t save the video.");

    /// <summary>
    /// Brings back recordings in the captures folder that the list has no record of, from a save
    /// that was cut off. Only recordings: a picture is on the list the moment it is taken, and
    /// brought back without its record it would have nothing hidden.
    /// </summary>
    public void RecoverRecordings()
    {
        var known = items.Select(i => PathText.Name(i.Url)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] files;
        try { files = Directory.Exists(disk.Captures) ? Directory.GetFiles(disk.Captures, "*.mp4") : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith('.') || known.Contains(name)) continue;
            ui.Track(RecoverAsync(file));
        }
    }

    async Task RecoverAsync(string file)
    {
        await ui.Yield();
        // A file that was never finished cannot be measured, and stays where it is.
        var found = await platform.Recordings.Measure(file).ConfigureAwait(false);
        await ui.Switch();
        if (found is not var (size, seconds)) return;
        DateTimeOffset made;
        try { made = File.GetCreationTime(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { made = DateTimeOffset.Now; }
        var item = new ShelfItem(
            file, ShelfItem.Kinds.Video, ShelfItem.Sources.Snapario, made,
            pixelWidth: (int)size.Width, pixelHeight: (int)size.Height, ownsFile: true)
        {
            Duration = seconds,
        };
        Add(item);
    }

    static readonly HashSet<string> ImageTypes = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".heif", ".avif", ".ico" };

    static readonly HashSet<string> VideoTypes = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mov", ".m4v", ".webm", ".mkv", ".avi", ".wmv" };

    Task lastFile = Task.CompletedTask;

    /// <summary>Adds a file from a watched folder or a drop. With <paramref name="owns"/> it is a copy Snapario made.</summary>
    public void AddFile(string path, ShelfItem.Sources source, bool owns = false)
    {
        if (source != ShelfItem.Sources.Dropped && recentCopies.Contains(path)) return;
        var extension = Path.GetExtension(path);
        var kind = ImageTypes.Contains(extension) ? ShelfItem.Kinds.Image
            : VideoTypes.Contains(extension) ? ShelfItem.Kinds.Video : ShelfItem.Kinds.File;
        if (source == ShelfItem.Sources.ScreenshotFolder && kind == ShelfItem.Kinds.File) return;
        var item = new ShelfItem(path, kind, source, DateTimeOffset.Now, ownsFile: owns);
        if (source.IsCapture())
        {
            // The app in front, which for a capture is the app that was captured.
            var app = platform.Front.Current();
            item.SourceApp = app?.Name;
            item.SourceBundleID = app?.Id;
        }
        lastFile = ui.Track(ReadAndAdd(item, lastFile));
    }

    /// <summary>Reads the file off the store's thread, since its drive may be slow. Each waits for the one before, to keep their order.</summary>
    async Task ReadAndAdd(ShelfItem item, Task previous)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var (host, size) = await Task.Run(() => (
            item.Source.IsCapture() ? null : DownloadHost(item.Url),
            item.Kind == ShelfItem.Kinds.Image ? Upright.PixelSize(item.Url) : null)).ConfigureAwait(false);
        await ui.Switch();
        item.SourceHost = host;
        if (size is var (width, height)) (item.PixelWidth, item.PixelHeight) = (width, height);
        // A file deleted and downloaded again takes the place of the one that may still be listed.
        if (item.Source != ShelfItem.Sources.Dropped
            && items.Where(i => PathText.Same(i.Url, item.Url) && !i.OwnsFile && i.Pinned != true).Select(i => i.Id).ToList() is { Count: > 0 } old)
            Remove(old);
        Add(item);
    }

    /// <summary>Keeps an item with its file when that got another name in its folder.</summary>
    public void FileRenamed(string from, string to)
    {
        foreach (var item in items.Where(i => !i.OwnsFile && PathText.Same(i.Url, from)).ToList())
            Update(item.Id, (ref ShelfItem i) => i.Url = to);
    }

    /// <summary>Reads the address Windows records on a downloaded file, in the stream browsers add to it.</summary>
    static string? DownloadHost(string path)
    {
        string text;
        try { text = File.ReadAllText(path + ":Zone.Identifier"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
        return DownloadHostIn(text);
    }

    /// <summary>The site named by the download's address, or else by the page that linked to it.</summary>
    internal static string? DownloadHostIn(string zoneIdentifier)
    {
        foreach (var key in new[] { "HostUrl=", "ReferrerUrl=" })
        {
            foreach (var line in zoneIdentifier.Split('\n'))
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(key, StringComparison.OrdinalIgnoreCase)) continue;
                if (Uri.TryCreate(trimmed[key.Length..], UriKind.Absolute, out var address) && address.SiteName() is string site) return site;
            }
        }
        return null;
    }
}
