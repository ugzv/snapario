using System.Text.Json;

namespace Snapario.Core;

public static class Salvage
{
    /// <summary>
    /// A saved list, read entry by entry, so one that cannot be read does not take the rest
    /// with it. <c>Complete</c> is false when anything was left behind, which the next save would
    /// write over.
    /// </summary>
    public static (List<T> Kept, bool Complete) Salvaged<T>(byte[] data)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(data, new JsonDocumentOptions { AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            return ([], false);
        }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array) return ([], false);
            var kept = new List<T>();
            var entries = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                entries++;
                if (element.ValueKind == JsonValueKind.Null) continue;
                try
                {
                    var value = element.Deserialize<T>(Json.Options);
                    if (value is not null) kept.Add(value);
                }
                catch (JsonException)
                {
                }
                catch (NotSupportedException)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }
            return (kept, kept.Count == entries);
        }
    }

    public static (List<T> Kept, bool Complete) Salvaged<T>(string json) => Salvaged<T>(System.Text.Encoding.UTF8.GetBytes(json));
}
