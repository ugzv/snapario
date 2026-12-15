namespace Snapario.Core.Tests;

public class CellsTests
{
    static readonly Size Cell = new(200, 100);

    static CellShape Shape(double width, double height, bool known = true) =>
        new(width / height, known ? new Size(width, height) : null);

    public static TheoryData<string, CellShape, Rect> FrameCases => new()
    {
        // Prevents: a picture stretched out of shape to match its cell.
        { "same shape fills the cell", Shape(800, 400), new Rect(0, 0, 200, 100) },
        // Prevents: a wide strip blown up to the cell's height, which made it blurry.
        { "small strip keeps its true size", Shape(700, 50), new Rect(0, 25, 700, 50) },
        // Prevents: a small picture stretched to fill a big cell.
        { "small picture sits in the middle", Shape(80, 40), new Rect(60, 30, 80, 40) },
        // Prevents: a long page showing its middle and not its top.
        { "tall picture keeps its top", Shape(400, 4000), new Rect(0, 0, 200, 2000) },
        // Prevents: a wide picture showing its middle and not where its lines start.
        { "wide picture keeps its left", Shape(4000, 400), new Rect(0, 0, 1000, 100) },
        // Prevents: a video or document, whose size is not on file, left uncovered or misplaced.
        { "unknown size covers the cell", Shape(16, 9, known: false), new Rect(0, 0, 200, 112.5) },
    };

    [Theory]
    [MemberData(nameof(FrameCases))]
    public void PictureFrame(string name, CellShape shape, Rect expected)
    {
        var frame = Cells.Frame(shape, Cell);
        Assert.True(Math.Abs(frame.MinX - expected.MinX) < 0.01 && Math.Abs(frame.MinY - expected.MinY) < 0.01, name);
        Assert.True(Math.Abs(frame.Width - expected.Width) < 0.01 && Math.Abs(frame.Height - expected.Height) < 0.01, name);
    }

    static readonly double Widest = Cells.AspectLimits.UpperBound;
    static readonly double Narrowest = Cells.AspectLimits.LowerBound;

    /// Each case: the pictures, and the size expected for each cell in a row 240 wide, at most
    /// 120 tall, with gaps of 4.
    public static TheoryData<string, CellShape[], Size[]> RowCases => new()
    {
        // Prevents: a row that does not reach both edges.
        { "two pictures share the width", [Shape(1000, 1000), Shape(1000, 1000)], [new Size(118, 118), new Size(118, 118)] },
        // Prevents: a lone screenshot stopping just short of the row's edge, a lopsided margin.
        { "row just short of the width fills it", [Shape(1800, 1000)], [new Size(240, 120)] },
        // Prevents: filling that margin by stretching a picture past its true size.
        { "filling never passes true size", [Shape(216, 120)], [new Size(216, 120)] },
        // Prevents: one narrow picture growing as tall as the row is wide.
        { "row stops at its tallest", [Shape(1000, 1000)], [new Size(120, 120)] },
        // Prevents: an extreme picture getting a sliver of a cell or a whole row to itself.
        { "extreme shapes stay within limits", [Shape(300, 3000), Shape(1000, 1000)],
            [new Size(Narrowest * 120, 120), new Size(120, 120)] },
        // Prevents: a cell taller than its small picture, which stretched it or left bands.
        { "small picture gets a small row", [Shape(180, 60)], [new Size(180, 60)] },
        // Prevents: a thin strip shown as a narrow cell with the row's width unused.
        { "strip takes the spare width", [Shape(900, 60)], [new Size(240, 60)] },
        // Prevents: a cell too short for the buttons shown on a picture.
        { "tiny picture keeps a usable row", [Shape(40, 10)], [new Size(Cells.MinRowHeight * Widest, Cells.MinRowHeight)] },
        // Prevents: one small picture shrinking the big ones beside it.
        { "big neighbour sets the height", [Shape(40, 20), Shape(1000, 1000)],
            [new Size(236.0 / 3 * 2, 236.0 / 3), new Size(236.0 / 3, 236.0 / 3)] },
    };

