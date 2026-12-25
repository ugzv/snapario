using System.Runtime.InteropServices;
using Snapario.Capture;
using Snapario.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;
using static Snapario.Platform.Native;

namespace Snapario.Services;

/// <summary>The services the shelf store asks of Windows.</summary>
static class StoreServices
{
    public static StorePlatform Make() => new()
    {
        Board = new Board(),
        Trash = new RecycleBin(),
        Front = new Front(),
        Recordings = new RecordingFiles(),
        Wallpaper = new Wallpaper(),
        Frames = new VideoFrames(),
        LocalServers = new LocalServer(),
    };
}

/// <summary>The app's settings.json, as the store reads it.</summary>
sealed class StoreSettings : ISettings
{
    public bool On(string name) => Setting.On(name);
    public string[]? GetStrings(string name) => Setting.Get<string[]>(name);
    public void SetStrings(string name, string[]? value) => Setting.Set(name, value);
    public int GetInt(string name) => Setting.Get<int>(name);
    public void SetInt(string name, int value) => Setting.Set(name, value);
}

/// <summary>
/// The clipboard. Files go on it the way the Explorer copies them, with the picture beside them for
/// apps that take only pictures. Snapario's own copies carry a mark, so its watcher skips them.
/// </summary>
sealed class Board : IBoard
{
    public const string OwnFormat = "Snapario.Own";

    public long ChangeCount => GetClipboardSequenceNumber();

    public bool Clear()
    {
        try { Clipboard.Clear(); return true; }
        catch (COMException) { return false; }
    }

    public bool SetText(string text)
    {
        var package = Package();
        package.SetText(text);
        return Put(package, history: true);
    }

    public bool SetFiles(IReadOnlyList<string> files)
    {
        var package = Package();
        OfferFiles(package, files);
        return Put(package, history: true);
    }

    static DataPackage Picture(IReadOnlyList<string> files, byte[] png)
    {
        var package = Package();
        OfferFiles(package, files);
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(Stream(png)));
        return package;
    }

    // Load the Windows file and bitmap providers while idle. The first call can
    // take several frames. This package never goes on the clipboard.
    public static void Prepare()
    {
        try { _ = Picture([], []); }
        catch (COMException) { }
    }

    public long SetPicture(string file, byte[] png)
    {
        // Quit flushes outstanding offers. Flushing here would block on all their providers.
        return Put(Picture([file], png), history: true) ? ChangeCount : -1;
    }

    public long SetHeldPicture(string file, Func<byte[]?> provide)
    {
        var package = Package();
        OfferFiles(package, [file]);
        // Drawn only when an app asks for it, which can be on any thread.
        package.SetDataProvider(StandardDataFormats.Bitmap, request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                if (provide() is byte[] png) request.SetData(RandomAccessStreamReference.CreateFromStream(Stream(png)));
            }
            finally { deferral.Complete(); }
        });
        // Not flushed: a flush asks for every format at once, which would look like a paste. The
        // app flushes it as it quits, so the picture outlives it.
        return Put(package, history: false) ? ChangeCount : -1;
    }

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    static bool Held(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    // Ctrl, or Shift and Insert.
    public bool PasteKeyHeld => Held(0x11) || Held(0x10) && Held(0x2D);

    static DataPackage Package()
    {
        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        package.SetData(OwnFormat, Stream([1]));
        return package;
    }

    static bool Put(DataPackage package, bool history)
    {
        try
        {
            return Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = history, IsRoamable = false });
        }
        catch (COMException) { return false; }
    }

    // Resolving a path can wait on a cloud drive. Publish the formats at once, then resolve
    // the files only if an app actually asks to paste them.
    static void OfferFiles(DataPackage package, IReadOnlyList<string> files)
    {
        package.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var items = new List<IStorageItem>(files.Count);
                foreach (var file in files)
                    items.Add(await StorageFile.GetFileFromPathAsync(file).AsTask().ConfigureAwait(false));
                request.SetData(items);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException)
            {
                Trail.Note($"[clipboard] Could not supply files: {e.HResult}");
            }
            finally { deferral.Complete(); }
        });
    }

    static IRandomAccessStream Stream(byte[] bytes) => new MemoryStream(bytes, writable: false).AsRandomAccessStream();
}

/// <summary>Sends files to the Recycle Bin without asking, as the Mac moves them to the Trash.</summary>
sealed class RecycleBin : ITrash
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    const uint FO_DELETE = 3;
    const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    public void MoveToTrash(string path) => MoveToTrash([path]);

    public void MoveToTrash(IReadOnlyList<string> paths)
    {
        var found = paths.Where(File.Exists).Select(p => (Path: p, Written: File.GetLastWriteTimeUtc(p))).ToList();
        if (found.Count == 0) return;
        Delete(string.Join('\0', found.Select(f => f.Path)), 0);
        // One that is open somewhere can stop the rest, so those left go one by one. A file written
        // since is a new capture that took a freed name.
        foreach (var (path, written) in found)
            if (File.GetLastWriteTimeUtc(path) == written) Recycle(path, 0);
    }

    // Keep copies on network and removable drives. Ask if Windows would bypass the bin.
    public static bool RecycleCopy(string path)
    {
        const ushort FOF_WANTNUKEWARNING = 0x4000, FOF_NO_CONNECTED_ELEMENTS = 0x2000;
        try
        {
            return Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") && File.Exists(path)
                && new DriveInfo(path).DriveType == DriveType.Fixed
                && Recycle(path, FOF_WANTNUKEWARNING | FOF_NO_CONNECTED_ELEMENTS);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    static bool Recycle(string path, ushort flags)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return false;
        return Delete(path, flags) && !File.Exists(path);
    }

    /// <summary>Several paths have a null between them.</summary>
    static bool Delete(string paths, ushort flags)
    {
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = paths + "\0\0",
            fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | flags),
        };
        return SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }
}

/// <summary>The program in front, by its name and file.</summary>
sealed class Front : IFrontApp
{
    public FrontApp? Current()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId) return null;
        var path = ProcessPath(pid);
        return path is null ? null : new FrontApp(WindowProbe.AppName(path), Path.GetFileName(path).ToLowerInvariant());
    }
}

/// <summary>The size and length of a recording file, from what Windows knows about it.</summary>
sealed class RecordingFiles : IRecordings
{
    public async Task<(Size Size, double Seconds)?> Measure(string file)
    {
        try
        {
            var video = await (await StorageFile.GetFileFromPathAsync(file)).Properties.GetVideoPropertiesAsync();
            if (video.Width == 0 || video.Height == 0 || video.Duration <= TimeSpan.Zero) return null;
            return (new Size(video.Width, video.Height), video.Duration.TotalSeconds);
        }
        catch (Exception) { return null; }
    }
}

/// <summary>The desktop picture. Windows keeps one file for every display unless a slideshow is on.</summary>
sealed class Wallpaper : IWallpaper
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint size, System.Text.StringBuilder value, uint flags);

    public string? Display(Area? area) => Current() is string path && File.Exists(path) ? path : null;

    public Task<PixelImage?> Capture(string display) => Task.Run(() => Upright.Image(display, 3000));

    static string? Current()
    {
        var path = new System.Text.StringBuilder(260);
        // SPI_GETDESKWALLPAPER
        return SystemParametersInfo(0x0073, (uint)path.Capacity, path, 0) && path.Length > 0 ? path.ToString() : null;
    }
}
