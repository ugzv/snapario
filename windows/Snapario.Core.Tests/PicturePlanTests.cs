namespace Snapario.Core.Tests;

public class PicturePlanTests
{
    static readonly Size Cell = new(200, 100);

    [Fact]
    public void CompositionFitsMixedShapesWithoutCroppingOrOverlaps()
    {
        var sizes = new[] { new Size(720, 480), new Size(220, 580), new Size(160, 115) };
        foreach (var style in Enum.GetValues<PicturePlan.Styles>())
        {
            var plan = PicturePlan.Create(sizes, style, 12, 900) ?? throw new Xunit.Sdk.XunitException("no plan");
            Assert.Equal(sizes.Length, plan.Frames.Length);
            Assert.True(Math.Max(plan.Size.Width, plan.Size.Height) <= 900);
            for (var i = 0; i < plan.Frames.Length; i++)
            {
                var frame = plan.Frames[i];
                Assert.True(new Rect(Point.Zero, plan.Size).Contains(frame));
                Assert.DoesNotContain(plan.Frames.Take(i), other => other.Intersects(frame));
                Assert.True(Math.Abs(frame.Width / frame.Height - sizes[i].Width / sizes[i].Height) < 0.001);
            }
        }
        Assert.Null(PicturePlan.Create([Cell, Size.Zero], PicturePlan.Styles.Row, 0));
    }

    /// <summary>Failure: a picture centred beside one of an odd height lies between pixels, which blurs its words.</summary>
    [Fact]
    public void CombinedPicturesKeepEveryPixel()
    {
        var sizes = new[] { new Size(721, 480), new Size(220, 581), new Size(160, 115) };
        foreach (var style in Enum.GetValues<PicturePlan.Styles>())
        {
            var plan = PicturePlan.Create(sizes, style, 12)!.Value;
            foreach (var (frame, size) in plan.Frames.Zip(sizes))
            {
                Assert.Equal(size, new Size(frame.Width, frame.Height));
                Assert.True(double.IsInteger(frame.MinX) && double.IsInteger(frame.MinY));
            }
        }
    }

    /// <summary>Failure: noise shows up as a change, removed text does not, or two far apart become one.</summary>
    [Fact]
    public void ChangesAreThePartsThatDiffer()
    {
        const int width = 200, height = 100;
        var before = Enumerable.Repeat((byte)255, width * height * 4).ToArray();
        var after = before.Select((b, i) => i % 4 == 3 ? b : (byte)(b - 10)).ToArray();
        static void Paint(byte[] pixels, int x, int y) => Array.Clear(pixels, (y * width + x) * 4, 3);
        for (var x = 20; x < 30; x++) Paint(before, x, 20);
        for (var x = 150; x < 160; x++) Paint(after, x, 80);
        var made = PicturePlan.Changes(before, after, width)!.Value;
        Assert.Equal(2, made.Parts.Count);
        Assert.Contains(made.Parts, p => p.Contains(new Rect(20, 20, 10, 1)) && p.Width < 30);
        Assert.Contains(made.Parts, p => p.Contains(new Rect(150, 80, 10, 1)) && p.Width < 30);
        // What changed keeps its own look.
        Assert.Equal(0, made.Pixels[(80 * width + 155) * 4]);
        Assert.Empty(PicturePlan.Changes(before, before, width)!.Value.Parts);
        Assert.Null(PicturePlan.Changes(before, [], width));
    }
}
