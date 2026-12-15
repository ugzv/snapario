namespace Snapario.Core;

/// <summary>
/// Where one mark's number and its note sit on a picture. The editor and the finished picture
/// both ask here, so a note stays where it was typed.
/// </summary>
public readonly record struct NoteSpot
{
    /// <summary>
    /// How far off a box's corner its number sits, each way, in number radii: just enough for
    /// the circle to touch the corner and stay out of the box.
    /// </summary>
    public const double NumberOffset = 0.7;
    /// <summary>The pin that marks a bare spot with no number, in number radii.</summary>
    public const double PinRadius = 0.45;

    /// <summary>Where the number goes: on a marked spot, at an arrow's tail, or just off a box's corner.</summary>
    public Point Center { get; }
    public Rect? Box { get; }
    /// <summary>
    /// How far what is drawn at the center reaches: a number, a pin, or nothing when an arrow or
    /// a box stands for itself.
    /// </summary>
    public double Badge { get; }
    readonly Point? tip;
    readonly double gap;
    readonly Size size;

    /// <summary><paramref name="radius"/> is a number's, in the same units as the picture's <paramref name="size"/>.</summary>
    public NoteSpot(Marker marker, Size size, double radius, bool numbered)
    {
        this.size = size;
        gap = radius * 0.35;
        if (marker.Box?.ScaledTo(size) is Rect box)
        {
            // Off the corner, so it never covers what the box is around, but inside the picture.
            var off = radius * NumberOffset;
            Center = new Point(Math.Min(Math.Max(box.MinX - off, radius), size.Width - radius),
                               Math.Min(Math.Max(box.MinY - off, radius), size.Height - radius));
            Box = box;
        }
        else
        {
            Center = marker.Anchor.ScaledTo(size);
            Box = null;
        }
        tip = marker.ArrowTail is null ? null : marker.Tip.ScaledTo(size);
        Badge = numbered ? radius : Box is null && tip is null ? radius * PinRadius : 0;
    }

    /// <summary>
    /// The sides a note can go, best first. An arrow comes out of its note, so the note lies
    /// past the tail, away from the tip. On a box it sits like a tab.
    /// </summary>
    public Marker.Sides[] Sides
    {
        get
        {
            if (tip is not Point tip0)
                return Box is null
                    ? [Marker.Sides.Right, Marker.Sides.Left, Marker.Sides.Below, Marker.Sides.Above]
                    : [Marker.Sides.Above, Marker.Sides.Right, Marker.Sides.Below, Marker.Sides.Left];
            double dx = Center.X - tip0.X, dy = Center.Y - tip0.Y;
            Marker.Sides[] across = dx < 0 ? [Marker.Sides.Left, Marker.Sides.Right] : [Marker.Sides.Right, Marker.Sides.Left];
            Marker.Sides[] along = dy < 0 ? [Marker.Sides.Above, Marker.Sides.Below] : [Marker.Sides.Below, Marker.Sides.Above];
            // Words run sideways, so a note goes beside the tail unless the arrow is close to upright.
            return Math.Abs(dx) * 2 >= Math.Abs(dy)
                ? [across[0], along[0], along[1], across[1]]
                : [along[0], across[0], across[1], along[1]];
        }
    }

    /// <summary>Where a note goes on this side, moved along the picture's edge where it would run off it.</summary>
    public Rect Place(Size bubble, Marker.Sides side, double margin)
    {
        var wanted = Free(bubble, side);
        return new Rect(Math.Min(Math.Max(wanted.MinX, margin), Math.Max(size.Width - bubble.Width - margin, margin)),
                        Math.Min(Math.Max(wanted.MinY, margin), Math.Max(size.Height - bubble.Height - margin, margin)),
                        bubble.Width, bubble.Height);
    }

    /// <summary>Whether a note on this side stays off its own mark once it is moved in from the edge.</summary>
    public bool Fits(Size bubble, Marker.Sides side, double margin)
    {
        var place = Place(bubble, side, margin);
        var around = Math.Max(Badge, gap / 2);
        return !place.Intersects(new Rect(Center.X - around, Center.Y - around, around * 2, around * 2))
            && !(Box is Rect box && place.Intersects(box));
    }

    /// <summary>The best side with room for the note, or the best one when none has.</summary>
    public Marker.Sides SideFor(Size bubble, double margin)
    {
        var sides = Sides;
        foreach (var side in sides)
            if (Fits(bubble, side, margin)) return side;
        return sides[0];
    }

    /// <summary>The side a point is on, for a note that is dragged there.</summary>
    public Marker.Sides SideToward(Point point)
    {
        var around = Box ?? new Rect(Center, Size.Zero);
        var reach = new (Marker.Sides Side, double Reach)[]
        {
            (Marker.Sides.Left, around.MinX - point.X), (Marker.Sides.Right, point.X - around.MaxX),
            (Marker.Sides.Above, around.MinY - point.Y), (Marker.Sides.Below, point.Y - around.MaxY),
        };
        return reach[SwiftSupport.FirstMax(reach, (a, b) => a.Reach < b.Reach)!.Value].Side;
    }

    Rect Free(Size bubble, Marker.Sides side)
    {
        Point origin;
        if (Box is Rect box)
        {
            // Clear of the box's line. Level with a low box, or with the top of a tall one.
            var clear = gap * 1.4;
            var level = box.Height < bubble.Height * 2 ? box.MidY - bubble.Height / 2 : box.MinY;
            origin = side switch
            {
                Marker.Sides.Above => new Point(Badge > 0 ? Center.X + Badge + gap : box.MinX, box.MinY - clear - bubble.Height),
                Marker.Sides.Below => new Point(box.MinX, box.MaxY + clear),
                Marker.Sides.Left => new Point((Badge > 0 ? Center.X - Badge - gap : box.MinX - clear) - bubble.Width,
                                               Badge > 0 ? Center.Y - bubble.Height / 2 : level),
                _ => new Point(box.MaxX + clear, level),
            };
        }
        else
        {
            var reach = Badge + gap;
            origin = side switch
            {
                Marker.Sides.Right => new Point(Center.X + reach, Center.Y - bubble.Height / 2),
                Marker.Sides.Left => new Point(Center.X - reach - bubble.Width, Center.Y - bubble.Height / 2),
                Marker.Sides.Below => new Point(Center.X - bubble.Width / 2, Center.Y + reach),
                _ => new Point(Center.X - bubble.Width / 2, Center.Y - reach - bubble.Height),
            };
        }
        return new Rect(origin, bubble);
    }
}
