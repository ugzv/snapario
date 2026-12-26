using System.Text.Json;
using System.Text.Json.Nodes;
using Snapario.Core;

namespace Snapario;

/// <summary>
/// The person's choices, kept in settings.json in Snapario's folder: what UserDefaults holds on a
/// Mac, under the same names. Switches default to on.
/// </summary>
static class Setting
{
    public const string Clipboard = "importClipboardImages";
    /// <summary>Set once a picture, or a whole group, was dragged out: the tip that says it can be is done.</summary>
    public const string DraggedOne = "draggedOne", DraggedSet = "draggedSet";
    public const string Downloads = "importDownloads";
    public const string Screenshots = "importScreenshots";
    public const string ScreenshotFolder = "screenshotFolder";
    public const string NameImages = "nameImages";
    public const string SiteIcons = "downloadSiteIcons";
    /// <summary>When Snapario began to look for sharp icons. What it kept before that may have a better one.</summary>
    public const string SharpIconsSince = "sharpIconsSince";
    public const string Opening = "shelfOpening";
    public const string ShelfDelay = "shelfDelay";
    public const string Flight = "captureFlight";
    public const string SnapEdges = "snapEdges";
    public const string Magnifier = "magnifier";
    /// <summary>The shape and colour used last while marking a capture. No colour means the one that stands out from the picture.</summary>
    public const string MarkStyle = "markStyle", MarkColor = "markColor";
    /// <summary>Whether Hide also erases. On until turned off.</summary>
    public const string EraseHidden = "eraseHidden";
    /// <summary>Whether every selection is held to be marked before it is copied. Off unless chosen.</summary>
    public const string MarkFirst = "markFirst";
    /// <summary>Whether marks get numbers: what was chosen last, on a capture or in the editor. Off until then.</summary>
    public const string MarkNumbers = "markNumbers";
    /// <summary>Scrolling right after a screenshot makes it longer.</summary>
    public const string KeepScrolling = "keepScrolling";
    /// <summary>Snapario scrolls the page itself. Off unless turned on.</summary>
    public const string AutoScroll = "autoScroll";
    /// <summary>How many times it was said that scrolling on makes a screenshot longer.</summary>
    public const string ScrollHints = "scrollHints";
    /// <summary>How many times it was offered that Snapario can scroll.</summary>
    public const string AutoScrollOffers = "autoScrollOffers";
    public const string ShowCursor = "recordCursor";
    public const string RecordingLimit = "recordingLimit";
    /// <summary>The system-wide shortcuts the person changed, by ShortcutAction. See HotKeys.</summary>
    public const string Shortcuts = "shortcuts";
    /// <summary>There while Snapario has the Print Screen key from the Snipping Tool. See PrintScreenKey.</summary>
    public const string TookPrintScreen = "tookPrintScreen";
    /// <summary>Where the first-run setup stands: absent, "open", or "done".</summary>
    public const string Setup = "setup";
    public const string SuggestTasks = "suggestTasks";
    /// <summary>Paths, when the person has chosen them. Otherwise they are found.</summary>
    public const string ProjectFolders = "projectFolders";
    public const string LearnPicks = "learnPicks";
    public const string Branding = "branding";
    public const string BlendStrip = "blendStrip";
    public const string ContextStrip = "contextStrip";
    public const string ShrinkCaptures = "shrinkCaptures";
    public const string ShareLight = "shareLight";
    public const string AutomaticUpdates = "automaticUpdates";
    public const string LastUpdateCheck = "lastUpdateCheck";
    /// <summary>The version to announce once it runs. See Updater.</summary>
    public const string UpdateNews = "updateNews";
    // See UsageCount. The days are DailyCount's.
    public const string CountCopies = "countCopies";
    public const string CountTold = "countTold";
    public const string CountFirstDay = "countFirstDay";
    public const string CountLastDay = "countLastDay";

    static readonly SettingsFile file = new(Folders.Data);
    static JsonObject values => file.Values;
    /// <summary>Something to tell the person once the shelf is up.</summary>
    public static string? Notice => file.Notice;
    /// <summary>Called with the name of a setting that changed.</summary>
    public static event Action<string>? Changed;

    /// <summary>True unless the switch was turned off.</summary>
    public static bool On(string name) => values[name] is not JsonValue value || !value.TryGetValue<bool>(out var on) || on;

    public static T? Get<T>(string name)
    {
        try { return values[name] is JsonNode node ? node.Deserialize<T>(Json.Options) : default; }
        catch (JsonException) { return default; }
    }

    public static bool Has(string name) => values.ContainsKey(name);

    /// <summary>Sets a value, or removes it with null so the default applies again.</summary>
    public static void Set<T>(string name, T? value)
    {
        if (value is null) values.Remove(name);
        else values[name] = JsonSerializer.SerializeToNode(value, Json.Options);
        file.Save();
        Changed?.Invoke(name);
    }
}

/// <summary>Where Snapario keeps its files.</summary>
static class Folders
{
    /// <summary>
    /// %LocalAppData%\SnaparioData, or SNAPARIO_DATA for scripted checks: the same folder the
    /// store and the agent server use. Not next to the program, which Velopack replaces with each update.
    /// </summary>
    public static readonly string Data = ShelfDisk.DefaultFolder;
}
