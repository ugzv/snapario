using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>What Hide covers, and what Erase puts in its place.</summary>
public class HideTests
{
    static readonly SKColor Page = Pen.Srgb(0.95, 0.96, 0.97), Ink = Pen.Srgb(0.1, 0.1, 0.12);
    static readonly Size Size = new(600, 300);

    /// <summary>A 600 by 300 page, drawn from the top left.</summary>
    static PixelImage Picture(Action<Pen> draw) => PixelImage.Draw(600, 300, canvas =>
    {
        var pen = new Pen(canvas) { FillColor = Page };
        pen.Fill(0, 0, 600, 300);
        draw(pen);
    });

    /// <summary>Bars that stand like the letters of a word.</summary>
    static void Word(Pen pen, double x, double y, int letters)
    {
        pen.FillColor = Ink;
        for (var index = 0; index < letters; index++) pen.Fill(x + index * 7, y, 3, 20);
    }

    static void Button(Pen pen, Rect rect)
    {
        foreach (var (inset, color) in new[] { (0, Pen.Srgb(0.7, 0.72, 0.75)), (2, Pen.Srgb(1, 1, 1)) })
        {
            pen.FillColor = color;
            pen.FillRounded(rect.Inset(inset, inset), 12 - inset);
        }
    }

    /// <summary>
    /// A pick that ended at the picture on a button cut the button in half, and one of two joined
    /// buttons took a strip of the other.
    /// </summary>
    [Fact]
    public void AButtonIsTakenToTheEndOfItsOwnColorAndNoFurther()
    {
        var violet = Pen.Srgb(0.36, 0.09, 0.77);
        var button = new Rect(60, 100, 220, 45);
        var pictured = Picture(pen =>
        {
            pen.FillColor = violet;
            pen.Fill(button);
            pen.Fill(288, 100, 220, 45);
            pen.FillColor = Ink;
            pen.Fill(200, 90, 50, 65);
        });
        Assert.True(ThingShape.Whole(new Rect(60, 100, 160, 45), pictured)?.Rect.IsClose(button, 1) == true);
        var joined = Picture(pen =>
        {
            pen.FillColor = violet;
            pen.Fill(button);
            pen.FillColor = Pen.Srgb(0.9, 0.5, 0.1);
            pen.Fill(280, 100, 120, 45);
        });
        Assert.True(ThingShape.Whole(new Rect(60, 100, 238, 45), joined)?.Rect.IsClose(button, 1) == true);
        // Part of a page of one colour has no end to go to.
        Assert.Null(ThingShape.Whole(new Rect(40, 220, 160, 45), joined));
    }

    [Fact]
    public void ABoxDrawnThroughAWordHidesAllOfItAndNeverLess()
    {
        var image = Picture(pen => { Word(pen, 100, 100, 8); Word(pen, 164, 100, 4); });
        // From the middle of the third letter to the middle of the sixth.
        var drawn = new Rect(118, 104, 24, 10);
        var hidden = HideSpot.Area(drawn.SharesOf(Size), image).ScaledTo(Size);
        Assert.True(hidden.Contains(new Rect(100, 100, 52, 20)), $"no letter is cut: {hidden}");
        Assert.True(hidden.MaxX < 164, $"the next word stays: {hidden}");
        // With nothing to grow to, it is what was drawn.
        var blank = new Rect(400, 200, 60, 40);
        Assert.True(HideSpot.Area(blank.SharesOf(Size), image).ScaledTo(Size).Inset(-0.01, -0.01).Contains(blank));
    }

    [Fact]
    public void ABoxDrawnRoundAButtonHidesTheButtonUnlessThereIsMoreInIt()
    {
        var box = new Rect(200, 100, 160, 48);
        var drawn = box.Inset(-8, -8);
        var alone = Picture(pen => { Button(pen, box); Word(pen, 240, 114, 6); });
        var found = HideSpot.Area(drawn.SharesOf(Size), alone).ScaledTo(Size);
        Assert.True(found.IsClose(box, 1.5), $"{found}");
        // Faint writing just above it is in the box too, and must not be left out.
        var more = Picture(pen =>
        {
            Button(pen, box);
            pen.FillColor = Pen.Srgb(0.88, 0.89, 0.9);
            pen.Fill(240, 94, 30, 3);
        });
        Assert.True(HideSpot.Area(drawn.SharesOf(Size), more).ScaledTo(Size).Inset(-0.01, -0.01).Contains(drawn));
    }

