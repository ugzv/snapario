using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Snapario.Core;

/// <summary>
/// Where the shelf lives on disk, and how its lists are read and written. The agent server
/// reads the same files from its own process, so every write replaces the file whole.
/// </summary>
public sealed class ShelfDisk
{
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Keep captures and settings outside the directory replaced by Setup.</summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("SNAPARIO_DATA") is { Length: > 0 } other ? other :
        OperatingSystem.IsWindows() ? DataFolder(Local) : Path.Combine(Local, "SnaparioData");

    // Setup renames the entire old install before this hook, and deletes that rollback folder
    // as soon as the hook returns.
    public static void PreservePreviousInstall()
    {
        // Not "Snapario?…": on Windows a ? in a search pattern never matches the dot in Snapario.<16>.
        foreach (var old in Directory.EnumerateDirectories(Local, "Snapario*"))
        {
            if (!IsRollbackName(Path.GetFileName(old)) ||
                !File.Exists(Path.Combine(old, "current", "Snapario.exe")) ||
                !File.Exists(Path.Combine(old, "Update.exe")) ||
                !Directory.Exists(Path.Combine(old, "Data")) ||
                File.GetAttributes(old).HasFlag(FileAttributes.ReparsePoint)) continue;
            DataFolder(Local, old);
        }
    }

    /// <summary>The name Setup gives the old install: Snapario_ and 16 letters or digits from
    /// Velopack 0.0.1298, Snapario. and 16 from Velopack 1.2.</summary>
    internal static bool IsRollbackName(string name) =>
        name.Length == 25 && name.StartsWith("Snapario") && name[8] is '_' or '.' && name[9..].All(char.IsAsciiLetterOrDigit);

    // Ordinary updates leave Data in the old location. Full reinstalls only expose it in the
    // rollback directory. Rename on the same volume so even a large library moves in one step.
    internal static string DataFolder(string local, string? rollback = null)
    {
        var folder = Path.Combine(local, "SnaparioData");
        var previous = Path.Combine(local, "Snapario", "Data");
        var source = rollback is null ? previous : Path.Combine(rollback, "Data");
        if (!Directory.Exists(source) || File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint)) return folder;
        if (Directory.Exists(folder))
        {
            // A second library must never overwrite the first one.
            if (rollback is null) return folder;
            folder += "-" + Guid.NewGuid().ToString("N");
        }
        try { Directory.Move(source, folder); }
        catch (IOException) when (!Directory.Exists(source) && Directory.Exists(folder)) { return folder; }

