using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Covers the hidden parts of a picture, so that nothing of them can be read or worked back
/// out, and what is left looks as if it always said that: stand-in text, a row of dots, a
/// melted photo, or pixels.
/// </summary>
public static class Redactor
{
    /// <summary>Stands in for a hidden part that cannot be covered any other way.</summary>
    static readonly SKColor Fill = Ink.Srgb(0.55, 0.55, 0.55);

    /// <summary>A picture file with its hidden parts covered, and no longer than <paramref name="limit"/> on either side.</summary>
    public static PixelImage? Picture(string path, IReadOnlyList<HiddenArea> hiding, int? limit = null)
    {
        if (hiding.Count == 0) return Upright.Image(path, limit);
        if (Upright.Image(path) is not { } original || Hiding(hiding, original) is not { } full) return null;
        if (limit is not int max || Math.Max(full.Width, full.Height) <= max) return full;
        return full.Scaled((double)max / Math.Max(full.Width, full.Height));
    }

    /// <summary>
    /// The picture with each of <paramref name="areas"/> covered. One with a stand-in is rewritten to look
    /// untouched; any other is dotted out, melted or pixelated.
    /// </summary>
    public static PixelImage? Hiding(IReadOnlyList<HiddenArea> areas, PixelImage image)
    {
        if (areas.Count == 0) return image;
        using var bitmap = image.ToBitmap();
        using var canvas = new SKCanvas(bitmap);
        foreach (var area in areas)
        {
            // Everything here counts from the picture's top left, as the area does.
            var source = area.Rect.ScaledTo(new Size(image.Width, image.Height));
            if (area.Face == true)
            {
                MeltPhoto(source, image, canvas);
                continue;
            }
            if (area.StandIn is string standIn && Rewrite(source, standIn, image, canvas)) continue;
            if (area.StandIn is null && DotOut(source, image, canvas)) continue;
            if (Mosaic(image, source) is not { } mosaic)
            {
                FillHidden(source, canvas);
                continue;
            }
            canvas.Save();
            // Over a photo the same blocks run into each other, which sits better in one.
            if (PlainPatch.Of(image, source.Integral()) is null && Softened(mosaic, source.Width / mosaic.Width) is { } soft)
            {
                Draw(canvas, soft, source, Quality.High);
            }
            else
            {
                var corner = (float)(Math.Min(source.Height, source.Width) * 0.15);
                using var path = new SKPath();
                path.AddRoundRect(Ink.Box(source), corner, corner);
                canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
                Draw(canvas, mosaic, source, Quality.None);
            }
            canvas.Restore();
        }
        return PixelImage.From(bitmap);
    }