    [Fact]
    public void AClickOnAWordOnAButtonHidesTheButton()
    {
        var box = new Rect(200, 100, 160, 48);
        var image = Picture(pen => { Button(pen, box); Word(pen, 240, 114, 6); });
        var words = new ScreenBox(new Rect(240, 114, 45, 20), ScreenBox.Kinds.Content) { IsWriting = true };
        var hidden = HideSpot.Area(new Point(260, 124), [new ScreenBox(box, ScreenBox.Kinds.Surface), words], Size, image)?.ScaledTo(Size);
        Assert.True(hidden?.IsClose(box, 1.5) == true, $"{hidden}");
    }

    [Fact]
    public void WhatIsErasedLeavesThePageAndTheLinesThatRunThroughIt()
    {
        var box = new Rect(200, 100, 160, 48);
        void Line(Pen pen)
        {
            pen.FillColor = Pen.Srgb(0.6, 0.62, 0.65);
            pen.Fill(0, 124, 600, 2);
        }
        var bare = Picture(Line);
        var image = Picture(pen => { Line(pen); Button(pen, box); });
        var patch = Fill.Patch(box, image);
        Assert.NotNull(patch);
        var (made, rect) = patch.Value;
        Assert.True(rect.Contains(box));
        var wanted = bare.Cropping(rect)!;
        var off = made.Pixels.Zip(wanted.Pixels).Count(p => Math.Abs(p.First - p.Second) > 2);
        Assert.True(off == 0, $"{rect}: {off} of {made.Pixels.Length}");
    }

    /// <summary>
    /// On the screen an icon went cleanly, but in the picture taken of it, where it touched the edge,
    /// the letters under it were drawn on over it as stripes.
    /// </summary>
    [Theory]
    [InlineData(60, 400)]
    [InlineData(200, 260)]
    [InlineData(200, 80)]
    public void WhatIsErasedAtTheEdgeOfAPictureTakesNothingFromTheLettersBesideIt(double left, double wide)
    {
        Rect icon = new(200, 100, 80, 50), line = new(262, 0, 2, 300), taken = new(left, 100, wide, 150);
        var image = Picture(pen =>
        {
            pen.FillColor = Pen.Srgb(0.8, 0.1, 0.1);
            pen.Fill(icon);
            Word(pen, 205, 151, 7);
            pen.FillColor = Ink;
            pen.Fill(line);
        }).Cropping(taken)!;
        var patch = Fill.Patch(icon.Offset(-taken.MinX, -taken.MinY), image);
        Assert.NotNull(patch);
        var (made, rect) = patch.Value;
        for (var x = 0; x < made.Width; x++)
        {
            var there = x + rect.MinX + taken.MinX;
            // Halfway up, and at the edge.
            foreach (var y in new[] { 0, 25 })
                Assert.Equal(there >= line.MinX && there < line.MaxX ? 26 : 242, made.Pixels[(y * made.Width + x) * 4]);
        }
    }

    /// <summary>
    /// What was erased can be private, so what is put there may depend on nothing that was there,
    /// nor on another part that is still to go.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnErasedPartIsMadeOnlyFromWhatIsRoundIt(bool photo, bool painted)
    {
        Rect box = new(240, 110, 80, 50), other = new(326, 110, 60, 50);
        PixelImage Scene(SKColor secret, SKColor next) => Picture(pen =>
        {
            if (photo)
            {
                uint seed = 5;
                for (var y = 0; y < 300; y += 3)
                    for (var x = 0; x < 600; x += 3)
                    {
                        seed = unchecked(seed * 1_664_525 + 1_013_904_223);
                        pen.FillColor = Pen.Srgb((seed >> 24) / 255.0, x / 600.0, y / 300.0);
                        pen.Fill(x, y, 3, 3);
                    }
            }
            pen.FillColor = secret;
            pen.Fill(box);
            pen.FillColor = next;
            pen.Fill(other);
        });
        SKColor red = new(255, 0, 0), blue = new(0, 0, 255);
        // Hands back all it is given, so anything it should not have seen is in the picture.
        var asked = 0;
        float[] Echo(float[] input)
        {
            asked++;
            return input[(PhotoFill.Side * PhotoFill.Side)..];
        }
        var patches = new[] { Scene(red, blue), Scene(blue, red) }.Select(image =>
        {
            var (made, rect) = Fill.Patch(box, image, [other], painted ? Echo : null)!.Value;
            Assert.True(rect.Contains(box));
            return made.Pixels;
        }).ToArray();
        Assert.Equal(painted ? 2 : 0, asked);
        Assert.Equal(patches[0], patches[1]);
    }

    [Fact]
    public void APictureThatIsAllErasedHasNothingToGoBy() =>
        Assert.Null(Fill.Patch(new Rect(Point.Zero, Size), Picture(pen => Word(pen, 100, 100, 8))));

