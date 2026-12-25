using Snapario.Core;
using Snapario.Record;
using Snapario.Shelf;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Snapario.Capture;

/// <summary>
/// Puts what Snapario itself captured or recorded on the shelf: the picture flies to its place,
/// the page it shows is filled in once the browser says, and then its project.
/// </summary>
sealed class CaptureIntake(ShelfStore store, ShelfPanel panel)
{
    /// <summary>Puts a picture on the shelf and says which item it became, or null.</summary>
    public async Task<Guid?> Keep(Taken taken)
    {
        var window = taken.Source;
        // A capture that might fall under a hiding rule waits to be copied until that is known.
        var held = store.HideRules.MightCover(window?.AppId, BrowserPage.IsOne(window?.AppId));
        // Off the page before it is saved, which for a whole screen takes long enough to feel.
        var release = taken.Release ?? new Release(new Point(taken.Area.Width, taken.Area.Height));
        // A long picture lifts off the small one beside the page, not off the page itself.
        var from = taken.Longer is { Small: { } small } longer
            ? (Image: small.Resized((int)longer.Place.Width, (int)longer.Place.Height), Area: longer.Place)
            : (taken.Image, taken.Area);
        CaptureFlight? flight = null;
        try { flight = CaptureFlight.Lift(from.Image, taken.Scale, from.Area, release); }
        // The picture counts, not how it gets there.
        catch (Exception e) { CrashLog.Write(e); }
        if (flight is not null && store.Items.Count == 0)
            panel.FirstLift = Task.Delay(TimeSpan.FromSeconds(FlightCard.LiftTime));
        taken.Selection?.Leave(fading: flight is not null);
        if (flight is null && taken.Longer is null) CaptureFlash.Show(taken.Area);
        Guid? saved = null;
        try
        {
            saved = await store.AddCaptureAsync(taken.ToShelf(),
                window is null ? null : new ShelfWindow(window.AppName, window.AppId, window.Title),
                held, Setting.Get<string>(Setting.ScreenshotFolder));
        }
        finally { flight?.Land(saved, store, panel); }
        if (saved is not Guid item)
        {
            store.Show("Couldn’t save the screenshot.");
            return null;
        }
        // The long picture is in. The short one it grew from has had its day.
        if (taken.Longer?.Replaces is { } shorter) _ = Replace(shorter);
        _ = Settle(item, window, held, automaticCopy: taken.Batch is null, taken.Correction, WorkingFoldersOf(window));
        return item;
    }

    async Task Replace(Task<Guid?> shorter)
    {
        if (await shorter is Guid old) store.Remove([old], forGood: true);
    }

    /// <summary>Adds a finished recording, its first picture flying into the shelf as a capture does.</summary>
    public void Keep(Recording recording)
    {
        var folders = WorkingFoldersOf(recording.Window);
        var adding = Add(recording);
        Adding = adding;
        _ = Place();

        async Task Place()
        {
            var id = await adding;
            await ReadPage(recording.Window, id);
            await store.PlaceCaptured(id, recording.Window?.Title, await folders);
        }
    }

    /// <summary>Done once the last recording is on the shelf's list. Quitting before that would leave
    /// the file without its app, and so without its privacy rules.</summary>
    public Task Adding { get; private set; } = Task.CompletedTask;

    async Task<Guid> Add(Recording recording)
    {
        // A slow video decoder must not hold up the saved file or block the next capture.
        var preview = Task.Run(() => FirstFrame(recording.File.File));
        var first = await Task.WhenAny(preview, Task.Delay(500)) == preview ? await preview : null;
        panel.JustCaptured = recording.Area;
        var flight = first is null ? null : CaptureFlight.Lift(first, first.Width / recording.Area.Width, recording.Area);
        var id = store.AddRecording(recording.File);
        flight?.Land(id, store, panel);
        return id;
    }

    /// <summary>
    /// What a capture is waiting for: the page it shows, then the check that lets it be copied,
    /// what the pick taught, and the project it belongs to.
    /// </summary>
    async Task Settle(Guid id, CapturedWindow? window, bool held, bool automaticCopy, PickHistory.Choice? correction, Task<List<string?>> folders)
    {
        try { await ReadPage(window, id); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        // Now that the site is known, or cannot be.
        if (held) store.Release(id, copy: automaticCopy);
        if (correction is { } choice && store.Item(id) is { } item) SelectionLearning.Learn(choice, item);
        await store.PlaceCaptured(id, window?.Title, await folders);
    }

    /// <summary>Asked at once, and off the UI thread, where the picture is in flight.</summary>
    static Task<List<string?>> WorkingFoldersOf(CapturedWindow? window) =>
        Task.Run(() => window is not null && WindowProbe.StillOpen(window.Handle, window.ProcessId) ? WorkingFolders.Of(window) : []);

    /// <summary>Fills in the page a browser's window showed. Only the front window's can be asked for.</summary>
    async Task ReadPage(CapturedWindow? window, Guid id)
    {
        if (window is not { IsFrontWindow: true, AppId: string browser } || !BrowserPage.IsOne(browser) || !WindowProbe.SamePage(window)) return;
        var page = await BrowserPage.Page(window.Handle, browser, includeTitle: true);
        if (page is not { } read || read.Url.SiteName() is not string site || !WindowProbe.SamePage(window)) return;
        var (url, title) = read;
        store.Update(id, (ref ShelfItem item) =>
        {
            item.SourceHost = site;
            item.PageURL = url.AbsoluteUri;
            if (ShelfItem.CaptureTitle(window.Title, title, window.AppName) is string named) item.Title = named;
        });
        Favicons.Shared.Load(site, browser);
    }

    /// <summary>The first picture of a video, or null when it cannot be read.</summary>
    static async Task<PixelImage?> FirstFrame(string file)
    {
        try
        {
            var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
            var composition = new MediaComposition();
            composition.Clips.Add(clip);
            var size = clip.GetVideoEncodingProperties();
            using var stream = await composition.GetThumbnailAsync(TimeSpan.Zero, (int)size.Width, (int)size.Height, VideoFramePrecision.NearestFrame);
            var bytes = new byte[stream.Size];
            using var reader = new DataReader(stream);
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(bytes);
            return PixelImage.Decode(bytes);
        }
        catch (Exception) { return null; }
    }
}
