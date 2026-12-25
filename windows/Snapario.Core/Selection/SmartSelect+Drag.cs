namespace Snapario.Core;

/// <summary>Where a drag was meant to go.</summary>
public static partial class SmartSelect
{
    /// <summary>What a drag was meant to take.</summary>
    public record struct Crop(Rect Rect)
    {
        /// <summary>What it holds, when that has the same room on facing sides, and all round where it can.</summary>
        public Rect? Held { get; set; }
        /// <summary>Where a drag that has only begun could end to fit what it started beside.</summary>
        public Point? Suggestion { get; set; }
    }

    /// <summary>An edge this far from a clean place still meant it.</summary>
    const double Tolerance = 6;
    /// <summary>How far an edge may go to leave the same room on every side.</summary>
    const double FitReach = 20;

    static readonly Side[] AllSides = [Side.Left, Side.Right, Side.Top, Side.Bottom];

    /// <summary>
    /// One set of detected boxes at one size. Separating lines from paragraphs takes a pass over
    /// their neighbours. Do it once, on the first drag.
    /// </summary>
    public sealed class Targets(IReadOnlyList<ScreenBox> boxes)
    {
        public IReadOnlyList<ScreenBox> Boxes { get; } = boxes;
        List<ScreenBox>? lines;
        internal List<ScreenBox> Lines => lines ??= Pieces(Boxes);
    }

    public static Crop CropFor(Point anchor, Point point, IReadOnlyList<ScreenBox> boxes, Rect? window, Rect? bounds = null) =>
        CropFor(anchor, point, new Targets(boxes), window, bounds);

