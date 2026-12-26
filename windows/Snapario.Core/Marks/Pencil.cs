using SkiaSharp;

namespace Snapario.Core;

/// <summary>A line drawn by hand, as the points it went through.</summary>
public static class Pencil
{
    /// <summary>How wide it is drawn, in number radii.</summary>
    public const double Width = 0.3;

    /// <summary>
    /// The clean line or circle a rough one was meant to be, or null when it is neither and
    /// should stay as drawn.
    /// </summary>
    public static Point[]? Tidied(IReadOnlyList<Point> points)
    {
        if (points.Count <= 2) return null;
        Point first = points[0], last = points[^1];
        var bounds = Bounds(points);
        if (Math.Max(bounds.Width, bounds.Height) < 24) return null;
        double across = first.DistanceTo(last), along = 0;
        for (var i = 1; i < points.Count; i++) along += points[i - 1].DistanceTo(points[i]);

        // A line keeps to its course and never turns back.
        if (along <= across * 1.3 && points.All(p => Offset(p, first, last) <= Math.Max(3, across * 0.06)))
        {
            var x = Math.Abs(last.X - first.X) <= across * 0.09 ? first.X : last.X;
            var y = Math.Abs(last.Y - first.Y) <= across * 0.09 ? first.Y : last.Y;
            return [first, new Point(x, y)];
        }

        // A circle ends about where it began, goes round once, and fills as much of its box as one does.
        if (across > along * 0.25 || Math.Min(bounds.Width, bounds.Height) < 12) return null;
        var round = Math.PI * (bounds.Width + bounds.Height) / 2;
        var share = Area(points) / (bounds.Width * bounds.Height);
        return along <= round * 1.4 && share is >= 0.62 and <= 0.9 ? Circle(bounds) : null;
    }

    /// <summary>
    /// The circle a click on a thing leaves round it. An oval has to be larger than what it goes
    /// round, more so sideways. <paramref name="unit"/> is half a number's size.
    /// </summary>
    public static Point[] Circle(Rect round, double unit, Rect picture) =>
        Circle(round.Inset(-unit * 0.5 - round.Width * 0.08, -unit * 0.5).Intersection(picture));

    /// <summary>The dot a click on a bare spot leaves, as a pencil does.</summary>
    public static Point[] Dot(Point at, double unit) => Circle(new Rect(at.X - unit * 0.2, at.Y - unit * 0.2, unit * 0.4, unit * 0.4));

    public static Point[] Circle(Rect box)
    {
        var points = new Point[49];
        for (var step = 0; step < points.Length; step++)
        {
            var angle = step / 48.0 * 2 * Math.PI - Math.PI / 2;
            points[step] = new Point(box.MidX + Math.Cos(angle) * box.Width / 2, box.MidY + Math.Sin(angle) * box.Height / 2);
        }
        return points;
    }

    /// <summary>The same line with only the points that shape it.</summary>
    public static Point[] Simplified(IReadOnlyList<Point> points, double within = 0.25)
    {
        if (points.Count <= 2) return [.. points];
        var keep = new SortedSet<int> { 0, points.Count - 1 };
        var open = new Stack<(int From, int To)>();
        open.Push((0, points.Count - 1));
        while (open.TryPop(out var part))
        {
            var (far, most) = (-1, within);
            for (var i = part.From + 1; i < part.To; i++)
            {
                var off = Offset(points[i], points[part.From], points[part.To]);
                if (off > most) (far, most) = (i, off);
            }
            if (far < 0) continue;
            keep.Add(far);
            open.Push((part.From, far));
            open.Push((far, part.To));
        }
        return [.. keep.Select(i => points[i])];
    }

    /// <summary>A smooth line through the points.</summary>
    public static SKPath Path(IReadOnlyList<Point> points)
    {
        var path = new SKPath();
        if (points.Count == 0) return path;
        path.MoveTo((float)points[0].X, (float)points[0].Y);
        for (var i = 1; i + 1 < points.Count; i++)
        {
            Point point = points[i], next = points[i + 1];
            path.QuadTo((float)point.X, (float)point.Y, (float)((point.X + next.X) / 2), (float)((point.Y + next.Y) / 2));
        }
        path.LineTo((float)points[^1].X, (float)points[^1].Y);
        return path;
    }

    public static Rect Bounds(IReadOnlyList<Point> points)
    {
        if (points.Count == 0) return Rect.Null;
        double minX = points[0].X, minY = points[0].Y, maxX = minX, maxY = minY;
        foreach (var point in points)
        {
            (minX, maxX) = (Math.Min(minX, point.X), Math.Max(maxX, point.X));
            (minY, maxY) = (Math.Min(minY, point.Y), Math.Max(maxY, point.Y));
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>How far a point is from the stretch between two others.</summary>
    internal static double Offset(Point point, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var length = dx * dx + dy * dy;
        if (!(length > 0)) return point.DistanceTo(a);
        var along = Math.Min(Math.Max(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0), 1);
        return double.Hypot(point.X - (a.X + along * dx), point.Y - (a.Y + along * dy));
    }

    static double Area(IReadOnlyList<Point> points)
    {
        var sum = 0.0;
        for (var i = 0; i < points.Count; i++)
        {
            Point a = points[i], b = points[(i + 1) % points.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }
}
