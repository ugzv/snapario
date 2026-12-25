using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// One file on the shelf. Its lists (<see cref="Markers"/>, <see cref="Hidden"/>) are shared
/// between copies: change one by putting a new list in, never by editing the old one.
/// </summary>
public partial record struct ShelfItem
{
    public enum Kinds { Image, Video, File }

    /// <summary>
    /// Where the item came from. Captures and files never share a set.
    /// <c>Snapario</c> is a capture taken with Snapario's own shortcut.
    /// </summary>
    public enum Sources { Clipboard, ScreenshotFolder, Snapario, Downloads, Dropped }

    /// <summary>Fixed membership after a manual merge. Missing on automatically grouped items.</summary>
    public Guid? SetID { get; set; }
    /// <summary>A set pinned on the shelf stays at the top and out of automatic cleanup.</summary>
    public bool? Pinned { get; set; }
    [JsonRequired]
    public Guid Id { get; set; }
    /// <summary>The file's path.</summary>
    [JsonRequired]
    public string Url { get; set; }
    [JsonRequired]
    public Kinds Kind { get; set; }
    [JsonRequired]
    public Sources Source { get; set; }
    [JsonRequired]
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Name of the app in front when the item arrived.</summary>
    public string? SourceApp { get; set; }
    /// <summary>That app's bundle identifier, used to show its icon.</summary>
    public string? SourceBundleID { get; set; }
    /// <summary>The site a download came from or a capture shows, such as "github.com".</summary>
    public string? SourceHost { get; set; }
    /// <summary>A short name for what a capture shows: its page or window title, or one made on device.</summary>
    public string? Title { get; set; }
    /// <summary>
    /// The name, without its extension, that the item goes out under when its title came
    /// after its file was written. Null goes out under the file's own name. See <see cref="Naming"/>.
    /// </summary>
    public string? FileName { get; set; }
    /// <summary>The project the item is from, by its folder's name. Null for none.</summary>
    public string? Project { get; set; }
    /// <summary>What its project rests on. Null until it has been looked for.</summary>
    public ProjectEvidence? ProjectFrom { get; set; }
    /// <summary>The full address of the page a capture shows.</summary>
    public string? PageURL { get; set; }
    /// <summary>Numbered spots the user marked on the picture, each with a note.</summary>
    public Marker[]? Markers { get; set; }
    /// <summary>Whether the marks carry numbers. Null for no choice, which is without.</summary>
    public Numbering? Numbering { get; set; }
    /// <summary>
    /// Parts of the picture covered up before it is handed out, such as an email or a key.
    /// Areas that are switched off stay on file, so showing them again and hiding them again
    /// are both one click.
    /// </summary>
    public HiddenArea[]? Hidden { get; set; }
    [JsonInclude, JsonPropertyName("searchedForPrivate")]
    internal bool? SearchedForPrivate { get; set; }
    [JsonInclude, JsonPropertyName("searchedForPeople")]
    internal bool? SearchedForPeople { get; set; }

    /// <summary>The levels the picture has been searched for.</summary>
    [JsonIgnore]
    public PrivacyLevel Searched
    {
        readonly get
        {
            var levels = PrivacyLevel.None;
            if (SearchedForPrivate == true) levels |= PrivacyLevel.Details;
            if (SearchedForPeople == true) levels |= PrivacyLevel.People;
            return levels;
        }
        set
        {
            SearchedForPrivate = value.Contains(PrivacyLevel.Details) ? true : null;
            SearchedForPeople = value.Contains(PrivacyLevel.People) ? true : null;
        }
    }

    /// <summary>
    /// True while a capture from a source set to be hidden is still being checked. Nothing
    /// of it goes out until then.
    /// </summary>
    public bool? AwaitingCheck { get; set; }
    /// <summary>True for a capture from such a source: its words stay in, even with nothing covered.</summary>
    public bool? Guarded { get; set; }
    /// <summary>
    /// When notes or hidden parts were last changed by hand. A picture that was worked on
    /// is finished business: later captures start a new set instead of joining its set.
    /// </summary>
    public DateTimeOffset? MarkedUpAt { get; set; }
    /// <summary>
    /// Where on the screens a Snapario capture was taken, in points from the top left of
    /// the main screen, so the same place can be captured again.
    /// </summary>
    public Area? CapturedArea { get; set; }
    /// <summary>The window a Snapario capture picked, while that window is still open.</summary>
    public uint? CapturedWindow { get; set; }
    /// <summary>Presentation for exports. Legacy screenshots already contain their original framing.</summary>
    public CaptureFrame? Frame { get; set; }
    public Guid? DesktopImage { get; set; }
    /// <summary>How long a recording runs, in seconds.</summary>
    public double? Duration { get; set; }
    /// <summary>Pixel size, used to spot the same capture arriving twice.</summary>
    public int? PixelWidth { get; set; }
    public int? PixelHeight { get; set; }
    /// <summary>Set when the item was dragged out or copied.</summary>
    public DateTimeOffset? UsedAt { get; set; }
    /// <summary>The app it went to, by its program's file name, when a drop or a paste told.</summary>
    public string? UsedIn { get; set; }
    /// <summary>True when the file lives in Snapario's own folder and may be deleted with the item.</summary>
    [JsonRequired]
    public bool OwnsFile { get; set; }

