using System.Text.Json;

namespace Snapario.Capture;

/// <summary>
/// The folders that what was captured may have been working in, read the moment it is captured:
/// a second later another tab may be in front.
/// </summary>
static class WorkingFolders
{
    /// <summary>
    /// One folder when it is sure, several when any of them may be it, and null among them for a
    /// place with no folder here. Empty when the app has no terminals.
    /// </summary>
    public static List<string?> Of(CapturedWindow window)
    {
        try
        {
            if (window.Title is string title && CodexFolder(title) is string folder) return [folder];
            // Only the front window's tab is the last one used.
            return window.IsFrontWindow ? OpenTabs.Folders(window.ProcessId) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>
    /// The folder of the Codex session a window is titled after, as ChatGPT titles its own. Null
    /// when no session has that name, or several do in different folders.
    /// </summary>
    static string? CodexFolder(string title)
    {
        var codex = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var indexFile = Path.Combine(codex, "session_index.jsonl");
        if (!File.Exists(indexFile)) return null;
        // A session renamed has a line for each name, and the last one counts.
        var names = new Dictionary<string, string>();
        foreach (var line in File.ReadLines(indexFile))
        {
            try
            {
                using var session = JsonDocument.Parse(line);
                var root = session.RootElement;
                if (root.TryGetProperty("id", out var id) && root.TryGetProperty("thread_name", out var name)
                    && id.GetString() is string key && name.GetString() is string value) names[key] = value;
            }
            catch (JsonException) { }
        }
        var ids = names.Where(n => n.Value == title).Select(n => n.Key).ToList();
        var sessions = Path.Combine(codex, "sessions");
        if (ids.Count == 0 || !Directory.Exists(sessions)) return null;
        // Each session's file is named for its id, and its first line says where it runs.
        var folders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(sessions, "*.jsonl", SearchOption.AllDirectories))
        {
            if (!ids.Any(id => file.EndsWith(id + ".jsonl", StringComparison.Ordinal))) continue;
            if (FirstLine(file) is not byte[] first) continue;
            try
            {
                using var opening = JsonDocument.Parse(first);
                if (opening.RootElement.TryGetProperty("payload", out var payload) && payload.TryGetProperty("cwd", out var cwd)
                    && cwd.GetString() is string folder) folders.Add(folder);
            }
            catch (JsonException) { }
        }
        return folders.Distinct().Count() == 1 ? folders[0] : null;
    }

    /// <summary>A session's file can be very long, and its first line holds all that is needed.</summary>
    static byte[]? FirstLine(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var line = new List<byte>();
        var part = new byte[65536];
        while (line.Count < 4_000_000)
        {
            var count = stream.Read(part, 0, part.Length);
            if (count <= 0) break;
            var end = Array.IndexOf(part, (byte)'\n', 0, count);
            if (end >= 0)
            {
                line.AddRange(part.AsSpan(0, end).ToArray());
                return line.ToArray();
            }
            line.AddRange(part.AsSpan(0, count).ToArray());
        }
        return line.ToArray();
    }
}
