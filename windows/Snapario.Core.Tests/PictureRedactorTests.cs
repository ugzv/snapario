using SkiaSharp;

namespace Snapario.Core.Tests;

public class PictureRedactorTests : IDisposable
{
    readonly PictureFolder folder = new();
    public void Dispose() => folder.Dispose();

    static Rect Shares(Rect pixels, int w = 600, int h = 300) => pixels.SharesOf(new Size(w, h));

    /// <summary>A page of white with writing made of dark bars, as a text page looks to a counting rule.</summary>
    static PixelImage TextPage() => PictureDrawing.Canvas(pen =>
    {
        pen.FillColor = Pen.Srgb(0.1, 0.1, 0.1);
        pen.Fill(100, 100, 120, 14);
        pen.Fill(100, 130, 100, 14);
    });

    [Fact]
    public void NothingToHideLeavesThePictureAsItIs()
    {
        var image = TextPage();
        Assert.Same(image, Redactor.Hiding([], image));
    }

    [Fact]
    public void ABoxDrawnByHandOverTextBecomesDotsAndNothingOutsideItChanges()
    {
        var image = TextPage();
        var box = new Rect(90, 90, 160, 70);
        var made = Redactor.Hiding([new HiddenArea(Shares(box))], image)!;
        Assert.True(Pictures.SameOutside(image, made, box), "only the box is touched");
        int Dark(PixelImage i) => Enumerable.Range(100, 14).Sum(y => Enumerable.Range(100, 120).Count(x => Pictures.At(i, x, y).Red < 100));
        Assert.True(Dark(made) > 0, "dots stand where the line was");
        Assert.True(Dark(made) < Dark(image) / 2, "the writing itself is gone");
        Assert.Equal(SKColors.White, Pictures.At(made, 95, 95));
    }

    /// <summary>
    /// A word was dots on the screen and a grey block in a small picture taken of it. What had vanished was
    /// painted again from the little that was taken, and was not what had been on the screen.
    /// </summary>
    [Fact]
    public void APictureTakenOfTheScreenShowsWhatWasHiddenThereTheSame()
    {
        var image = PictureDrawing.Canvas(pen =>
        {
            pen.FillColor = Pen.Srgb(0.1, 0.1, 0.1);
            for (var i = 0; i < 8; i++) pen.Fill(100 + i * 16, 100, 10, 40);
        });
        Rect box = new(90, 90, 150, 60), taken = new(80, 80, 200, 80);
        var area = new HiddenArea(Shares(box));
        var small = Redactor.Hiding([area.Inside(Shares(taken))!.Value], image.Cropping(taken)!)!;
        // Dots, in the colour of the word, and as much of them.
        int Dark(PixelImage i) => Enumerable.Range(0, i.Height).Sum(y => Enumerable.Range(0, i.Width).Count(x => Pictures.At(i, x, y).Red < 100));
        Assert.InRange(Dark(small), Dark(Redactor.Hiding([area], image)!) * 0.9, Dark(Redactor.Hiding([area], image)!) * 1.1);

        area.Erased = true;
        var red = PictureDrawing.Canvas(pen => { pen.FillColor = Pen.Srgb(1, 0, 0); pen.Fill(0, 0, 600, 300); }).Cropping(box)!;
        var kept = area.Inside(Shares(taken))!.Value with { Painted = PaintedPart.Of(red, box, taken) };
        var read = System.Text.Json.JsonSerializer.Deserialize<HiddenArea>(System.Text.Json.JsonSerializer.Serialize(kept));
        Assert.Equal(kept, read);
        var made = Redactor.Hiding([read], image.Cropping(taken)!)!;
        Assert.Equal(SKColors.Red, Pictures.At(made, 20, 20));
        Assert.Equal(SKColors.White, Pictures.At(made, 5, 5));
        // What is hidden later covers that too.
        var over = Redactor.Hiding([read, new HiddenArea(new Rect(0, 0, 1, 1), standIn: null, face: true)], image.Cropping(taken)!)!;
        Assert.NotEqual(SKColors.Red, Pictures.At(over, 20, 20));
    }

    [Fact]
    public void AStandInReplacesTheWordsAndEverythingAboveAndBelowStaysTheSame()
    {
        var image = PictureDrawing.Canvas(pen =>
        {
            pen.FillColor = Pen.Srgb(0.1, 0.1, 0.1);
            using var font = Fonts.System(26);
            using var paint = new SKPaint { Color = pen.FillColor, IsAntialias = true };
            pen.Canvas.DrawText("Write to anna@example.com now", 40, 150, font, paint);
        });
        // The word's box: the email only, a line high.
        using var f = Fonts.System(26);
        double Width(string s) => f.MeasureText(s);
        var left = 40 + Width("Write to ");
        var box = new Rect(left, 150 - 26 * 0.72, Width("anna@example.com"), 26 * 0.94);
        var grown = box.Inset(0, -box.Height * PrivateDetails.VerticalGrowth);
        var made = Redactor.Hiding([new HiddenArea(Shares(grown), "name@example.com")], image)!;
        Assert.NotEqual(image.Pixels, made.Pixels);
        Assert.True(Pictures.SameOutside(image, made, new Rect(0, grown.MinY, 600, grown.Height)), "rows above and below are untouched");
        Assert.True(Pictures.Differing(image, made, new Rect(left, grown.MinY, box.Width, grown.Height)) > 50);
        // The first word is left alone: the cover begins in the gap before the email.
        Assert.True(Pictures.Differing(image, made, new Rect(0, grown.MinY, 40 + Width("Write to") - 2, grown.Height)) == 0);
    }

