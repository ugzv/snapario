using SkiaSharp;

namespace Snapario.Core.Tests;

public class PictureMeasureTests
{
    static PixelImage Page(Action<Pen> draw) => PictureDrawing.Canvas(draw);

    [Fact]
    public void APlainPatchNeedsOnePlainColourBehindItsContent()
    {
        var page = Page(pen => { pen.FillColor = Pen.Plain(0); pen.Fill(100, 100, 60, 12); });
        var patch = PlainPatch.Of(page, new Rect(80, 80, 120, 60))!;
        Assert.Equal((120, 60), (patch.Columns, patch.Rows));
        Assert.All(patch.Background, v => Assert.InRange(v, 253, 255));
        Assert.True(patch.Distance(25 * 120 + 40) > PlainPatch.ContentDistance);
        Assert.Equal(0, patch.Distance(0));
        Assert.Null(PlainPatch.Of(Pictures.Noise(300, 300), new Rect(0, 0, 100, 100)));
        Assert.Null(PlainPatch.Of(page, new Rect(0, 0, 4, 4)));
        // A patch where the plain colour is under half is not plain.
        var split = Page(pen => { pen.FillColor = Pen.Plain(0); pen.Fill(0, 0, 300, 300); pen.FillColor = Pen.Srgb(1, 0.2, 0.2); pen.Fill(0, 0, 100, 300); pen.FillColor = Pen.Srgb(0.2, 0.9, 0.2); pen.Fill(100, 0, 100, 300); });
        Assert.Null(PlainPatch.Of(split, new Rect(0, 0, 300, 300)));
        Assert.Null(PlainPatch.Of(page, new Rect(700, 700, 50, 50)));
    }

    [Fact]
    public void InkRowsAreTheUnbrokenRunAroundTheMiddleAndIgnoreOtherColours()
    {
        var page = Page(pen =>
        {
            pen.FillColor = Pen.Plain(0);
            pen.Fill(100, 100, 60, 20);
            // A second line close below, past the allowed gap: not part of this one.
            pen.Fill(100, 130, 60, 20);
            // A badge in another colour on the same rows.
            pen.FillColor = Pen.Srgb(1, 0.6, 0);
            pen.Fill(170, 80, 20, 70);
        });
        var rows = PictureMeasure.InkRows(new Rect(90, 80, 70, 70), page)!.Value;
        Assert.Equal(100, rows.Lower);
        Assert.Equal(120, rows.Upper);
        // The middle row is empty: nothing to measure.
        Assert.Null(PictureMeasure.InkRows(new Rect(90, 118, 70, 8), Page(pen => { })));
        Assert.Null(PictureMeasure.InkRows(new Rect(0, 0, 100, 100), Pictures.Noise(300, 300)));
    }

    [Fact]
    public void TheBoundsOfAProfilePictureAreTheSmallSquareAroundTheFace()
    {
        var page = Page(pen =>
        {
            pen.FillColor = Pen.Srgb(0.2, 0.3, 0.8);
            pen.Fill(100, 100, 48, 48);
            pen.FillColor = Pen.Srgb(0.8, 0.6, 0.5);
            pen.Fill(112, 112, 24, 24);
        });
        var found = PictureMeasure.PictureBounds(new Rect(112, 112, 24, 24), page)!.Value;
        Assert.True(found.IsClose(new Rect(100, 100, 48, 48), 1));
        // A face in a photo with no plain page round it is not a profile picture.
        Assert.Null(PictureMeasure.PictureBounds(new Rect(200, 100, 24, 24), Pictures.Noise(600, 300)));
        // Nor is one that is too wide a thing to be square.
        var wide = Page(pen => { pen.FillColor = Pen.Srgb(0.2, 0.3, 0.8); pen.Fill(90, 110, 80, 30); });
        Assert.Null(PictureMeasure.PictureBounds(new Rect(120, 115, 20, 20), wide));
    }
}
