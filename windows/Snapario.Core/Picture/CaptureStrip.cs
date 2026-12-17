using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Source details and branding share a framed picture's background. A clean
/// or transparent capture gets a separate strip tinted by the picture.
/// </summary>
public sealed class CaptureStrip
{
    /// <summary>
    /// The Snapario wordmark shown after the details, as a picture: the version for dark ink when
    /// the argument is true. The Windows app fills this from its resources; without it no credit is drawn.
    /// </summary>
    public static Func<bool, PixelImage?>? Lockup { get; set; }

    /// <summary>Resolve once for both the strip and Adaptive, even on crops too small for a strip.</summary>
    public sealed class SourceIcon
    {
        public PixelImage Image { get; }
        public bool Site { get; }

        /// <summary>Finds the icon of an app by its identifier. Null means no app icons are available.</summary>
        public static IAppIcons? Apps { get; set; }

        SourceIcon(PixelImage image, bool site) => (Image, Site) = (image, site);

        /// <summary>The site's icon when there is one, else the app's, else null.</summary>
        public static SourceIcon? Create(string? appBundleID, PixelImage? favicon)
        {
            if (favicon is not null) return new SourceIcon(favicon, true);
            if (appBundleID is not null && Apps?.Icon(appBundleID) is { } icon) return new SourceIcon(icon, false);
            return null;
        }

        /// <summary>
        /// A small stretch blurs one-pixel strokes. Keep a nearby native
        /// bitmap size without letting a tiny favicon shrink the whole row.
        /// </summary>
        public double Side(double preferred)
        {
            if (!Site) return preferred;
            double native = Image.Width == Image.Height && Image.Width <= preferred ? Image.Width : 0;
            return native >= preferred * 0.875 ? native : preferred;
        }

        static string? File(string host, string folder) =>
            host.Length == 0 || host is "." or ".." || host.Contains('/') || host.Contains('\\') ? null : Path.Combine(folder, host);

