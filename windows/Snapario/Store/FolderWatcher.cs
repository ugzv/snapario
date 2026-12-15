using Microsoft.UI.Dispatching;
using Snapario.Platform;

namespace Snapario.Store;

/// <summary>Reports files that appear in one folder, on the UI thread, once they are complete.</summary>
sealed class FolderWatcher : IDisposable
{
    readonly FileSystemWatcher watcher;
    readonly Func<string, bool> accepts;
    readonly Action<string> onNew;
    readonly DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
    readonly HashSet<string> reported = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Browsers write a download under these extensions, then rename it when it is complete.</summary>
    static readonly HashSet<string> partialExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".crdownload", ".download", ".part", ".partial", ".tmp", ".opdownload" };

    FolderWatcher(string folder, Func<string, bool> accepts, Action<string> onNew)
    {
        this.accepts = accepts;
        this.onNew = onNew;
        watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
        watcher.Created += (_, e) => Arrived(e.FullPath);
        watcher.Renamed += (_, e) => Arrived(e.FullPath);
        watcher.EnableRaisingEvents = true;
    }

    /// <summary>Null when the folder is missing or can't be watched.</summary>
    public static FolderWatcher? Watch(string? folder, Action<string> onNew, Func<string, bool>? accepts = null)
    {
        if (folder is null || !Directory.Exists(folder)) return null;
        try { return new FolderWatcher(folder, accepts ?? (_ => true), onNew); }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    void Arrived(string path)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith('.') || name.StartsWith('~') || partialExtensions.Contains(Path.GetExtension(path))) return;
        // Wait until the program writing it lets go, so nothing reads half a file.
        _ = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 40; attempt++)
            {
                await Task.Delay(250);
                if (!File.Exists(path)) return;
                try
                {
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                    break;
                }
                catch (IOException) { }
            }
            queue.TryEnqueue(() =>
            {
                if (File.Exists(path) && reported.Add(path) && accepts(path)) onNew(path);
            });
        });
    }

    public void Dispose() => watcher.Dispose();

    /// <summary>
    /// Where Windows itself saves screenshots: Print Screen with the Windows key, and the Snipping
    /// Tool. Made when it is missing, as on a new PC before its first screenshot: Windows makes it
    /// then, and a folder that appears after Snapario started would go unwatched.
    /// </summary>
    public static string ScreenshotsFolder
    {
        get
        {
            var folder = Native.KnownFolder(Native.Screenshots)
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            try { Directory.CreateDirectory(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return folder;
        }
    }

    public static string? DownloadsFolder => Native.KnownFolder(Native.Downloads);
}
