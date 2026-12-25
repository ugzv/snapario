using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Decides how the notes on one picture look, from the picture itself: a colour that stands
/// out from it, a place for each note where it covers the least, and a size that stays easy
/// to read after the picture is shrunk.
/// </summary>
public sealed class NoteLayout
{
    /// <summary>
    /// One note. <c>Center</c> is where the number goes, in the picture's pixels from its top left: on a marked
    /// spot, or just off a box's corner. <c>Box</c> is the box drawn around something, in the same pixels, null
    /// for a spot. <c>Label</c> is where the note's words go, in the same pixels, null for a marker without words.
    /// </summary>
    public record struct Note(
        int Number,
        string Text,
        Point Center,
        Rect? Box,
        double? CornerRadius,
        Marker.Styles? Style,
        Rect? Label,
        Marker.Sides Side);

    /// <summary>
    /// Colours a note may take, all dark enough for white text. The first that does not
    /// clash with the picture wins, so most pictures get red.
    /// </summary>
    public static readonly SKColor[] Palette = Array.ConvertAll(Marker.Palette, ColorOf);

    /// <summary>The colour of a mark's 0xRRGGBB.</summary>
    public static SKColor ColorOf(int hex) => Ink.Hex((uint)hex);

    /// <summary>The colour a mark is drawn in: its own, or the one chosen for the picture.</summary>
    public SKColor ColorFor(Marker marker) => marker.Color is int own ? ColorOf(own) : Color;

    /// <summary>
    /// Whether each mark carries its number. Without one an arrow or a box stands for itself
    /// and a bare spot gets a small pin.
    /// </summary>
    public bool Numbered { get; } = true;
    public SKColor Color { get; }
    public double FontSize { get; }
    public double Radius { get; }
    /// <summary>How wide a note's words run before they wrap.</summary>
    public double Widest { get; }
    /// <summary>Space between a label's edge and its words.</summary>
    public Size Inset { get; }
    public List<Note> Notes { get; } = [];

    /// <summary>The font the words are drawn in. The caller disposes it.</summary>
    public SKFont Font => Fonts.Semibold(FontSize);

    /// <summary>The size notes are drawn at in the finished picture, in its pixels.</summary>
    const double FinishedLow = 22, FinishedHigh = 30;

    public static double FontSizeFor(double width, double scale) =>
        Math.Min(Math.Max(width * scale / 52, FinishedLow), FinishedHigh) / scale;

    /// <summary>A small picture gives its notes a larger share of its width, or they wrap to slivers.</summary>
    public static double WidestFor(double width, double fontSize) => Math.Max(width * 0.42, Math.Min(width * 0.8, fontSize * 12));

    /// <summary>
    /// <paramref name="image"/> may be a small copy of the picture: it is only looked at, not drawn on.
    /// <paramref name="width"/> and <paramref name="height"/> are the full picture's pixels; <paramref name="scale"/> is how much the finished
    /// picture is shrunk, 1 for not at all.
    /// </summary>
    public NoteLayout(IReadOnlyList<Marker> markers, PixelImage image, double width, double height, double scale, bool numbered = true)
    {
        Numbered = numbered;
        var view = PictureView.Make(image);
        // Sized for the finished picture, then scaled back up to the full one.
        FontSize = FontSizeFor(width, scale);
        Radius = (FontSize * 0.95).Rounded();
        Inset = new Size((FontSize * 0.6).Rounded(), (FontSize * 0.35).Rounded());
        Color = view?.ClearestColor(markers) ?? Palette[0];
        var radius = Radius;
        var pictureSize = new Size(width, height);
        var spots = markers.Select(m => new NoteSpot(m, pictureSize, radius, numbered)).ToList();

        var bounds = new Rect(0, 0, width, height);
        var margin = (FontSize * 0.4).Rounded();
        // A note right up against other words looks as bad as one on top of them.
        var air = radius * 0.4;
        Widest = WidestFor(width, FontSize);
        var taken = spots.Select(spot =>
        {
            var around = Math.Max(spot.Badge, 1);
            return new Rect(spot.Center, Size.Zero).Inset(-around, -around);
        }).ToList();
        // A note keeps off the boxes too: what is inside one is what it is about.
        taken.AddRange(spots.Where(s => s.Box is not null).Select(s => s.Box!.Value));

        using var font = Font;
        for (var index = 0; index < markers.Count; index++)
        {
            var marker = markers[index];
            var spot = spots[index];
            var corner = spot.Box is Rect box ? marker.CornerRadius(box.Size) : null;
            var words = marker.Note.Trim();
            if (words.Length == 0)
            {
                Notes.Add(new Note(index + 1, "", spot.Center, spot.Box, corner, marker.Style, null, Marker.Sides.Right));
                continue;
            }
            var measured = TextBox.Measure(words, font, Widest);
            var size = new Size(
                Math.Ceiling(measured.Width) + Inset.Width * 2,
                Math.Max(Math.Ceiling(measured.Height) + Inset.Height * 2, radius * 2));

            // Try each side and keep the one that covers the least: no other note, and the
            // calmest part of the picture, so text and controls stay visible. An arrow's note
            // stays in line with it, and only gives way to the edge or to another mark.
            (Rect Rect, Marker.Sides Side, double Cost)? best = null;
            // The side it was typed on or dragged to is kept as it is.
            var sides = marker.Side is Marker.Sides chosen ? new[] { chosen } : spot.Sides;
            for (var order = 0; order < sides.Length; order++)
            {
                var side = sides[order];
                var slid = spot.Place(size, side, margin);
                var own = taken[index];
                var pointed = marker.ArrowTail is not null;
                var cost = (view?.Busyness(slid.Inset(-air, -air), bounds) ?? 0) + order * (pointed ? 0.5 : 0.004);
                if (pointed && !spot.Fits(size, side, margin)) cost += 0.75;
                if (slid.Intersects(own.Inset(-radius * 0.2, -radius * 0.2))) cost += 10;
                for (var other = 0; other < taken.Count; other++)
                    if (other != index && taken[other].Intersects(slid)) cost += 2;
                if (best is null || cost < best.Value.Cost) best = (slid, side, cost);
            }
            taken.Add(best!.Value.Rect);
            Notes.Add(new Note(index + 1, words, spot.Center, spot.Box, corner, marker.Style, best.Value.Rect, best.Value.Side));
        }
    }
}