        static PixelImage? Read(string path)
        {
            try { return System.IO.File.Exists(path) ? PixelImage.Decode(System.IO.File.ReadAllBytes(path)) : null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>
        /// The icon kept for a site. Private sites can redirect icon requests to a login page. Check only
        /// public assets in the project whose folder matches the full hostname.
        /// </summary>
        public static PixelImage? Favicon(string host, string folder, IEnumerable<string> projects)
        {
            if (File(host, folder) is not { } cache) return null;
            if (Read(cache) is { } icon) return icon;
            if (!host.Contains('.') || host.StartsWith('.')) return null;
            var project = projects.FirstOrDefault(p => File(host, p) is { } f && Directory.Exists(f));
            if (project is null) return null;
            var root = Resolve(Path.Combine(project, host));
            foreach (var asset in new[] { "public/app-icon-192.png", "public/favicon.png", "public/favicon.ico", "src/app/favicon.ico" })
            {
                foreach (var path in new[] { asset, "frontend/" + asset })
                {
                    var file = Path.Combine(root, path);
                    // A link could lead out of the project.
                    if (!System.IO.File.Exists(file) || !IsPlain(root, path) || Read(file) is not { } found) continue;
                    return found;
                }
            }
            return null;
        }

        static string Resolve(string path)
        {
            try { return new DirectoryInfo(path).ResolveLinkTarget(true)?.FullName ?? path; }
            catch (IOException) { return path; }
        }

        /// <summary>True when no part of the path below the root is a link.</summary>
        static bool IsPlain(string root, string relative)
        {
            var at = root;
            foreach (var part in relative.Split('/'))
            {
                at = Path.Combine(at, part);
                try { if (new FileInfo(at).LinkTarget is not null || new DirectoryInfo(at).LinkTarget is not null) return false; }
                catch (IOException) { return false; }
            }
            return true;
        }
    }

    public bool Integrated { get; }
    readonly bool tinted;
    readonly double width;
    readonly (SourceIcon Source, Rect Rect)? icon;
    readonly (string Words, SKFont Font, Rect Rect)[] lines;
    readonly Rect? credit;
    /// <summary>
    /// Extra canvas height this footer needs. A blended footer fits in the frame's bottom margin
    /// when it can, so this is often zero.
    /// </summary>
    public double Height { get; }
    /// <summary>The text block that gets drawn, without the room around it.</summary>
    public double Block { get; }

    /// <summary>
    /// <paramref name="noteSize"/> is the notes' type size, so the strip reads as well as they do once shrunk. On
    /// a narrow picture the type is smaller, or the strip would be taller than the picture.
    /// </summary>
    public CaptureStrip(IReadOnlyList<string> words, SourceIcon? source, CaptureFrame frame, double width, double noteSize, bool branding, double? inset)
    {
        Integrated = inset is not null;
        this.width = width;
        var fontSize = Math.Min(noteSize, Math.Max(width / 34, 16));
        var padding = (fontSize * 0.8).Rounded();
        var margin = Math.Max(padding, Math.Min(inset ?? 0, width * 0.065)).Rounded();
        var gap = (fontSize * 0.2).Rounded();
        var adaptive = frame.Background == CaptureFrame.Backgrounds.Adaptive;
        tinted = adaptive || frame.Background is CaptureFrame.Backgrounds.Clean or CaptureFrame.Backgrounds.Transparent;
        source = width >= 240 ? source : null;
        var preferred = (fontSize * 2.2).Rounded();
        var side = source?.Side(preferred) ?? preferred;
        var iconWidth = source is null ? 0 : side + padding;
        var available = width - margin * 2 - iconWidth;
        var titleFont = Fonts.Semibold(Math.Ceiling(fontSize * 0.9));
        var detailFont = Fonts.System(Math.Ceiling(fontSize * 0.76));
        static double Measure(string text, SKFont font) => Math.Ceiling(TextBox.Width(text, font));
        var title = words.Count > 0 ? words[0] : "";
        var details = words.Count > 1 ? words[1] : "";
        var signed = details + "  ·  ";
        var titleWidth = Measure(title, titleFont);
        var detailsWidth = Measure(details, detailFont);
        var signedWidth = Measure(signed, detailFont);
        var logoHeight = (double)detailFont.Size;
        var lockup = branding ? Lockup?.Invoke(false) : null;
        var logoWidth = lockup is null ? 0 : Math.Ceiling(logoHeight * lockup.Width / lockup.Height);
        var layout = frame.FooterLayout(available, titleWidth, detailsWidth, logoWidth > 0 ? signedWidth - detailsWidth + logoWidth : 0);
        var textWidth = available - layout.Inset * 2;
        var left = margin + layout.Inset;
        var titleHeight = Math.Ceiling(TextBox.LineHeight(titleFont));
        var detailHeight = Math.Ceiling(TextBox.LineHeight(detailFont));
        var textHeight = titleHeight + gap + detailHeight;
        var content = Math.Max(textHeight, source is null ? 0 : side);
        // The frame's bottom margin is as wide as the other three sides, and a blended footer sits
        // inside it. Add canvas height only when that margin is too small to hold the text.
        var room = Math.Max(padding, (fontSize * 1.2).Rounded());
        Height = (inset is double blended ? Math.Max(0, content + room * 2 - blended) : content + padding * 1.7).Rounded();
        Block = inset is null ? Height : content;
        var center = Block / 2;
        icon = source is null ? null : (source, new Rect(left, (center - side / 2).Rounded(), side, side));

        // Without an icon center each line as a unit, including the credit.
        var centered = adaptive && source is null;
        double Start(double length) => left + iconWidth + (centered ? Math.Max(0, Math.Floor((textWidth - length) / 2)) : 0);
        var y = (center - textHeight / 2).Rounded();
        var x = Start(layout.ShowCredit ? signedWidth + logoWidth : detailsWidth);
        lines =
        [
            (title, titleFont, new Rect(Start(titleWidth), y + detailHeight + gap, textWidth, titleHeight)),
            (layout.ShowCredit ? signed : details, detailFont, new Rect(x, y, textWidth, detailHeight)),
        ];
        // The vector wordmark's baseline sits a fifth of its height above its bottom.
        var baseline = y + detailHeight - Math.Ceiling(TextBox.Ascender(detailFont));
        credit = layout.ShowCredit
            ? new Rect(x + signedWidth, (baseline - logoHeight * 0.2).Rounded(), logoWidth, logoHeight)
            : null;
    }

    /// <summary>
    /// Read only the finished background. If both bright and dark details
    /// would run behind the type, fade the wallpaper toward one tone. Counted from the top left:
    /// <paramref name="bitmap"/> is what <paramref name="canvas"/> draws on, whose height is
    /// <paramref name="canvasHeight"/> in the units it draws in.
    /// </summary>
    public bool PrepareBackground(SKCanvas canvas, SKBitmap bitmap, double canvasHeight, double offset = 0)
    {
        if (!Integrated)
        {
            using var fill = new SKPaint { Color = tinted ? Ink.Gray(1, 0.62) : Ink.Gray(0.12) };
            canvas.DrawRect(0, (float)(canvasHeight - Height), (float)width, (float)Height, fill);
            using var rule = new SKPaint { Color = tinted ? Ink.Gray(0, 0.09) : Ink.Gray(1, 0.18) };
            var line = Math.Max((Height / 70).Rounded(), 1);
            canvas.DrawRect(0, (float)(canvasHeight - Height), (float)width, (float)line, rule);
            return tinted;
        }
        var bytes = bitmap.GetPixelSpan();
        double low = 1, high = 0;
        // In the canvas's own pixels, which can be fewer than the picture's.
        var d = bitmap.Height / canvasHeight;
        var end = bitmap.Height - (int)(offset * d);
        var tall = (int)(Block * d);
        for (var y = Math.Max(0, end - tall); y < end; y += Math.Max(1, tall / 40))
        {
            for (var x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 240))
            {
                var i = y * bitmap.RowBytes + x * 4;
                double r = bytes[i], g = bytes[i + 1], b = bytes[i + 2];
                var light = Math.Sqrt(0.2126 * r * r + 0.7152 * g * g + 0.0722 * b * b) / 255;
                low = Math.Min(low, light);
                high = Math.Max(high, light);
            }
        }
        var shade = Math.Max(0, 1 - 0.34 / Math.Max(0.01, high));
        var lift = Math.Max(0, (0.67 - low) / Math.Max(0.01, 1 - low));
        var darkInk = lift < shade;
        var strength = Math.Min(shade, lift);
        if (strength > 0)
        {
            double tone = darkInk ? 1 : 0;
            using var shader = SKShader.CreateLinearGradient(
                new SKPoint(0, (float)(canvasHeight - (offset + Block))), new SKPoint(0, (float)(canvasHeight - (offset + Block * 2.4))),
                [Ink.Gray(tone, strength), Ink.Gray(tone, 0)], null, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawPaint(paint);
        }
        return darkInk;
    }

    /// <summary>
    /// Draws the strip with its bottom <paramref name="offset"/> above the bottom of a canvas
    /// <paramref name="canvasHeight"/> high, counted from the top left.
    /// </summary>
    public void Draw(SKCanvas canvas, double canvasHeight, double offset, bool darkInk)
    {
        // The strip's own rects count up from its bottom left.
        double Top(Rect rect) => canvasHeight - offset - rect.MaxY;
        // NSColor(white:) goes into the picture as the number stands.
        var ink = darkInk ? Ink.Srgb(0.07, 0.07, 0.07) : SKColors.White;
        if (icon is { } shown)
        {
            canvas.Save();
            var target = new SKRect((float)shown.Rect.MinX, (float)Top(shown.Rect), (float)shown.Rect.MaxX, (float)(Top(shown.Rect) + shown.Rect.Height));
            if (shown.Source.Site)
            {
                var radius = (float)(shown.Rect.Width * 0.23);
                using var clip = new SKPath();
                clip.AddRoundRect(target, radius, radius);
                canvas.ClipPath(clip, SKClipOperation.Intersect, antialias: true);
            }
            using var picture = shown.Source.Image.ToSkImage();
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(picture, target, PixelImage.Sampling(Quality.Default), paint);
            canvas.Restore();
        }
        var opacity = Integrated ? 0.84 : 0.74;
        for (var index = 0; index < lines.Length; index++)
        {
            var (words, font, rect) = lines[index];
            var text = TextBox.Truncated(words, font, rect.Width);
            TextBox.DrawLine(canvas, text, font, rect.MinX, Top(rect), ink.Faded((index == 0 ? 1 : opacity) * ink.Alpha / 255.0));
        }
        if (credit is { } place && Lockup?.Invoke(darkInk) is { } logo)
        {
            using var picture = logo.ToSkImage();
            using var paint = new SKPaint { IsAntialias = true };
            var target = new SKRect((float)place.MinX, (float)Top(place), (float)place.MaxX, (float)(Top(place) + place.Height));
            canvas.DrawImage(picture, target, PixelImage.Sampling(Quality.Default), paint);
        }
    }
}
