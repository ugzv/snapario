namespace Snapario.Core;

/// <summary>What a row needs to know about one picture to give it a cell.</summary>
public readonly record struct CellShape
{
    /// <summary>The picture's width over its height.</summary>
    public double Aspect { get; init; }
    /// <summary>
    /// The picture's size in points when one of its pixels takes one screen pixel. Null when the
    /// size is not known, or the picture has no size of its own, such as a file icon.
    /// </summary>
    public Size? TrueSize { get; init; }

    public CellShape(double aspect, Size? trueSize = null)
    {
        Aspect = aspect;
        TrueSize = trueSize;
    }
}

/// <summary>
/// Where pictures sit on the shelf: the size of each cell in a row, and the part of a
/// picture its cell shows. A picture is never stretched past its true size, since that is
/// what makes it blurry.
/// </summary>
public static class Cells
{
    /// <summary>
    /// Cells keep the picture's own shape within these limits, so a wide screenshot looks
    /// wide without one extreme picture taking a whole row.
    /// </summary>
    public static readonly (double LowerBound, double UpperBound) AspectLimits = (0.6, 2.4);
    /// <summary>A row of small pictures is still this tall, so the buttons on a picture fit.</summary>
    public const double MinRowHeight = 44;
    /// <summary>How much a picture grows under the pointer. Previews are made sharp at this size.</summary>
    public const double Lift = 1.05;
    /// <summary>The gap under the heading belongs to the pictures, which grow into it on hover.</summary>
    public const double HeadingGap = 6;
    /// <summary>No preview is made with more pixels than this on its longer side.</summary>
    public const int MaxPixelSide = 4096;
    /// <summary>The share of a cell's shorter side a file icon takes.</summary>
    const double IconShare = 0.76;
    /// <summary>A row short of the width by no more than this share is stretched to fill it.</summary>
    const double FillShare = 0.15;

    static double Limited(double aspect) => Math.Min(Math.Max(aspect, AspectLimits.LowerBound), AspectLimits.UpperBound);

    /// <summary>
    /// The cells of one row, side by side from x 0. The row fills <paramref name="width"/> at the height
    /// where its pictures add up to it, but is never taller than <paramref name="maxHeight"/>, nor than its
    /// tallest picture at true size. Width left over goes to pictures wider than the limit.
    /// </summary>
    public static Rect[] Row(IReadOnlyList<CellShape> shapes, double width, double maxHeight, double spacing)
    {
        if (shapes.Count == 0 || !(width > 0)) return [];
        var aspects = shapes.Select(s => Limited(s.Aspect)).ToArray();
        var room = width - spacing * (shapes.Count - 1);
        var tallest = shapes.Select(s => s.TrueSize?.Height ?? double.PositiveInfinity).DefaultIfEmpty(double.PositiveInfinity).Max();
        var height = Math.Max(Math.Min(Math.Min(room / aspects.Sum(), maxHeight), Math.Max(tallest, Math.Min(MinRowHeight, maxHeight))), 0);
        var widths = aspects.Select(a => a * height).ToArray();

        // More of a wide picture shows where the row has width to spare.
        var wants = shapes.Select((shape, i) =>
            Math.Max(shape.Aspect * Math.Min(height, shape.TrueSize?.Height ?? height) - widths[i], 0)).ToArray();
        var wanted = wants.Sum();
        var spare = room - widths.Sum();
        if (wanted > 0 && spare > 0)
        {
            for (var index = 0; index < widths.Length; index++) widths[index] += wants[index] * Math.Min(spare / wanted, 1);
        }

        // A narrow margin left on one side reads as a mistake, so such a row is filled at the
        // cost of a sliver off the bottom. No picture grows past its true width.
        var used = widths.Sum();
        if (used > 0 && room > used && room - used <= room * FillShare)
        {
            for (var index = 0; index < widths.Length; index++)
            {
                var widest = Math.Max(widths[index], shapes[index].TrueSize?.Width ?? double.PositiveInfinity);
                widths[index] = Math.Min(widths[index] * room / used, widest);
            }
        }

        double x = 0;
        var cells = new Rect[widths.Length];
        for (var i = 0; i < widths.Length; i++)
        {
            cells[i] = new Rect(x, 0, widths[i], height);
            x += widths[i] + spacing;
        }
        return cells;
    }

