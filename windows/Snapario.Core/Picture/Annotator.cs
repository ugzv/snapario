using SkiaSharp;
using NoteLayoutType = Snapario.Core.NoteLayout;

namespace Snapario.Core;

/// <summary>
/// All destinations use the same covers and numbered notes. Only a presentation
/// copy can include a frame, source strip or branding.
/// </summary>
public static class Annotator
{
    /// <summary>
    /// The usual note colour, for places that do not look at the picture, such as the dots
    /// on a shelf thumbnail.
    /// </summary>
    public static readonly SKColor MarkerColor = NoteLayoutType.Palette[0];

    /// <summary>
    /// A capture's longer side is brought down to this many pixels. Vision models shrink
    /// larger pictures themselves, so the extra pixels only cost upload time. A Retina
    /// capture of a full window stays easy to read at this size.
    /// </summary>
    public const int MaxLongSide = 2000;
    /// <summary>A long page is brought down by its width instead, or its words would be too small to read.</summary>
    public const int MaxTallWidth = 1600;

    /// <summary>How much smaller a picture of this size is made, 1 for the same size.</summary>
    static double Fitting(int width, int height)
    {
        if (width <= 0 || height <= 0) return 1;
        return TallPicture.IsTall(new Size(width, height))
            ? Math.Min(1, (double)MaxTallWidth / width)
            : Math.Min(1, (double)MaxLongSide / Math.Max(width, height));
    }

    /// <summary>What to add to a picture on its way out.</summary>
    public record struct Options
    {
        public bool Context { get; set; }
        public bool Shrink { get; set; }
        public bool Presentation { get; set; }
        public bool Branding { get; set; }
        public bool BlendStrip { get; set; }
        /// <summary>Whether a heavy picture goes out as a JPEG.</summary>
        public bool Light { get; set; }
        /// <summary>The wallpaper on screen now, for an item that has not kept the one it was taken on.</summary>
        public PixelImage? Wallpaper { get; set; }
        public Guid? DesktopID { get; set; }
        /// <summary>The folder of the style library, where an imported picture is kept as <c>ID.png</c> (the ID in capitals).</summary>
        public string? Assets { get; set; }
        public string? Favicons { get; set; }
        public string[] Projects { get; set; }
        /// <summary>
        /// Loads a picture of the style library. Without one, <see cref="Assets"/> is looked in. The
        /// store fills it when it keeps the library itself.
        /// </summary>
        public Func<Guid?, PixelImage?>? AssetLoader { get; set; }

        public Options(bool context, bool shrink, bool presentation = false, bool branding = true, bool blendStrip = true,
            PixelImage? wallpaper = null, Guid? desktopID = null, string? assets = null, string? favicons = null, string[]? projects = null)
        {
            (Context, Shrink, Presentation, Branding, BlendStrip) = (context, shrink, presentation, branding, blendStrip);
            (Wallpaper, DesktopID, Assets, Favicons) = (wallpaper, desktopID, assets, favicons);
            Projects = projects ?? [];
            AssetLoader = null;
        }

        /// <summary>A picture of the style library, or null when there is none by this ID.</summary>
        public readonly PixelImage? Asset(Guid? id)
        {
            if (id is not Guid known) return null;
            if (AssetLoader is { } load) return load(known);
            if (Assets is not string folder) return null;
            return Upright.Image(Path.Combine(folder, known.ToString().ToUpperInvariant() + ".png"));
        }

        /// <summary>Whether captures are shrunk before an agent gets them. Set by the app from its settings; on by default.</summary>
        public static Func<bool> ShrinkCaptures { get; set; } = () => true;

        public static Options Agent => new(context: false, shrink: ShrinkCaptures());
    }

    /// <summary>True when <see cref="Export"/> would change this item's picture.</summary>
    public static bool HasAdditions(ShelfItem item, Options options)
    {
        if (item.Kind != ShelfItem.Kinds.Image) return false;
        // A picture whose words are kept in is written out anew, to go under its plain name.
        return (item.Markers ?? []).Length != 0 || item.KeepsWordsIn
            || (options.Presentation && item.Frame?.Decorated == true)
            || (options.Presentation && (item.Frame?.Footer ?? options.Context) && item.Strip != null)
            || (options.Shrink && Shrinks(item)) || (options.Light && IsHeavy(item));
    }

