using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// Imported images and wallpaper snapshots are local PNGs. A preset or a screenshot keeps its
/// image even after it is removed from the gallery.
/// </summary>
public sealed class StyleLibrary
{
    public sealed record Preset(Guid Id, string Name, CaptureFrame Frame);

    public sealed record Asset(Guid Id, string Name, bool Logo);

    /// <summary>The kinds of capture that each get a default design.</summary>
    public enum Slots { Window, Selection, Plain }

    sealed class Contents
    {
        public List<Asset> Assets { get; set; } = [];
        public List<Preset> Presets { get; set; } = [];
        /// <summary>By the slot's name: a list read back from a Mac's file would need another key.</summary>
        public Dictionary<string, CaptureFrame> Defaults { get; set; } = [];

        public Contents Copy() => new()
        {
            Assets = [.. Assets], Presets = [.. Presets], Defaults = new Dictionary<string, CaptureFrame>(Defaults),
        };
    }

    Contents contents;
    readonly string file;
    readonly bool readable;
    /// <summary>The folder the images are in.</summary>
    public string Folder { get; }
    public string? Error { get; set; }
    /// <summary>Called when the library changed.</summary>
    public event Action? Changed;

    public IReadOnlyList<Asset> Assets => contents.Assets;
    public IReadOnlyList<Preset> Presets => contents.Presets;

    public StyleLibrary(string folder)
    {
        Folder = Path.Combine(folder, "StyleImages");
        file = Path.Combine(folder, "styles.json");
        Contents? loaded = null;
        try { loaded = File.Exists(file) ? System.Text.Json.JsonSerializer.Deserialize<Contents>(File.ReadAllText(file), Json.Options) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        readable = loaded is not null || !File.Exists(file);
        contents = loaded ?? new Contents();
    }

    /// <summary>What such captures get until a default is picked for them.</summary>
    public static CaptureFrame Automatic(Slots slot) => slot switch
    {
        Slots.Window => new CaptureFrame(CaptureFrame.Backgrounds.Desktop),
        Slots.Selection => new CaptureFrame(CaptureFrame.Backgrounds.Adaptive),
        _ => new CaptureFrame(),
    };

    public static string Title(Slots slot) => slot switch
    {
        Slots.Window => "Windows",
        Slots.Selection => "Cards and controls",
        _ => "Text, photos and areas",
    };

    void Change(Action<Contents> update)
    {
        if (!readable)
        {
            Error = "Couldn’t read the style library. Your previous styles are still on disk.";
            return;
        }
        var copy = contents.Copy();
        update(copy);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(copy, Json.Options));
            File.Move(temp, file, overwrite: true);
            contents = copy;
            Changed?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = "Couldn’t save your styles.";
        }
    }

    public void Save(CaptureFrame frame, string name)
    {
        var title = SwiftSupport.TrimBlanks(name.Trim());
        if (SwiftSupport.Count(title) > 48) title = new System.Globalization.StringInfo(title).SubstringByTextElements(0, 48);
        if (title.Length == 0) return;
        Change(data =>
        {
            var unique = title;
            var index = 2;
            while (data.Presets.Any(p => p.Name == unique))
            {
                unique = $"{title} {index}";
                index++;
            }
            data.Presets.Add(new Preset(Guid.NewGuid(), unique, frame.Applying(null)));
        });
    }

    public void RemovePreset(Guid id) => Change(c => c.Presets.RemoveAll(p => p.Id == id));

    public void RemoveAsset(Asset asset) => Change(c => c.Assets.RemoveAll(a => a.Id == asset.Id && a.Logo == asset.Logo));

    public void SetDefault(CaptureFrame? frame, Slots slot) => Change(c =>
    {
        if (frame is CaptureFrame value) c.Defaults[slot.ToString()] = value.Applying(null);
        else c.Defaults.Remove(slot.ToString());
    });

    public CaptureFrame? DefaultFrame(Slots slot) => contents.Defaults.TryGetValue(slot.ToString(), out var f) ? f : null;

    /// <summary>The design a new capture gets: the default for its kind, with its own corner.</summary>
    public CaptureFrame FrameFor(ShelfCapture capture)
    {
        var slot = capture.WindowID is not null ? Slots.Window
            : (capture.Frame?.Background ?? CaptureFrame.Backgrounds.Clean) == CaptureFrame.Backgrounds.Clean ? Slots.Plain : Slots.Selection;
        return (DefaultFrame(slot) ?? Automatic(slot)).Applying(capture.Frame);
    }

    public string Url(Guid id) => Path.Combine(Folder, ShelfIds.Text(id) + ".png");

    /// <summary>Imports a picture, as the logo or as a background. Null, with <see cref="Error"/> set, when it can't be read.</summary>
    public async Task<Guid?> Load(string path, bool logo)
    {
        var target = Folder;
        var result = await Task.Run(() =>
        {
            var image = Upright.Image(path, logo ? 1024 : 4096);
            return image is null ? null : Keep(image, target);
        }).ConfigureAwait(false);
        if (result is not Guid id)
        {
            Error = "Couldn’t import this picture. Try another image.";
            return null;
        }
        if (!Assets.Any(a => a.Id == id && a.Logo == logo))
            Change(c => c.Assets.Add(new Asset(id, Path.GetFileNameWithoutExtension(path), logo)));
        return id;
    }

    /// <summary>
    /// Writes the picture under a name made from its own bytes, so the same picture is kept once.
    /// Null when it could not be written.
    /// </summary>
    public static Guid? Keep(PixelImage image, string folder)
    {
        var data = image.Encoded(ImageFormat.Png);
        if (data is null) return null;
        var id = new Guid(SHA256.HashData(data)[..16]);
        var destination = Path.Combine(folder, ShelfIds.Text(id) + ".png");
        try
        {
            if (!File.Exists(destination))
            {
                Directory.CreateDirectory(folder);
                var temp = destination + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
                File.WriteAllBytes(temp, data);
                File.Move(temp, destination, overwrite: true);
            }
            return id;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Only run after a successful shelf load. Styles being edited and Undo history can keep
    /// removed images alive until the app quits.
    /// </summary>
    public void CleanUp(IEnumerable<ShelfItem> items)
    {
        if (!readable || !Directory.Exists(Folder)) return;
        var list = items.ToList();
        var frames = list.Where(i => i.Frame is not null).Select(i => i.Frame!.Value)
            .Concat(Presets.Select(p => p.Frame)).Concat(contents.Defaults.Values);
        var used = new HashSet<Guid>(Assets.Select(a => a.Id));
        foreach (var item in list) if (item.DesktopImage is Guid id) used.Add(id);
        foreach (var frame in frames)
        {
            if (frame.Wallpaper is Guid wallpaper) used.Add(wallpaper);
            if (frame.Watermark is Guid watermark) used.Add(watermark);
        }
        foreach (var path in Directory.EnumerateFiles(Folder, "*.png"))
        {
            if (Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id) && !used.Contains(id))
            {
                try { File.Delete(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