    [Fact]
    public void APainterThatFailsLeavesThePhotoToThePieces()
    {
        uint seed = 5;
        var image = Picture(pen =>
        {
            for (var y = 0; y < 300; y += 3)
                for (var x = 0; x < 600; x += 3)
                {
                    seed = unchecked(seed * 1_664_525 + 1_013_904_223);
                    pen.FillColor = Pen.Plain((seed >> 24) / 255.0);
                    pen.Fill(x, y, 3, 3);
                }
        });
        var box = new Rect(240, 110, 80, 50);
        var plain = Fill.Patch(box, image)!.Value.Image.Pixels;
        var notNumbers = Enumerable.Repeat(float.NaN, PhotoFill.Side * PhotoFill.Side * 3).ToArray();
        foreach (var bad in new[] { null, [], notNumbers })
            Assert.Equal(plain, Fill.Patch(box, image, painter: _ => bad)!.Value.Image.Pixels);
    }

    [Fact]
    public void AnErasedPartOnFoundDetailsIsErasedAndNotOnlyCovered()
    {
        var found = new HiddenArea(new Rect(0.1, 0.1, 0.3, 0.1), standIn: "name@example.com", off: true);
        HiddenArea[] areas = [found];
        areas = areas.Covering(new Rect(0.15, 0.12, 0.1, 0.05));
        Assert.True(areas.Length == 1 && areas.Covered().Length == 1);
        areas = areas.Covering(new Rect(0.15, 0.12, 0.1, 0.05), erasing: true);
        Assert.True(areas.Length == 2 && areas[^1].Erased == true);
        // A shelf saved earlier has no such value, and one is written only when set.
        Assert.DoesNotContain("erased", System.Text.Json.JsonSerializer.Serialize(found, Json.Options));
    }

    /// <summary>What vanished on the screen has to be gone from the part that is then taken, at the same place.</summary>
    [Fact]
    public void HiddenAreaMovesOntoAPartOfThePicture()
    {
        var area = new HiddenArea(new Rect(0.4, 0.4, 0.2, 0.2), erased: true);
        var whole = area.Inside(new Rect(0.2, 0.2, 0.5, 0.5));
        Assert.True(whole!.Value.Rect.IsClose(new Rect(0.4, 0.4, 0.4, 0.4), 0.0001) && whole.Value.Erased == true && whole.Value.Id == area.Id);
        var cut = area.Inside(new Rect(0.45, 0, 0.5, 1));
        Assert.True(cut!.Value.Rect.IsClose(new Rect(0, 0.4, 0.3, 0.2), 0.0001));
        Assert.Null(area.Inside(new Rect(0.7, 0, 0.3, 1)));
    }

    /// <summary>
    /// What lay over a window can be taken off it, and the page behind it is then real. A button that is only
    /// lit under the pointer is the page's own, and would come straight back.
    /// </summary>
    [Fact]
    public void WhatLiesOverAWindowIsToldFromTheWindow()
    {
        static PixelImage Page(Action<SKCanvas>? over = null) => PixelImage.Draw(400, 200, canvas =>
        {
            canvas.Clear(SKColors.White);
            for (var row = 0; row < 9; row++) Fill(canvas, 20, 12 + row * 20, 300 - row * 17, 8, new SKColor(25, 25, 25));
            over?.Invoke(canvas);
        });
        static void Fill(SKCanvas canvas, float x, float y, float width, float height, SKColor color)
        {
            using var paint = new SKPaint { Color = color };
            canvas.DrawRect(x, y, width, height, paint);
        }
        static void Button(SKCanvas canvas, byte blue)
        {
            Fill(canvas, 80, 40, 240, 120, new SKColor(25, 76, blue));
            Fill(canvas, 160, 90, 80, 20, SKColors.White);
        }
        static void Note(SKCanvas canvas, byte gray)
        {
            Fill(canvas, 80, 40, 240, 120, new SKColor(gray, gray, gray));
            Fill(canvas, 95, 80, 40, 40, SKColors.Orange);
        }
        var box = new Rect(0.2, 0.2, 0.6, 0.6);
        var text = Page();
        Assert.True(Page(c => Note(c, 247)).IsCovered(text, box));
        Assert.True(Page(c => Note(c, 38)).IsCovered(text, box));
        Assert.False(text.IsCovered(text, box));
        Assert.False(Page(c => Button(c, 230)).IsCovered(Page(c => Button(c, 150)), box));
        Assert.False(Page(c => Note(c, 247)).IsCovered(Page(c => Fill(c, 0, 0, 400, 200, new SKColor(50, 50, 50))), box));

        // Laid back over the screen, the page is as it was.
        var part = text.Cropping(new Rect(80, 40, 240, 120))!;
        Assert.Equal(text.Pixels, Page(c => Note(c, 38)).With([(part, new Point(80, 40))]).Pixels);
    }
}