    /// <summary>
    /// What the two corners of a drag were meant to span. Where it holds whole things, they get
    /// the same room on every side, by how far from them the button went down. Otherwise each
    /// side catches on the edge of the window or of a thing near it, and never runs through a
    /// word or a line of text when a clean place is close by.
    /// </summary>
    public static Crop CropFor(Point anchor, Point point, Targets targets, Rect? window, Rect? bounds = null)
    {
        var raw = Rect.FromCorners(anchor, point);
        var boxes = targets.Lines;
        double side(Side edge)
        {
            var wanted = edge.Of(raw);
            int cuts(double at) => CutCount(at, edge, raw, boxes);
            // The window first: a few points past it, or short of it, was meant for its edge.
            if (window is Rect frame)
            {
                var past = (wanted - edge.Of(frame)) * edge.Outward;
                if (past >= -10 && past <= 24) return edge.Of(frame);
            }
            // A side that has run into writing takes it in, unless it barely grazed it.
            var crossed = cuts(wanted);
            double? near = null;
            foreach (var box in boxes)
            {
                if (!edge.CrossOverlaps(box.Rect, raw, 24)) continue;
                // A surface is caught on its edge; writing with room to breathe.
                var room = box.IsDetail ? Air : 0;
                for (var end = 0; end < 2; end++)
                {
                    var found = end == 0 ? edge.Near(box.Rect) - room : edge.Far(box.Rect) + room;
                    var moved = found - wanted;
                    if (!(found != near && Math.Abs(moved) <= (near is double n ? Math.Abs(n - wanted) : Tolerance)
                        && (crossed == 0 || moved * edge.Outward > 0 || Math.Abs(moved) <= 3)
                        && cuts(found) == 0
                        // An edge in line with writing would touch its letters.
                        && !boxes.Any(b => b.IsDetail && Math.Abs(edge.Of(b.Rect) - found) < 3 && edge.CrossOverlaps(b.Rect, raw, -3)))) continue;
                    near = found;
                }
            }
            if (near is double result) return result;
            return crossed > 0 ? Clear(wanted, crossed, edge, raw, boxes) : wanted;
        }
        var ends = AllSides.Select(side).ToList();
        Rect? limit = bounds is Rect outer ? (window?.Intersection(outer) ?? outer) : window;
        Rect? begun = limit is Rect reach ? Suggestion(anchor, point, boxes, reach) : null;
        Side[] moving = [point.X >= anchor.X ? Side.Right : Side.Left, point.Y >= anchor.Y ? Side.Bottom : Side.Top];
        var crop = new Crop(raw);
        // What is held already, and then what the drag started beside and is on its way round.
        foreach (var candidate in new[] { Whole(raw, boxes), begun ?? Rect.Null })
        {
            if (candidate.IsNull || crop.Held != null) continue;
            var held = candidate;
            double gap(Side s) => (s.Of(raw) - s.Of(held)) * s.Outward;
            // A press inside its edge asked for no room.
            var press = moving.Select(s => Math.Max(0, gap(s.Opposite))).ToArray();
            var solid = boxes.Any(x => !x.IsDetail && x.Rect.IsClose(held, 2));
            var rooms = AllSides.Select(s => RoomBeside(s, held, raw, moving.Contains(s), boxes, limit)).ToArray();
            // Well inside it all round, and through nothing in it: the drag was after a part.
            bool isPart(Side[] sides) =>
                sides.Sum(gap) < -8 * sides.Length
                    && !sides.Any(s => CutCount(s.Of(raw), s, raw, boxes) > 0);
            // Where these sides go to leave the same room, or null where one of them cannot.
            double[]? fit(Side[] sides, double spare, bool anywhere = false)
            {
                var kept = sides.Select(s => rooms[s.Index]).OfType<double>().ToArray();
                if (!(kept.Length == sides.Length && (anywhere || !isPart(sides)))) return null;
                var wanted = spare <= Tolerance ? solid ? 0 : Air : spare.Rounded();
                var margin = Math.Max(solid ? 0 : 2, Math.Min(wanted, kept.Length > 0 ? kept.Min() : wanted));
                var at = sides.Select(s => s.Of(held) + margin * s.Outward).ToArray();
                return anywhere || sides.Zip(at, (s, v) => Math.Abs(s.Of(raw) - v) <= FitReach).All(ok => ok) ? at : null;
            }
            // A press much further off one way than the other was meant, so it keeps both.
            double? round = Math.Abs(press[0] - press[1]) <= FitReach ? (press[0] + press[1]) / 2 : null;
            var across = fit([Side.Left, Side.Right], press[0]);
            var down = fit([Side.Top, Side.Bottom], press[1]);
            if (round is double equal && fit(AllSides, equal) is { } all)
            {
                ends = all.ToList();
                crop.Held = held;
            }
            else if (across != null && down != null)
            {
                ends = [.. across, .. down];
                if (round == null || Math.Abs(Side.Left.Of(held) - across[0] - (Side.Top.Of(held) - down[0])) <= Tolerance) crop.Held = held;
            }
            else if (begun != held)
            {
                if (across != null) { ends[0] = across[0]; ends[1] = across[1]; }
                if (down != null) { ends[2] = down[0]; ends[3] = down[1]; }
            }
            else if (fit([moving[0]], round ?? press[0], anywhere: true) is { Length: > 0 } xs
                && fit([moving[1]], round ?? press[1], anywhere: true) is { Length: > 0 } ys)
            {
                crop.Suggestion = new Point(xs[0], ys[0]);
            }
        }
        crop.Rect = new Rect(ends[0], ends[2], ends[1] - ends[0], ends[3] - ends[2]);
        return crop;
    }

    /// <summary>
    /// Whether a moving hand is close enough to a clean fit to catch on it. Once caught it
    /// takes a little more to come loose, so the frame does not flicker between the two.
    /// </summary>
    public static bool Catches(Crop crop, Point at, bool caught)
    {
        var reach = caught ? 14.0 : 10.0;
        return crop.Held != null && Math.Min(Math.Abs(crop.Rect.MinX - at.X), Math.Abs(crop.Rect.MaxX - at.X)) <= reach
            && Math.Min(Math.Abs(crop.Rect.MinY - at.Y), Math.Abs(crop.Rect.MaxY - at.Y)) <= reach;
    }

    /// <summary>How fast the hand goes. A fast hand is on its way past things. Times are in seconds.</summary>
    public struct Pace(Point at, double time)
    {
        double speed = 0;
        (Point Point, double At) last = (at, time);

