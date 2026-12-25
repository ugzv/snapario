using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Platform;

namespace Snapario.Store;

/// <summary>Reports files that appear in one folder, on the UI thread, once they are complete.</summary>
sealed class FolderWatcher : IDisposable
{
    readonly string folder;
    readonly FileSystemWatcher watcher;
    readonly Action<string> onNew;
    readonly Action<string, string> onRename;
    readonly Arrivals arrivals;
    readonly DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
    readonly Lock gate = new();
    // What happened since the last look. Only used inside the gate.
    readonly Dictionary<string, string> renames = new(StringComparer.OrdinalIgnoreCase);
    bool changed, looking;
    volatile bool disposed;

    FolderWatcher(string folder, Action<string> onNew, Action<string, string> onRename)
    {
        this.folder = folder;
        this.onNew = onNew;
        this.onRename = onRename;
        watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
        watcher.Created += (_, _) => Changed();
        watcher.Deleted += (_, _) => Changed();
        watcher.Renamed += (_, e) => Changed(e.OldName, e.Name);
        // Too much at once for Windows to list: the next look sees it all the same.
        watcher.Error += (_, _) => Changed();
        arrivals = new Arrivals(Names());
        watcher.EnableRaisingEvents = true;
    }

    /// <summary>Null when the folder is missing or can't be watched.</summary>
    public static FolderWatcher? Watch(string? folder, Action<string> onNew, Action<string, string> onRename)
    {
        if (folder is null || !Directory.Exists(folder)) return null;
        try { return new FolderWatcher(folder, onNew, onRename); }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    IEnumerable<string> Names() => Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)).ToList();

    void Changed(string? from = null, string? to = null)
    {
        lock (gate)
        {
            // A file renamed twice in a row went from its first name to its last.
            if (from is not null && to is not null) renames[to] = renames.Remove(from, out var first) ? first : from;
            changed = true;
            if (looking) return;
            looking = true;
        }
        _ = Task.Run(LookUntilQuiet);
    }

    async Task LookUntilQuiet()
    {
        var wait = TimeSpan.FromSeconds(0.25);
        while (!disposed)
        {
            // Also lets a program that swaps two files finish.
            await Task.Delay(wait).ConfigureAwait(false);
            Dictionary<string, string>? moves = null;
            lock (gate)
            {
                if (changed) moves = new(renames, renames.Comparer);
                renames.Clear();
                changed = false;
            }
            try
            {
                if (moves is not null)
                    foreach (var (from, to) in arrivals.Update(Names(), moves, DateTimeOffset.Now))
                        Tell(() => onRename(Path.Combine(folder, from), Path.Combine(folder, to)));
                foreach (var name in arrivals.Complete(DateTimeOffset.Now, Look, IsOpen))
                    Tell(() => onNew(Path.Combine(folder, name)));
            }
            // The folder is away for now, such as on a drive that was taken out.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            lock (gate)
            {
                var next = arrivals.NextLook(DateTimeOffset.Now);
                if (next is null && !changed)
                {
                    looking = false;
                    return;
                }
                wait = next ?? TimeSpan.FromSeconds(0.25);
            }
        }
    }

    void Tell(Action news) => queue.TryEnqueue(() => { if (!disposed) news(); });

    Arrivals.Look? Look(string name)
    {
        var file = new FileInfo(Path.Combine(folder, name));
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
    }

    /// <summary>True while the program writing it has not let go, or a virus scanner holds it.</summary>
    bool IsOpen(string name)
    {
        try
        {
            using (File.Open(Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.Read)) { }
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    public void Dispose()
    {
        disposed = true;
        watcher.Dispose();
    }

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