    static void Draw(SKCanvas canvas, PixelImage picture, Rect into, Quality quality)
    {
        using var image = picture.ToSkImage();
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, Ink.Box(into), PixelImage.Sampling(quality), paint);
    }

    static void FillRect(SKCanvas canvas, Rect rect, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.DrawRect(Ink.Box(rect), paint);
    }

    /// <summary>
    /// Paints over a piece of text with the colour behind it and writes <paramref name="standIn"/> there in
    /// the text's own colour, so the picture looks as if it always said that.
    ///
    /// Text recognition places a word's sides only roughly, so the sides are moved to the
    /// nearest gaps between words. Returns false when the background is not one plain
    /// colour, such as text over a photo; the caller then pixelates instead.
    /// </summary>
    static bool Rewrite(Rect source, string standIn, PixelImage image, SKCanvas canvas)
    {
        // Look a little past both sides, to find the gaps around the text.
        var reach = (source.Height * 0.7).Rounded();
        var wide = source.Inset(-reach, 0).Intersection(new Rect(0, 0, image.Width, image.Height)).Integral();
        if (PlainPatch.Of(image, wide) is not { } patch) return false;
        int columns = patch.Columns, rows = patch.Rows;

        // Columns with nothing but background are the gaps between words and letters.
        var empty = new bool[columns];
        for (var column = 0; column < columns; column++)
        {
            empty[column] = true;
            for (var row = 0; row < rows && empty[column]; row++)
                if (patch.Distance(row * columns + column) > PlainPatch.ContentDistance) empty[column] = false;
        }
        // A gap between words is wider than one between letters.
        var wordGap = Math.Max((int)(source.Height * 0.12), 3);
        var gaps = new List<(int Lower, int Upper)>();
        int? start = null;
        for (var column = 0; column <= columns; column++)
        {
            if (column < columns && empty[column])
            {
                start ??= column;
            }
            else if (start is int from)
            {
                // A gap that runs to the edge of the view counts whatever its width.
                if (column - from >= wordGap || from == 0 || column == columns) gaps.Add((from, column));
                start = null;
            }
        }
        (int Lower, int Upper)? NearestGap(int edge)
        {
            var at = SwiftSupport.FirstMin(gaps, (a, b) => Math.Abs((a.Lower + a.Upper) / 2 - edge) < Math.Abs((b.Lower + b.Upper) / 2 - edge));
            return at is int i ? gaps[i] : null;
        }
        int roughLeft = (int)(source.MinX - wide.MinX), roughRight = (int)(source.MaxX - wide.MinX);
        var pad = Math.Max((int)(source.Height * 0.04), 1);
        var left = Math.Max((NearestGap(roughLeft)?.Upper ?? roughLeft) - pad, 0);
        var gapAfter = NearestGap(roughRight);
        var right = Math.Min((gapAfter?.Lower ?? roughRight) + pad, columns);
        if (!(right - left > 4)) return false;

        // The text's colour is the one furthest from the background.
        int ink = 0, inkDistance = 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = left; column < right; column++)
            {
                if (patch.Distance(row * columns + column) > inkDistance)
                {
                    ink = row * columns + column;
                    inkDistance = patch.Distance(ink);
                }
            }
        }
        if (!(inkDistance > 40)) return false;

        // The box is one full line of text, from the bottom of a hanging "g" to the top of a
        // capital, plus the growth added when it was found (see PrivateDetails.Area).
        var textHeight = source.Height / (1 + 2 * PrivateDetails.VerticalGrowth);
        var line = PrivateDetails.TallShare + PrivateDetails.HangShare;
        var size = textHeight / line;
        using var font = Fonts.System(size);
        var inkColor = patch.Color(ink);
        // A stand-in wider than what it replaces first takes the empty space after it,
        // leaving a clear gap before the next word. Only then is it made smaller.
        var wanted = (int)Math.Ceiling(TextBox.Width(standIn, font)) + pad * 2;
        if (wanted > right - left && gapAfter is { } after)
            right = Math.Min(left + wanted, Math.Max(after.Upper - (int)(source.Height * 0.3), right));
        var cover = new Rect(wide.MinX + left, source.MinY, right - left, source.Height);
        FillRect(canvas, cover, patch.BackgroundColor);

        var room = cover.Width - pad * 2;
        var labelWidth = TextBox.Width(standIn, font);
        SKFont drawn = font;
        if (labelWidth > room)
        {
            size *= room / labelWidth;
            drawn = Fonts.System(size);
        }
        // On the line the old text stood on, whatever size the stand-in ended up.
        var baseline = source.MaxY - (PrivateDetails.VerticalGrowth + PrivateDetails.HangShare / line) * textHeight;
        using var paint = new SKPaint { Color = inkColor, IsAntialias = true };
        canvas.DrawText(standIn, (float)(cover.MinX + pad), (float)baseline, drawn, paint);
        if (!ReferenceEquals(drawn, font)) drawn.Dispose();
        return true;
    }

    /// <summary>A hidden profile picture is cut down to this many patches a side.</summary>
    const int PhotoPatches = 6;

    /// <summary>
    /// Hides a profile picture by melting it into a soft blur of its own colours. It still
    /// reads as a photo of someone, in the place and shape it had, with any ring or border
    /// around it untouched, but no face can be made out or worked back.
    /// </summary>
    static void MeltPhoto(Rect source, PixelImage image, SKCanvas canvas)
    {
        // Shrinking to a few patches is where the face is lost for good. The blur after
        // only smooths the patches' edges away.
        if (image.Cropping(source.Integral()) is not { } crop) { FillHidden(source, canvas); return; }
        var patches = Scaling.Shrunk(crop, PhotoPatches, PhotoPatches);
        if (Softened(patches, source.Integral().Width / PhotoPatches) is not { } melted) { FillHidden(source, canvas); return; }
        canvas.Save();
        // A round photo shows the page at its box's corners: the same colour as just above
        // it. Such a photo keeps its round edge; a square one is covered corner to corner.
        var corner = PlainPatch.Of(image, new Rect(source.MinX, source.MinY, 6, 6))?.Background;
        var above = PlainPatch.Of(image, new Rect(source.MinX, source.MinY - 6, source.Width, 5))?.Background;
        if (corner is not null && above is not null && corner.Zip(above).All(p => Math.Abs(p.First - p.Second) < 12))
        {
            using var path = new SKPath();
            path.AddOval(Ink.Box(source));
            canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
        }
        Draw(canvas, melted, source, Quality.High);
        canvas.Restore();
    }

    /// <summary>A few patches, each grown to <paramref name="patch"/> pixels a side, with their edges smoothed away.</summary>
    static PixelImage? Softened(PixelImage patches, double patch)
    {
        int width = (int)Math.Ceiling(patches.Width * patch), height = (int)Math.Ceiling(patches.Height * patch);
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) return null;
        // Smoothed after it is grown, with the edge colours running on past it.
        return Scaling.Blurred(patches.Resized(width, height, Quality.Low), patch * 0.8);
    }

    /// <summary>Never hand out a part that was meant to be hidden.</summary>
    static void FillHidden(Rect box, SKCanvas canvas) => FillRect(canvas, box, Fill);

    /// <summary>
    /// A line of text is at most this share of the picture's height. Anything taller in a
    /// box is a picture or an icon, which dots would not stand in for.
    /// </summary>
    const double TallestLine = 0.08;

    /// <summary>
    /// Hides a box drawn by hand over text: paints the whole box in the colour behind the
    /// text, then puts a row of dots where each line was, in the line's own colour. Nothing
    /// in the box survives, and it reads as text that was taken out, not as a smudge.
    ///
    /// Returns false when the box holds no text on a plain background; the caller then
    /// pixelates it.
    /// </summary>
    static bool DotOut(Rect source, PixelImage image, SKCanvas canvas)
    {
        var area = source.Intersection(new Rect(0, 0, image.Width, image.Height)).Integral();
        if (PlainPatch.Of(image, area) is not { } patch) return false;
        int columns = patch.Columns, rows = patch.Rows;

        // Rows that hold content, joined into bands: each band is one line of text.
        var bands = new List<(int Lower, int Upper)>();
        int? start = null;
        for (var row = 0; row <= rows; row++)
        {
            var hasInk = false;
            if (row < rows)
                for (var column = 0; column < columns && !hasInk; column++)
                    hasInk = patch.Distance(row * columns + column) > PlainPatch.ContentDistance;
            if (hasInk)
            {
                start ??= row;
            }
            else if (start is int from)
            {
                bands.Add((from, row));
                start = null;
            }
        }
        var tallest = Math.Max(image.Height * TallestLine, 24);
        if (bands.Count == 0 || !bands.All(b => b.Upper - b.Lower <= tallest)) return false;

        FillRect(canvas, source, patch.BackgroundColor);
        // A line cut through by the box's edge is too thin to tell its height from: it
        // takes the height of the fullest line instead.
        double fullHeight = bands.Max(b => b.Upper - b.Lower);
        foreach (var band in bands)
        {
            // The line's own colour is the one furthest from the background, and its length
            // runs from its first to its last column with content.
            var ink = band.Lower * columns;
            var furthest = 0;
            int left = columns, right = 0;
            for (var row = band.Lower; row < band.Upper; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var distance = patch.Distance(row * columns + column);
                    if (!(distance > PlainPatch.ContentDistance)) continue;
                    left = Math.Min(left, column);
                    right = Math.Max(right, column);
                    if (distance > furthest) (ink, furthest) = (row * columns + column, distance);
                }
            }
            var count = band.Upper - band.Lower;
            var height = Math.Max(count, fullHeight * 0.6);
            var dot = (height * 0.3).Rounded();
            var pitch = (height * 0.62).Rounded();
            if (!(dot >= 1 && pitch >= 2)) continue;
            // Rows count from the top of the box.
            var middle = source.MinY + (band.Lower + count / 2.0) * source.Height / rows;
            using var paint = new SKPaint { Color = patch.Color(ink), IsAntialias = true, Style = SKPaintStyle.Fill };
            var x = source.MinX + left + dot / 2;
            var end = source.MinX + Math.Max(right, left + pitch);
            while (x <= end)
            {
                canvas.DrawOval(new SKRect((float)(x - dot / 2), (float)(middle - dot / 2), (float)(x + dot / 2), (float)(middle + dot / 2)), paint);
                x += pitch;
            }
        }
        return true;
    }

    /// <summary>
    /// A hidden part is cut into about this many blocks along its shorter side. Each block is
    /// then far bigger than a letter's strokes, so the text cannot be worked back out.
    /// </summary>
    const double MosaicBlocks = 2.5;

    /// <summary>
    /// A tiny picture of one part of <paramref name="image"/>, a few blocks wide and high. Drawn back at full
    /// size without smoothing, it gives the pixelated look. Each block is the average colour
    /// of what it covers, shifted at random so it cannot be matched against known text.
    /// </summary>
    static PixelImage? Mosaic(PixelImage image, Rect area)
    {
        if (image.Cropping(area.Integral()) is not { } crop) return null;
        var block = Math.Max(Math.Min(area.Width, area.Height) / MosaicBlocks, 8);
        var columns = Math.Max((int)Math.Ceiling(area.Width / block), 1);
        var rows = Math.Max((int)Math.Ceiling(area.Height / block), 1);
        var bytes = (byte[])Scaling.Shrunk(crop, columns, rows).Pixels.Clone();
        for (var cell = 0; cell < columns * rows; cell++)
        {
            // Always toward the middle and by a clear amount, so the blocks show even on
            // a blank part: a hidden box must never look as if nothing happened.
            var light = bytes[cell * 4] + bytes[cell * 4 + 1] + bytes[cell * 4 + 2] > 382;
            var nudge = Random.Shared.Next(10, 43) * (light ? -1 : 1);
            for (var channel = 0; channel < 3; channel++)
                bytes[cell * 4 + channel] = (byte)Math.Min(255, Math.Max(0, bytes[cell * 4 + channel] + nudge));
            bytes[cell * 4 + 3] = 255;
        }
        return new PixelImage(columns, rows, bytes);
    }
}
