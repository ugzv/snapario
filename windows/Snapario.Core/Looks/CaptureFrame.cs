using System.Text.Json;
using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// What the shared copy of a picture sits on, and its shape. Its dimensions follow the picture in
/// pixels, so a capture on a high-density display and a repeat on another have the same proportions.
///
/// These are saved with the pictures. A missing choice is left to Snapario, and unknown ones
/// are skipped, so choices can be added and removed without breaking what was saved.
/// </summary>
public partial record struct CaptureFrame
{
    [JsonConverter(typeof(BackgroundConverter))]
    public enum Backgrounds { Clean, Adaptive, Studio, Ember, Tide, Summit, Desktop, Transparent, Solid, Custom }

    [JsonConverter(typeof(JsonStringEnumConverter<Canvases>))]
    public enum Canvases
    {
        [JsonStringEnumMemberName("Original")] Original,
        [JsonStringEnumMemberName("1:1")] Square,
        [JsonStringEnumMemberName("4:5")] Portrait,
        [JsonStringEnumMemberName("16:9")] Wide,
        [JsonStringEnumMemberName("9:16")] Story,
        [JsonStringEnumMemberName("Custom")] Custom,
    }

    [JsonConverter(typeof(JsonStringEnumConverter<Positions>))]
    public enum Positions
    {
        [JsonStringEnumMemberName("Top left")] TopLeft,
        [JsonStringEnumMemberName("Top right")] TopRight,
        [JsonStringEnumMemberName("Bottom left")] BottomLeft,
        [JsonStringEnumMemberName("Bottom right")] BottomRight,
    }

    public CaptureFrame() : this(Backgrounds.Clean) { }

    public CaptureFrame(Backgrounds background) { Background = background; }