        public readonly bool IsSlow => speed < 600;

        public void Move(Point point, double time)
        {
            var passed = time - last.At;
            if (!(passed > 0)) return;
            speed = (speed + point.DistanceTo(last.Point) / passed) / 2;
            last = (point, time);
        }
    }

    /// <summary>
    /// A box being drawn round something on a picture. It is under the hand while that moves, and
    /// goes to the clean fit once the hand slows down on it, rests or lets go. Times are in seconds.
    /// </summary>
    public struct BoxDrag(Point press, double time)
    {
        public Point Press { get; } = press;
        public Rect Rect { get; private set; } = new(press, Size.Zero);
        /// <summary>What the box has caught on.</summary>
        public Rect? Held { get; private set; }
        Pace pace = new(press, time);
        Point? rested;

        public void Move(Point point, double time, Targets targets, Rect window, bool snapping)
        {
            pace.Move(point, time);
            if (rested is Point still && point.DistanceTo(still) > 3) rested = null;
            if (snapping)
            {
                var crop = CropFor(Press, point, targets, window);
                if (rested != null || (Held != null || pace.IsSlow) && Catches(crop, point, Held != null))
                {
                    (Rect, Held) = (crop.Rect.Intersection(window), crop.Held);
                    return;
                }
            }
            (Rect, Held) = (Rect.FromCorners(Press, point).Intersection(window), null);
        }

        /// <summary>The hand has stopped, or let go: the box shows what is taken.</summary>
        public void Rest(Point point, Targets targets, Rect window, bool snapping)
        {
            rested = point;
            if (!snapping) return;
            var crop = CropFor(Press, point, targets, window);
            (Rect, Held) = (crop.Rect.Intersection(window), crop.Held);
        }
    }

    /// <summary>
    /// Everything with an edge and each line of writing. A block of lines is left out, since a
    /// side may run between its lines.
    /// </summary>
    internal static List<ScreenBox> Pieces(IReadOnlyList<ScreenBox> boxes)
    {
        var details = boxes.Where(b => b.IsDetail).ToList();
        var pills = boxes.Where(b => b.Kind == ScreenBox.Kinds.Surface && b.Rect.Height >= 18 && b.Rect.Height <= 64).ToList();
        return boxes.Where(box =>
        {
            if (!box.IsDetail) return box.Kind != ScreenBox.Kinds.Group;
            // The words of two pills side by side are no line either.
            var runsOn = pills.Any(pill =>
                pill.Rect.MinY <= box.Rect.MinY + 2 && pill.Rect.MaxY >= box.Rect.MaxY - 2
                    && new[] { pill.Rect.MinX, pill.Rect.MaxX }.Any(x => x > box.Rect.MinX + 3 && x < box.Rect.MaxX - 3));
            return !runsOn && (box.Rect.Height <= SmallText
                || !details.Any(d => d.Rect.Height < box.Rect.Height * 0.6 && box.Rect.Contains(d.Rect)));
        }).ToList();
    }

    /// <summary>All that a drag holds whole, with what it fell just short of.</summary>
    static Rect Whole(Rect raw, List<ScreenBox> boxes) =>
        boxes.Aggregate(Rect.Null, (held, box) =>
        {
            var part = box.Rect.Intersection(raw);
            if (!(part.Width > 0 && part.Height > 0)) return held;
            var over = AllSides.Select(s => Math.Abs(s.Of(box.Rect) - s.Of(part))).Max();
            var most = part.Width >= box.Rect.Width * MostOfALine && part.Height >= box.Rect.Height * MostOfALine;
            return over <= 1 || most && over <= FitReach ? held.Union(box.Rect) : held;
        });