        RepairPaths(previous, folder);
        return folder;
    }

    // Keep the JSON reader off the install path until the directory is safe.
    static void RepairPaths(string previous, string folder)
    {
        var disk = new ShelfDisk(folder);
        var saved = disk.Read<ShelfItem>(disk.ItemsFile);
        if (saved.Complete && Rebase(saved.Kept, previous, folder)) disk.Save(saved.Kept);
    }

    static bool Rebase(List<ShelfItem> items, string previous, string folder)
    {
        var prefix = previous + Path.DirectorySeparatorChar;
        var changed = false;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Url is null || !item.Url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            item.Url = folder + item.Url[previous.Length..];
            items[i] = item;
            changed = true;
        }
        return changed;
    }

    public string Folder { get; }
    /// <summary>Clipboard images are written here so they can be dragged as files.</summary>
    public string Captures { get; }
    public string Exports { get; }
    /// <summary>Pictures made for agents live here, one folder for each item.</summary>
    public string Agent { get; }
    /// <summary>Site icons, one file for each host.</summary>
    public string Favicons { get; }
    string ItemsFile { get; }
    string RulesFile { get; }
    string SitesFile { get; }

    public ShelfDisk(string? folder = null)
    {
        Folder = folder ?? DefaultFolder;
        Captures = Path.Combine(Folder, "Captures");
        Exports = Path.Combine(Folder, "Exports");
        Agent = Path.Combine(Folder, "Agent");
        Favicons = Path.Combine(Folder, "Favicons");
        ItemsFile = Path.Combine(Folder, "items.json");
        RulesFile = Path.Combine(Folder, "hide-rules.json");
        SitesFile = Path.Combine(Folder, "project-sites.json");
    }

    // MARK: The lists

    /// <summary>The lists that were there at the last read and could not be opened.</summary>
    readonly HashSet<string> unreadable = [];

    /// <summary>The items as last saved, or null when none of them could be read.</summary>
    public List<ShelfItem>? Items() => ReadItems() is var items && items.Kept.Count == 0 && !items.Complete ? null : items.Kept;

    (List<ShelfItem> Kept, bool Complete) ReadItems()
    {
        var items = Read<ShelfItem>(ItemsFile);
        // Setup can stop between moving the library and updating the list. A damaged list
        // also needs its readable paths restored before the store checks which files exist.
        if (OperatingSystem.IsWindows() && Folder.Equals(Path.Combine(Local, "SnaparioData"), StringComparison.OrdinalIgnoreCase))
            Rebase(items.Kept, Path.Combine(Local, "Snapario", "Data"), Folder);
        return items;
    }

    /// <summary>The rules as last saved, or null when any of them could not be read.</summary>
    public List<HideRule>? Rules() => Read<HideRule>(RulesFile) is { Complete: true } rules ? rules.Kept : null;

    /// <summary>
    /// Both lists as the app starts from them. A list that could not be read in full is kept
    /// aside, since the next save writes over it, and <c>Notice</c> says so. With <c>IsBlind</c>
    /// the items could not be read at all, so the shelf only looks empty.
    /// </summary>
    public (List<ShelfItem> Items, List<HideRule> Rules, string? Notice, bool IsBlind) Load()
    {
        var items = ReadItems();
        var rules = Read<HideRule>(RulesFile);
        string? notice = null;
        if (KeepUnreadable(ItemsFile, items.Complete)) notice = "Couldn’t load some items. Snapario kept a copy of the shelf list.";
        if (KeepUnreadable(RulesFile, rules.Complete)) notice = "Some privacy rules didn’t load. Check Settings → Privacy.";
        return (items.Kept, rules.Kept, notice, IsUnreadable(ItemsFile));
    }

    /// <summary>The sites the person has given to a project, by lower-case host.</summary>
    public Dictionary<string, string> Sites()
    {
        var data = ReadAll(SitesFile);
        return data is null ? [] : Json.Read<Dictionary<string, string>>(System.Text.Encoding.UTF8.GetString(data)) ?? [];
    }

    // Each is false when the list was not saved, such as on a full disk.
    public bool Save(Dictionary<string, string> sites) => Write(SitesFile, Json.Write(sites));

    public bool Save(IEnumerable<ShelfItem> items) => Write(ItemsFile, Json.Write(items.ToArray()));

    public bool Save(IEnumerable<HideRule> rules) => Write(RulesFile, Json.Write(rules.ToArray()));

    (List<T> Kept, bool Complete) Read<T>(string file)
    {
        var data = ReadAll(file);
        return data is null ? ([], !IsUnreadable(file)) : Salvage.Salvaged<T>(data);
    }

    bool IsUnreadable(string file)
    {
        lock (unreadable) return unreadable.Contains(file);
    }

    /// <summary>
    /// The file's bytes, or null when there is none or it cannot be read: see <see cref="unreadable"/>.
    /// It is opened so that the app can replace it while this reads: a plain read would make that
    /// replacement fail.
    /// </summary>
    byte[]? ReadAll(string file)
    {
        lock (unreadable) unreadable.Remove(file);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return memory.ToArray();
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            // The app may be replacing the file this very moment: try again before giving up.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt < 4) { Thread.Sleep(15); continue; }
                lock (unreadable) unreadable.Add(file);
                return null;
            }
        }
    }

    /// <summary>
    /// Writes beside the file, then renames over it, so a reader sees the old list or the new one.
    /// A list that could not be read is moved aside first, and nothing is written while it cannot be moved.
    /// </summary>
    bool Write(string file, string text)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (TryWrite(file, text)) return true;
            // Something else may have it open for a moment.
            Thread.Sleep(15);
        }
        return false;
    }

    bool TryWrite(string file, string text)
    {
        if (IsUnreadable(file))
        {
            try { if (File.Exists(file)) File.Move(file, Aside(file)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
            lock (unreadable) unreadable.Remove(file);
        }
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            WriteThrough(temp, text);
            try { File.Move(temp, file, overwrite: true); }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows() && File.Exists(file))
            {
                if (!ReplaceOpenFile(temp, file)) throw;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    /// <summary>Writes a file that is on the disk itself before this returns, so a power cut after the rename leaves no empty one.</summary>
    internal static void WriteThrough(string file, string text)
    {
        using var stream = File.Create(file);
        stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
        stream.Flush(flushToDisk: true);
    }

    // On Windows a normal rename can fail while the agent reads the previous list.
    // FileRenameInfoEx swaps the name in one step and leaves that reader on its snapshot.
    static bool ReplaceOpenFile(string temp, string file)
    {
        const uint deleteAccess = 0x10000, renameInfoEx = 22;
        const int replaceExisting = 1, posixSemantics = 2;
        using var handle = CreateFileW(temp, deleteAccess, FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (handle.IsInvalid) return false;

        // FILE_RENAME_INFO holds flags, a pointer-aligned null root, byte count and UTF-16 path.
        var path = Path.GetFullPath(file);
        int lengthAt = 2 * IntPtr.Size, bytes = path.Length * sizeof(char);
        var info = new byte[lengthAt + sizeof(int) + bytes + sizeof(char)];
        BitConverter.TryWriteBytes(info, replaceExisting | posixSemantics);
        BitConverter.TryWriteBytes(info.AsSpan(lengthAt), bytes);
        MemoryMarshal.AsBytes(path.AsSpan()).CopyTo(info.AsSpan(lengthAt + sizeof(int)));
        return SetFileInformationByHandle(handle, renameInfoEx, info, info.Length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, uint kind, byte[] info, int size);

    /// <summary>
    /// Returns true when part of a list could not be read. One that could not be opened cannot be
    /// copied either, and is moved aside by the next save.
    /// </summary>
    bool KeepUnreadable(string file, bool complete)
    {
        if (complete) return false;
        if (IsUnreadable(file)) return true;
        try { File.Copy(file, Aside(file), overwrite: false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return true;
    }

    /// <summary>Where a list that could not be read is kept, beside the one in use.</summary>
    internal static string Aside(string file) => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)
        + " (" + ShelfItem.TimeName("unreadable", DateTimeOffset.Now) + ").json");

    // MARK: Files

    /// <summary>
    /// Writes a new picture to the captures folder and gives an item for it, which is not on the
    /// shelf yet. Null when it could not be written. The file gets a readable name, since that
    /// shows wherever it is dropped.
    /// </summary>
    public ShelfItem? Keep(byte[]? png, int width, int height, string? name = null, ShelfItem.Sources source = ShelfItem.Sources.Snapario)
    {
        if (png is null) return null;
        var now = DateTimeOffset.Now;
        string? owned = null;
        try
        {
            Directory.CreateDirectory(Captures);
            name ??= ShelfItem.TimeName("Screenshot", now);
            while (true)
            {
                var file = Unused(Captures, name, "png", now);
                FileStream stream;
                try { stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                // A clipboard image or another capture took the same name in the meantime.
                catch (IOException) when (File.Exists(file)) { continue; }
                owned = file;
                using (stream) stream.Write(png);
                Pack(file);
                return new ShelfItem(file, ShelfItem.Kinds.Image, source, now, pixelWidth: width, pixelHeight: height, ownsFile: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { if (owned is not null) File.Delete(owned); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    /// <summary>The packing under way, one file after another.</summary>
    internal Task Packing { get; private set; } = Task.CompletedTask;
    readonly Lock packs = new();

    /// <summary>
    /// Makes a picture's file smaller in a moment, once it is ready to be pasted. On the way it is among
    /// the exports, which are cleared when Snapario starts, so quitting leaves no copy behind.
    /// </summary>
    public void Pack(string file)
    {
        lock (packs) Packing = Packing.ContinueWith(_ => PackedPng.Pack(file, Exports), TaskScheduler.Default);
    }

    public string NewRecording(DateTimeOffset date) => Unused(Captures, ShelfItem.TimeName("Recording", date), "mp4");

    /// <summary>
    /// Gives a new recording its readable name, before a paste can point at it. Returns where it
    /// is now, which is where it was when there is no name or it could not be moved.
    /// </summary>
    public string Rename(string file, string? name)
    {
        if (name is null) return file;
        var named = Unused(Captures, name, "mp4");
        try { File.Move(file, named); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return file; }
        return named;
    }

    /// <summary>A file with this name that does not exist yet, with the time when the plain name is taken.</summary>
    public static string Unused(string folder, string name, string ext, DateTimeOffset? date = null)
    {
        name = PathText.SafeFileName(name);
        string file(string name) => Path.Combine(folder, $"{name}.{ext}");
        return file(Naming.Unused(name, date ?? DateTimeOffset.Now, name => File.Exists(file(name))));
    }

    /// <summary>Publish only a complete PNG. A simultaneous capture may take the same name.</summary>
    internal static bool SaveCopy(string? file, string folder, ScreenshotCopies? tracking, Action<string> beforeMove)
    {
        if (file is null) return false;
        try
        {
            // Before the folder sees anything, as this takes a moment.
            var png = PackedPng.Bytes(file);
            png = PackedPng.Pack(png) ?? png;
            var temp = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
            try
            {
                // Not copied from the file, which is packed at the same time and may just be moving.
                File.WriteAllBytes(temp, png);
                var remember = tracking?.Prepare(temp, DateTimeOffset.UtcNow);
                var name = Path.GetFileNameWithoutExtension(file);
                while (true)
                {
                    var target = Unused(folder, name, "png");
                    beforeMove(target);
                    try { File.Move(temp, target); }
                    catch (IOException) when (File.Exists(target)) { continue; }
                    remember?.Invoke(target);
                    return true;
                }
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>A fresh folder for a finished picture: the file keeps a clean name, and nothing shows a stale copy.</summary>
    public string NewExportFolder(Guid id) =>
        Path.Combine(Exports, $"{ShelfIds.Text(id)}-{ShelfIds.Text(Guid.NewGuid())[..8]}");

    /// <summary>The exact picture, which an export keeps beside a lighter one.</summary>
    public string Exact(string made)
    {
        var png = Path.ChangeExtension(made, ".png");
        return made.StartsWith(Exports + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(png) ? png : made;
    }

    public void ClearExports()
    {
        try { if (Directory.Exists(Exports)) Directory.Delete(Exports, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Where the key frames of a recording are kept.</summary>
    public string FramesFor(Guid id) => KeyFrames.FolderFor(Folder, id);
}
