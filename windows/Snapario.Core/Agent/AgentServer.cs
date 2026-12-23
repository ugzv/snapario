using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Snapario.Core;

/// <summary>
/// Lets an agent read the shelf itself, so nothing has to be dragged to it.
///
/// It speaks the Model Context Protocol over standard input and output: the agent's app starts
/// <c>snapario-mcp.exe</c> and sends one JSON message per line. It runs as its own process, so it
/// reads the shelf as last saved and tells the running app what was fetched, through a file
/// (see <see cref="FetchedFolder"/>).
/// </summary>
public sealed class AgentServer
{
    const string ToolName = "shelf";

    /// <summary>Shown to an agent from the start of a session, before it has loaded the tool.</summary>
    public const string Instructions =
        "Snapario holds the user's recent screenshots and downloads. When they point at something "
        + "they captured or downloaded without attaching it, even loosely (\"I just grabbed the "
        + "error\"), call the shelf tool before searching folders or asking them to attach it. "
        + "Fetching marks items as used on their shelf, so call it only for such a request.";

    public const string ToolDescription =
        "Find recent screenshots, recordings and files the user refers to without attaching. "
        + "Each available item includes its file path, source if known and any notes. "
        + "Use note numbers when \"numbered\" is true and coordinates otherwise. "
        + "Coordinates are fractions of the picture’s width and height, "
        + "measured from the top left. Box dimensions use the same units. "
        + "Read the list first. Open only the pictures needed for the request. "
        + "For recordings, use the key frames instead of the video. "
        + "For a long page, open its parts instead of the whole picture.";

    const int MaxSets = 5;

    static readonly JsonSerializerOptions Output = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly ShelfDisk disk;
    readonly Func<ShelfItem, IReadOnlyList<KeyFrame>> frames;
    readonly Func<DateTimeOffset> now;

