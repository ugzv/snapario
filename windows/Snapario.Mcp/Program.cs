// The agent server's entry point. The server itself is in Snapario.Core (Agent/), so it is
// tested on any system. An agent starts this program and talks to it over standard input and
// output, one JSON message a line.
using System.Text;
using System.Text.Json.Nodes;
using Snapario.Core;

var disk = new ShelfDisk();
// The app keeps its choices in settings.json; whether captures are shrunk for an agent is one.
Annotator.Options.ShrinkCaptures = () =>
{
    try
    {
        return JsonNode.Parse(File.ReadAllText(Path.Combine(disk.Folder, "settings.json")))?[SettingKeys.ShrinkCaptures] is not JsonValue value
            || !value.TryGetValue<bool>(out var on) || on;
    }
    catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
    {
        return true;
    }
};

using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
Redactor.Painter = Snapario.ErasePainter.Paint;
new AgentServer(disk).Run(input, output);
return 0;
