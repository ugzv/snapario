using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Covers the hidden parts of a picture, so that nothing of them can be read or worked back
/// out, and what is left looks as if it always said that: stand-in text, a row of dots, a
/// melted photo, or pixels.
/// </summary>
public static class Redactor
{
    /// <summary>What paints over what is erased in a photo. Each program sets it as it starts.</summary>
    public static PhotoFill.Painter? Painter { get; set; }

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
    /// untouched; any other is dotted out, melted or pixelated. Tells <paramref name="onPaint"/> what it puts
    /// in the place of each that is erased, and where, in pixels.
    /// </summary>
    public static PixelImage? Hiding(IReadOnlyList<HiddenArea> areas, PixelImage image, Action<HiddenArea, PixelImage, Rect>? onPaint = null)
    {
        if (areas.Count == 0) return image;
        using var bitmap = image.ToBitmap();
        using var canvas = new SKCanvas(bitmap);
        // What was painted on the screen comes first, as if the picture had been taken so: what is hidden
        // beside it later has to cover that too.
        var kept = areas.Where(area => DrawPainted(area, image, canvas)).Select(a => a.Id).ToHashSet();
        if (kept.Count > 0)
        {
            canvas.Flush();
            image = PixelImage.From(bitmap) ?? image;
            areas = areas.Where(a => !kept.Contains(a.Id)).ToList();
        }
        // What is erased goes last, and is made from what is round it: never from a part that is
        // still to be hidden, or that would come back there.
        var waiting = areas.Where(a => a.Erased == true).ToList();
        foreach (var area in areas.Where(a => a.Erased != true).Concat(waiting.ToArray()))
        {
            // Everything here counts from the picture's top left, as the area does.
            var source = area.Rect.ScaledTo(new Size(image.Width, image.Height));
            if (area.Erased == true)
            {
                waiting.RemoveAt(0);
                var others = waiting.Select(a => a.Rect.ScaledTo(new Size(image.Width, image.Height))).ToList();
                canvas.Flush();
                if (PixelImage.From(bitmap) is { } covered && Core.Fill.Patch(source, covered, others, Painter) is { } patch)
                {
                    onPaint?.Invoke(area, patch.Image, patch.Rect);
                    Draw(canvas, patch.Image, patch.Rect, Quality.None);
                }
                else FillHidden(source, canvas);
                continue;
            }
            if (area.Face == true)
            {
                MeltPhoto(source, image, canvas);
                continue;
            }
            if (area.StandIn is string standIn && Rewrite(source, standIn, image, canvas)) continue;
            canvas.Save();
            // A button or a card that is hidden stays one: its border and corners say nothing.
            var shape = area.StandIn is null ? ThingShape.Find(source, image, within: 1.5) : null;
            if (shape is not null)
            {
                var inset = shape.Border + 1;
                source = shape.Rect.Inset(inset, inset);
                using var inside = shape.Path(inset);
                canvas.ClipPath(inside, SKClipOperation.Intersect, antialias: true);
            }
            Cover(source, shape, area, image, canvas);
            canvas.Restore();
        }
        return PixelImage.From(bitmap);
    }

    /// <summary>Draws what was painted over an erased part on the screen, when that is there and covers all of it.</summary>
    static bool DrawPainted(HiddenArea area, PixelImage image, SKCanvas canvas)
    {
        if (area.Erased != true || area.Painted is not { } painted) return false;
        var at = painted.Rect.ScaledTo(image.Size);
        var place = new Rect(at.MinX.Rounded(), at.MinY.Rounded(), at.Width.Rounded(), at.Height.Rounded());
        if (!place.Inset(-1, -1).Contains(area.Rect.ScaledTo(image.Size)) || painted.Image() is not { } part) return false;
        Draw(canvas, part, place, Quality.None);
        return true;
    }

