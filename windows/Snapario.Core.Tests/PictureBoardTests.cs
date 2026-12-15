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
        // The ten by ten block and the extra strip below the shorter picture, which is see-through there.
        Assert.Equal((100, 140), (result.Image.Width, result.Image.Height));
        Assert.Equal(100 + 100 * 40, result.Changes);
        var slider = PictureBoard.Compare(before, after, showChanges: false)!;
        Assert.Equal((100, 140), (slider.Image.Width, slider.Image.Height));
        Assert.Equal((100, 140), (slider.Before!.Width, slider.Before.Height));
        Assert.Null(slider.Changes);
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
        Assert.Null(PictureBoard.Render(new PictureBoard.Request([one, waiting], PictureBoard.Modes.Row, 10, PictureBoard.Papers.Light)));

        var plan = PicturePlan.Create([new Size(100, 50), new Size(60, 80)], PicturePlan.Styles.Row, 10)!.Value;
        var row = PictureBoard.Render(new PictureBoard.Request([one, two], PictureBoard.Modes.Row, 10, PictureBoard.Papers.Light))!.Image;
        Assert.Equal((int)plan.Size.Width, row.Width);
        Assert.Equal((int)plan.Size.Height, row.Height);
        // Each lies in its own place on the paper, from the top left.
        var first = plan.Frames[0];
        Assert.Equal(SKColors.White, Pictures.At(row, (int)first.MidX, (int)first.MidY));
        var second = plan.Frames[1];
        Assert.Equal(SKColors.Black, Pictures.At(row, (int)second.MidX, (int)second.MidY));
        Assert.Equal(0, PictureBoard.Render(new PictureBoard.Request([one, two], PictureBoard.Modes.Column, 10, PictureBoard.Papers.Clear))!.Image.Pixels[3]);
        // Three or more cannot be compared two by two.
        Assert.Null(PictureBoard.Render(new PictureBoard.Request([one, two, one], PictureBoard.Modes.Wipe, 10, PictureBoard.Papers.Light)));
        // A cancelled render makes nothing.
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Null(PictureBoard.Render(new PictureBoard.Request([one, two], PictureBoard.Modes.Grid, 10, PictureBoard.Papers.Dark), cancelled.Token));
    }

    [Fact]
    public void ARequestEqualsAnotherWithTheSamePicturesAndChoices()
    {
        var one = folder.Item(Pictures.Flat(10, 10, SKColors.White), "one");
        var two = folder.Item(Pictures.Flat(10, 10, SKColors.White), "two");
        var a = new PictureBoard.Request([one, two], PictureBoard.Modes.Row, 8, PictureBoard.Papers.Light);
        Assert.Equal(a, new PictureBoard.Request([one, two], PictureBoard.Modes.Row, 8, PictureBoard.Papers.Light));
        Assert.NotEqual(a, a with { Gap = 9 });
        Assert.NotEqual(a, a with { Items = [two, one] });
    }
}
