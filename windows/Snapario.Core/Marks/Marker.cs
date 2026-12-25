using System.Text.Json.Serialization;
using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Whether the marks on a picture carry numbers. A number links a mark to what is said about it
/// elsewhere ("1 is misaligned, 2 is fine"). They are there only when asked for.
/// </summary>
public enum Numbering
{
    /// <summary>Numbers only once there are several marks.</summary>
    Auto,
    Always,
    Never,
}

public static class NumberingRules
{
    /// <summary><paramref name="mode"/> is a picture's own choice, null for none.</summary>
    public static bool Shows(Numbering? mode, int markers) => (mode ?? Numbering.Never) switch
    {
        Numbering.Always => markers > 0,
        Numbering.Never => false,
        _ => markers > 1,
    };
}

/// <summary>A numbered spot or box on a picture, with a note about it.</summary>
public record struct Marker
{
    [JsonRequired]
    public Guid Id { get; set; }
    /// <summary>Where it is in shares of the picture. For a box, its top left corner.</summary>
    [JsonRequired]
    public double X { get; set; }
    [JsonRequired]
    public double Y { get; set; }
    /// <summary>A box's size in the same shares. Null for a spot.</summary>
    public double? Width { get; set; }
    public double? Height { get; set; }
    /// <summary>
    /// Corner radius as a fraction of the box's shorter side. Older marks
    /// and freehand boxes use the renderer's default.
    /// </summary>
    [JsonInclude, JsonPropertyName("cornerFraction")]
    internal double? CornerFraction { get; set; }

    public enum Styles { Arrow, Outline, Highlight, Pencil }

    /// <summary>
    /// Absent on old files and plain numbered points. A version from before the pencil cannot
    /// read a style it does not know, so a pencil's line is saved as an outline with its points.
    /// </summary>
    [JsonIgnore]
    public Styles? Style
    {
        readonly get => Stroke is null ? Shape : Styles.Pencil;
        set
        {
            Shape = value == Styles.Pencil ? Styles.Outline : value;
            if (value != Styles.Pencil) Stroke = null;
        }
    }
    [JsonInclude, JsonPropertyName("style")]
    internal Styles? Shape { get; set; }
    /// <summary>A line drawn by hand, in shares of its box, so it moves with it.</summary>
    [JsonInclude, JsonPropertyName("stroke")]
    internal PointList? Stroke { get; set; }
    /// <summary>Its own colour as 0xRRGGBB. Null takes the one that stands out from the picture.</summary>
    public int? Color { get; set; }
    /// <summary>Colours a mark may take, all dark enough for white words: red, blue, purple, green, pink.</summary>
    public static readonly int[] Palette = [0xE6332B, 0x0D6BF2, 0x7A40EB, 0x1A8C45, 0xD62499];
    /// <summary>For a directed arrow, x and y are the tip. Older arrows still point at a box.</summary>
    [JsonConverter(typeof(PointArrayConverter))]
    public Point? ArrowTail { get; set; }

    /// <summary>What it points at.</summary>
    [JsonIgnore]
    public readonly Point Tip => new(X, Y);
    /// <summary>The number sits at the tail so the tip leaves its target visible.</summary>
    [JsonIgnore]
    public readonly Point Anchor => ArrowTail ?? Tip;
    /// <summary>The box it draws, in shares of the picture. Null for a spot or an arrow with a tail.</summary>
    [JsonIgnore]
    public readonly Rect? Box => Width is double width && Height is double height ? new Rect(X, Y, width, height) : null;
    /// <summary>Whether that box is what is seen, not just the room a hand-drawn line takes.</summary>
    [JsonIgnore]
    public readonly bool IsBox => Width is not null && Stroke is null;

    [JsonRequired]
    public string Note { readonly get; set => field = Lines(value); }

    /// <summary>A note with every line break as "\n". The text box in Windows gives "\r", which nothing that draws a note breaks at.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public static string? Lines(string? text) => text?.Replace("\r\n", "\n").Replace('\r', '\n');

    public enum Sides { Right, Left, Below, Above }

    /// <summary>
    /// The side the note was typed on or dragged to. Null lets Snapario pick the side that
    /// covers the least.
    /// </summary>
    public Sides? Side { get; set; }

