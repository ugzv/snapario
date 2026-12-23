namespace Snapario.Core;

// Points, sizes and boxes that behave like CoreGraphics' CGPoint, CGSize and CGRect, so the
// rules ported from the Mac app give the same answers. Counted from the top left unless a
// comment says otherwise.

public readonly record struct Point(double X, double Y)
{
    public static readonly Point Zero = new(0, 0);

    /// <summary>A point in shares of a picture that is this large.</summary>
    public Point ScaledTo(Size size) => new(X * size.Width, Y * size.Height);

    /// <summary>The way back from <see cref="ScaledTo"/>.</summary>
    public Point SharesOf(Size size) => new(X / size.Width, Y / size.Height);

    public Point Offset(double dx, double dy) => new(X + dx, Y + dy);

    public double DistanceTo(Point other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}

public readonly record struct Size(double Width, double Height)
{
    public static readonly Size Zero = new(0, 0);
}

/// <summary>
/// A box with CGRect's rules: a negative size is turned round, a box made from two that don't
/// meet is <see cref="Null"/>, two that only touch don't intersect, and a point on the far edge
/// is outside.
/// </summary>
public readonly record struct Rect
{
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }

    public Rect(double x, double y, double width, double height)
    {
        if (width < 0) { x += width; width = -width; }
        if (height < 0) { y += height; height = -height; }
        (X, Y, Width, Height) = (x, y, width, height);
    }

    public Rect(Point origin, Size size) : this(origin.X, origin.Y, size.Width, size.Height) { }

    /// <summary>The box with these two points as opposite corners.</summary>
    public static Rect FromCorners(Point start, Point end) =>
        new(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));

    public static readonly Rect Zero = new(0, 0, 0, 0);
    /// <summary>What two boxes that don't meet have in common.</summary>
    public static readonly Rect Null = new(double.PositiveInfinity, double.PositiveInfinity, 0, 0);

    public bool IsNull => double.IsPositiveInfinity(X) || double.IsPositiveInfinity(Y);
    public bool IsEmpty => IsNull || Width == 0 || Height == 0;
    public bool IsInfinite => double.IsInfinity(Width) || double.IsInfinity(Height);

    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;
    public Point Origin => new(X, Y);
    public Size Size => new(Width, Height);
    public Point Center => new(MidX, MidY);
    public double Area => IsNull ? 0 : Width * Height;

    public Rect WithX(double x) => new(x, Y, Width, Height);
    public Rect WithY(double y) => new(X, y, Width, Height);
    public Rect WithWidth(double width) => new(X, Y, width, Height);
    public Rect WithHeight(double height) => new(X, Y, Width, height);

    public Rect Offset(double dx, double dy) => IsNull ? this : new(X + dx, Y + dy, Width, Height);

    /// <summary>Smaller by dx on the left and right and dy on top and bottom; Null when nothing is left.</summary>
    public Rect Inset(double dx, double dy)
    {
        if (IsNull) return this;
        var width = Width - 2 * dx;
        var height = Height - 2 * dy;
        return width < 0 || height < 0 ? Null : new(X + dx, Y + dy, width, height);
    }

    public Rect Inset(double d) => Inset(d, d);

    /// <summary>What the two have in common: a box of no width when they only touch, Null when they don't meet.</summary>
    public Rect Intersection(Rect other)
    {
        if (IsNull || other.IsNull) return Null;
        var minX = Math.Max(MinX, other.MinX);
        var minY = Math.Max(MinY, other.MinY);
        var maxX = Math.Min(MaxX, other.MaxX);
        var maxY = Math.Min(MaxY, other.MaxY);
        return maxX < minX || maxY < minY ? Null : new(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>True when they overlap. Boxes that only touch don't; a box of no size inside one does.</summary>
    public bool Intersects(Rect other)
    {
        if (IsNull || other.IsNull) return false;
        // A side of no length counts as a sliver past its start, as CoreGraphics has it.
        static bool Before(double start, double lo, double hi) => hi > lo ? start < hi : start <= hi;
        return Before(MinX, other.MinX, other.MaxX) && Before(other.MinX, MinX, MaxX)
            && Before(MinY, other.MinY, other.MaxY) && Before(other.MinY, MinY, MaxY);
    }

    /// <summary>The smallest box round both. Null boxes are left out; boxes of no size are not.</summary>
    public Rect Union(Rect other)
    {
        if (IsNull) return other;
        if (other.IsNull) return this;
        var minX = Math.Min(MinX, other.MinX);
        var minY = Math.Min(MinY, other.MinY);
        return new(minX, minY, Math.Max(MaxX, other.MaxX) - minX, Math.Max(MaxY, other.MaxY) - minY);
    }

    /// <summary>True when the point is inside; the far edges are outside.</summary>
    public bool Contains(Point point) =>
        !IsNull && point.X >= MinX && point.X < MaxX && point.Y >= MinY && point.Y < MaxY;

    /// <summary>True when the other box fits inside, edges included.</summary>
    public bool Contains(Rect other) => !IsNull && !other.IsNull
        && other.MinX >= MinX && other.MaxX <= MaxX && other.MinY >= MinY && other.MaxY <= MaxY;

    /// <summary>The smallest box of whole numbers round this one.</summary>
    public Rect Integral()
    {
        if (IsNull) return this;
        var minX = Math.Floor(MinX);
        var minY = Math.Floor(MinY);
        return new(minX, minY, Math.Ceiling(MaxX) - minX, Math.Ceiling(MaxY) - minY);
    }

    /// <summary>A rect in shares of a picture that is this large.</summary>
    public Rect ScaledTo(Size size) => new(MinX * size.Width, MinY * size.Height, Width * size.Width, Height * size.Height);

    /// <summary>The way back from <see cref="ScaledTo"/>.</summary>
    public Rect SharesOf(Size size) => new(MinX / size.Width, MinY / size.Height, Width / size.Width, Height / size.Height);

    /// <summary>Shares counted from the bottom left turned into shares from the top left, and back.</summary>
    public Rect UpsideDown => new(MinX, 1 - MaxY, Width, Height);

    /// <summary>True when every side of one is near the same side of the other.</summary>
    public bool IsClose(Rect other, double within) =>
        Math.Abs(MinX - other.MinX) <= within && Math.Abs(MinY - other.MinY) <= within
        && Math.Abs(MaxX - other.MaxX) <= within && Math.Abs(MaxY - other.MaxY) <= within;

    public override string ToString() => $"({X}, {Y}, {Width}, {Height})";
}

/// <summary>Swift's rounding, which C# does differently by default.</summary>
public static class Numbers
{
    /// <summary>Swift's <c>rounded()</c>: halves go away from zero (2.5 → 3, -2.5 → -3).</summary>
    public static double Rounded(this double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    public static double Clamp01(this double value) => Math.Min(1, Math.Max(0, value));
}
