namespace Snapario.Core;

// What the shelf asks of the system. Each service is small, does nothing until the Windows app
// fills it in, and is called from the thread the store lives on unless it says otherwise.

/// <summary>
/// The clipboard, as the shelf uses it. <see cref="OwnClipboard"/> builds on it the part that
/// tells whether a capture was pasted.
/// </summary>
public interface IBoard
{
    /// <summary>Rises with every change anyone makes to the clipboard.</summary>
    long ChangeCount { get; }
    /// <summary>False when another app has the clipboard open.</summary>
    bool Clear();
    bool SetText(string text);
    /// <summary>Puts files on the clipboard, the way the Explorer copies them.</summary>
    bool SetFiles(IReadOnlyList<string> files);
    /// <summary>
    /// Copies the picture as both a named file and an image, so a paste gives the file where files
    /// are taken and the image elsewhere. Returns the change count after the write, or -1 if the clipboard is busy.
    /// </summary>
    long SetPicture(string file, byte[] png);
    /// <summary>
    /// The same file, marked so that clipboard history leaves it alone, with the picture held back:
    /// <paramref name="provide"/> is called, on any thread, when an app asks for it. Returns the
    /// change count after the write, or -1 if the clipboard is busy.
    /// </summary>
    long SetHeldPicture(string file, Func<byte[]?> provide);
    /// <summary>True while Ctrl, or Shift and Insert, is held, which is what a paste looks like from here.</summary>
    bool PasteKeyHeld { get; }
}

/// <summary>Moves files to the Recycle Bin.</summary>
public interface ITrash
{
    /// <summary>All in one go, off the store's thread. A file that is gone already is passed over.</summary>
    void MoveToTrash(IReadOnlyList<string> paths);
}

/// <summary>The app in front.</summary>
/// <param name="Id">The program's file name in lower case, such as "chrome.exe".</param>
public sealed record FrontApp(string? Name, string? Id);

public interface IFrontApp
{
    FrontApp? Current();
}

/// <summary>A moment of a recording, saved as a picture.</summary>
public sealed record KeyFrame(double Seconds, string File);

/// <summary>
/// The key frames of a recording. The Windows app writes them when a recording is saved, into
/// <see cref="KeyFrames.FolderFor"/>, and the agent server reads them from there.
/// </summary>
public interface IKeyFrames
{
    /// <summary>Writes the frames into <paramref name="folder"/> (see <see cref="KeyFrames.Write"/>) and returns them. Empty when none could be made.</summary>
    Task<IReadOnlyList<KeyFrame>> Write(string video, string folder);
}

/// <summary>A short message to show the person, such as a notification. The shelf shows its own copy too.</summary>
public interface IToasts
{
    void Show(string message);
}

/// <summary>The wallpaper behind a capture, for a background that shows the desktop.</summary>
public interface IWallpaper
{
    /// <summary>A name for the screen the area is on, or null when no wallpaper can be read (no access, no screen).</summary>
    string? Display(Area? area);
    /// <summary>The wallpaper of that screen, without windows on it.</summary>
    Task<PixelImage?> Capture(string display);
}

/// <summary>Where the server answering on a local port runs from.</summary>
public interface ILocalServers
{
    /// <summary>The folders of whatever listens on <paramref name="port"/>, as paths.</summary>
    Task<IReadOnlyList<string>> Folders(int port);
}

/// <summary>A word list, to tell a name that is an everyday word from one that is not.</summary>
public interface ISpelling
{
    /// <summary>True for a word the dictionary does not know.</summary>
    bool IsMisspelled(string word);
}

/// <summary>Measures a recording file left behind by a save that was cut off.</summary>
public interface IRecordings
{
    /// <summary>Null for a file that was never finished.</summary>
    Task<(Size Size, double Seconds)?> Measure(string file);
}

/// <summary>Where the person's choices are kept: UserDefaults on a Mac, settings.json here.</summary>
public interface ISettings
{
    /// <summary>True unless the switch was turned off.</summary>
    bool On(string name);
    string[]? GetStrings(string name);
    /// <summary>Null takes the setting away.</summary>
    void SetStrings(string name, string[]? value);
    int GetInt(string name);
    void SetInt(string name, int value);
}

/// <summary>The names the store reads its settings under. They match the Mac's.</summary>
public static class SettingKeys
{
    public const string KeepDays = "shelfKeepDays";
    public const string CopyDays = "screenshotCopyDays";
    public const string NameImages = "nameImages";
    public const string SuggestTasks = "suggestTasks";
    public const string ProjectFolders = "projectFolders";
    public const string Branding = "branding";
    public const string BlendStrip = "blendStrip";
    public const string ContextStrip = "contextStrip";
    public const string ShrinkCaptures = "shrinkCaptures";
    public const string ShareLight = "shareLight";
    internal const string PrivateSearchRules = "privateSearchRules";
}

/// <summary>Settings held in memory: for tests, and for a program with no settings file.</summary>
public sealed class MemorySettings : ISettings
{
    readonly Dictionary<string, object> values = [];
    readonly object gate = new();

    public bool On(string name) { lock (gate) return !(values.TryGetValue(name, out var v) && v is false); }
    public void SetOn(string name, bool on) { lock (gate) values[name] = on; }
    public string[]? GetStrings(string name) { lock (gate) return values.TryGetValue(name, out var v) ? v as string[] : null; }
    public void SetStrings(string name, string[]? value) { lock (gate) { if (value is null) values.Remove(name); else values[name] = value; } }
    public int GetInt(string name) { lock (gate) return values.TryGetValue(name, out var v) && v is int i ? i : 0; }
    public void SetInt(string name, int value) { lock (gate) values[name] = value; }
}