    /// <summary>True for a capture that may be worth making lighter. A downloaded picture goes out as it is.</summary>
    static bool IsHeavy(ShelfItem item)
    {
        if (!item.Source.IsCapture()) return false;
        try { return new FileInfo(item.Url) is { Exists: true, Length: > 2_000_000 }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>How much smaller the finished picture is than the original, 1 for the same size.</summary>
    public static double FinishedScale(ShelfItem item, Options options)
    {
        if (!options.Shrink || !Shrinks(item)) return 1;
        return Fitting(item.PixelWidth ?? 0, item.PixelHeight ?? 0);
    }

    /// <summary>The same for a capture of so many pixels that is not on the shelf yet.</summary>
    public static double FinishedScale(Size capture, bool shrink) => shrink ? Fitting((int)capture.Width, (int)capture.Height) : 1;

    /// <summary>
    /// The colour and side of each note, worked out from a <paramref name="small"/> copy of the picture, for
    /// the editor to show notes the way they will be sent.
    /// </summary>
    public static NoteLayoutType? NoteLayout(IReadOnlyList<Marker> markers, bool numbered, ShelfItem item, PixelImage small, Options options)
    {
        if (item.PixelWidth is not int width || item.PixelHeight is not int height) return null;
        return new NoteLayout(markers, small, width, height, FinishedScale(item, options), numbered);
    }

    /// <summary>Only captures are shrunk. A downloaded picture is a file to pass on as it is.</summary>
    static bool Shrinks(ShelfItem item) =>
        item.Source.IsCapture() && Fitting(item.PixelWidth ?? 0, item.PixelHeight ?? 0) < 1;

    /// <summary>Agent copies are always PNG, including a clean image with no additions. Returns the file's path.</summary>
    public static string? Export(ShelfItem item, Options options, string folder)
    {
        // Only a file that opens as a picture is exported.
        if (item.Kind != ShelfItem.Kinds.Image || (options.Presentation && !HasAdditions(item, options))
            || Upright.PixelSize(item.Url) is null || Render(item, options) is not { } made) return null;
        var (result, density) = made;
        var markers = item.Markers ?? [];
        var stem = item.OutgoingName;
        var file = Path.Combine(folder, markers.Length == 0 ? $"{stem}.png" : $"{stem} (notes).png");
        try
        {
            Directory.CreateDirectory(folder);
            if (result.Encoded(ImageFormat.Png) is not { } png) return null;
            // Keep the picture's size in points, so a Retina capture still opens at its true size after shrinking.
            var temp = file + ".tmp";
            var perMetre = Density.Of(item.Url) * density;
            File.WriteAllBytes(temp, Density.Tagged(png, perMetre));
            File.Move(temp, file, overwrite: true);
            if (!options.Light || result.Lighter(png.Length) is not { } jpeg) return file;
            // The exact picture stays beside it. See ShelfDisk.Exact.
            var light = Path.ChangeExtension(file, ".jpg");
            File.WriteAllBytes(light, Density.Tagged(jpeg, perMetre));
            return light;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Also used by Compare and Combine. Apply privacy and notes once, before
    /// any pixels are compared, resized or placed beside another picture.
    /// <paramref name="longSide"/> draws a picture on a background with fewer pixels, for a screen that shows no more.
    /// </summary>
    public static (PixelImage Image, double Scale)? Render(ShelfItem item, Options options, PixelImage? example = null, int longSide = int.MaxValue) =>
        Finish(item, options, example, longSide) is { } done ? (done.Image, done.Density) : null;

    /// <summary>
    /// The picture as it will be shared but for its marks, which the editor draws on top, and
    /// where the original lies in it, in shares from the top left. <paramref name="longSide"/> is as many pixels as
    /// the screen has room for. <paramref name="colors"/> is a picture to take the background's colours from instead.
    /// </summary>
    public static (PixelImage Image, Rect Place)? Stage(ShelfItem item, Options options, int longSide = int.MaxValue, PixelImage? example = null, PixelImage? colors = null)
    {
        var bare = item;
        bare.Markers = null;
        // A plain editor preview needs only the screen resolution. Zoom requests the original.
        // Covers, cutouts, and decorated frames still use their original pixel coordinates.
        if (longSide is > 0 and < int.MaxValue && example is null && bare.Kind == ShelfItem.Kinds.Image
            && !HasAdditions(bare, options))
            return Upright.Image(bare.Url, longSide) is { } preview ? (preview, new Rect(0, 0, 1, 1)) : null;
        return Finish(bare, options, example, longSide, colors) is { } done ? (done.Image, done.Place) : null;
    }

    static (PixelImage Image, double Density, Rect Place)? Finish(ShelfItem item, Options options, PixelImage? example = null, int longSide = int.MaxValue, PixelImage? colors = null)
    {
        if (item.AwaitingCheck == true || (example ?? Upright.Image(item.Url)) is not { } image) return null;
        var markers = item.Markers ?? [];
        double width = image.Width, height = image.Height;
        if (Redactor.Hiding(item.Covered, image) is not { } covered) return null;
        var result = covered;
        var place = new Rect(0, 0, 1, 1);
        if (markers.Length != 0)
        {
            var layout = new NoteLayout(markers, image, width, height, FinishedScale(item, options), item.ShowsNumbers);
            using var bitmap = covered.ToBitmap();
            using (var canvas = new SKCanvas(bitmap)) Draw(layout, markers, canvas, new Size(width, height));
            if (PixelImage.From(bitmap) is not { } marked) return null;
            result = marked;
        }
        if (options.Presentation)
        {
            var frame = item.Frame ?? new CaptureFrame();
            var subject = new FramedPicture(result, frame);
            if (subject.Layout() is not { } plan) return null;
            var showStrip = (frame.Footer ?? options.Context) && plan.Size.Width >= 160;
            CaptureStrip.SourceIcon? source = null;
            if (frame.Background == CaptureFrame.Backgrounds.Adaptive || (showStrip && plan.Size.Width >= 240))
            {
                PixelImage? favicon = null;
                if (options.Favicons is string folder && item.SourceHost is string host)
                    favicon = CaptureStrip.SourceIcon.Favicon(host, folder, options.Projects ?? []);
                source = CaptureStrip.SourceIcon.Create(item.SourceBundleID, favicon);
            }
            CaptureStrip? strip = null;
            if (showStrip && item.Strip is { } words)
            {
                var blend = options.BlendStrip && frame.Background != CaptureFrame.Backgrounds.Clean && frame.Background != CaptureFrame.Backgrounds.Transparent;
                var size = NoteLayoutType.FontSizeFor(subject.Image.Width, FinishedScale(item, options));
                CaptureStrip Fitted() => new(words, source, frame, plan.Size.Width, size, options.Branding, blend ? plan.Gap : null);
                var candidate = Fitted();
                // A fixed shape gets wider to make room for the strip, which then has to span it.
                while (subject.Layout(candidate.Height) is { } grown && grown.Size.Width > plan.Size.Width)
                {
                    plan = grown;
                    candidate = Fitted();
                }
                if (frame.IncludesStrip(plan.Size, candidate.Height, options.Context)
                    && ((frame.Canvas ?? CaptureFrame.Canvases.Original) == CaptureFrame.Canvases.Original || candidate.Height < plan.Size.Height * 0.65))
                    strip = candidate;
            }
            var wallpaper = frame.Background switch
            {
                CaptureFrame.Backgrounds.Custom => options.Asset(frame.Wallpaper),
                CaptureFrame.Backgrounds.Desktop => options.Asset(item.DesktopImage) ?? options.Wallpaper,
                _ => null,
            };
            var logo = options.Asset(frame.Watermark);
            if ((frame.Background == CaptureFrame.Backgrounds.Custom && wallpaper is null) || (frame.Watermark != null && logo is null)) return null;
            // Marks must not change the background, or it would shift as they are added.
            colors ??= markers.Length == 0 ? null : covered.Cropping(subject.Part);
            if (subject.Compose(wallpaper, logo, strip, source, colors, longSide) is not { } framed
                || subject.Place(strip?.Height ?? 0) is not { } placed) return null;
            (result, place) = (framed, placed);
        }
        double density = 1;
        if (options.Shrink && Shrinks(item) && Fitting(result.Width, result.Height) < 1)
        {
            density = Fitting(result.Width, result.Height);
            result = result.Scaled(density);
        }
        return (result, density, place);
    }

    /// <summary>Draws the numbered notes on a canvas the size of the picture, counted from the top left.</summary>
    static void Draw(NoteLayoutType layout, Marker[] markers, SKCanvas canvas, Size pictureSize)
    {
        double fontSize = layout.FontSize, radius = layout.Radius;
        // A white edge and a shadow set every note apart from whatever is behind it.
        var edge = Math.Max((fontSize * 0.09).Rounded(), 2);
        void Shape(SKPath path, SKColor color)
        {
            // CoreGraphics' blur is twice the Gaussian's spread.
            using (var filter = SKImageFilter.CreateDropShadow(0, (float)(fontSize * 0.1), (float)(fontSize * 0.25), (float)(fontSize * 0.25), Ink.Gray(0, 0.45)))
            using (var shadowed = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill, ImageFilter = filter })
                canvas.DrawPath(path, shadowed);
            using var stroke = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)edge };
            canvas.DrawPath(path, stroke);
        }
        // A bold line on a white edge.
        void Line(SKPath path, SKColor color, double width)
        {
            foreach (var (ink, across) in new[] { (SKColors.White, width + edge * 2), (color, width) })
            {
                using var stroke = new SKPaint
                {
                    Color = ink, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)across,
                    StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
                };
                canvas.DrawPath(path, stroke);
            }
        }
        foreach (var marker in markers)
        {
            using var arrow = marker.ArrowPath(pictureSize, radius);
            if (arrow is not null) Shape(arrow, layout.ColorFor(marker));
        }
        // Boxes first, so numbers and labels sit on top of their lines.
        var line = Math.Max((fontSize * 0.16).Rounded(), 3);
        foreach (var (note, marker) in layout.Notes.Zip(markers))
        {
            if (note.Box is not Rect box) continue;
            var color = layout.ColorFor(marker);
            using var drawn = marker.StrokePath(pictureSize);
            if (drawn is not null)
            {
                Line(drawn, color, radius * Pencil.Width);
                continue;
            }
            var corner = (float)(note.CornerRadius ?? Math.Min(radius * 0.4, Math.Min(box.Width / 2, box.Height / 2)));
            using var path = new SKPath();
            path.AddRoundRect(Ink.Box(box), corner, corner);
            if (note.Style == Marker.Styles.Arrow)
            {
                using var arrow = Marker.ArrowTo(box, new Rect(Point.Zero, pictureSize), radius);
                if (arrow is not null) Shape(arrow, color);
            }
            if (note.Style == Marker.Styles.Highlight)
            {
                // A highlighter: it tints what is under it, so words stay sharp, and only a
                // fine edge keeps its shape.
                using (var tint = new SKPaint { Color = color.Faded(0.34), IsAntialias = true, Style = SKPaintStyle.Fill, BlendMode = SKBlendMode.Multiply })
                    canvas.DrawPath(path, tint);
                using var rim = new SKPaint
                {
                    Color = color.Faded(0.85), IsAntialias = true, Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)Math.Max((fontSize * 0.07).Rounded(), 1.5),
                };
                canvas.DrawPath(path, rim);
                continue;
            }
            Line(path, color, line);
        }
        using var font = layout.Font;
        foreach (var (note, marker) in layout.Notes.Zip(markers))
        {
            if (note.Label is not Rect label) continue;
            using (var path = new SKPath())
            {
                path.AddRoundRect(Ink.Box(label), (float)(radius * 0.6), (float)(radius * 0.6));
                Shape(path, layout.ColorFor(marker));
            }
            var lines = TextBox.Wrap(note.Text, font, label.Width - layout.Inset.Width * 2);
            var wordsHeight = Math.Ceiling(lines.Count * TextBox.LineHeight(font));
            TextBox.DrawLines(canvas, lines, font, label.MinX + layout.Inset.Width, label.MidY - wordsHeight / 2, SKColors.White);
        }
        // Numbers go on last, so no label ever covers one.
        using var numberFont = Fonts.Bold(radius * 1.15);
        foreach (var (note, marker) in layout.Notes.Zip(markers))
        {
            var (center, color) = (note.Center, layout.ColorFor(marker));
            if (layout.Numbered)
            {
                using (var path = new SKPath())
                {
                    path.AddOval(new SKRect((float)(center.X - radius), (float)(center.Y - radius), (float)(center.X + radius), (float)(center.Y + radius)));
                    Shape(path, color);
                }
                var number = note.Number.ToString();
                var wordsWidth = TextBox.Width(number, numberFont);
                TextBox.DrawLine(canvas, number, numberFont, center.X - wordsWidth / 2, center.Y - TextBox.LineHeight(numberFont) / 2, SKColors.White);
            }
            else if (note.Box is null && note.Style != Marker.Styles.Arrow)
            {
                // No number: a bare spot keeps a small pin, so its note still has a place.
                var pin = radius * NoteSpot.PinRadius;
                using var path = new SKPath();
                path.AddOval(new SKRect((float)(center.X - pin), (float)(center.Y - pin), (float)(center.X + pin), (float)(center.Y + pin)));
                Shape(path, color);
            }
        }
    }
}