    /// <summary>
    /// A mark made while capturing: a box around something, or a spot when <paramref name="mark"/> has no
    /// size. Both rects count from the same top left.
    /// </summary>
    public Marker(Rect mark, Rect picture, double? cornerRadius = null) : this(0, 0)
    {
        var box = mark.Offset(-picture.MinX, -picture.MinY).SharesOf(picture.Size);
        (X, Y) = (box.MinX, box.MinY);
        if (!(mark.Width > 0 && mark.Height > 0)) return;
        (Width, Height) = (box.Width, box.Height);
        CornerFraction = cornerRadius is double r ? Math.Min(0.5, Math.Max(0, r / Math.Min(mark.Width, mark.Height))) : null;
    }

    /// <summary>A line drawn by hand. The points and the picture count from the same top left.</summary>
    public static Marker Drawn(IReadOnlyList<Point> points, Rect picture)
    {
        var inside = points.Select(p => new Point(
            Math.Min(Math.Max(p.X, picture.MinX), picture.MaxX), Math.Min(Math.Max(p.Y, picture.MinY), picture.MaxY))).ToList();
        // A level or upright line still gets a box with an inside.
        var box = Pencil.Bounds(inside).Inset(-2, -2).Intersection(picture);
        static double Short(double share) => (share * 10_000).Rounded() / 10_000;
        return new Marker(box, picture)
        {
            Shape = Styles.Outline,
            Stroke = new PointList(Pencil.Simplified(inside)
                .Select(p => new Point(Short((p.X - box.MinX) / box.Width), Short((p.Y - box.MinY) / box.Height))).ToArray()),
        };
    }

    /// <summary>The hand-drawn line on a picture of this size.</summary>
    readonly Point[]? StrokePoints(Size size) =>
        Stroke is { } stroke && Box?.ScaledTo(size) is Rect box
            ? Array.ConvertAll(stroke.Points, p => new Point(box.MinX + p.X * box.Width, box.MinY + p.Y * box.Height)) : null;

    public readonly SKPath? StrokePath(Size size) => StrokePoints(size) is { } points ? Pencil.Path(points) : null;

    /// <summary>How far a point is from the hand-drawn line.</summary>
    readonly double? OffStroke(Point point, Size size)
    {
        if (StrokePoints(size) is not { } line) return null;
        var least = double.PositiveInfinity;
        for (var i = 1; i < line.Length; i++) least = Math.Min(least, Pencil.Offset(point, line[i - 1], line[i]));
        return least;
    }

    public readonly double? CornerRadius(Size box) =>
        CornerFraction is double fraction ? Math.Min(0.5, Math.Max(0, fraction)) * Math.Min(box.Width, box.Height) : null;

    public Marker(double x, double y, string note = "", Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        X = x;
        Y = y;
        Note = note;
        Width = Height = null;
        CornerFraction = null;
        Shape = null;
        Stroke = null;
        Color = null;
        ArrowTail = null;
        Side = null;
    }

    /// <summary>Project a point or the visible part of a box onto a crop in unit coordinates.</summary>
    public readonly Marker? Cropped(Rect crop)
    {
        if (crop.IsEmpty) return null;
        var result = this;
        if (Box is Rect box)
        {
            var clipped = crop.Intersection(box);
            if (clipped.IsEmpty) return null;
            result.X = (clipped.MinX - crop.MinX) / crop.Width;
            result.Y = (clipped.MinY - crop.MinY) / crop.Height;
            result.Width = clipped.Width / crop.Width;
            result.Height = clipped.Height / crop.Height;
            // The hand-drawn line goes on past the edge its box was cut at.
            if (Stroke is { } stroke)
                result.Stroke = new PointList(Array.ConvertAll(stroke.Points, p => new Point(
                    (box.MinX + p.X * box.Width - clipped.MinX) / clipped.Width, (box.MinY + p.Y * box.Height - clipped.MinY) / clipped.Height)));
        }
        else
        {
            if (!crop.Contains(Tip)) return null;
            if (ArrowTail is Point arrowTail)
            {
                // Shorten the shaft at the crop boundary without turning the arrow.
                var tail = ClippedTail(Tip, arrowTail, crop);
                result.ArrowTail = new Point((tail.X - crop.MinX) / crop.Width, (tail.Y - crop.MinY) / crop.Height);
            }
            result.X = (X - crop.MinX) / crop.Width;
            result.Y = (Y - crop.MinY) / crop.Height;
        }
        return result;
    }

