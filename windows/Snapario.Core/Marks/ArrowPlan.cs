namespace Snapario.Core;

/// <summary>
/// Decides how an arrow points at something: from which side, at what angle and how long, so
/// that neither it nor its note lies on what has to stay readable.
///
/// Every way to point is given a cost and the cheapest wins. On an empty picture that is the
/// slanted arrow from below left; words, controls and other marks in the way push it round.
/// </summary>
public sealed class ArrowPlan
{
    readonly record struct Shaft(Point Tip, Point Tail);
    readonly record struct Way(Point Tip, double Dx, double Dy);

    readonly Size size;
    /// <summary>A number's radius in the picture's units, which sizes everything drawn.</summary>
    readonly double unit;
    /// <summary>What an arrow or a note should not cover.</summary>
    readonly IReadOnlyList<Rect> content;
    /// <summary>Boxes, notes and numbers already on the picture.</summary>
    readonly List<Rect> taken = [];
    readonly List<Shaft> arrows = [];
    /// <summary>Whether marks carry a number, which sits at an arrow's tail with the note beside it.</summary>
    readonly bool numbered;

    /// <summary><paramref name="markers"/> are the marks already there and <paramref name="notes"/> where their notes lie.</summary>
    public ArrowPlan(Size size, double unit, IReadOnlyList<Rect> content, IReadOnlyList<Marker>? markers = null,
        IEnumerable<Rect>? notes = null, bool numbered = false)
    {
        (this.size, this.unit, this.content, this.numbered) = (size, unit, content, numbered);
        taken.AddRange(notes ?? []);
        foreach (var marker in markers ?? [])
        {
            if (marker.ArrowTail is Point tail) arrows.Add(new Shaft(marker.Tip.ScaledTo(size), tail.ScaledTo(size)));
            if (marker.Box?.ScaledTo(size) is Rect box) taken.Add(box);
            if (!numbered) continue;
            var center = new NoteSpot(marker, size, unit, true).Center;
            taken.Add(new Rect(center.X - unit, center.Y - unit, unit * 2, unit * 2));
        }
    }

    /// <summary>How far off a thing its arrow stops.</summary>
    double Gap => unit * 0.35;
    /// <summary>Lengths to try, in units. The first is the usual one; a longer one reaches past something.</summary>
    static readonly double[] Lengths = [6.5, 5, 9, 12];
    /// <summary>
    /// Something no larger than this, in units, is pointed at from its edge. Something larger,
    /// such as a photo, is pointed into.
    /// </summary>
    const double Small = 4;

    /// <summary>What on a picture has to stay readable: writing, icons, controls and photos.</summary>
    public static List<Rect> Content(IReadOnlyList<ScreenBox> boxes)
    {
        var detail = boxes.Where(b => b.IsDetail).Select(b => b.Rect).ToList();
        var rest = boxes.Where(box => box.Kind == ScreenBox.Kinds.Picture
            || box.Kind == ScreenBox.Kinds.Surface && box.Rect.Height <= 72 && box.Rect.Width <= 420
                && detail.Any(d => box.Rect.Contains(d))).Select(b => b.Rect);
        return [.. detail, .. rest];
    }

    public bool StopsAtEdge(Rect thing) => Math.Min(thing.Width, thing.Height) <= Nearby;

    // A click

    /// <summary>How far from a click its arrow may point, so it is always where the hand is.</summary>
    double Nearby => Math.Max(unit * Small, 64);

    /// <summary>
    /// The best arrow at a thing, from an edge of it near the <paramref name="spot"/> that was clicked. Something
    /// large is pointed into, at the spot itself. <paramref name="note"/> is the room its note is likely to need. An
    /// arrow already <paramref name="shown"/> keeps its slant unless another is clearly better, so a preview does not
    /// flip about under a moving pointer.
    /// </summary>
    public Marker Arrow(Rect thing, Size note, Point? spot = null, Marker? shown = null)
    {
        var aim = spot is Point at && !StopsAtEdge(thing) ? new Rect(at, Size.Zero) : thing;
        // What the thing is part of, or made of, is not in the way.
        var reach = aim.Inset(-(unit * 11 + note.Width), -(unit * 11 + note.Height));
        List<Rect> near = Around(aim, reach, content), clash = Around(aim, reach, taken);
        Shaft? last = shown is { ArrowTail: Point end } before ? new Shaft(before.Tip.ScaledTo(size), end.ScaledTo(size)) : null;
        var room = Room;
        (Marker Marker, double Cost)? best = null;
        var order = -1;
        foreach (var way in Ways(aim, spot))
        {
            order++;
            for (var index = 0; index < Lengths.Length; index++)
            {
                var length = Lengths[index] * unit;
                var tail = way.Tip.Offset(way.Dx * length, way.Dy * length);
                if (!room.Contains(tail) || !room.Contains(way.Tip)) continue;
                var cost = order * 0.012 + index * 0.14;
                // Arrows that all lean the same way look like one hand drew them.
                if (arrows.Count > 0 && !Leans(way, arrows[^1])) cost += 0.1;
                if (last is Shaft was && !Leans(way, was)) cost += 0.3;
                cost += CostOfShaft(way.Tip, tail, near, clash);
                if (best is { } b && cost >= b.Cost) continue;
                var marker = Marker.Pointing(way.Tip, size, tail);
                var side = SideOf(marker, note, near, clash);
                cost += side.Cost;
                marker.Side = side.Side;
                if (best is not { } known || cost < known.Cost) best = (marker, cost);
            }
        }
        return best?.Marker ?? Marker.Pointing(spot ?? thing.Center, size);
    }

