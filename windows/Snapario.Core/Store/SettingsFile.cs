using System.Text.Json;
using System.Text.Json.Nodes;

namespace Snapario.Core;

/// <summary>
/// The person's choices, in settings.json. A file that is there but cannot be read is not taken for
/// no choices: they may have chosen to keep everything, so nothing is cleaned up until they choose
/// again, and the file is kept aside before a new one is written.
/// </summary>
public sealed class SettingsFile
{
    readonly string file;
    bool unreadable;

    public JsonObject Values { get; }
    /// <summary>Something to tell the person when their choices could not be read.</summary>
    public string? Notice { get; }

    public SettingsFile(string folder)
    {
        file = Path.Combine(folder, "settings.json");
        Values = Read() ?? [];
        if (!unreadable) return;
        Values[SettingKeys.KeepDays] = -1;
        Notice = "Couldn’t read your settings. Nothing old is cleared until you choose again in Settings → Shelf.";
    }

    JsonObject? Read()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject values) return values;
                break;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (JsonException) { break; }
            // Something else may have it open for a moment.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == 4) break;
                Thread.Sleep(15);
            }
        }
        unreadable = true;
        return null;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (unreadable && File.Exists(file)) File.Move(file, ShelfDisk.Aside(file));
            unreadable = false;
            var temp = file + ".tmp";
            ShelfDisk.WriteThrough(temp, Values.ToJsonString(Json.Indented));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
