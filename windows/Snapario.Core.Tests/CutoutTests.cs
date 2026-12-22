using static Snapario.Core.CaptureFrame;
using static Snapario.Core.Tests.PictureDrawing;

namespace Snapario.Core.Tests;

public class CutoutTests
{
    /// <summary>The picture's alpha at a pixel.</summary>
    static byte Alpha(PixelImage image, int x, int y) => image.Pixels[(y * image.Width + x) * 4 + 3];

    static IEnumerable<byte> Alphas(PixelImage image) => image.Pixels.Where((_, i) => i % 4 == 3);

    static byte[] Colour(PixelImage image, int x, int y) => image.Pixels.AsSpan((y * image.Width + x) * 4, 4).ToArray();

    static IEnumerable<(int X, int Y)> Corners(PixelImage image) =>
        [(0, 0), (image.Width - 1, 0), (0, image.Height - 1), (image.Width - 1, image.Height - 1)];

    static byte Red(PixelImage image, int x, int y) => image.Pixels[(y * image.Width + x) * 4];

    [Fact]
    public void AdaptiveExportRemovesOnlyThePageOutsideMatchingRoundedCorners()
    {
        static PixelImage Card(Rect bounds, double radius, bool extra = false) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0.3);
                pen.FillRounded(bounds, radius);
                if (extra) pen.Fill(2, 80, 4, 6);
            });
        foreach (var bounds in new[] { new Rect(0, 0, 599, 300), new Rect(26, 12, 568, 276) })
        {
            var fit = Snapario.Core.Card.Find(Card(bounds, 12))![0];
            Assert.Equal(bounds, fit.Rect);
            Assert.True(Math.Abs(fit.Radius - 12) <= 2);
            Assert.Null(Snapario.Core.Card.Find(Card(bounds, 0)));
        }
        var inset = new Rect(12, 12, 576, 276);
        Assert.Null(Snapario.Core.Card.Find(Card(inset, 12, extra: true)));
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        Assert.NotNull(frame.ExportCutout(Card(inset, 12)));
        frame.Rounding = 0;
        Assert.Null(frame.ExportCutout(Card(inset, 12)));
    }

    [Fact]
    public void ExportClearsThePageAndClippedDividerButKeepsWhiteDetailsAndOutsideMarks()
    {
        var bounds = new Rect(24, 16, 564, 272);
        PixelImage Photo(double radius, bool mark = false) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0.9);
                pen.Fill(24, 0, 576, 2);
                pen.FillColor = Pen.Gray(0.3);
                pen.FillRounded(bounds, radius);
                if (mark) pen.Fill(4, 80, 6, 6);
                pen.FillColor = Pen.Gray(1);
                pen.Fill(120, 108, 36, 20);
            });
        foreach (var style in new[] { Backgrounds.Adaptive, Backgrounds.Transparent })
        {
            var frame = new CaptureFrame(style);
            foreach (var radius in new[] { 0.0, 12 })
            {
                var image = Photo(radius);
                var cut = frame.ExportCutout(image)!.Value;
                Assert.Equal(bounds, cut.Rect);
                Assert.Equal(radius > 0 ? 0 : 255, Alpha(cut.Image, 0, 0));
                Assert.Equal([255, 255, 255, 255], Colour(cut.Image, 100, 100));
                Assert.Null(frame.ExportCutout(Photo(radius, mark: true)));
                Assert.Null(frame.SelectionCutout(image));
            }
            frame.Rounding = 0;
            Assert.Null(frame.ExportCutout(Photo(12)));
        }
    }

    [Fact]
    public void ClippedBottomAndRightEdgesDoNotLeaveSquarePageCornersOnDrop()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.9);
            pen.FillRounded(new Rect(0, 0, 601, 302), 12);
        });
        var cut = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(image)!.Value;
        Assert.All(Corners(cut.Image), corner => Assert.Equal(0, Alpha(cut.Image, corner.X, corner.Y)));
    }

    [Fact]
    public void DarkPhotoDoesNotTurnItsSolidLightBorderTransparent()
    {
        var image = Canvas(pen =>
        {
            var bounds = new Rect(0, 0, 600, 300);
            pen.FillColor = Pen.Gray(0.9);
            pen.FillRounded(bounds, 12);
            pen.FillColor = Pen.Gray(0);
            pen.FillRounded(bounds.Inset(2, 2), 10);
        });
        var cut = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(image)!.Value.Image;
        Assert.Equal(255, Alpha(cut, 10, 1));
        Assert.Equal(Red(cut, 100, 0), Red(cut, 10, 1));
        // A drag ended one pixel early on the right and two early at the bottom.
        var tight = image.Cropping(new Rect(0, 0, 599, 298))!;
        var restored = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(tight)!.Value.Image;
        Assert.Equal(image.Size, restored.Size);
        Assert.Equal(Alphas(cut), Alphas(restored));
        foreach (var (x, y) in new[] { (0, 100), (100, 0), (599, 100), (100, 299), (598, 100), (100, 298), (100, 297) })
            Assert.Equal(Colour(cut, x, y), Colour(restored, x, y));
    }

    [Fact]
    public void RetinaSelectionKeepsTheEntireCardBeforeACropCanLosePhotoRows()
    {
        var bounds = new Rect(21, 20, 553, 254);
        PixelImage Screen(double radius = 12, bool extra = false) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0.9);
                pen.FillRounded(bounds, radius);
                pen.FillColor = Pen.Gray(0.25);
                pen.FillRounded(bounds.Inset(2, 2), radius - 2);
                if (extra) pen.Fill(16, 80, 3, 4);
            });
        var size = new Size(300, 150);
        var exact = new Rect(10.5, 10, 276.5, 127);
        var image = Screen();
        // The top and both sides cut through the rim. The bottom also loses two rows of photo.
        var tight = new Rect(11, 11, 275, 124);
        foreach (var candidate in new[] { tight, exact.Integral(), exact.Inset(-2, -2) })
        {
            var card = SmartSelect.Card(candidate, image, size)!.Value;
            Assert.Equal(exact, card.Rect);
            Assert.True(Math.Abs(card.Radius - 6) < 1);
        }
        Assert.Null(SmartSelect.Card(tight, Screen(extra: true), size));
        Assert.Null(SmartSelect.Card(tight, Screen(radius: 2), size));
        Assert.Null(SmartSelect.Card(exact.Inset(8, 5), image, size));
    }

    [Fact]
    public void MissingOppositeBordersMatchTheWholeCardEvenWithPageOnTheOtherSides()
    {
        var bounds = new Rect(12, 12, 576, 276);
        var page = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.9);
            pen.FillRounded(bounds, 12);
            // Pale photo pixels can look exactly like a blend of the rim and page.
            pen.FillColor = Pen.Gray(0.97);
            pen.FillRounded(bounds.Inset(2, 2), 10);
        });
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        var whole = frame.ExportCutout(page)!.Value;
        foreach (var crop in new[] { bounds.Inset(-1, 2), bounds.Inset(2, -1) })
        {
            var tight = page.Cropping(crop)!;
            var cut = frame.ExportCutout(tight)!.Value;
            Assert.True(cut.Image.Width == whole.Image.Width && cut.Image.Height == whole.Image.Height);
            Assert.Equal(whole.Image.Pixels, cut.Image.Pixels);
        }
    }

    [Fact]
    public void AdaptiveGridClearsOnlyThePageBetweenCardsAndKeepsWhiteText()
    {
        static PixelImage Grid(bool mark) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0.25);
                foreach (var rect in new[]
                {
                    new Rect(12, 12, 280, 276), new Rect(304, 12, 284, 132), new Rect(304, 156, 136, 130), new Rect(452, 156, 136, 130),
                }) pen.FillRounded(rect, 12);
                if (mark) pen.Fill(296, 100, 3, 5);
                pen.FillColor = Pen.Gray(1);
                pen.Fill(60, 36, 40, 8);
            });
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        var cut = frame.ExportCutout(Grid(mark: false))!.Value;
        Assert.Equal(new Rect(12, 12, 576, 276), cut.Rect);
        byte At(int x, int y) => Alpha(cut.Image, x - 12, y - 12);
        Assert.True(At(298, 70) == 0 && At(410, 150) == 0 && At(446, 200) == 0);
        Assert.True(At(70, 40) == 255 && At(310, 80) == 255 && At(490, 260) == 255);
        Assert.Null(frame.ExportCutout(Grid(mark: true)));
    }

    [Fact]
    public void SelectionRemovesPageTintFromRetinaEdgesWithoutErasingMatchingInteriorPixels()
    {
        var bounds = new Rect(24, 40, 240, 96);
        var frame = CaptureFrame.Selection(new ScreenBox(bounds, ScreenBox.Kinds.Surface));
        PixelImage Pick(double radius, bool badge = false) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0.2);
                pen.FillRounded(bounds, radius);
                if (badge) pen.Fill(bounds.MinX, bounds.MinY, 6, 6);
                pen.FillColor = Pen.Gray(1);
                pen.Fill(bounds.MidX, bounds.MidY, 8, 8);
            }).Cropping(bounds)!;
        var (cut, radius) = frame.SelectionCutout(Pick(24))!.Value;
        Assert.True(Math.Abs(radius - 24) <= 2);
        Assert.True(Alpha(cut, 0, 0) == 0 && Alpha(cut, 239, 95) == 0);
        Assert.Equal(255, Alpha(cut, 124, 52));
        var edge = Enumerable.Range(0, 24).First(x => Alpha(cut, x, 6) >= 1 && Alpha(cut, x, 6) <= 254);
        Assert.True(Red(cut, edge, 6) < Alpha(cut, edge, 6) / 2);
        // Along a near-horizontal arc, one row can contain many blended pixels.
        Assert.All(Enumerable.Range(0, 24).Where(x => Alpha(cut, x, 0) > 10), x => Assert.True(Red(cut, x, 0) < Alpha(cut, x, 0) / 2));
        Assert.Null(frame.SelectionCutout(Pick(0)));
        Assert.Null(frame.SelectionCutout(Pick(24, badge: true)));
        Assert.Null(new CaptureFrame().SelectionCutout(Pick(24)));
    }

    [Fact]
    public void AutomaticRoundingOnlyClipsEmptyCornersAndRespectsSquareOverrides()
    {
        var plain = Canvas(_ => { });
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        double Radius(PixelImage image) => frame.Radius(image.Height, image);
        Assert.True(Radius(plain) > 0);
        foreach (var (x, y) in Corners(plain))
        {
            Assert.Equal(0, Radius(Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0);
                pen.Fill(x, y, 1, 1);
            })));
        }
        Assert.Equal(0, Radius(Canvas(pen => pen.Clear(0, 0, 12, 12))));
        frame.Rounding = 0;
        Assert.Equal(0, Radius(plain));
        frame.Rounding = null;
        frame.InsetShare = 0;
        Assert.Equal(0, Radius(plain));
        Assert.All(new[] { Backgrounds.Clean, Backgrounds.Transparent, Backgrounds.Studio },
            background => Assert.Equal(0, new CaptureFrame(background).Radius(plain.Height, plain)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoftShadowDoesNotBecomeAnOpaqueHaloAroundAPaleControl(bool dark)
    {
        var bounds = new Rect(24, 26, 260, 128);
        double Tone(double grey) => dark ? 1 - grey : grey;
        PixelImage Badge(bool extra) => Canvas(pen =>
        {
            void Fill(Rect rect, double grey)
            {
                pen.FillColor = Pen.Plain(grey);
                pen.Fill(rect);
            }
            Fill(new Rect(0, 0, 600, 300), Tone(1));
            pen.FillColor = Pen.Plain(dark ? 0.1 : 0.9);
            pen.FillRounded(bounds, 32, new Pen.Shadow(4, 12, Pen.Gray(Tone(0), 0.1)));
            // The bottom of a blurred outline can fade over two extra rows.
            Fill(new Rect(56, 154, 196, 1), Tone(0.92));
            Fill(new Rect(56, 155, 196, 1), Tone(0.94));
            pen.FillColor = Pen.Plain(Tone(1));
            pen.FillRounded(bounds.Inset(2, 2), 30);
            Fill(new Rect(130, 65, 12, 55), Tone(0));
            if (extra) Fill(new Rect(5, 65, 6, 10), Tone(0));
        }).Cropping(new Rect(0, 0, 306, 180))!;
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        var cut = frame.ExportCutout(Badge(extra: false))!.Value;
        Assert.Equal(bounds, cut.Rect);
        Assert.Null(frame.ExportCutout(Badge(extra: true)));
        Assert.Null(new CaptureFrame().ExportCutout(Badge(extra: false)));
        var image = frame.SelectionCutout(Badge(extra: false))!.Value.Image;
        Assert.Equal(cut.Image.Pixels, frame.ExportCutout(image)!.Value.Image.Pixels);
        Assert.True(Alpha(image, 18, 90) == 0 && Alpha(image, 130, 160) == 0);
        Assert.Equal((255, dark ? 0 : 255), (Alpha(image, 70, 90), Red(image, 70, 90)));
        Assert.Equal((255, dark ? 255 : 0), (Alpha(image, 135, 90), Red(image, 135, 90)));
        Assert.True(Enumerable.Range(25, 29).Count(y => Enumerable.Range(22, 32).Any(x => Alpha(image, x, y) is >= 1 and <= 254)) > 15);
    }

    [Fact]
    public void SoftShadowFollowsARecessInsteadOfCoveringItWithPagePixels()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Plain(0.25);
            pen.FillBoxes(new Pen.Shadow(4, 12, Pen.Gray(0, 0.1)), new Rect(24, 26, 180, 128), new Rect(204, 26, 80, 54));
        }).Cropping(new Rect(0, 0, 306, 180))!;
        var selection = new CaptureFrame(Backgrounds.Adaptive).SelectionCutout(image)!.Value;
        Assert.Equal(255, Alpha(selection.Image, 240, 60));
        Assert.Equal(0, Alpha(selection.Image, 240, 110));
        Assert.InRange((int)Alpha(selection.Image, 204, 110), 1, 254);
    }

    [Fact]
    public void AvatarCutoutKeepsTheBadgeAndEnclosedPageColors()
    {
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        static PixelImage Avatar(bool square) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(0.25);
                if (square) pen.Fill(4, 8, 72, 72); else pen.FillEllipse(4, 8, 72, 72);
                pen.FillColor = Pen.Gray(1);
                pen.FillEllipse(52, 0, 32, 32);
                pen.Fill(32, 36, 16, 16);
                pen.FillColor = Pen.Gray(0.1);
                pen.FillEllipse(56, 4, 24, 24);
            }).Cropping(new Rect(0, 0, 84, 84))!;
        var cut = frame.AvatarCutout(Avatar(square: false))!;
        Assert.Equal(0, Alpha(cut, 0, 0));
        Assert.Equal(0, Alpha(cut, 54, 16));
        Assert.Equal(255, Alpha(cut, 68, 16));
        Assert.Contains(Enumerable.Range(56, 24), x => Alpha(cut, x, 5) >= 1 && Alpha(cut, x, 5) <= 254);
        Assert.Equal(255, Alpha(cut, 40, 44));
        Assert.Null(frame.AvatarCutout(Avatar(square: true)));
    }

    /// <summary>
    /// The photo on top of a card came out with white page corners, square ones below and a sliver
    /// of the card's border along its side.
    /// </summary>
    [Fact]
    public void PhotoFromTheTopOfACardGetsFourRoundCornersAndNoSliver()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(1);
            pen.Fill(0, 0, 600, 300);
            pen.Canvas.ClipRoundRect(new SkiaSharp.SKRoundRect(new SkiaSharp.SKRect(4, 0, 600, 400), 24, 24), SkiaSharp.SKClipOperation.Intersect, antialias: true);
            pen.Grain(new Rect(4, 0, 596, 300), baseLevel: 0.45);
        });
        var edges = PhotoEdges.Find(image)!.Value;
        Assert.Equal(new Rect(4, 0, 596, 300), edges.Rect);
        Assert.True(Math.Abs(edges.Radius - 24) <= 3);
        var cut = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(image)!.Value.Image;
        Assert.All(Corners(cut), corner => Assert.Equal(0, Alpha(cut, corner.X, corner.Y)));
        Assert.True(Red(cut, 0, 150) < 200);
    }

    [Fact]
    public void DrawingOrWritingKeepsItsMargin()
    {
        var drawing = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.95);
            pen.Fill(0, 0, 600, 300);
            pen.FillColor = Pen.Gray(0.3);
            pen.Fill(60, 60, 534, 150);
        });
        Assert.Null(PhotoEdges.Find(drawing));
        var writing = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(1);
            pen.Fill(0, 0, 600, 300);
            pen.FillColor = Pen.Gray(0.1);
            for (var x = 5; x < 590; x += 14) pen.Fill(x, 5, 5, 290);
        });
        Assert.Null(PhotoEdges.Find(writing));
    }
}