    // The choices are named on the property, not the enum: a converter in Json.Options would win over one on the type.
    [JsonConverter(typeof(BackgroundConverter))]
    public Backgrounds Background { get; set; }
    /// <summary>The info strip. Null follows the sharing settings and lets small crops omit it.</summary>
    public bool? Footer { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter<Canvases>))]
    public Canvases? Canvas { get; set; }
    /// <summary>For the custom canvas, in pixels.</summary>
    public Size? CustomSize { get; set; }
    /// <summary>The room round the picture and the radius of its corners, in shares of its shorter side.</summary>
    public double? InsetShare { get; set; }
    public double? Rounding { get; set; }
    /// <summary>0 for no shadow.</summary>
    public double? ShadowStrength { get; set; }
    public const double DefaultShadowStrength = 0.28;
    /// <summary>For a wallpaper or a picture of one's own, in shares of its shorter side.</summary>
    public double? Blur { get; set; }
    /// <summary>How much the folds of Adaptive and Studio bend.</summary>
    public double? PatternStrength { get; set; }
    public const double DefaultPatternStrength = 0.5;
    /// <summary>For the solid background, as 0xRRGGBB.</summary>
    public uint? Color { get; set; }
    /// <summary>The picture behind a custom background, and the logo on top, in the style library.</summary>
    public Guid? Wallpaper { get; set; }
    public Guid? Watermark { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter<Positions>))]
    public Positions? Position { get; set; }
    /// <summary>The corner that was measured when the picture was taken.</summary>
    [JsonInclude, JsonPropertyName("cornerShare")]
    internal double CornerShare { get; set; }
    /// <summary>No longer choices. Version 0.1.123 and earlier can't read a saved frame without them.</summary>
    [JsonInclude, JsonPropertyName("padding")]
    internal string? Padding { get; set; } = "regular";
    [JsonInclude, JsonPropertyName("shadow")]
    internal bool? Shadow { get; set; } = true;

    public static CaptureFrame Selection(ScreenBox box)
    {
        var shortSide = Math.Min(box.Rect.Width, box.Rect.Height);
        if (box.Kind != ScreenBox.Kinds.Surface || shortSide <= 0) return new();
        return new(Backgrounds.Adaptive) { CornerShare = Math.Min(0.5, Math.Max(0, (box.CornerRadius ?? 0) / shortSide)) };
    }

    public readonly double Radius(double shortSide, PixelImage? image = null)
    {
        if (Rounding != null || CornerShare > 0)
            return Math.Min(0.5, Math.Max(0, Rounding ?? CornerShare)) * shortSide;
        if (Background != Backgrounds.Adaptive || image is null) return 0;
        double sourceSide = Math.Min(image.Width, image.Height);
        const double share = 0.012;
        var radius = share * sourceSide;
        if (radius < 2 || Inset(sourceSide) <= 0 || !HasPlainCorners(image, radius)) return 0;
        return share * shortSide;
    }

    public readonly double Inset(double shortSide)
    {
        if (Background == Backgrounds.Clean) return 0;
        if (InsetShare is double share) return (Math.Min(0.5, Math.Max(0, share)) * shortSide).Rounded();
        return Math.Max(1, Math.Min(shortSide * 0.24, Math.Max(shortSide * 0.065, 2.4 * Math.Sqrt(shortSide))).Rounded());
    }

    /// <summary>
    /// Leave room for the shadow to fade before the footer or canvas edge.
    /// Extra padding shouldn't lift a small control further off the page.
    /// </summary>
    public readonly (double Strength, double Blur, double Drop)? ShadowStyle(double shortSide, double clearance, Func<double> backgroundLight)
    {
        if (Background == Backgrounds.Clean || clearance <= 0) return null;
        var span = Math.Min(clearance, shortSide * 0.1);
        var strength = ShadowStrength ?? (DefaultShadowStrength + (0.5 - backgroundLight()) * 0.16);
        if (strength <= 0.01) return null;
        return (strength, span * 0.56, span * 0.12);
    }

    /// <summary>
    /// The credit shares the time's line. Drop it together with its separator
    /// if it would shorten the metadata. The title still has the full width.
    /// </summary>
    public readonly (bool ShowCredit, double Inset) FooterLayout(double available, double title, double details, double credit)
    {
        var show = credit > 0 && details > 0 && details + credit <= available;
        var longest = Math.Max(title, details + (show ? credit : 0));
        return (show, Background == Backgrounds.Adaptive ? Math.Max(0, Math.Floor((available - longest) / 2)) : 0);
    }

    public readonly bool IncludesStrip(Size size, double height, bool enabled)
    {
        if (size.Width < 160) return false;
        return Footer ?? (enabled && height <= size.Height * 0.4);
    }

    /// <summary>The backgrounds shown side by side, in this order. The others are under More.</summary>
    public static readonly Backgrounds[] Looks =
        [Backgrounds.Clean, Backgrounds.Adaptive, Backgrounds.Studio, Backgrounds.Ember, Backgrounds.Tide, Backgrounds.Summit, Backgrounds.Desktop];

    /// <summary>The same design on another background, with <paramref name="image"/> behind an imported one.</summary>
    public readonly CaptureFrame On(Backgrounds background, Guid? image = null) => this with { Background = background, Wallpaper = image };

    /// <summary>The next background that Snapario draws itself, for a button that steps through them.</summary>
    [JsonIgnore]
    public readonly CaptureFrame Next
    {
        get
        {
            var drawn = Looks.Where(b => b != Backgrounds.Clean && b != Backgrounds.Desktop).ToArray();
            var at = Array.IndexOf(drawn, Background);
            return On(drawn[at < 0 ? 0 : (at + 1) % drawn.Length]);
        }
    }

    /// <summary>The detected corner is part of the subject, not the design.</summary>
    public readonly CaptureFrame Applying(CaptureFrame? source) => this with { CornerShare = source?.CornerShare ?? 0 };

    [JsonIgnore]
    public readonly bool Decorated => Background != Backgrounds.Clean || (Canvas ?? Canvases.Original) != Canvases.Original || Watermark != null;

    /// <param name="Picture">Bottom-left canvas coordinates, above the reserved footer.</param>
    public readonly record struct Layout(Size Size, Rect Picture, double Gap);

    public const int MinimumSide = 128;
    public const int MaximumSide = 6144;

    /// <summary>
    /// A fixed canvas always includes the footer. A shape grows round the source, which keeps its
    /// own pixels: even a hair of scaling blurs small type. Only a canvas at its largest, or one
    /// of a custom size, has the source scaled to fit.
    /// </summary>
    public readonly Layout? LayoutFor(Size source, double footer = 0)
    {
        if (Math.Min(source.Width, source.Height) <= 0 || !double.IsFinite(source.Width) || !double.IsFinite(source.Height)
            || !double.IsFinite(footer) || footer < 0) return null;
        var gap = Inset(Math.Min(source.Width, source.Height));
        var padded = new Size(source.Width + 2 * gap, source.Height + 2 * gap);
        Size size;
        switch (Canvas ?? Canvases.Original)
        {
            case Canvases.Original:
                size = new(padded.Width, padded.Height + footer);
                break;
            case Canvases.Custom:
                if (CustomSize is not Size custom || !new[] { custom.Width, custom.Height }.All(v =>
                        double.IsFinite(v) && v.Rounded() == v && v >= MinimumSide && v <= MaximumSide)) return null;
                size = custom;
                break;
            case var format:
                var (w, h) = format switch
                {
                    Canvases.Portrait => (4.0, 5.0),
                    Canvases.Wide => (16.0, 9.0),
                    Canvases.Story => (9.0, 16.0),
                    _ => (1.0, 1.0),
                };
                var units = Math.Min(Math.Floor(MaximumSide / Math.Max(w, h)), Math.Ceiling(Math.Max(padded.Width / w, (padded.Height + footer) / h)));
                size = new(w * units, h * units);
                break;
        }
        if (size.Height <= footer) return null;
        var fit = Math.Min(size.Width / padded.Width, (size.Height - footer) / padded.Height);
        var scale = Canvas == Canvases.Custom ? fit : Math.Min(1, fit);
        double width = source.Width * scale, height = source.Height * scale;
        double x = (size.Width - width) / 2, y = (size.Height + footer - height) / 2;
        // Half a pixel off blurs as much as scaling does.
        if (scale == 1) (x, y) = (Math.Floor(x), Math.Floor(y));
        var rect = new Rect(x, y, width, height);
        return new Layout(size, rect, gap * scale);
    }

    /// <summary>A background that is no longer drawn becomes Adaptive. Failing here would lose the whole saved item.</summary>
    sealed class BackgroundConverter : JsonConverter<Backgrounds>
    {
        public override Backgrounds Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && Enum.TryParse<Backgrounds>(reader.GetString(), ignoreCase: true, out var value)
                ? value : Backgrounds.Adaptive;

        public override void Write(Utf8JsonWriter writer, Backgrounds value, JsonSerializerOptions options) =>
            writer.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));
    }
}
