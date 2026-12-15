namespace Snapario.Core;

/// <summary>Making items out of what arrives: captures, recordings, files and drops.</summary>
public sealed partial class ShelfStore
{
    /// <summary>
    /// Saves a capture taken with Snapario's own shortcut, puts it on the clipboard, and adds it
    /// to the shelf. Returns the new item's id, or null if the file could not be written.
    ///
    /// <paramref name="window"/> is what the picture shows, as far as is known. With
    /// <paramref name="hold"/> it is not copied until it has been checked. Marks drawn while
    /// capturing do not close the set, since more captures for the same message may follow.
    /// </summary>
    public Guid? AddCapture(ShelfCapture capture, ShelfWindow? window, bool hold)
    {
        var image = capture.Image;
        var marks = capture.Marks ?? [];
        var title = ShelfItem.CaptureTitle(window?.Title, null, window?.AppName);
        // The Mac marks the file as Retina by a point size below its pixel size. A PNG written
        // here carries none: the capture's own scale stays with the item's area.
        if (disk.Keep(image.Encoded(ImageFormat.Png), image.Width, image.Height, title is null ? null : Naming.FileName(title)) is not ShelfItem item)
            return null;
        item.SourceApp = window?.AppName;
        item.SourceBundleID = window?.AppId;
        item.Title = title;
        item.CapturedArea = new Area(capture.Area);
        item.CapturedWindow = capture.WindowID;
        item.Frame = Styles.FrameFor(capture);
        item.Markers = marks.Length == 0 ? null : marks;
        item.SetID = capture.Batch;

        if (capture.Batch is not null)
        {
            // A batch goes to the shelf together. Do not overwrite the clipboard once per item,
            // including when a deferred privacy check finishes.
            if (hold) item.AwaitingCheck = true;
        }
        else if (hold)
        {
            // Nothing is copied until it has been checked, and what was copied before must not
            // be pasted in its place.
            item.AwaitingCheck = true;
            platform.Board.Clear();
        }
        else if (marks.Length != 0)
        {
            // Only the marked picture will do, so the clipboard waits empty until it is drawn.
            platform.Board.Clear();
            awaitingClipboard[item.Id] = marks.Length == 1 ? "Copied with 1 mark." : $"Copied with {marks.Length} marks.";
        }
        else
        {
            // The plain picture goes on the clipboard at once, so a paste never waits. It is
            // swapped for the dressed-up one as soon as that is made (see ExportMade).
            PutOnClipboard(item, item.Url);
        }

        unread.Add(item.Id);
        Add(item);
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
            platform.Board.Clear();
            platform.Board.SetFiles([recording.File]);
            Show("Recording saved and copied.");
        }
        else
        {
            Show("Recording saved. A privacy rule blocked automatic copying.");
        }
        unread.Add(item.Id);
        Add(item);
        return item.Id;
    }

    /// <summary>Says that a recording came to nothing.</summary>
    public void ReportLostRecording() => Show("Couldn’t save the recording.");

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

    /// <summary>Adds a file from a watched folder or a drop.</summary>
    public void AddFile(string path, ShelfItem.Sources source)
    {
        var extension = Path.GetExtension(path);
        var kind = ImageTypes.Contains(extension) ? ShelfItem.Kinds.Image
            : VideoTypes.Contains(extension) ? ShelfItem.Kinds.Video : ShelfItem.Kinds.File;
        if (source == ShelfItem.Sources.ScreenshotFolder && kind == ShelfItem.Kinds.File) return;
        var item = new ShelfItem(path, kind, source, DateTimeOffset.Now);
        if (source.IsCapture())
        {
            // The app in front, which for a capture is the app that was captured.
            var app = platform.Front.Current();
            item.SourceApp = app?.Name;
            item.SourceBundleID = app?.Id;
        }
        else
        {
            item.SourceHost = DownloadHost(path);
        }
        if (kind == ShelfItem.Kinds.Image && Upright.PixelSize(path) is var (width, height))
        {
            item.PixelWidth = width;
            item.PixelHeight = height;
        }
        Add(item);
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
