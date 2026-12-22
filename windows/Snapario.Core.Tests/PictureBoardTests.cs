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

    (ShelfItem White, ShelfItem Black) Two() =>
        (folder.Item(Pictures.Flat(100, 50, SKColors.White), "one"), folder.Item(Pictures.Flat(60, 80, SKColors.Black), "two"));

    static PixelImage? Rendered(PictureBoard.Modes mode, PictureBoard.Papers paper, ShelfItem[] items, CancellationToken cancel = default) =>
        PictureBoard.Render(new PictureBoard.Request(items, mode, 10, paper), cancel)?.Image;

    [Fact]
    public void NothingIsMadeFromOnePictureOneBeingCheckedThreeToCompareOrAfterCancelling()
    {
        var (one, two) = Two();
        var waiting = two;
        waiting.AwaitingCheck = true;
        Assert.True(PictureBoard.Available([one, two]));
        Assert.False(PictureBoard.Available([one]));
        Assert.False(PictureBoard.Available([one, waiting]));
        Assert.Null(Rendered(PictureBoard.Modes.Row, PictureBoard.Papers.Light, [one, waiting]));
        Assert.Null(Rendered(PictureBoard.Modes.Wipe, PictureBoard.Papers.Light, [one, two, one]));
        Assert.Null(Rendered(PictureBoard.Modes.Grid, PictureBoard.Papers.Dark, [one, two], new CancellationToken(canceled: true)));
    }

    [Fact]
    public void ARowLaysEachPictureInItsOwnPlaceFromTheTopLeft()
    {
        var (one, two) = Two();
        var plan = PicturePlan.Create([new Size(100, 50), new Size(60, 80)], PicturePlan.Styles.Row, 10)!.Value;
        var row = Rendered(PictureBoard.Modes.Row, PictureBoard.Papers.Light, [one, two])!;
        Assert.Equal(((int)plan.Size.Width, (int)plan.Size.Height), (row.Width, row.Height));
        Assert.Equal(SKColors.White, Pictures.At(row, (int)plan.Frames[0].MidX, (int)plan.Frames[0].MidY));
        Assert.Equal(SKColors.Black, Pictures.At(row, (int)plan.Frames[1].MidX, (int)plan.Frames[1].MidY));
        Assert.Equal(0, Rendered(PictureBoard.Modes.Column, PictureBoard.Papers.Clear, [one, two])!.Pixels[3]);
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