    /// <summary>
    /// The arrow or box a click is meant for, so a note can be written about it instead of
    /// dropping a second mark beside it. <paramref name="size"/> is the picture on screen and <paramref name="reach"/> how far
    /// off a line still counts. An arrow and a pencil's line answer along their length, an outline only on its
    /// edge (the thing inside it can still get a note of its own) and a highlight anywhere in
    /// it. Where several answer, an arrow wins, then the smaller box.
    /// </summary>
    public static Marker? Hit(Point point, Size size, IEnumerable<Marker> among, double reach)
    {
        (Marker Marker, double Score)? best = null;
        foreach (var marker in among)
        {
            double score;
            if (marker.ArrowTail is Point tail)
            {
                var distance = Pencil.Offset(point, marker.Tip.ScaledTo(size), tail.ScaledTo(size));
                if (!(distance <= reach)) continue;
                score = distance;
            }
            else if (marker.OffStroke(point, size) is double off)
            {
                if (!(off <= reach)) continue;
                score = off;
            }
            else if (marker.Box?.ScaledTo(size) is Rect box)
            {
                if (!box.Inset(-reach, -reach).Contains(point)) continue;
                // A box too small to have an inside is all edge: `Inset` gives it a null rect.
                if (marker.Style != Styles.Highlight && box.Inset(reach, reach).Contains(point)) continue;
                score = reach + box.Width * box.Height / Math.Max(size.Width * size.Height, 1);
            }
            else
            {
                continue;
            }
            if (score < (best?.Score ?? double.PositiveInfinity)) best = (marker, score);
        }
        return best?.Marker;
    }

    /// <summary>
    /// What a click at this point means, or null for a bare spot. A large background is not a
    /// target. With <paramref name="finest"/>, the smallest thing there, such as one line rather than its card.
    /// </summary>
    public static ScreenBox? Target(Point point, IReadOnlyList<ScreenBox> boxes, Rect picture, bool finest = false)
    {
        var levels = SmartSelect.Levels(point, boxes, null);
        if (levels.Count == 0) return null;
        var index = finest ? 0 : SmartSelect.Likely(levels);
        var target = levels[index];
        target.Rect = SmartSelect.Cut(index, levels).Intersection(picture);
        return IsPart(target, picture) ? target : null;
    }

    /// <summary>
    /// Whether something is a part of the picture that can be pointed out, not what the rest lies
    /// on. A photo is meant even when it is most of the picture.
    /// </summary>
    public static bool IsPart(ScreenBox box, Rect picture) =>
        !box.Rect.IsEmpty && box.Rect.Width * box.Rect.Height < picture.Width * picture.Height * (box.Kind == ScreenBox.Kinds.Picture ? 0.8 : 0.35);

    /// <summary>The box already drawn round this, so a second click on a thing is about the first mark.</summary>
    public static Marker? Around(Rect rect, Size size, IEnumerable<Marker> among)
    {
        Marker? found = null;
        foreach (var marker in among)
        {
            if (marker.Box?.ScaledTo(size) is not Rect box) continue;
            if (box.Inset(-3, -3).Contains(rect) && rect.Inset(-3, -3).Contains(box)) found = marker;
        }
        return found;
    }

    /// <summary>
    /// Match the toolbar icon unless the tail would fall outside the picture, or the note at its
    /// end, about <paramref name="note"/> wide, has more room on the other side.
    /// </summary>
    public static Marker Pointing(Point end, Size size, Point? start = null, double note = 0, double? shortest = null)
    {
        var tip = new Point(Math.Min(Math.Max(0, end.X), size.Width), Math.Min(Math.Max(0, end.Y), size.Height));
        var length = Math.Min(size.Width, size.Height) * 0.13;
        Point tail;
        if (start is Point from && from != tip)
        {
            // Extend a short drag along its own line so the number clears the tip.
            tail = ClippedTail(tip, from, new Rect(Point.Zero, size), shortest ?? length);
        }
        else
        {
            double clearance = length * 1.4, right = size.Width - tip.X;
            var cramped = tip.X < length + note && right > tip.X && right >= clearance;
            tail = new Point(tip.X + (tip.X < clearance || cramped ? length : -length),
                             tip.Y + (size.Height - tip.Y < clearance ? -length : length));
        }
        var target = tip.SharesOf(size);
        var mark = new Marker(target.X, target.Y);
        mark.Style = Styles.Arrow;
        mark.ArrowTail = tail.SharesOf(size);
        return mark;
    }