/// <summary>
/// How many of a picture's pixels go in a metre, which says how large it is meant to be shown. What is made
/// from a picture has to say the same, or a Retina capture opens at twice its size and blurred.
/// </summary>
public static class Density
{
    static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Null when the file doesn't say, or is no PNG.</summary>
    public static double? Of(string path)
    {
        try { return Read(PackedPng.Bytes(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The PNG or JPEG, as just encoded, with this density written in it.</summary>
    public static byte[] Tagged(byte[] picture, double? perMetre)
    {
        if (perMetre is not double density) return picture;
        // pHYs goes right after a PNG's header, which is the first chunk.
        const int header = 8 + 12 + 13;
        if (picture.Length > header && picture.AsSpan(0, 8).SequenceEqual(Signature))
        {
            var chunk = new byte[9];
            WriteBigEndian(chunk, 0, (uint)Math.Round(density));
            WriteBigEndian(chunk, 4, (uint)Math.Round(density));
            chunk[8] = 1;
            using var output = new MemoryStream();
            output.Write(picture, 0, header);
            WriteChunk(output, "pHYs", chunk);
            output.Write(picture, header, picture.Length - header);
            return output.ToArray();
        }
        // A JPEG starts with a JFIF block: its unit, 1 for an inch, then the density both ways.
        if (picture.Length > 18 && picture.AsSpan(6, 5).SequenceEqual("JFIF\0"u8))
        {
            var tagged = (byte[])picture.Clone();
            var perInch = (ushort)Math.Clamp(Math.Round(density * 0.0254), 1, ushort.MaxValue);
            tagged[13] = 1;
            (tagged[14], tagged[15]) = ((byte)(perInch >> 8), (byte)perInch);
            (tagged[16], tagged[17]) = (tagged[14], tagged[15]);
            return tagged;
        }
        return picture;
    }

    static double? Read(byte[] data)
    {
        if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(Signature)) return null;
        var at = 8;
        while (at + 12 <= data.Length)
        {
            var length = (int)ReadBigEndian(data, at);
            var kind = System.Text.Encoding.ASCII.GetString(data, at + 4, 4);
            // Without the unit it is only the shape of a pixel.
            if (kind == "pHYs" && length == 9 && at + 8 + 9 <= data.Length)
                return data[at + 16] == 1 && ReadBigEndian(data, at + 8) is > 0 and var found ? found : null;
            if (kind is "IDAT" or "IEND" || length < 0) return null;
            at += 12 + length;
        }
        return null;
    }

    static uint ReadBigEndian(byte[] data, int at) => (uint)(data[at] << 24 | data[at + 1] << 16 | data[at + 2] << 8 | data[at + 3]);

    static void WriteBigEndian(byte[] data, int at, uint value)
    {
        data[at] = (byte)(value >> 24);
        data[at + 1] = (byte)(value >> 16);
        data[at + 2] = (byte)(value >> 8);
        data[at + 3] = (byte)value;
    }

    static uint Crc(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    internal static void WriteChunk(Stream output, string kind, byte[] body)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, (uint)body.Length);
        output.Write(length);
        var typed = System.Text.Encoding.ASCII.GetBytes(kind).Concat(body).ToArray();
        output.Write(typed);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, Crc(typed));
        output.Write(crc);
    }
}