    /// <summary>Whether the marks are numbered where the picture is shown and sent.</summary>
    [JsonIgnore]
    public readonly bool ShowsNumbers => NumberingRules.Shows(Numbering, Markers?.Length ?? 0);

    public ShelfItem(
        string url, Kinds kind, Sources source, DateTimeOffset createdAt,
        string? sourceApp = null, int? pixelWidth = null, int? pixelHeight = null,
        DateTimeOffset? usedAt = null, bool ownsFile = false, Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        Url = url;
        Kind = kind;
        Source = source;
        CreatedAt = createdAt;
        SourceApp = sourceApp;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        UsedAt = usedAt;
        OwnsFile = ownsFile;
    }

    /// <summary>The title, or the file's name while it has none.</summary>
    [JsonIgnore]
    public readonly string DisplayName => Title ?? SwiftSupport.LastPathComponent(Url);

    /// <summary>The name, without its extension, that the item goes out under while its words may go.</summary>
    [JsonIgnore]
    public readonly string FileStem => FileName ?? SwiftSupport.NameWithoutExtension(Url);

    /// <summary>True when the title gives no more than the app does, so a model may name the picture.</summary>
    [JsonIgnore]
    public readonly bool TitleSaysLittle => Naming.SaysLittle(Title, SourceApp);

    /// <summary>A picture that may be shown, changed and handed out: not one still being checked.</summary>
    [JsonIgnore]
    public readonly bool IsReadyPicture => Kind == Kinds.Image && AwaitingCheck != true;

    /// <summary>Records that the picture was just worked on, or that it is back to plain.</summary>
    public void StampMarkup()
    {
        MarkedUpAt = (Markers ?? []).Length == 0 && Covered.Length == 0 ? null : DateTimeOffset.Now;
    }

    /// <summary>The areas that are covered right now.</summary>
    [JsonIgnore]
    public readonly HiddenArea[] Covered => (Hidden ?? []).Covered();

    /// <summary>What one press of "hide or show private details" should do next.</summary>
    public enum PrivacySteps
    {
        /// <summary>Something is covered: show it all again.</summary>
        Show,
        /// <summary>Areas are on file but none is covered: cover them all.</summary>
        Hide,
        /// <summary>Nothing on file and the picture was never searched: search it, then cover.</summary>
        Search,
        /// <summary>Searched, and nothing private is in it.</summary>
        Nothing,
    }

    public readonly PrivacySteps PrivacyStep(PrivacyLevel? level = null, bool onlyFound = false)
    {
        var chosen = level ?? PrivacyLevel.Details;
        var areas = (Hidden ?? []).At(chosen, onlyFound);
        if (areas.Covered().Length != 0) return PrivacySteps.Show;
        if (areas.Length != 0) return PrivacySteps.Hide;
        return Searched.Contains(chosen) ? PrivacySteps.Nothing : PrivacySteps.Search;
    }
}

public static class ShelfSources
{
    public static bool IsCapture(this ShelfItem.Sources source) =>
        source is ShelfItem.Sources.Clipboard or ShelfItem.Sources.ScreenshotFolder or ShelfItem.Sources.Snapario;

    /// <summary>The name an item's source is saved under, as the Mac saves it.</summary>
    public static string RawValue(this ShelfItem.Sources source) => source switch
    {
        ShelfItem.Sources.Clipboard => "clipboard",
        ShelfItem.Sources.ScreenshotFolder => "screenshotFolder",
        ShelfItem.Sources.Snapario => "snapario",
        ShelfItem.Sources.Downloads => "downloads",
        _ => "dropped",
    };
}

/// <summary>A plain box on the screens, in points.</summary>
public record struct Area
{
    [JsonRequired]
    public double X { get; set; }
    [JsonRequired]
    public double Y { get; set; }
    [JsonRequired]
    public double Width { get; set; }
    [JsonRequired]
    public double Height { get; set; }

    public Area(Rect rect)
    {
        (X, Y, Width, Height) = (rect.MinX, rect.MinY, rect.Width, rect.Height);
    }

    [JsonIgnore]
    public readonly Rect Rect => new(X, Y, Width, Height);
}