    /// <summary>
    /// How much blank there is beside what is held before the next thing, or the edge of what
    /// both lie on. Null when something is cut by that side, so no margin there would be clean.
    /// </summary>
    static double? RoomBeside(Side edge, Rect held, Rect raw, bool moving, List<ScreenBox> boxes, Rect? limit)
    {
        var gap = (edge.Of(raw) - edge.Of(held)) * edge.Outward;
        var room = limit is Rect inLimit ? Math.Max(0, (edge.Of(inLimit) - edge.Of(held)) * edge.Outward) : double.PositiveInfinity;
        var inner = held.Inset(-2, -2);
        foreach (var box in boxes)
        {
            if (inner.Contains(box.Rect)) continue;
            var end = (edge.Of(box.Rect) - edge.Of(held)) * edge.Outward;
            if (box.Rect.Inset(-1, -1).Contains(held))
            {
                // Its border lies inside the drag, which took in some of what is round it.
                if (gap > end + (moving ? 8 : 4)) return null;
                room = Math.Min(room, Math.Max(0, end - 1));
            }
            else if (edge.CrossOverlaps(box.Rect, held, -1))
            {
                var start = (edge.Opposite.Of(box.Rect) - edge.Of(held)) * edge.Outward;
                // A strip that starts right where the thing ends is the blank beside it, or the
                // next cell of a table. What lies in it is looked at by itself.
                if (Math.Abs(start) <= 2 && box.Kind == ScreenBox.Kinds.Surface) continue;
                if (start >= -4) room = Math.Min(room, Math.Max(0, start - 1));
                else if (end > 2) return null;
            }
        }
        return room;
    }

    /// <summary>
    /// Mirror the press across an item only when it starts close to a corner
    /// and the drag runs towards it. Never stretch the selection to this hint.
    /// </summary>
    static Rect? Suggestion(Point anchor, Point point, List<ScreenBox> boxes, Rect limit)
    {
        double dx = point.X > anchor.X ? 1 : -1;
        double dy = point.Y > anchor.Y ? 1 : -1;
        if (!(Math.Abs(point.X - anchor.X) >= 4 && Math.Abs(point.Y - anchor.Y) >= 4)) return null;
        ScreenBox? best = null;
        var distance = double.PositiveInfinity;
        foreach (var box in boxes)
        {
            var r = box.Rect;
            if (!(r.Width >= 48 && r.Height >= 24)) continue;
            var x = dx * (r.MidX - anchor.X) - r.Width / 2;
            var y = dy * (r.MidY - anchor.Y) - r.Height / 2;
            if (!(x >= 4 && x <= 32 && y >= 4 && y <= 32 && x + y < distance && limit.Contains(r.Inset(-x, -y)))) continue;
            best = box;
            distance = x + y;
        }
        if (best is not ScreenBox chosen) return null;
        var target = chosen.Rect;
        // Grow past a picture to include the caption as a unit, never the next thumbnail.
        if (chosen.Kind == ScreenBox.Kinds.Picture && dy > 0)
        {
            var caption = boxes.Where(b =>
            {
                var r = b.Rect;
                return r.MinY >= target.MaxY && r.MaxY <= target.MaxY + Math.Min(120, target.Height / 2)
                    && r.MinX >= target.MinX && r.MaxX <= target.MaxX
                    && (b.IsDetail || (b.Kind == ScreenBox.Kinds.Picture && r.Width <= 48));
            }).OrderBy(b => b.Rect.MinY).ToList();
            var mirroredBottom = 2 * target.MidY - anchor.Y;
            if (point.Y >= target.MaxY || (caption.Count > 0 && caption[0].Rect.MinY < mirroredBottom))
            {
                foreach (var box in caption)
                {
                    if (box.Rect.MinY - target.MaxY > 18) break;
                    target = target.Union(box.Rect);
                }
            }
        }
        var corner = new Point(2 * target.MidX - anchor.X, 2 * target.MidY - anchor.Y);
        if (!((point.X - corner.X) * dx <= 18 && (point.Y - corner.Y) * dy <= 18
            && limit.Contains(Rect.FromCorners(anchor, corner)))) return null;
        return target;
    }