    internal static Point ClippedTail(Point tip, Point tail, Rect bounds, double minimum = 0)
    {
        double dx = tail.X - tip.X, dy = tail.Y - tip.Y;
        if (dx == 0 && dy == 0) return tip;
        var scale = Math.Max(1, minimum / double.Hypot(dx, dy));
        if (dx != 0) scale = Math.Min(scale, ((dx > 0 ? bounds.MaxX : bounds.MinX) - tip.X) / dx);
        if (dy != 0) scale = Math.Min(scale, ((dy > 0 ? bounds.MaxY : bounds.MinY) - tip.Y) / dy);
        return new Point(tip.X + scale * dx, tip.Y + scale * dy);
    }

    public readonly SKPath? ArrowPath(Size size, double unit)
    {
        if (ArrowTail?.ScaledTo(size) is not Point tail) return null;
        var tip = Tip.ScaledTo(size);
        double dx = tail.X - tip.X, dy = tail.Y - tip.Y;
        var distance = double.Hypot(dx, dy);
        if (!(distance > 0)) return null;
        return Arrow(tip, (dx / distance, dy / distance), Math.Min(unit, distance / 4), distance);
    }

    /// <summary>
    /// The point touches the middle of an edge, clear of the rounded corners.
    /// Draw on the side with the most room and shrink before crossing a boundary.
    /// </summary>
    public static SKPath? ArrowTo(Rect box, Rect bounds, double unit)
    {
        if (!bounds.Contains(box) || box.IsEmpty) return null;
        var edges = new (Point Tip, (double Dx, double Dy) Direction, double Room)[]
        {
            (new Point(box.MinX, box.MidY), (-1, 0), box.MinX - bounds.MinX),
            (new Point(box.MaxX, box.MidY), (1, 0), bounds.MaxX - box.MaxX),
            (new Point(box.MidX, box.MinY), (0, -1), box.MinY - bounds.MinY),
            (new Point(box.MidX, box.MaxY), (0, 1), bounds.MaxY - box.MaxY),
        };
        var best = SwiftSupport.FirstMax(edges, (a, b) => a.Room < b.Room);
        if (best is not int at) return null;
        var (tip, v, room) = edges[at];
        var clearance = v.Dx == 0 ? Math.Min(tip.X - bounds.MinX, bounds.MaxX - tip.X)
                                  : Math.Min(tip.Y - bounds.MinY, bounds.MaxY - tip.Y);
        var scale = Math.Min(unit, Math.Min((room - 1) / 4, clearance));
        if (scale < 2) return null;
        return Arrow(tip, v, scale, scale * 4);
    }

    /// <summary>
    /// A barbed head on a shaft that tapers to a round tail, so it reads as one stroke rather
    /// than a block. Drawn along the x axis from the tip, in units of <paramref name="scale"/>, then turned to
    /// point back along <paramref name="v"/>. The tail never goes past <paramref name="length"/>.
    /// </summary>
    static SKPath Arrow(Point tip, (double Dx, double Dy) v, double scale, double length)
    {
        var reach = length / scale;
        const double neck = 0.36, tail = 0.17;
        var path = new SKPath();
        path.MoveTo(0, 0);
        path.LineTo(1.9f, -1.05f);
        path.LineTo(1.6f, (float)-neck);
        path.LineTo((float)(reach - tail), (float)-tail);
        // A half circle round the tail's end, from the top to the bottom through the far point.
        path.ArcTo(new SKRect((float)(reach - 2 * tail), (float)-tail, (float)reach, (float)tail), -90, 180, false);
        path.LineTo(1.6f, (float)neck);
        path.LineTo(1.9f, 1.05f);
        path.Close();
        // Scaled first, then turned, then moved to the tip.
        var angle = Math.Atan2(v.Dy, v.Dx);
        float cos = (float)(Math.Cos(angle) * scale), sin = (float)(Math.Sin(angle) * scale);
        var turn = new SKMatrix(cos, -sin, (float)tip.X, sin, cos, (float)tip.Y, 0, 0, 1);
        path.Transform(turn);
        return path;
    }
}

public static class StyleRules
{
    /// <summary>The next one round, or the one before.</summary>
    public static Marker.Styles Next(this Marker.Styles style, bool back = false)
    {
        var all = Enum.GetValues<Marker.Styles>();
        return all[((int)style + (back ? all.Length - 1 : 1)) % all.Length];
    }
}
