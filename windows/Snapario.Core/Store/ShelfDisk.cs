using System.Globalization;

namespace Snapario.Core;

/// <summary>
/// Where the shelf lives on disk, and how its lists are read and written. The agent server
/// reads the same files from its own process, so every write replaces the file whole.
/// </summary>
public sealed class ShelfDisk
{
    /// <summary>
    /// %LocalAppData%\Snapario\Data, or the folder SNAPARIO_DATA names, for scripted checks and tests.
    /// Not next to the program: an update replaces that folder.
    /// </summary>
    public static string DefaultFolder =>
        Environment.GetEnvironmentVariable("SNAPARIO_DATA") is { Length: > 0 } other
            ? other
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snapario", "Data");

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

    /// <summary>The items as last saved.</summary>
    public List<ShelfItem> Items() => Read<ShelfItem>(ItemsFile).Kept;

    public List<HideRule> Rules() => Read<HideRule>(RulesFile).Kept;

    /// <summary>
    /// Both lists as the app starts from them. A list that could not be read in full is copied
    /// aside first, since the next save writes over it, and <c>Notice</c> says so.
    /// </summary>
    public (List<ShelfItem> Items, List<HideRule> Rules, string? Notice) Load()
    {
        var items = Read<ShelfItem>(ItemsFile);
        var rules = Read<HideRule>(RulesFile);
        string? notice = null;
        if (KeepUnreadable(ItemsFile, items.Complete)) notice = "Couldn’t load some items. Snapario kept a copy of the shelf list.";
        if (KeepUnreadable(RulesFile, rules.Complete)) notice = "Some privacy rules didn’t load. Check Settings → Privacy.";
        return (items.Kept, rules.Kept, notice);
    }

    /// <summary>The sites the person has given to a project, by lower-case host.</summary>
    public Dictionary<string, string> Sites()
    {
        var data = ReadAll(SitesFile);
        return data is null ? [] : Json.Read<Dictionary<string, string>>(System.Text.Encoding.UTF8.GetString(data)) ?? [];
    }

    public void Save(Dictionary<string, string> sites) => Write(SitesFile, Json.Write(sites));

    public void Save(IEnumerable<ShelfItem> items) => Write(ItemsFile, Json.Write(items.ToArray()));

    public void Save(IEnumerable<HideRule> rules) => Write(RulesFile, Json.Write(rules.ToArray()));

    (List<T> Kept, bool Complete) Read<T>(string file)
    {
        var data = ReadAll(file);
        return data is null ? ([], true) : Salvage.Salvaged<T>(data);
    }

    /// <summary>
    /// The file's bytes, or null when there is none. It is opened so that the app can replace it
    /// while this reads: a plain read would make that replacement fail.
    /// </summary>
    static byte[]? ReadAll(string file)
    {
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
                if (attempt >= 4) return null;
                Thread.Sleep(15);
            }
        }
    }

    /// <summary>Writes beside the file, then renames over it, so a reader sees the old list or the new one.</summary>
    bool Write(string file, string text)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var temp = file + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Returns true when a copy of an unreadable list was needed.</summary>
    static bool KeepUnreadable(string file, bool complete)
    {
        if (complete) return false;
        var copy = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)
            + " (" + ShelfItem.TimeName("unreadable", DateTimeOffset.Now) + ").json");
        try { File.Copy(file, copy, overwrite: false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return true;
    }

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
                var file = Unused(Captures, name, "png");
                FileStream stream;
                try { stream = File.Open(file, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                // A clipboard image or another capture took the same name in the meantime.
                catch (IOException) when (File.Exists(file)) { continue; }
                owned = file;
                using (stream) stream.Write(png);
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

    public string NewRecording(DateTimeOffset date) => Unused(Captures, ShelfItem.TimeName("Recording", date), "mp4");

    /// <summary>A file with this name that does not exist yet, numbered when the plain name is taken.</summary>
    public static string Unused(string folder, string name, string ext)
    {
        name = PathText.SafeFileName(name);
        var path = Path.Combine(folder, $"{name}.{ext}");
        var copy = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(folder, $"{name} {copy.ToString(CultureInfo.InvariantCulture)}.{ext}");
            copy++;
        }
        return path;
    }

    /// <summary>A fresh folder for a finished picture: the file keeps a clean name, and nothing shows a stale copy.</summary>
    public string NewExportFolder(Guid id) =>
        Path.Combine(Exports, $"{ShelfIds.Text(id)}-{ShelfIds.Text(Guid.NewGuid())[..8]}");

    public void ClearExports()
    {
        try { if (Directory.Exists(Exports)) Directory.Delete(Exports, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Where the key frames of a recording are kept.</summary>
    public string FramesFor(Guid id) => KeyFrames.FolderFor(Folder, id);
}