    /// <param name="disk">The shelf to read. Defaults to the person's own.</param>
    /// <param name="frames">The key frames of a recording. Defaults to those in the shelf's <c>Frames</c> folder.</param>
    /// <param name="now">What time it is, for saying how old a set is.</param>
    public AgentServer(ShelfDisk? disk = null, Func<ShelfItem, IReadOnlyList<KeyFrame>>? frames = null, Func<DateTimeOffset>? now = null)
    {
        this.disk = disk ?? new ShelfDisk();
        this.frames = frames ?? (item => item.Kind == ShelfItem.Kinds.Video ? KeyFrames.Read(this.disk.FramesFor(item.Id)) : []);
        this.now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>Where a notice of each fetch is written, for the running app to read.</summary>
    public static string FetchedFolder(string dataFolder) => Path.Combine(dataFolder, "Agent", "fetched");

    /// <summary>
    /// The ids of the items agents fetched since this was last called, oldest fetch first. The
    /// notices are deleted. The app calls this when <see cref="FetchedFolder"/> changes, and
    /// marks the items used (without leaving the shelf, as it would for a drag).
    /// </summary>
    public static List<Guid> CollectFetched(string dataFolder)
    {
        var folder = FetchedFolder(dataFolder);
        var ids = new List<Guid>();
        if (!Directory.Exists(folder)) return ids;
        string[] files;
        try { files = Directory.GetFiles(folder, "*.ids"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ids; }
        foreach (var file in files.OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                string text;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream)) text = reader.ReadToEnd();
                File.Delete(file);
                foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (Guid.TryParse(part, out var id)) ids.Add(id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return ids;
    }

    /// <summary>Answers the messages on <paramref name="input"/>, one line each, until it ends.</summary>
    public void Run(TextReader input, TextWriter output)
    {
        while (input.ReadLine() is string line)
        {
            if (Handle(line) is not string answer) continue;
            output.Write(answer + "\n");
            output.Flush();
        }
    }

    /// <summary>The answer to one message, as one line of JSON. Null for a notice, and for a line that is no message.</summary>
    public string? Handle(string line)
    {
        JsonObject message;
        try { message = JsonNode.Parse(line) as JsonObject ?? throw new JsonException(); }
        catch (JsonException) { return null; }
        // A message without an id is a notice and gets no answer.
        if (Text(message["method"]) is not string method || !message.TryGetPropertyValue("id", out var rawId)) return null;
        var id = rawId?.DeepClone();
        var parameters = message["params"] as JsonObject ?? new JsonObject();
        switch (method)
        {
            case "initialize":
                return Result(id, new JsonObject
                {
                    ["protocolVersion"] = Text(parameters["protocolVersion"]) ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "snapario", ["version"] = "1" },
                    ["instructions"] = Instructions,
                });
            case "ping":
                return Result(id, new JsonObject());
            case "tools/list":
                return Result(id, new JsonObject { ["tools"] = new JsonArray(Tool()) });
            case "tools/call" when Text(parameters["name"]) == ToolName:
                var arguments = parameters["arguments"] as JsonObject;
                var wanted = Whole(arguments?["sets"]) ?? (arguments?["find"] is null ? 1 : MaxSets);
                var (text, items) = Shelf(Math.Min(Math.Max(wanted, 1), MaxSets), Text(arguments?["find"]) ?? "");
                return Result(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
                    ["structuredContent"] = new JsonObject { ["items"] = items },
                });
            default:
                return Write(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id,
                    ["error"] = new JsonObject { ["code"] = -32601, ["message"] = $"Unknown method: {method}" },
                });
        }
    }

    static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A JSON number that is a whole number, as Swift's <c>as? Int</c> takes it.</summary>
    static int? Whole(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<int>(out var whole)) return whole;
        return value.TryGetValue<double>(out var number) && number == Math.Floor(number) && Math.Abs(number) < int.MaxValue ? (int)number : null;
    }

    static JsonObject Tool() => new()
    {
        ["name"] = ToolName,
        ["description"] = ToolDescription,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["sets"] = new JsonObject
                {
                    ["type"] = "integer", ["minimum"] = 1, ["maximum"] = MaxSets,
                    ["description"] = $"Number of recent sets to return. Defaults to 1, or {MaxSets} when searching.",
                },
                ["find"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "Search the shelf by project folder, app, site, title or filename. Each item must match every word.",
                },
            },
        },
    };

    /// <summary>
    /// Keep the text response for older clients. Both responses point at the same clean
    /// picture, with covers and numbered notes baked in.
    /// </summary>
    (string Text, JsonArray Items) Shelf(int count, string find)
    {
        if (disk.Items() is not { } saved) return ("Snapario couldn’t read the shelf. Try again.", []);
        var items = saved.Where(i => File.Exists(i.Url)).ToList();
        ClearPictures(items.Select(i => ShelfIds.Text(i.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var sets = Grouper.Sets(items).Matching(find);
        sets = sets.Skip(Math.Max(0, sets.Count - count)).Reverse().ToList();
        if (sets.Count == 0)
            return (find.Length == 0 ? "The shelf is empty." : $"Nothing on the shelf matches “{find}”.", []);

        var entries = new JsonArray();
        var given = new List<Guid>();
        var options = Annotator.Options.Agent;
        // Without all the rules, nobody can say which recordings they withhold.
        var rules = disk.Rules();
        var current = now();
        var text = string.Join("\n\n", sets.Select((set, index) =>
        {
            var heading = $"Set {index + 1}: {set.Items.Length} item{(set.Items.Length == 1 ? "" : "s")}, newest {RelativeAge(set.Newest, current)}";
            var shared = set.Items.Where(item => rules is null ? item.Kind != ShelfItem.Kinds.Video
                : !rules.Withholds(item, Browser.IsOne(item.SourceBundleID))).ToList();
            var kept = set.Items.Length - shared.Count;
            var reason = rules is null ? "because Snapario couldn’t read the privacy rules." : "by privacy rules. Snapario can’t hide details in video.";
            var note = kept == 0 ? "" : $"\n{kept} recording{(kept == 1 ? "" : "s")} withheld {reason}";
            return heading + note + "\n" + ShelfStore.Details(shared, frames, item =>
            {
                var target = Path.Combine(disk.Agent, ShelfIds.Text(item.Id));
                DeleteFolder(target);
                var file = item.Kind == ShelfItem.Kinds.Image && (item.Source.IsCapture() || Annotator.HasAdditions(item, options))
                    ? Annotator.Export(item, options, target) : item.Handout(null);
                if (file is null) return null;
                var entry = new JsonObject
                {
                    ["file"] = file,
                    ["set"] = index + 1,
                    ["source"] = new JsonObject(item.AgentSource.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
                    ["type"] = item.Kind.ToString().ToLowerInvariant(),
                    ["protected"] = item.KeepsWordsIn,
                    ["numbered"] = item.ShowsNumbers,
                };
                var notes = new JsonArray();
                var marks = item.Markers ?? [];
                for (var n = 0; n < marks.Length; n++)
                {
                    var note = new JsonObject { ["number"] = n + 1, ["text"] = marks[n].Note, ["x"] = marks[n].X, ["y"] = marks[n].Y };
                    if (marks[n].Width is double width && marks[n].Height is double height)
                    {
                        note["width"] = width;
                        note["height"] = height;
                    }
                    notes.Add(note);
                }
                entry["notes"] = notes;
                entries.Add(entry);
                given.Add(item.Id);
                return file;
            }, file =>
            {
                var made = Parts(file);
                if (made.Count != 0 && entries.Count != 0) entries[^1]!["parts"] = new JsonArray(made.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());
                return made;
            });
        }));

        Notify(given.Select(ShelfIds.Text));
        return (text, entries);
    }

    /// <summary>Rows in one part of a long page. Models shrink anything much larger.</summary>
    const int PartHeight = 1600;

    /// <summary>A long page in parts that can be read, written beside it. None for any other picture.</summary>
    List<string> Parts(string file)
    {
        var parts = new List<string>();
        if (!file.StartsWith(disk.Agent, StringComparison.OrdinalIgnoreCase) || Upright.PixelSize(file) is not { } size
            || size.Height <= Annotator.MaxLongSide || !TallPicture.IsTall(new Size(size.Width, size.Height))
            || Upright.Image(file) is not { } image) return parts;
        var rows = TallPicture.Parts(image, PartHeight);
        for (var i = 0; i < rows.Count; i++)
        {
            var part = Path.Combine(Path.GetDirectoryName(file)!, $"Part {i + 1}.png");
            var (from, to) = rows[i];
            if (image.Cropping(new Rect(0, from, image.Width, to - from)) is { } cut && cut.WritePng(part)) parts.Add(part);
        }
        return parts;
    }

    /// <summary>
    /// How long ago, as Swift writes a relative date with named parts: "now", "5 minutes ago",
    /// "yesterday", "last week".
    /// </summary>
    internal static string RelativeAge(DateTimeOffset date, DateTimeOffset now)
    {
        var seconds = (now - date).TotalSeconds;
        string Ago(long n, string unit) => $"{n.ToString(CultureInfo.InvariantCulture)} {unit}{(n == 1 ? "" : "s")} ago";
        if (seconds < 60) return "now";
        var minutes = (long)(seconds / 60);
        if (minutes < 60) return Ago(minutes, "minute");
        var hours = minutes / 60;
        if (hours < 24) return Ago(hours, "hour");
        var days = hours / 24;
        if (days < 7) return days == 1 ? "yesterday" : Ago(days, "day");
        if (days < 30) return days < 14 ? "last week" : Ago(days / 7, "week");
        if (days < 365) return days < 60 ? "last month" : Ago(days / 30, "month");
        var years = days / 365;
        return years == 1 ? "last year" : Ago(years, "year");
    }

    /// <summary>Tells the running app which items were fetched: one file for each fetch, written whole.</summary>
    void Notify(IEnumerable<string> ids)
    {
        try
        {
            var folder = FetchedFolder(disk.Folder);
            Directory.CreateDirectory(folder);
            var name = $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():D15}-{Guid.NewGuid().ToString("N")[..8]}";
            var temp = Path.Combine(folder, name + ".tmp");
            File.WriteAllText(temp, string.Join(",", ids));
            File.Move(temp, Path.Combine(folder, name + ".ids"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Removes pictures made for items that have since left the shelf.</summary>
    void ClearPictures(HashSet<string> keeping)
    {
        if (!Directory.Exists(disk.Agent)) return;
        try
        {
            foreach (var entry in Directory.GetFileSystemEntries(disk.Agent))
            {
                var name = Path.GetFileName(entry);
                if (keeping.Contains(name) || name == "fetched") continue;
                if (Directory.Exists(entry)) DeleteFolder(entry);
                else File.Delete(entry);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void DeleteFolder(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string Result(JsonNode? id, JsonObject result) => Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });

    static string Write(JsonObject message) => message.ToJsonString(Output);
}
