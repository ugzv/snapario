using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// How every saved list is written: camelCase names as in the Mac app, enums by name, and
/// missing values left out, so an optional property added later still reads older files.
/// </summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = Make(indented: false);
    public static readonly JsonSerializerOptions Indented = Make(indented: true);

    static JsonSerializerOptions Make(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = indented,
            AllowTrailingCommas = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }

    public static string Write<T>(T value, bool indented = false) => JsonSerializer.Serialize(value, indented ? Indented : Options);

    public static T? Read<T>(string text)
    {
        try { return JsonSerializer.Deserialize<T>(text, Options); }
        catch (JsonException) { return default; }
    }
}