    [Fact]
    public void ATextOverAPhotoCannotBeRewrittenAndIsPixelatedInstead()
    {
        var image = Pictures.Noise(600, 300);
        var box = new Rect(100, 100, 200, 40);
        var made = Redactor.Hiding([new HiddenArea(Shares(box), "name@example.com")], image)!;
        Assert.True(Pictures.SameOutside(image, made, box));
        Assert.True(Pictures.Differing(image, made, box.Inset(4, 4)) > box.Inset(4, 4).Area * 0.9);
    }

    [Fact]
    public void APixelatedPartKeepsNoPixelOfTheOriginalAndHasBlocksOfAFewPixelsAcross()
    {
        var image = Pictures.Noise(600, 300);
        var box = new Rect(100, 100, 200, 60);
        var made = Redactor.Hiding([new HiddenArea(Shares(box))], image)!;
        Assert.True(Pictures.SameOutside(image, made, box));
        // Blurred blocks: neighbours inside agree far more than the noise does.
        double Step(PixelImage i) => Enumerable.Range(110, 40).Average(y => Enumerable.Range(110, 180).Average(x => Math.Abs(Pictures.At(i, x, y).Red - Pictures.At(i, x + 1, y).Red)));
        Assert.True(Step(made) < Step(image) / 4);
    }

    [Fact]
    public void AMeltedPhotoIsTheSameEveryTimeAndTouchesOnlyItsBox()
    {
        var image = Pictures.Noise(600, 300);
        var box = new Rect(100, 100, 80, 80);
        HiddenArea[] area = [new HiddenArea(Shares(box), face: true)];
        var first = Redactor.Hiding(area, image)!;
        var second = Redactor.Hiding(area, image)!;
        Assert.Equal(first.Pixels, second.Pixels);
        Assert.True(Pictures.SameOutside(image, first, box));
        // Nothing of the face is left: the inside is smooth.
        Assert.True(Pictures.Differing(image, first, box.Inset(2, 2)) > box.Inset(2, 2).Area * 0.9);
        Assert.Equal(255, Pictures.At(first, 140, 140).Alpha);
    }

    [Fact]
    public void ARoundPhotoKeepsItsRoundEdge()
    {
        // A white page with a round photo: the box's corners show the page.
        var image = PixelImage.Draw(300, 200, c =>
        {
            c.Clear(SKColors.White);
            using var paint = new SKPaint { Color = new SKColor(180, 120, 80), IsAntialias = true };
            c.DrawCircle(100, 100, 40, paint);
        });
        var box = new Rect(60, 60, 80, 80);
        var made = Redactor.Hiding([new HiddenArea(Shares(box, 300, 200), face: true)], image)!;
        Assert.Equal(SKColors.White, Pictures.At(made, 61, 61));
        Assert.NotEqual(SKColors.White, Pictures.At(made, 100, 100));
    }

    [Fact]
    public void APictureFileComesCoveredAndNoLongerThanTheLimit()
    {
        var item = folder.Item(Pictures.Noise(400, 200));
        var area = new HiddenArea(new Rect(0.25, 0.25, 0.5, 0.5));
        var whole = Redactor.Picture(item.Url, [area])!;
        Assert.Equal(400, whole.Width);
        Assert.True(Pictures.Differing(Upright.Image(item.Url)!, whole, new Rect(110, 60, 180, 80)) > 1000);
        var small = Redactor.Picture(item.Url, [area], 100)!;
        Assert.Equal((100, 50), (small.Width, small.Height));
        Assert.Equal(100, Redactor.Picture(item.Url, [], 100)!.Width);
        Assert.Null(Redactor.Picture(folder.Combine("missing.png"), [area]));
    }

    /// Prevents: what was erased or hidden coming back where another part is erased.
    [Fact]
    public void ErasedPartsDependOnNothingThatWasInThem()
    {
        Rect first = new(100, 100, 80, 40), second = new(184, 100, 80, 40), dotted = new(268, 100, 80, 40);
        PixelImage Scene(SKColor one, SKColor two) => PictureDrawing.Canvas(pen =>
        {
            pen.FillColor = one;
            pen.Fill(first);
            pen.FillColor = two;
            pen.Fill(second);
        });
        HiddenArea[] areas = [new(Shares(first), erased: true), new(Shares(second), erased: true)];
        SKColor red = new(255, 0, 0), blue = new(0, 0, 255);
        Assert.Equal(Redactor.Hiding(areas, Scene(red, blue))!.Pixels, Redactor.Hiding(areas, Scene(blue, red))!.Pixels);
        // Erasing beside a part that is covered copies from the cover, not from what it covers.
        HiddenArea[] mixed = [new(Shares(dotted)), new(Shares(first), erased: true)];
        var made = Redactor.Hiding(mixed, Scene(red, blue))!;
        Assert.Equal(SKColors.White, Pictures.At(made, 140, 120));
    }
}
