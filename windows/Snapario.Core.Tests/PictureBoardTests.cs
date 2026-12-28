using SkiaSharp;

namespace Snapario.Core.Tests;

public class PictureBoardTests : IDisposable
{
    readonly PictureFolder folder = new();
    public void Dispose() => folder.Dispose();

    [Fact]
    public void ChangesAreCountedOnACommonCanvasFromTheTopLeft()
    {
        var before = Pictures.Flat(100, 100, SKColors.White);
        var after = PixelImage.Draw(100, 140, c =>
        {
            c.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black };
            c.DrawRect(10, 10, 10, 10, paint);
        });
        var result = PictureBoard.Compare(before, after, showChanges: true)!;
        // The block, and the extra strip below the shorter picture, which is see-through there.
        Assert.Equal((100, 140), (result.Image.Width, result.Image.Height));
        Assert.Equal(2, result.Changes);
        var slider = PictureBoard.Compare(before, after, showChanges: false)!;
        Assert.Equal((100, 140), (slider.Image.Width, slider.Image.Height));
        Assert.Equal((100, 140), (slider.Before!.Width, slider.Before.Height));
        Assert.Null(slider.Changes);
    }

    /// <summary>Failure: the copy of the slider holds only one of the two pictures.</summary>
    [Fact]
    public void TheSliderIsCopiedWithOnePictureOnEachSideOfTheLine()
    {
        var made = PictureBoard.Compare(Pictures.Flat(400, 200, SKColors.Red), Pictures.Flat(400, 200, SKColors.Blue), showChanges: false)!;
        var copy = PictureBoard.Split(made, 0.25, 1, "Before", "After")!;
        Assert.Equal(SKColors.Red, Pictures.At(copy, 90, 20));
        Assert.Equal(new SKColor(255, 84, 36), Pictures.At(copy, 100, 20));
        Assert.Equal(SKColors.Blue, Pictures.At(copy, 110, 20));
        // The names lie in the lower corners.
        Assert.NotEqual(SKColors.Red, Pictures.At(copy, 16, 180));
        Assert.NotEqual(SKColors.Blue, Pictures.At(copy, 384, 180));
        Assert.Null(PictureBoard.Split(made with { Before = null }, 0.5, 1, "Before", "After"));
    }

    [Fact]
    public void ALargeComparisonIsBroughtDownToTheLimit()
    {
        var big = Pictures.Flat(6144, 100, SKColors.White);
        var result = PictureBoard.Compare(big, big, showChanges: false)!;
        Assert.Equal(3072, result.Image.Width);
    }

    [Fact]
    public void TwoReadyPicturesAreNeededAndModesOtherThanSliderLaySeveralOut()
    {
        var one = folder.Item(Pictures.Flat(100, 50, SKColors.White), "one");
        var two = folder.Item(Pictures.Flat(60, 80, SKColors.Black), "two");
        Assert.False(PictureBoard.Available([one]));
        Assert.True(PictureBoard.Available([one, two]));
        var waiting = two;
        waiting.AwaitingCheck = true;
        Assert.False(PictureBoard.Available([one, waiting]));
        Assert.Null(PictureBoard.Render(new PictureBoard.Request([one, waiting], PictureBoard.Modes.Row)));

        // Half the room that the background gives around the two, which are 160 by 80 together.
        var gap = (new CaptureFrame(CaptureFrame.Backgrounds.Adaptive).Inset(80) / 2).Rounded();
        var plan = PicturePlan.Create([new Size(100, 50), new Size(60, 80)], PicturePlan.Styles.Row, gap)!.Value;
        var row = PictureBoard.Render(new PictureBoard.Request([one, two], PictureBoard.Modes.Row))!.Image;
        Assert.Equal((int)plan.Size.Width, row.Width);
        Assert.Equal((int)plan.Size.Height, row.Height);
        // Each lies in its own place from the top left, with nothing between them.
        var first = plan.Frames[0];
        Assert.Equal(SKColors.White, Pictures.At(row, (int)first.MidX, (int)first.MidY));
        var second = plan.Frames[1];
        Assert.Equal(SKColors.Black, Pictures.At(row, (int)second.MidX, (int)second.MidY));
        Assert.Equal(0, Pictures.At(row, (int)first.MaxX + 1, (int)first.MidY).Alpha);
        // Three or more cannot be compared two by two.
        Assert.Null(PictureBoard.Render(new PictureBoard.Request([one, two, one], PictureBoard.Modes.Wipe)));
        // A cancelled render makes nothing.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Null(PictureBoard.Render(new PictureBoard.Request([one, two], PictureBoard.Modes.Grid), cancelled.Token));
    }

    [Fact]
    public void ARequestEqualsAnotherWithTheSamePicturesAndChoices()
    {
        var one = folder.Item(Pictures.Flat(10, 10, SKColors.White), "one");
        var two = folder.Item(Pictures.Flat(10, 10, SKColors.White), "two");
        var a = new PictureBoard.Request([one, two], PictureBoard.Modes.Row);
        Assert.Equal(a, new PictureBoard.Request([one, two], PictureBoard.Modes.Row));
        Assert.NotEqual(a, a with { Rounding = 0.1 });
        Assert.NotEqual(a, a with { Items = [two, one] });
    }
}
