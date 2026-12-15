namespace Snapario.Core.Tests;

/// The ported rules lean on CoreGraphics' edge cases. These values were read from CGRect on a Mac.
public class GeometryTests
{
    static readonly Rect A = new(0, 0, 10, 10);

    [Fact]
    public void TouchingBoxesMeetInALineButDoNotIntersect()
    {
        var b = new Rect(10, 0, 10, 10);
        Assert.Equal(new Rect(10, 0, 0, 10), A.Intersection(b));
        Assert.False(A.Intersects(b));
        Assert.True(A.Intersection(new Rect(20, 20, 5, 5)).IsNull);
    }

    [Theory]
    [InlineData(10, 5, 0, 0, false)]
    [InlineData(0, 5, 0, 0, true)]
    [InlineData(5, 0, 0, 10, true)]
    [InlineData(5, 10, 2, 0, false)]
    [InlineData(5, 9, 2, 0, true)]
    [InlineData(5, 5, 0, 0, true)]
    [InlineData(0, 10, 5, 5, false)]
    public void BoxesOfNoSizeIntersectLikeCoreGraphics(double x, double y, double w, double h, bool expected)
    {
        var r = new Rect(x, y, w, h);
        Assert.Equal(expected, A.Intersects(r));
        Assert.Equal(expected, r.Intersects(A));
    }

    [Fact]
    public void EdgesNullsAndRounding()
    {
        Assert.False(A.Contains(new Point(10, 5)));
        Assert.True(A.Contains(new Point(0, 0)));
        Assert.Equal(A, Rect.Null.Union(A));
        Assert.Equal(new Rect(0, 0, 30, 30), A.Union(new Rect(30, 30, 0, 0)));
        Assert.True(A.Inset(6, 6).IsNull);
        Assert.Equal(new Rect(5, 5, 0, 0), A.Inset(5, 5));
        Assert.Equal(new Rect(0, 0, 4, 5), new Rect(0.5, 0.2, 3.2, 3.9).Integral());
        Assert.True(A.Contains(Rect.Zero));
        Assert.Equal(new Rect(5, 5, 5, 5), new Rect(10, 10, -5, -5));
        Assert.Equal(3, 2.5.Rounded());
        Assert.Equal(-3, (-2.5).Rounded());
    }
}