/// <summary>
/// The services the store uses. Each one left out does nothing: no clipboard, a Recycle Bin that
/// keeps everything, no app in front, no key frames or wallpaper, no local servers.
/// </summary>
public sealed class StorePlatform
{
    public IBoard Board { get; init; } = new NoBoard();
    public ITrash Trash { get; init; } = new NoTrash();
    public IFrontApp Front { get; init; } = new NoFrontApp();
    public IKeyFrames Frames { get; init; } = new NoKeyFrames();
    public IToasts Toasts { get; init; } = new NoToasts();
    public IWallpaper Wallpaper { get; init; } = new NoWallpaper();
    public ILocalServers LocalServers { get; init; } = new NoLocalServers();
    public IRecordings Recordings { get; init; } = new NoRecordings();
    /// <summary>
    /// The model that tells which earlier sets belong to the same task as the newest. Without
    /// one, <see cref="Namer.Model"/> is used.
    /// </summary>
    public ILanguageModel? LanguageModel { get; init; }

    sealed class NoBoard : IBoard
    {
        public long ChangeCount => 0;
        public bool Clear() => true;
        public bool SetText(string text) => true;
        public bool SetFiles(IReadOnlyList<string> files) => true;
        public long SetPicture(string file, byte[] png) => 0;
        public long SetHeldPicture(string file, Func<byte[]?> provide) => 0;
        public bool PasteKeyHeld => false;
    }

    sealed class NoTrash : ITrash { public void MoveToTrash(IReadOnlyList<string> paths) { } }
    sealed class NoFrontApp : IFrontApp { public FrontApp? Current() => null; }
    sealed class NoKeyFrames : IKeyFrames { public Task<IReadOnlyList<KeyFrame>> Write(string video, string folder) => Task.FromResult<IReadOnlyList<KeyFrame>>([]); }
    sealed class NoToasts : IToasts { public void Show(string message) { } }
    sealed class NoWallpaper : IWallpaper
    {
        public string? Display(Area? area) => null;
        public Task<PixelImage?> Capture(string display) => Task.FromResult<PixelImage?>(null);
    }
    sealed class NoLocalServers : ILocalServers { public Task<IReadOnlyList<string>> Folders(int port) => Task.FromResult<IReadOnlyList<string>>([]); }
    sealed class NoRecordings : IRecordings { public Task<(Size Size, double Seconds)?> Measure(string file) => Task.FromResult<(Size, double)?>(null); }
}

/// <summary>A picture just taken, with what the shelf wants to know about it. A video's is <see cref="ShelfRecording"/>.</summary>
/// <param name="Image">The picture.</param>
/// <param name="Scale">Its pixels to a point.</param>
/// <param name="Area">Where on the screens it was taken, in global top-left-origin points.</param>
/// <param name="WindowID">The window that was picked, if one was.</param>
/// <param name="Marks">The boxes drawn while capturing.</param>
/// <param name="Hidden">What was hidden while capturing.</param>
/// <param name="Png">The picture already packed, where that was worth doing ahead of time.</param>
/// <param name="Numbering">Whether the boxes carry numbers. Null for no choice.</param>
public sealed record ShelfCapture(
    PixelImage Image, double Scale, Rect Area, uint? WindowID = null, Marker[]? Marks = null,
    CaptureFrame? Frame = null, Guid? Batch = null, byte[]? Png = null, Numbering? Numbering = null,
    HiddenArea[]? Hidden = null);

/// <summary>What sits under a captured area, as far as the shelf cares.</summary>
/// <param name="AppId">The program's file name in lower case, such as "chrome.exe".</param>
public sealed record ShelfWindow(string? AppName, string? AppId, string? Title);

/// <summary>A finished recording, with what the shelf wants to know about it.</summary>
public sealed record ShelfRecording(string File, Size Size, double Seconds, ShelfWindow? Window = null);

/// <summary>
/// The key frames of recordings, kept in a folder of their own for each: <c>Frames\&lt;item id&gt;</c>
/// beside the shelf's list. They are the pictures "Frame 1.png", "Frame 2.png" and so on, with
/// <c>frames.json</c> saying at which second each was taken.
/// </summary>
public static class KeyFrames
{
    const string Index = "frames.json";

    public static string FolderFor(string dataFolder, Guid id) => Path.Combine(dataFolder, "Frames", ShelfIds.Text(id));

    /// <summary>The frames in a folder, in the order they were taken. Empty when there are none.</summary>
    public static IReadOnlyList<KeyFrame> Read(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        try
        {
            var indexFile = Path.Combine(folder, Index);
            if (File.Exists(indexFile))
            {
                var listed = Json.Read<List<Entry>>(File.ReadAllText(indexFile)) ?? [];
                return listed.Select(e => new KeyFrame(e.Seconds, Path.Combine(folder, e.File)))
                    .Where(f => File.Exists(f.File)).ToList();
            }
            // Without the index the pictures still say which came first, but not when.
            return Directory.EnumerateFiles(folder, "*.png").OrderBy(f => NumberIn(f)).ThenBy(f => f, StringComparer.Ordinal)
                .Select(f => new KeyFrame(-1, f)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Writes the index beside the pictures, which are already in the folder.</summary>
    public static void Write(string folder, IEnumerable<KeyFrame> frames)
    {
        Directory.CreateDirectory(folder);
        var text = Json.Write(frames.Select(f => new Entry(f.Seconds, Path.GetFileName(f.File))).ToList());
        var temp = Path.Combine(folder, Index + ".tmp");
        File.WriteAllText(temp, text);
        File.Move(temp, Path.Combine(folder, Index), overwrite: true);
    }

    static int NumberIn(string file)
    {
        var digits = new string(Path.GetFileNameWithoutExtension(file).Where(char.IsAsciiDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : int.MaxValue;
    }

    sealed record Entry(double Seconds, string File);
}