    /// <summary>The side of a mark where a note of this size covers the least.</summary>
    public Marker.Sides SideFor(Marker marker, Size note)
    {
        var aim = marker.Box?.ScaledTo(size) ?? new Rect(marker.Tip.ScaledTo(size), Size.Zero);
        return SideOf(marker, note, Around(aim, null, content), Around(aim, null, taken)).Side;
    }

    /// <summary>What is near something without being part of it or holding it. With no reach, all there is.</summary>
    static List<Rect> Around(Rect aim, Rect? within, IEnumerable<Rect> rects)
    {
        var wide = aim.Inset(-1, -1);
        return rects.Where(r => (within is not Rect reach || r.Intersects(reach)) && !r.Inset(-1, -1).Contains(aim) && !wide.Contains(r)).ToList();
    }

    /// <summary>Everything but a hair along the picture's edge.</summary>
    Rect Room => new Rect(Point.Zero, size).Inset(Math.Min(unit * 0.3, size.Width / 8), Math.Min(unit * 0.3, size.Height / 8));

    /// <summary>
    /// Where the tip can go and which way the arrow leads from there, best first. The ends of a
    /// long line far from the <paramref name="spot"/> clicked are left out.
    /// </summary>
    List<Way> Ways(Rect aim, Point? spot)
    {
        // One spot is touched; a thing is stopped short of.
        var gap = aim.IsEmpty ? 0 : Gap;
        var slant = Math.Sqrt(0.5);
        // The middle of a side, or beside the click where that is far from it.
        double Along(double low, double high, double? at)
        {
            double middle = (low + high) / 2, inset = Math.Min((high - low) / 2, unit * 2);
            if (at is not double place || !(Math.Abs(place - middle) > Nearby / 2)) return middle;
            return Math.Min(Math.Max(place, low + inset), high - inset);
        }
        bool IsNear(double edge, double? at) => at is not double place || Math.Abs(place - edge) <= Nearby;
        var level = Along(aim.MinY, aim.MaxY, spot?.Y);
        Point left = new(aim.MinX - gap, level), right = new(aim.MaxX + gap, level);
        var ways = new List<Way>();
        foreach (var (dx, dy) in new[] { (slant, slant), (0.9, 0.436), (1.0, 0.0) })
        {
            foreach (var down in dy == 0 ? new[] { 1.0 } : [1.0, -1.0])
            {
                if (IsNear(aim.MinX, spot?.X)) ways.Add(new Way(left, -dx, dy * down));
                if (IsNear(aim.MaxX, spot?.X)) ways.Add(new Way(right, dx, dy * down));
            }
        }
        // Along a wide thing the ends serve as well as the middle.
        var end = Math.Min(aim.Width / 2, unit * 2);
        double[] across = spot is not null ? [Along(aim.MinX, aim.MaxX, spot?.X)]
            : aim.Width > unit * 6 ? [aim.MidX, aim.MinX + end, aim.MaxX - end] : [aim.MidX];
        foreach (var x in across)
        {
            foreach (var (y, down) in new[] { (aim.MaxY, 1.0), (aim.MinY, -1.0) })
            {
                if (!IsNear(y, spot?.Y)) continue;
                foreach (var dx in new[] { -slant, slant, 0 })
                    ways.Add(new Way(new Point(x, y + gap * down), dx, (dx == 0 ? 1 : slant) * down));
            }
        }
        return ways;
    }

    static bool Leans(Way way, Shaft arrow)
    {
        double dx = arrow.Tail.X - arrow.Tip.X, dy = arrow.Tail.Y - arrow.Tip.Y;
        return (dx * way.Dx + dy * way.Dy) / Math.Max(double.Hypot(dx, dy), 1) > 0.94;
    }