    static void Cover(Rect source, ThingShape? shape, HiddenArea area, PixelImage image, SKCanvas canvas)
    {
        if (area.StandIn is null && DotOut(source, shape, image, canvas)) return;
        if (Mosaic(image, source) is not { } mosaic)
        {
            FillHidden(source, canvas);
            return;
        }
        // Over a photo the same blocks run into each other, which sits better in one.
        if (PlainPatch.Of(image, source.Integral()) is null && Softened(mosaic, source.Width / mosaic.Width) is { } soft)
        {
            Draw(canvas, soft, source, Quality.High);
            return;
        }
        // Its corners are rounded only where they can be filled with the page, so nothing shows in them.
        if (shape is null && PlainPatch.Of(image, source.Inset(-4, -4).Integral())?.BackgroundColor is { } page)
        {
            FillRect(canvas, source, page);
            var corner = (float)Math.Min(12, Math.Min(source.Height, source.Width) * 0.15);
            using var path = new SKPath();
            path.AddRoundRect(Ink.Box(source), corner, corner);
            canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
        }
        Draw(canvas, mosaic, source, Quality.None);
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
    /// A line of text is at most so many pixels high, or this share of a larger picture. Anything taller
    /// in a box is a picture or an icon, which dots would not stand in for. The share alone made a word
    /// that was dots on the screen a grey block in a small picture taken of it.
    /// </summary>
    const double TallestLine = 0.08, TallestLinePixels = 144;

    /// <summary>
    /// Hides a box drawn by hand over text: paints the whole box in the colour behind the
    /// text, then puts a row of dots where each line was, in the line's own colour. Nothing
    /// in the box survives, and it reads as text that was taken out, not as a smudge.
    ///
    /// Returns false when the box holds no text on a plain background; the caller then
    /// pixelates it.
    /// </summary>
    static bool DotOut(Rect source, ThingShape? shape, PixelImage image, SKCanvas canvas)
    {
        var area = source.Intersection(new Rect(0, 0, image.Width, image.Height)).Integral();
        if (PlainPatch.Of(image, area) is not { } patch) return false;
        int columns = patch.Columns, rows = patch.Rows;
        int left = (int)area.MinX, top = (int)area.MinY;
        // How unlike the background a pixel is. In the corners of a round button that is the page.
        int Distance(int pixel) =>
            shape is not null && !shape.Contains(left + pixel % columns, top + pixel / columns, shape.Border + 1.5) ? 0 : patch.Distance(pixel);

        // Rows that hold content, joined into bands: each band is one line of text.
        var bands = new List<(int Lower, int Upper)>();
        int? start = null;
        for (var row = 0; row <= rows; row++)
        {
            var hasInk = false;
            if (row < rows)
                for (var column = 0; column < columns && !hasInk; column++)
                    hasInk = Distance(row * columns + column) > PlainPatch.ContentDistance;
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
        if (bands.Count == 0) return false;

        FillRect(canvas, source, patch.BackgroundColor);
        // The parts of some rows with content that lie apart, and a pixel in the colour most of it has.
        List<(int Lower, int Upper, int Ink)> Runs((int Lower, int Upper) band, int apart)
        {
            var runs = new List<(int Lower, int Upper)>();
            for (var column = 0; column < columns; column++)
            {
                var hasInk = false;
                for (var row = band.Lower; row < band.Upper && !hasInk; row++)
                    hasInk = Distance(row * columns + column) > PlainPatch.ContentDistance;
                if (!hasInk) continue;
                if (runs.Count > 0 && column - runs[^1].Upper < apart) runs[^1] = (runs[^1].Lower, column + 1);
                else runs.Add((column, column + 1));
            }
            return runs.Select(run =>
            {
                var content = new List<(int Pixel, int Far)>();
                for (var row = band.Lower; row < band.Upper; row++)
                    for (var column = run.Lower; column < run.Upper; column++)
                        content.Add((row * columns + column, Distance(row * columns + column)));
                // The edges of letters are blends with the background.
                var most = content.Max(c => c.Far);
                var tally = new Dictionary<int, (int Count, int Pixel, int Far)>();
                foreach (var (pixel, far) in content)
                {
                    if (!(far * 2 > most)) continue;
                    var key = patch.Pixels[pixel * 4] >> 5 << 6 | patch.Pixels[pixel * 4 + 1] >> 5 << 3 | patch.Pixels[pixel * 4 + 2] >> 5;
                    (int Count, int Pixel, int Far) known = tally.TryGetValue(key, out var before) ? before : (0, pixel, far);
                    tally[key] = far > known.Far ? (known.Count + 1, pixel, far) : (known.Count + 1, known.Pixel, known.Far);
                }
                var ink = tally.Count == 0 ? content[0].Pixel : tally.MaxBy(t => (t.Value.Count, t.Key)).Value.Pixel;
                return (run.Lower, run.Upper, ink);
            }).ToList();
        }
        // A place in the box, its rows counted from the top.
        Rect Place(int lower, int upper, (int Lower, int Upper) band) =>
            new(source.MinX + lower, source.MinY + band.Lower, upper - lower, band.Upper - band.Lower);
        // An icon leaves a soft spot of its colour. Dots would look like a word, or like eyes.
        void Spot(Rect around, int ink)
        {
            var side = Math.Min(around.Width, around.Height);
            double size = side * 0.8, soft = side * 0.22;
            double wide = Math.Max(size, around.Width * 0.8), high = Math.Max(size, around.Height * 0.8);
            using var paint = new SKPaint { Color = patch.Color(ink).WithAlpha(64), IsAntialias = true };
            canvas.DrawRoundRect(Ink.Box(new Rect(around.MidX - wide / 2, around.MidY - high / 2, wide, high)), (float)soft, (float)soft, paint);
        }
        // An icon can be in several pieces, one under the other.
        var tallest = Math.Max(image.Height * TallestLine, TallestLinePixels);
        var all = (Lower: bands[0].Lower, Upper: bands[^1].Upper);
        var whole = Runs(all, columns);
        if (bands.Count > 1 && whole.Count > 0 && all.Upper - all.Lower <= tallest && Distance(whole[0].Ink) > 0
            && whole[0].Upper - whole[0].Lower < (all.Upper - all.Lower) * 1.5)
        {
            Spot(Place(whole[0].Lower, whole[0].Upper, all), whole[0].Ink);
            return true;
        }
        // A line cut through by the box's edge is too thin to tell its height from: it
        // takes the height of the fullest line instead.
        var lines = bands.Select(b => b.Upper - b.Lower).Where(c => c <= tallest).Order().ToList();
        double fullHeight = lines.Count == 0 ? 0 : lines[^1], usual = lines.Count == 0 ? 0 : lines[lines.Count / 2];
        foreach (var band in bands)
        {
            var height = Math.Max(band.Upper - band.Lower, fullHeight * 0.6);
            // Words of one line are near each other. What is further off is a thing of its own.
            foreach (var run in Runs(band, (int)(height * 1.2)))
            {
                var around = Place(run.Lower, run.Upper, band);
                // So does a photo, and a graph, which is long and taller than the lines round it.
                if (around.Width < height * 1.35 || height > tallest || bands.Count > 2 && height > usual * 1.8 && around.Width > height * 5)
                {
                    Spot(around.Inset(0, Math.Min(0, (around.Height - height) / 2)), run.Ink);
                    continue;
                }
                var dot = (height * 0.3).Rounded();
                var pitch = (height * 0.62).Rounded();
                if (!(dot >= 1 && pitch >= 2)) continue;
                using var paint = new SKPaint { Color = patch.Color(run.Ink), IsAntialias = true, Style = SKPaintStyle.Fill };
                // As many as fit, in the middle of where the words were.
                var count = Math.Max(2, (int)((around.Width - dot) / pitch) + 1);
                var x = around.MidX - (count - 1) * pitch / 2;
                for (var i = 0; i < count; i++)
                {
                    canvas.DrawOval(new SKRect((float)(x - dot / 2), (float)(around.MidY - dot / 2), (float)(x + dot / 2), (float)(around.MidY + dot / 2)), paint);
                    x += pitch;
                }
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
