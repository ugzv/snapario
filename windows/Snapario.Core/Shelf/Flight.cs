namespace Snapario.Core;

/// <summary>
/// How a capture flies to the shelf. Every flight lifts, flies and is set down in the same
/// time; what changes is the one moment on the way that shows what Snapario found, and how
/// heavy the capture feels. Distances and sizes are in points.
/// </summary>
public static class Flight
{
    /// <summary>
    /// The one thing shown on the way. Never two: when several fit, the first in this order. The
    /// Mac also lets a photo's subject step off it, which takes a model Windows does not have.
    /// </summary>
    public enum Beat
    {
        /// <summary>Private details are marked where they are.</summary>
        PrivateDetails,
        /// <summary>A highlighter runs along the lines that were read.</summary>
        Reading,
        /// <summary>Light runs round the edge in the picture's colours.</summary>
        Ring,
    }

    /// <summary>How the size of a capture makes it move: a button hops, a window glides.</summary>
    public enum Weight { Light, Normal, Heavy }

    /// <summary>How much of the show a capture gets, by how many came just before it.</summary>
    public enum Calm
    {
        /// <summary>The beat, the arc and the landing.</summary>
        Full,
        /// <summary>No beat and a low arc.</summary>
        Short,
        /// <summary>Straight into the cell.</summary>
        Slide,
    }

    /// <summary>At least this many lines make a capture something read, not a thing with a label.</summary>
    public const int FewestLines = 2;

    public static Beat BeatFor(int privateDetails, int lines) =>
        privateDetails > 0 ? Beat.PrivateDetails : lines >= FewestLines ? Beat.Reading : Beat.Ring;

    /// <summary>Up to this many square points, a capture is a small thing: a button, an icon, a word.</summary>
    const double LightArea = 160 * 160;
    /// <summary>From this share of the screen, it is a window or the screen itself.</summary>
    const double HeavyShare = 0.4;

    public static Weight WeightOf(Size size, Size screen)
    {
        var area = size.Width * size.Height;
        if (area <= LightArea) return Weight.Light;
        return area >= screen.Width * screen.Height * HeavyShare ? Weight.Heavy : Weight.Normal;
    }

    /// <summary>
    /// No flight takes longer than this from lift-off to its cell, so a capture never feels
    /// slower than it did before beats.
    /// </summary>
    public const double LongestGlide = 0.65;

    /// <summary>
    /// Seconds from lift-off to the cell. Longer the farther it goes, or a flight across a
    /// wide screen reads as a jump.
    /// </summary>
    public static double Glide(double distance, Weight weight, Calm calm)
    {
        var seconds = (calm, weight) switch
        {
            (Calm.Slide, _) => 0.26 + distance / 20_000,
            (Calm.Short, _) => 0.34 + distance / 14_000,
            (_, Weight.Light) => 0.32 + distance / 12_000,
            (_, Weight.Heavy) => 0.52 + distance / 9_000,
            _ => 0.42 + distance / 10_000,
        };
        return Math.Min(seconds, calm == Calm.Full ? LongestGlide : 0.45);
    }

    /// <summary>How far over the straight line it arcs on the way down into the cell.</summary>
    public static double Rise(double distance, Weight weight, Calm calm)
    {
        var full = Math.Min(150, distance * 0.3);
        return (calm, weight) switch
        {
            (Calm.Slide, _) => 0,
            (Calm.Short, _) => full * 0.35,
            (_, Weight.Light) => full * 0.8,
            (_, Weight.Heavy) => full * 0.6,
            _ => full,
        };
    }
}

/// <summary>
/// Counts captures that come one after another, so the first of a run gets the whole flight
/// and those after it get less.
/// </summary>
public sealed class FlightPace
{
    /// <summary>Captures this close together are one run. After a longer pause the show is back.</summary>
    public static readonly TimeSpan RunGap = TimeSpan.FromSeconds(20);

    DateTimeOffset? last;
    int run;

    public Flight.Calm Next(DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.Now;
        run = last is DateTimeOffset before && now >= before && now - before < RunGap ? run + 1 : 1;
        last = now;
        return run switch { 1 => Flight.Calm.Full, 2 => Flight.Calm.Short, _ => Flight.Calm.Slide };
    }
}

public static partial class SmartSelect
{
    /// <summary>
    /// The lines of writing in <paramref name="area"/>, in reading order: top to bottom, and left to
    /// right on one row. Counted from the area's top left. A paragraph gives its lines, and a line
    /// is given once, not with each of its words.
    /// </summary>
    public static List<Rect> Lines(Rect area, IReadOnlyList<ScreenBox> boxes)
    {
        var room = area.Inset(-2, -2);
        var written = boxes.Where(b => b.IsWriting == true && room.Contains(b.Rect)).Select(b => b.Rect).ToList();
        // A paragraph holds lines a good deal lower than itself; a line only its own words.
        var notParagraphs = written.Where(box => !written.Any(b => b != box && box.Contains(b) && b.Height < box.Height * 0.7));
        var lines = new List<Rect>();
        foreach (var box in notParagraphs.OrderByDescending(b => b.Width))
            if (!lines.Any(l => l.Contains(box))) lines.Add(box);
        // Rows first, each from the left.
        var rows = new List<List<Rect>>();
        foreach (var line in lines.OrderBy(l => l.MinY))
        {
            if (rows.Count > 0 && rows[^1].Any(r => Math.Abs(r.MidY - line.MidY) < Math.Min(r.Height, line.Height) / 2)) rows[^1].Add(line);
            else rows.Add([line]);
        }
        return rows.SelectMany(r => r.OrderBy(l => l.MinX)).Select(l => l.Offset(-area.MinX, -area.MinY)).ToList();
    }
}