    /// <summary>Lying on words costs most by how much of the arrow does so.</summary>
    double CostOfShaft(Point tip, Point tail, List<Rect> near, List<Rect> clash)
    {
        const int steps = 20;
        var length = tip.DistanceTo(tail);
        int covered = 0, clashes = 0;
        for (var step = 0; step <= steps; step++)
        {
            var t = step / (double)steps;
            double x = tip.X + (tail.X - tip.X) * t, y = tip.Y + (tail.Y - tip.Y) * t;
            // As it is drawn, with a little air: a head that widens from its point, then a thin shaft.
            var back = t * length / unit;
            var half = unit * (back < 1.9 ? 0.15 + back * 0.55 : 0.4);
            var spot = new Rect(x - half, y - half, half * 2, half * 2);
            if (near.Exists(r => r.Intersects(spot))) covered++;
            if (clash.Exists(r => r.Intersects(spot))) clashes++;
        }
        // By how much is covered, not by what share of the arrow does it, or a long one could run
        // across a button to the free space behind it.
        var each = length / unit / steps;
        var cost = covered * each * 0.4 + clashes * each;
        if (arrows.Exists(a => Cross(tip, tail, a.Tip, a.Tail))) cost += 4;
        return cost;
    }

    /// <summary>The side of the tail where the note covers the least.</summary>
    (Marker.Sides Side, double Cost) SideOf(Marker marker, Size note, List<Rect> near, List<Rect> clash)
    {
        var spot = new NoteSpot(marker, size, unit, numbered);
        var margin = unit * 0.4;
        (Marker.Sides Side, double Cost)? best = null;
        var order = -1;
        foreach (var side in spot.Sides)
        {
            order++;
            var place = spot.Place(note, side, margin);
            // A word half covered cannot be read either, so any cover costs something.
            var under = Share(place, near);
            var cost = order * 0.15 + under * 2 + (under > 0 ? 0.35 : 0);
            // Pushed in from the picture's edge, a note can end up on its own arrow.
            if (marker.ArrowTail?.ScaledTo(size) is Point tail)
            {
                var tip = marker.Tip.ScaledTo(size);
                for (var step = 1; step <= 9; step++)
                    if (place.Contains(new Point(tip.X + (tail.X - tip.X) * step / 10, tip.Y + (tail.Y - tip.Y) * step / 10))) cost += 0.3;
            }
            if (!spot.Fits(note, side, margin)) cost += 1.5;
            if (clash.Exists(r => r.Intersects(place))) cost += 3;
            if (best is not { } b || cost < b.Cost) best = (side, cost);
        }
        return best ?? (Marker.Sides.Right, 0);
    }

    /// <summary>How much of <paramref name="place"/> has something under it, from 0 to 1.</summary>
    static double Share(Rect place, List<Rect> under)
    {
        var here = under.Where(r => r.Intersects(place)).ToList();
        if (here.Count == 0) return 0;
        const int columns = 8, rows = 4;
        var hits = 0;
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var point = new Point(place.MinX + (column + 0.5) / columns * place.Width, place.MinY + (row + 0.5) / rows * place.Height);
                if (here.Exists(r => r.Contains(point))) hits++;
            }
        return hits / (double)(columns * rows);
    }

    static bool Cross(Point a, Point b, Point c, Point d)
    {
        static double Turn(Point p, Point q, Point r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return Turn(a, b, c) * Turn(a, b, d) < 0 && Turn(c, d, a) * Turn(c, d, b) < 0;
    }

    // A drag

    /// <summary>
    /// An arrow drawn by hand from <paramref name="start"/> to <paramref name="end"/>, tidied: it stops at the edge
    /// of a small thing it was let go on, meets the middle of a side it nearly met, and is made level or
    /// upright when it nearly was. The hand decides everything else.
    /// </summary>
    public Marker Drawn(Point start, Point end, Rect? on)
    {
        double tipX = end.X, tipY = end.Y;
        double dx = end.X - start.X, dy = end.Y - start.Y;
        bool level = Math.Abs(dy) <= Math.Abs(dx) * 0.09, upright = Math.Abs(dx) <= Math.Abs(dy) * 0.09;
        if (on is Rect thing && StopsAtEdge(thing))
        {
            var near = thing.Inset(-Gap, -Gap);
            if (near.Contains(end) && !near.Contains(start))
            {
                var tip = Marker.ClippedTail(end, start, near);
                (tipX, tipY) = (tip.X, tip.Y);
                var onSide = tipX <= near.MinX + 0.5 || tipX >= near.MaxX - 0.5;
                if (onSide && Math.Abs(tipY - thing.MidY) <= Math.Max(thing.Height * 0.3, unit * 0.7)) tipY = thing.MidY;
                if (!onSide && Math.Abs(tipX - thing.MidX) <= Math.Max(Math.Min(thing.Width * 0.15, unit * 1.5), unit * 0.5)) tipX = thing.MidX;
            }
        }
        var tail = new Point(upright ? tipX : start.X, level ? tipY : start.Y);
        return Marker.Pointing(new Point(tipX, tipY), size, tail, shortest: unit * 4);
    }
}
