namespace Snapario.Core;

/// <summary>What a press on a mark takes hold of. The corner's side is only read for <see cref="Parts.Corner"/>.</summary>
public readonly record struct MarkerGrip(MarkerGrip.Parts Part, bool Right = false, bool Bottom = false)
{
    public enum Parts { Whole, Tip, Tail, Corner }

    public static readonly MarkerGrip Whole = new(Parts.Whole), Tip = new(Parts.Tip), Tail = new(Parts.Tail);

    public static MarkerGrip Corner(bool right, bool bottom) => new(Parts.Corner, right, bottom);

    /// <summary>
    /// What a press at <paramref name="point"/>, on this mark's line, takes hold of: an arrow by either end or
    /// by its middle, a box by a corner or an edge. Null inside a highlight, where a new mark can start.
    /// </summary>
    public static MarkerGrip? At(Point point, Marker marker, Size size, double reach)
    {
        if (marker.ArrowTail?.ScaledTo(size) is Point tail)
        {
            var tip = marker.Tip.ScaledTo(size);
            var hold = Math.Max(reach, tip.DistanceTo(tail) * 0.25);
            if (point.DistanceTo(tip) <= hold) return Tip;
            return point.DistanceTo(tail) <= hold ? Tail : Whole;
        }
        if (!marker.IsBox || marker.Box?.ScaledTo(size) is not Rect box) return Whole;
        foreach (var right in new[] { false, true })
            foreach (var bottom in new[] { false, true })
                if (Math.Abs(point.X - (right ? box.MaxX : box.MinX)) <= reach && Math.Abs(point.Y - (bottom ? box.MaxY : box.MinY)) <= reach)
                    return Corner(right, bottom);
        return box.Inset(reach, reach).Contains(point) ? null : Whole;
    }

    /// <summary>The mark after what was gripped went from <paramref name="start"/> to <paramref name="end"/>, kept on the picture.</summary>
    public Marker Dragged(Marker marker, Point start, Point end, Size size)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        Point Kept(double x, double y) => new(Math.Min(Math.Max(x, 0), size.Width), Math.Min(Math.Max(y, 0), size.Height));
        switch (Part)
        {
            case Parts.Tip:
                var tip = Kept(marker.X * size.Width + dx, marker.Y * size.Height + dy).SharesOf(size);
                (marker.X, marker.Y) = (tip.X, tip.Y);
                break;
            case Parts.Tail:
                if (marker.ArrowTail is Point tail) marker.ArrowTail = Kept(tail.X * size.Width + dx, tail.Y * size.Height + dy).SharesOf(size);
                break;
            case Parts.Corner:
                if (marker.Box?.ScaledTo(size) is not Rect box) break;
                var corner = Kept((Right ? box.MaxX : box.MinX) + dx, (Bottom ? box.MaxY : box.MinY) + dy);
                var drawn = Rect.FromCorners(new Point(Right ? box.MinX : box.MaxX, Bottom ? box.MinY : box.MaxY), corner);
                if (drawn.Width < 8 || drawn.Height < 8) break;
                var share = drawn.SharesOf(size);
                (marker.X, marker.Y, marker.Width, marker.Height) = (share.X, share.Y, share.Width, share.Height);
                break;
            default:
                var around = marker.Box ?? (marker.ArrowTail is Point end2 ? Rect.FromCorners(marker.Tip, end2) : new Rect(marker.Tip, Size.Zero));
                dx = Math.Min(Math.Max(dx / size.Width, -around.MinX), 1 - around.MaxX);
                dy = Math.Min(Math.Max(dy / size.Height, -around.MinY), 1 - around.MaxY);
                (marker.X, marker.Y) = (marker.X + dx, marker.Y + dy);
                if (marker.ArrowTail is Point end1) marker.ArrowTail = end1.Offset(dx, dy);
                break;
        }
        return marker;
    }
}
