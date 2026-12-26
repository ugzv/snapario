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

    [Fact]
    public void ChangesIgnoreCompressionNoiseButShowRemovedText()
    {
        byte[] before = [70, 80, 90, 255, 0, 0, 0, 255];
        byte[] after = [72, 81, 89, 255, 255, 255, 255, 255];
        var delta = PicturePlan.Changes(before, after) ?? throw new Xunit.Sdk.XunitException("no changes");
        Assert.Equal(1, delta.Count);
        Assert.Equal(delta.Pixels[0], delta.Pixels[1]);
        Assert.True(delta.Pixels[4] > delta.Pixels[5]);
        Assert.Null(PicturePlan.Changes(before, []));
    }
}