    /// <summary>One of the four sides of a box, in the order the ends are kept: left, right, top, bottom.</summary>
    readonly record struct Side(int Index)
    {
        public static readonly Side Left = new(0), Right = new(1), Top = new(2), Bottom = new(3);

        public Side Opposite => Index switch { 0 => Right, 1 => Left, 2 => Bottom, _ => Top };

        public bool IsVertical => Index < 2;

        /// <summary>The way that makes the area larger.</summary>
        public double Outward => Index == 0 || Index == 2 ? -1 : 1;

        public double Of(Rect rect) => Index switch { 0 => rect.MinX, 1 => rect.MaxX, 2 => rect.MinY, _ => rect.MaxY };

        /// <summary>A box's start and end along the way this side moves.</summary>
        public double Near(Rect box) => IsVertical ? box.MinX : box.MinY;
        public double Far(Rect box) => IsVertical ? box.MaxX : box.MaxY;

        public bool CrossOverlaps(Rect box, Rect area, double reach) =>
            IsVertical
                ? box.MaxY >= area.MinY - reach && box.MinY <= area.MaxY + reach
                : box.MaxX >= area.MinX - reach && box.MinX <= area.MaxX + reach;
    }

    /// <summary>The tallest line of ordinary text. Anything taller is a heading or a block of lines.</summary>
    const double SmallText = 28;

    /// <summary>Something so small that half of it is no use: a word or a button across, a line down.</summary>
    static bool IsSmall(ScreenBox box, Side edge) =>
        box.Rect.Height <= (box.IsDetail ? 72 : 64) && (!edge.IsVertical || box.Rect.Width <= Math.Max(160, box.Rect.Height * 7));

    /// <summary>How many words, lines or buttons a side at <paramref name="at"/> would run through.</summary>
    static int CutCount(double at, Side edge, Rect area, List<ScreenBox> boxes) =>
        boxes.Count(b => IsSmall(b, edge) && edge.CrossOverlaps(b.Rect, area, -3)
            && at > edge.Near(b.Rect) + 1 && at < edge.Far(b.Rect) - 1);

    /// <summary>With this much of the longest line already held, the rest of it was meant too.</summary>
    const double MostOfALine = 0.6;

    /// <summary>
    /// The nearest place outward that runs through the least writing. Where lines leave no
    /// such place near, a side most of the way along them goes to their end.
    /// </summary>
    static double Clear(double wanted, int crossing, Side edge, Rect area, List<ScreenBox> boxes)
    {
        var best = (At: wanted, Cuts: crossing);
        var ends = boxes
            .Where(b => IsSmall(b, edge) && edge.CrossOverlaps(b.Rect, area, -3))
            .Select(b => (edge.Outward > 0 ? edge.Far(b.Rect) : edge.Near(b.Rect)) + Air * edge.Outward)
            .Where(v => (v - wanted) * edge.Outward > 0 && Math.Abs(v - wanted) <= 60)
            .OrderBy(v => Math.Abs(v - wanted))
            .ToList();
        // Aligned lines have the same end. Count cuts there only once.
        double? previous = null;
        foreach (var end in ends)
        {
            if (!(best.Cuts > 0)) break;
            if (end == previous) continue;
            previous = end;
            var cuts = CutCount(end, edge, area, boxes);
            if (cuts < best.Cuts) best = (end, cuts);
        }
        // Only along a line: down a page there is always a next line to take.
        if (!(best.Cuts > 0 && edge.IsVertical)) return best.At;
        var crossed = boxes.Where(b =>
            b.IsDetail && b.Rect.Height <= 28 && edge.CrossOverlaps(b.Rect, area, -3)
                && wanted > b.Rect.MinX && wanted < b.Rect.MaxX).Select(b => b.Rect).ToList();
        if (crossed.FirstMax((a, b) => (edge.Of(a) - edge.Of(b)) * edge.Outward < 0) is not Rect line) return best.At;
        var finish = edge.Of(line) + Air * edge.Outward;
        var start = edge == Side.Left ? Math.Min(area.MaxX, line.MaxX) : Math.Max(area.MinX, line.MinX);
        return (wanted - start) / (finish - start) >= MostOfALine ? finish : best.At;
    }
}