    /// <summary>
    /// How many of the pictures, in order, go in each of up to <paramref name="rows"/> rows, split so the rows
    /// come out about equally wide, and so about equally tall.
    /// </summary>
    public static List<int> RowCounts(IReadOnlyList<CellShape> shapes, int rows)
    {
        var aspects = shapes.Select(s => Limited(s.Aspect)).ToArray();
        var rowCount = Math.Max(1, Math.Min(rows, aspects.Length));
        var counts = new List<int>();
        var index = 0;
        var remaining = aspects.Sum();
        for (var row = 0; row < rowCount; row++)
        {
            var rowsLeft = rowCount - row;
            if (rowsLeft == 1)
            {
                counts.Add(aspects.Length - index);
                break;
            }
            var goal = remaining / rowsLeft;
            double sum = 0;
            var first = index;
            // Leave at least one picture for each row still to come.
            while (index < aspects.Length - (rowsLeft - 1))
            {
                var next = aspects[index];
                if (index > first && Math.Abs(sum + next - goal) > Math.Abs(sum - goal)) break;
                sum += next;
                index++;
            }
            counts.Add(index - first);
            remaining -= sum;
        }
        return counts;
    }

    /// <summary>
    /// Gaps and margins belong to the nearest picture. Only the heading (null) targets
    /// the whole set. <paramref name="yUp"/> is true where y grows upward.
    /// </summary>
    public static int? Cell(Point point, IReadOnlyList<Rect> cells, bool yUp)
    {
        if (cells.Count == 0) return null;
        for (var i = 0; i < cells.Count; i++) if (cells[i].Contains(point)) return i;
        var all = cells.Skip(1).Aggregate(cells[0], (sum, cell) => sum.Union(cell));
        var above = yUp ? point.Y - all.MaxY : all.MinY - point.Y;
        if (!(above <= HeadingGap)) return null;
        double Distance(Rect cell) =>
            double.Hypot(Math.Max(Math.Max(cell.MinX - point.X, 0), point.X - cell.MaxX),
                         Math.Max(Math.Max(cell.MinY - point.Y, 0), point.Y - cell.MaxY));
        // Room beside a row goes to that row's pictures, not to a nearer one in the row above.
        var level = Enumerable.Range(0, cells.Count).Where(i => cells[i].MinY <= point.Y && point.Y <= cells[i].MaxY).ToList();
        var candidates = level.Count == 0 ? Enumerable.Range(0, cells.Count).ToList() : level;
        return candidates[SwiftSupport.FirstMin(candidates, (a, b) => Distance(cells[a]) < Distance(cells[b]))!.Value];
    }

    /// <summary>
    /// Where a picture of this shape is drawn in its cell, from the cell's top left. It
    /// covers the cell, and what spills over is cut off at the right or the bottom: the top
    /// left is where a page or a line starts. A picture too small to cover the cell at its
    /// true size sits in the middle at that size.
    /// </summary>
    public static Rect Frame(CellShape shape, Size cell)
    {
        if (!(shape.Aspect > 0 && cell.Width > 0 && cell.Height > 0)) return new Rect(Point.Zero, cell);
        var height = Math.Max(cell.Height, cell.Width / shape.Aspect);
        if (shape.TrueSize?.Height is double trueHeight && trueHeight > 0) height = Math.Min(height, trueHeight);
        var width = height * shape.Aspect;
        return new Rect(Math.Max((cell.Width - width) / 2, 0), Math.Max((cell.Height - height) / 2, 0), width, height);
    }

    /// <summary>Where a file's icon is drawn in its cell: whole, in the middle.</summary>
    public static Rect IconFrame(Size cell)
    {
        var side = Math.Min(cell.Width, cell.Height) * IconShare;
        return new Rect((cell.Width - side) / 2, (cell.Height - side) / 2, side, side);
    }

    /// <summary>
    /// The pixels a preview needs on its longer side to stay sharp in the largest cell the
    /// shelf can give it, on a screen with <paramref name="scale"/> pixels to a point. With no <paramref name="aspect"/>, the
    /// shape is not known yet and the preview must fit a square.
    /// </summary>
    public static int PixelSide(double? aspect, Size largestCell, double scale)
    {
        var side = Math.Max(largestCell.Width, largestCell.Height);
        if (aspect is double a && a > 0)
        {
            var only = Row([new CellShape(a)], largestCell.Width, largestCell.Height, 0)[0].Size;
            var shown = Frame(new CellShape(a), only);
            side = Math.Max(shown.Width, shown.Height);
        }
        return (int)Math.Min(Math.Ceiling(side * Lift * scale), MaxPixelSide);
    }
}

public partial record struct ShelfItem
{
    /// <summary>The picture's size in points on a screen with <paramref name="scale"/> pixels to a point, when known.</summary>
    public readonly Size? TrueSize(double scale)
    {
        if (!(PixelWidth is int w && PixelHeight is int h && w > 0 && h > 0 && scale > 0)) return null;
        return new Size(w / scale, h / scale);
    }
}