/// <summary>A small copy of a picture, kept as numbers, for asking what is where in it.</summary>
public sealed class PictureView
{
    readonly int columns, rows;
    readonly byte[] pixels;
    /// <summary>
    /// Running totals of how much the picture changes from pixel to pixel, so the detail
    /// inside any box is four lookups.
    /// </summary>
    readonly double[] detail;

    PictureView(PixelImage image, int columns, int rows)
    {
        this.columns = columns;
        this.rows = rows;
        pixels = Scaling.Bytes(image, columns, rows, Quality.Default);
        detail = new double[(columns + 1) * (rows + 1)];
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var here = Light(column, row);
                var change = Math.Abs(Light(Math.Min(column + 1, columns - 1), row) - here) + Math.Abs(Light(column, Math.Min(row + 1, rows - 1)) - here);
                detail[(row + 1) * (columns + 1) + column + 1] = change
                    + detail[row * (columns + 1) + column + 1] + detail[(row + 1) * (columns + 1) + column]
                    - detail[row * (columns + 1) + column];
            }
        }
    }

    double Light(int column, int row)
    {
        var b = (row * columns + column) * 4;
        return (pixels[b] * 0.3 + pixels[b + 1] * 0.59 + pixels[b + 2] * 0.11) / 255;
    }

    public static PictureView? Make(PixelImage image)
    {
        const int columns = 240;
        var rows = Math.Max((int)((double)columns * image.Height / Math.Max(image.Width, 1)).Rounded(), 1);
        return new PictureView(image, columns, rows);
    }

    /// <summary>
    /// How much is going on inside a box, from 0 for a flat colour upward. Text, icons and
    /// edges count; empty background does not.
    /// </summary>
    public double Busyness(Rect box, Rect bounds)
    {
        var left = Math.Min(Math.Max((int)(box.MinX / bounds.Width * columns), 0), columns - 1);
        var right = Math.Min(Math.Max((int)Math.Ceiling(box.MaxX / bounds.Width * columns), left + 1), columns);
        var top = Math.Min(Math.Max((int)(box.MinY / bounds.Height * rows), 0), rows - 1);
        var bottom = Math.Min(Math.Max((int)Math.Ceiling(box.MaxY / bounds.Height * rows), top + 1), rows);
        var total = detail[bottom * (columns + 1) + right] - detail[top * (columns + 1) + right]
            - detail[bottom * (columns + 1) + left] + detail[top * (columns + 1) + left];
        return total / ((right - left) * (bottom - top));
    }

    /// <summary>
    /// The first palette colour the picture has little of, for the marks with none of their own.
    /// The part near the first of them counts most. Later ones do not, or the marks already
    /// there would change colour as another is added.
    /// </summary>
    public SKColor ClearestColor(IReadOnlyList<Marker> markers)
    {
        Point? spot = null;
        foreach (var marker in markers)
        {
            if (marker.Color is not null) continue;
            spot = marker.Tip;
            break;
        }
        var palette = NoteLayout.Palette;
        var clash = new double[palette.Length];
        var weightSum = 0.0;
        var targets = palette.Select(c => new double[] { c.Red, c.Green, c.Blue }).ToArray();
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                double x = (column + 0.5) / columns, y = (row + 0.5) / rows;
                var near = spot is Point s && Math.Abs(s.X - x) < 0.18 && Math.Abs(s.Y - y) < 0.18;
                var weight = near ? 4.0 : 1.0;
                weightSum += weight;
                var b = (row * columns + column) * 4;
                for (var index = 0; index < targets.Length; index++)
                {
                    var distance = 0.0;
                    for (var channel = 0; channel < 3; channel++)
                        distance = Math.Max(distance, Math.Abs(pixels[b + channel] - targets[index][channel]));
                    if (distance < 70) clash[index] += weight;
                }
            }
        }
        // Under 2% of the picture is too little to hide a note.
        var pick = Array.FindIndex(clash, c => c / weightSum < 0.02);
        if (pick < 0) pick = SwiftSupport.FirstMin(clash, (a, b) => a < b) ?? 0;
        return palette[pick];
    }
}