    [Theory]
    [MemberData(nameof(RowCases))]
    public void RowCells(string name, CellShape[] shapes, Size[] expected)
    {
        var frames = Cells.Row(shapes, 240, 120, 4);
        Assert.True(frames.Length == expected.Length, name);
        foreach (var (frame, size) in frames.Zip(expected))
            Assert.True(Math.Abs(frame.Width - size.Width) < 0.01 && Math.Abs(frame.Height - size.Height) < 0.01, name);
        // Prevents: cells that overlap or spill out of the row.
        foreach (var (left, right) in frames.Zip(frames.Skip(1)))
            Assert.True(Math.Abs(right.MinX - left.MaxX - 4) < 0.01, name);
        Assert.True((frames.Length == 0 ? 0 : frames[^1].MaxX) <= 240.01, name);
    }

    /// A full first row, and a shorter second row that leaves room on its right. Y grows down.
    static readonly Rect[] Grid =
    [
        new(0, 0, 100, 50), new(105, 0, 95, 50),
        new(0, 55, 80, 40),
    ];

    public static TheoryData<string, Point, int?> PointerCases => new()
    {
        { "on a picture", new Point(150, 20), 1 },
        // Prevents: the whole set lighting up each time the pointer crosses a gap.
        { "gap between pictures", new Point(102, 20), 0 },
        { "gap between rows", new Point(150, 52), 1 },
        // Prevents: the whole set lighting up beside a shorter last row.
        { "room beside a short row", new Point(180, 80), 2 },
        { "margin under the pictures", new Point(40, 104), 2 },
        { "raised edge below the heading", new Point(150, -Grid[1].Height * (Cells.Lift - 1) / 2), 1 },
        // The heading is where the whole set is meant.
        { "above the pictures", new Point(40, -10), null },
    };

    [Theory]
    [MemberData(nameof(PointerCases))]
    public void PointerCell(string name, Point point, int? expected)
    {
        Assert.True(Cells.Cell(point, Grid, yUp: false) == expected, name);
    }

    [Fact]
    public void PointerCellWithYUpTreatsTheTopAsLargestY()
    {
        var flipped = Grid.Select(r => new Rect(r.MinX, 100 - r.MaxY, r.Width, r.Height)).ToArray();
        var gap = flipped[0].MaxY + Cells.HeadingGap;
        Assert.Equal(0, Cells.Cell(new Point(40, gap), flipped, yUp: true));
        Assert.Null(Cells.Cell(new Point(40, 110), flipped, yUp: true));
        Assert.Equal(2, Cells.Cell(new Point(180, 20), flipped, yUp: true));
    }

    public static TheoryData<double, double> PreviewCases
    {
        get
        {
            var data = new TheoryData<double, double>();
            foreach (var aspect in new[] { 0.05, 0.4, 1, 1.6, 2.4, 3.2, 14 })
                foreach (var scale in new[] { 1.0, 2.0 }) data.Add(aspect, scale);
            return data;
        }
    }

    /// Prevents: a preview with too few pixels for the cell it ends up in, the cause of blur.
    [Theory]
    [MemberData(nameof(PreviewCases))]
    public void PreviewCoversItsLargestCell(double aspect, double scale)
    {
        var largest = new Size(264, 132);
        double side = Cells.PixelSide(aspect, largest, scale);
        var pixels = new Size(aspect >= 1 ? side : side * aspect, aspect >= 1 ? side / aspect : side);
        var lone = Cells.Row([new CellShape(aspect)], largest.Width, largest.Height, 0)[0].Size;
        var drawn = Cells.Frame(new CellShape(aspect), lone);
        var capped = side >= Cells.MaxPixelSide;
        Assert.True(capped || pixels.Width >= drawn.Width * Cells.Lift * scale - 1);
        Assert.True(capped || pixels.Height >= drawn.Height * Cells.Lift * scale - 1);
    }

    [Theory(DisplayName = "Every row of a set gets a picture, and the rows come out about equally wide")]
    [InlineData(new double[] { 1, 1, 1, 1 }, 2, new[] { 2, 2 })]
    [InlineData(new double[] { 2, 1, 1 }, 2, new[] { 1, 2 })]
    // The wide one takes more than its share, but the last row is never left empty.
    [InlineData(new double[] { 1, 1, 2.4 }, 3, new[] { 1, 1, 1 })]
    [InlineData(new double[] { 1, 1 }, 5, new[] { 1, 1 })]
    [InlineData(new double[0], 2, new[] { 0 })]
    public void RowsOfASet(double[] aspects, int rows, int[] expected)
    {
        Assert.Equal(expected, Cells.RowCounts(aspects.Select(a => new CellShape(a)).ToArray(), rows));
    }
}
