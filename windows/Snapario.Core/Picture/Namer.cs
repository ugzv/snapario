using System.Globalization;
using System.Text.Json;

namespace Snapario.Core;

/// <summary>Names screenshots with the language model on this PC. Nothing leaves it.</summary>
public static class Namer
{
    /// <summary>The model. Null means none is available, and nothing is named.</summary>
    public static ILanguageModel? Model { get; set; }

    const int MaxLength = 60;
    /// <summary>
    /// The model takes only so much text at once, so a picture's text goes to it in pieces
    /// of about this many characters.
    /// </summary>
    const int PieceLength = 1200;

    // What the model is asked to return. It answers in JSON, which is checked below.
    const string NameAnswer = "Reply with only a JSON object like {\"name\": \"...\"}. The name is a short name for what the screenshot shows, 2 to 5 words, like a file name a person would pick. Name the app, site or document and the specific thing on screen. No file extension.";
    const string PeopleAnswer = "Reply with only a JSON object like {\"names\": [\"...\"]}. The names are every name or @handle of a real person in the text, copied exactly as written. Leave out companies, products, apps, places, job titles, buttons and menu items.";

    public static bool IsReady => Model?.IsReady == true;

    /// <summary>
    /// The names of people in the lines of text read from a picture. Which words in running
    /// text are a person's name depends on what is around them, so the model decides. Null
    /// when the model is not ready or could read none of it. A small name tagger is no
    /// stand-in: it takes "CUDA" for a person and misses every handle.
    /// </summary>
    public static async Task<List<string>?> People(IEnumerable<string> lines)
    {
        if (Model is not { IsReady: true } model) return null;
        var pieces = new List<string>();
        foreach (var line in lines)
        {
            if (pieces.Count > 0 && SwiftSupport.Count(pieces[^1]) + SwiftSupport.Count(line) < PieceLength)
                pieces[^1] = pieces[^1] + "\n" + line;
            else
                pieces.Add(line);
        }
        var names = new List<string>();
        var failed = 0;
        foreach (var piece in pieces)
        {
            try
            {
                var answer = await model.Respond("You find the names of people in text read from a screenshot. " + PeopleAnswer,
                    "List the people named in this text:\n\n" + piece);
                if (ParsePeople(answer) is { } found) names.AddRange(found);
                else failed++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                failed++;
            }
        }
        return failed == pieces.Count && pieces.Count != 0 ? null : names;
    }

    /// <summary>Returns null when the model is not ready or gives no usable name.</summary>
    public static async Task<string?> Name(string path, string? app)
    {
        if (Model is not { IsReady: true } model) return null;
        var request = app is null ? "Name this screenshot." : $"Name this screenshot. It was taken in {app}.";
        // The model takes no pictures, so it is told what this one says.
        var text = await Task.Run(() => PrivateDetails.Text(path));
        if (string.IsNullOrEmpty(text)) return null;
        try
        {
            var answer = await model.Respond("You name screenshots so a person can tell them apart at a glance. " + NameAnswer,
                $"{request} It reads:\n\n{Prefix(text, 2000)}");
            return ParseName(answer) is { } name ? FileSafe(name) : null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }

    static string Prefix(string text, int count)
    {
        var elements = StringInfo.ParseCombiningCharacters(text);
        return elements.Length <= count ? text : text[..elements[count]];
    }

    /// <summary>The JSON object in a model's answer, which may come with words or a code fence round it.</summary>
    static JsonElement? Object(string? answer)
    {
        if (answer is null) return null;
        var start = answer.IndexOf('{');
        var end = answer.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            using var document = JsonDocument.Parse(answer[start..(end + 1)]);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The name in an answer such as <c>{"name": "Orders page"}</c>, or null when it is not one.</summary>
    internal static string? ParseName(string? answer) =>
        Object(answer) is { } json && json.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
            ? name.GetString() : null;

    /// <summary>
    /// The names in an answer such as <c>{"names": ["Anna Ruiz"]}</c>, or null when it is not one. Only
    /// plain words that could be a name are kept.
    /// </summary>
    internal static List<string>? ParsePeople(string? answer)
    {
        if (Object(answer) is not { } json || !json.TryGetProperty("names", out var names) || names.ValueKind != JsonValueKind.Array) return null;
        var result = new List<string>();
        foreach (var each in names.EnumerateArray())
        {
            if (each.ValueKind != JsonValueKind.String) continue;
            var name = each.GetString()!.Trim();
            if (name.Length is > 0 and <= 80 && !name.Any(char.IsControl)) result.Add(name);
        }
        return result;
    }

    /// <summary>Makes the name safe to use as a file name.</summary>
    public static string? FileSafe(string raw)
    {
        var spaced = string.Concat(raw.Select(c => c is '/' or ':' or '\\' or '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029' || char.IsControl(c) ? ' ' : c));
        var cleaned = string.Join(" ", SwiftSupport.SplitOn(spaced, ' ')).Trim('.', ' ');
        var name = SwiftSupport.TrimBlanks(Prefix(cleaned, MaxLength));
        return name.Length == 0 ? null : name;
    }
}
