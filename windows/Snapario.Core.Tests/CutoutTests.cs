using static Snapario.Core.CaptureFrame;
using static Snapario.Core.Tests.PictureDrawing;

namespace Snapario.Core.Tests;

public class CutoutTests
{
    /// <summary>The picture's alpha at a pixel.</summary>
    static byte Alpha(PixelImage image, int x, int y) => image.Pixels[(y * image.Width + x) * 4 + 3];

    static byte Red(PixelImage image, int x, int y) => image.Pixels[(y * image.Width + x) * 4];

    [Fact]
    public void EveryBackgroundRemovesOnlyThePageOutsideMatchingRoundedCorners()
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
        // The page in the corners is never part of the picture, whatever it is put on.
        foreach (var background in Enum.GetValues<Backgrounds>())
        {
            var frame = new CaptureFrame(background);
            Assert.True(frame.ExportCutout(Card(inset, 12)) != null, $"{background}");
            Assert.True(frame.SelectionCutout(Card(inset, 12)) != null, $"{background}");
            frame.Rounding = 0;
            Assert.Null(frame.ExportCutout(Card(inset, 12)));
        }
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
                var white = (100 * cut.Image.Width + 100) * 4;
                Assert.True(Enumerable.Range(0, 4).All(i => cut.Image.Pixels[white + i] == 255));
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
        foreach (var x in new[] { 0, image.Width - 1 })
        {
            foreach (var y in new[] { 0, image.Height - 1 }) Assert.Equal(0, Alpha(cut.Image, x, y));
        }
    }

    /// <summary>
    /// A page sets a photo off with a thin grey line. On a backdrop of its own that line, and the
    /// white page round its corners, looked like a bad cut (a photo on 24ur.com, December 2026).
    /// </summary>
    [Fact]
    public void PhotoLosesThePagesHairlineButCardsAndFramesKeepTheirLines()
    {
        var bounds = new Rect(0, 0, 600, 300);
        var light = Pen.Gray(0.9);
        PixelImage Picture(double page = 1, SkiaSharp.SKColor? line = null, double width = 2, double inside = 0, double sky = 0) =>
            Canvas(pen =>
            {
                pen.FillColor = Pen.Gray(page);
                pen.Fill(bounds);
                pen.FillColor = line ?? light;
                pen.FillRounded(bounds, 12);
                pen.FillColor = Pen.Gray(inside);
                pen.FillRounded(bounds.Inset(width), 12 - width);
                if (sky == 0) return;
                // A pale sky the colour of the line, touching it along the top.
                pen.Canvas.ClipRoundRect(new SkiaSharp.SKRoundRect(new SkiaSharp.SKRect(2, 2, 598, 298), 10, 10), SkiaSharp.SKClipOperation.Intersect, antialias: true);
                pen.FillColor = line ?? light;
                pen.Fill(0, 0, 600, sky);
            });
        var frame = new CaptureFrame(Backgrounds.Studio);

        // Light line on white and dark line on black: it goes, with the page in the corners.
        foreach (var image in new[] { Picture(), Picture(page: 0.1, line: Pen.Gray(0.2), inside: 0.8) })
        {
            var cut = frame.ExportCutout(image)!.Value;
            Assert.Equal(bounds.Inset(2), cut.Rect);
            int photo = Red(image, 300, 150), w = cut.Image.Width;
            Assert.True(Alpha(cut.Image, 0, 0) == 0 && Alpha(cut.Image, w - 1, 0) == 0);
            Assert.True(Red(cut.Image, 300, 0) == photo && Alpha(cut.Image, 300, 0) == 255);
            // No pixel of the line is left, also where the corners blend.
            for (var y = 0; y < cut.Image.Height; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    int alpha = Alpha(cut.Image, x, y);
                    if (alpha > 0) Assert.True(Math.Abs(Red(cut.Image, x, y) - photo * alpha / 255) <= 3, $"{x}, {y}");
                }
            }
        }

        // A selection keeps the coordinates and makes the line see-through.
        var (picked, radius) = frame.SelectionCutout(Picture())!.Value;
        Assert.True(picked.Width == 600 && Math.Abs(radius - 10) < 1);
        Assert.True(Alpha(picked, 300, 0) == 0 && Alpha(picked, 300, 1) == 0);
        Assert.True(Alpha(picked, 300, 2) == 255 && Red(picked, 300, 2) == 0);

        // A drag that ended one pixel early on the right and cut the bottom line off gives the same
        // photo, with corners as round, though only the top left one is whole. The radius is read from
        // blended pixels, which Skia rounds differently on x64: under a tenth of a pixel, or 10 levels.
        var whole = frame.ExportCutout(Picture())!.Value;
        var early = frame.ExportCutout(Picture().Cropping(new Rect(0, 0, 599, 298))!)!.Value;
        Assert.Equal(whole.Rect, early.Rect);
        for (var i = 0; i < whole.Image.Pixels.Length; i++)
            Assert.True(Math.Abs(whole.Image.Pixels[i] - early.Image.Pixels[i]) <= 12, $"byte {i}");

        // A pale sky touching the line stays; only the line comes off.
        Assert.Equal(bounds.Inset(2), frame.ExportCutout(Picture(sky: 40))!.Value.Rect);

        // A pale card, a focus ring and a wide frame keep their lines.
        foreach (var kept in new[] { Picture(inside: 0.98), Picture(line: Pen.Srgb(0, 0.48, 1)), Picture(width: 8) })
        {
            var cut = frame.ExportCutout(kept)!.Value;
            Assert.Equal(bounds, cut.Rect);
            Assert.Equal(255, Alpha(cut.Image, 300, 0));
            Assert.NotEqual(cut.Image.ColorAt(300, 150), cut.Image.ColorAt(300, 0));
        }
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
        for (var x = 0; x < 24; x++)
        {
            if (Alpha(cut, x, 0) > 10) Assert.True(Red(cut, x, 0) < Alpha(cut, x, 0) / 2);
        }
        Assert.Null(frame.SelectionCutout(Pick(0)));
        Assert.Null(frame.SelectionCutout(Pick(24, badge: true)));
    }

    [Fact]
    public void AutomaticRoundingOnlyClipsEmptyCornersAndRespectsSquareOverrides()
    {
        var plain = Canvas(_ => { });
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        double Radius(PixelImage image) => frame.Radius(image.Height, image);
        Assert.True(Radius(plain) > 0);
        foreach (var x in new[] { 0, plain.Width - 1 })
        {
            foreach (var y in new[] { 0, plain.Height - 1 })
            {
                var marked = Canvas(pen =>
                {
                    pen.FillColor = Pen.Gray(0);
                    pen.Fill(x, y, 1, 1);
                });
                Assert.Equal(0, Radius(marked));
            }
        }
        var cutout = Canvas(pen => pen.Clear(0, 0, 12, 12));
        Assert.Equal(0, Radius(cutout));
        frame.Rounding = 0;
        Assert.Equal(0, Radius(plain));
        frame.Rounding = null;
        frame.InsetShare = 0;
        Assert.Equal(0, Radius(plain));
        foreach (var background in new[] { Backgrounds.Clean, Backgrounds.Transparent, Backgrounds.Studio })
        {
            frame = new CaptureFrame(background);
            Assert.Equal(0, Radius(plain));
        }
    }

    [Fact]
    public void SoftShadowDoesNotBecomeAnOpaqueHaloAroundAPaleControl()
    {
        var bounds = new Rect(24, 26, 260, 128);
        PixelImage Badge(bool dark, bool extra = false) =>
            Canvas(pen =>
            {
                var paper = dark ? 0.0 : 1.0;
                pen.FillColor = Pen.Plain(paper);
                pen.Fill(0, 0, 600, 300);
                pen.FillColor = Pen.Plain(dark ? 0.1 : 0.9);
                pen.FillRounded(bounds, 32, new Pen.Shadow(4, 12, Pen.Gray(1 - paper, 0.1)));
                // The bottom of a blurred outline can fade over two extra rows.
                var row = 0;
                foreach (var shade in new[] { 0.92, 0.94 })
                {
                    pen.FillColor = Pen.Plain(dark ? 1 - shade : shade);
                    pen.Fill(56, 154 + row, 196, 1);
                    row += 1;
                }
                pen.FillColor = Pen.Plain(paper);
                pen.FillRounded(bounds.Inset(2, 2), 30);
                pen.FillColor = Pen.Plain(1 - paper);
                pen.Fill(130, 65, 12, 55);
                if (extra) pen.Fill(5, 65, 6, 10);
            }).Cropping(new Rect(0, 0, 306, 180))!;
        foreach (var dark in new[] { false, true })
        {
            var frame = new CaptureFrame(Backgrounds.Adaptive);
            var source = Badge(dark);
            var cut = frame.ExportCutout(source)!.Value;
            Assert.Equal(bounds, cut.Rect);
            var selection = frame.SelectionCutout(source)!.Value;
            var saved = frame.ExportCutout(selection.Image)!.Value;
            Assert.Equal(cut.Rect, saved.Rect);
            Assert.Equal(cut.Image.Pixels, saved.Image.Pixels);
            var bytes = selection.Image.Pixels;
            int At(int x, int y, int channel) => bytes[(y * selection.Image.Width + x) * 4 + channel];
            Assert.True(At(18, 90, 3) == 0 && At(130, 160, 3) == 0);
            Assert.True(At(70, 90, 3) == 255 && At(70, 90, 0) == (dark ? 0 : 255));
            Assert.True(At(135, 90, 3) == 255 && At(135, 90, 0) == (dark ? 255 : 0));
            Assert.True(Enumerable.Range(25, 29).Count(y => Enumerable.Range(22, 32).Any(x => At(x, y, 3) >= 1 && At(x, y, 3) <= 254)) > 15);
            Assert.Null(frame.ExportCutout(Badge(dark, extra: true)));
        }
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
        foreach (var x in new[] { 0, cut.Width - 1 })
        {
            foreach (var y in new[] { 0, cut.Height - 1 }) Assert.Equal(0, Alpha(cut, x, y));
        }
        Assert.True(Red(cut, 0, 150) < 200);
    }

    /// <summary>
    /// A page in a browser that rounds only the bottom of it came out with grey bits of the window in
    /// those corners: the window's edge shades them, so they are not of one colour.
    /// </summary>
    [Fact]
    public void PageRoundedAtTheBottomLosesTheShadedWindowBehindIt()
    {
        var image = Canvas(pen =>
        {
            foreach (var corner in new[] { 0, 600 })
            {
                using var shade = SkiaSharp.SKShader.CreateRadialGradient(new SkiaSharp.SKPoint(corner, 300), 26,
                    [Pen.Gray(0.92), Pen.Gray(0.8)], SkiaSharp.SKShaderTileMode.Clamp);
                using var paint = new SkiaSharp.SKPaint { Shader = shade };
                pen.Canvas.DrawRect(SkiaSharp.SKRect.Create(corner == 0 ? 0 : 300, 0, 300, 300), paint);
            }
            pen.Canvas.ClipRoundRect(new SkiaSharp.SKRoundRect(new SkiaSharp.SKRect(0, -100, 600, 300), 26, 26), SkiaSharp.SKClipOperation.Intersect, antialias: true);
            pen.Grain(new Rect(0, 0, 600, 300), baseLevel: 0.3);
        });
        var edges = PhotoEdges.Find(image)!.Value;
        Assert.Equal(new Rect(0, 0, 600, 300), edges.Rect);
        Assert.True(Math.Abs(edges.Radius - 26) <= 3);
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

    /// <summary>
    /// A glass menu pictured alone is grey. It must get the screen's colours inside its own outline
    /// only, the right way up, and never show the window lying over it.
    /// </summary>
    [Fact]
    public void AMenuTakesItsColoursFromTheScreenButKeepsItsOutline()
    {
        var bytes = new byte[40 * 20 * 4];
        for (var i = 0; i < 40 * 20; i++)
        {
            int x = i % 40, y = i / 40;
            var alpha = y >= 4 ? 255 : x < 4 ? 0 : x >= 36 ? 128 : 255;
            for (var c = 0; c < 3; c++) bytes[i * 4 + c] = (byte)(alpha / 2);
            bytes[i * 4 + 3] = (byte)alpha;
        }
        var menu = new PixelImage(40, 20, bytes);
        // The menu lies across the screen's right edge: red above, blue below.
        var screen = Canvas(pen =>
        {
            pen.FillColor = Pen.Srgb(1, 0, 0);
            pen.Fill(0, 0, 600, 110);
            pen.FillColor = Pen.Srgb(0, 0, 1);
            pen.Fill(0, 110, 600, 190);
        });
        Func<int, int, byte[]> At(double left, params Rect[] covers)
        {
            var image = menu.Coloured(screen, new Point(left, 100), covers);
            return (x, y) => image.Pixels[((y * 40 + x) * 4)..((y * 40 + x) * 4 + 4)];
        }
        byte[] red = [255, 0, 0, 255], blue = [0, 0, 255, 255], grey = [127, 127, 127, 255];
        var whole = At(300);
        Assert.Equal(red, whole(20, 2));
        Assert.Equal(blue, whole(20, 17));
        Assert.Equal(new byte[4], whole(1, 1));
        Assert.Equal(new byte[] { 128, 0, 0, 128 }, whole(38, 1));
        var covered = At(300, new Rect(290, 90, 20, 15), new Rect(305, 95, 10, 10));
        Assert.Equal(grey, covered(7, 4));
        Assert.Equal(grey, covered(12, 4));
        Assert.Equal(red, covered(20, 4));
        Assert.Equal(red, covered(7, 6));
        var across = At(580);
        Assert.Equal(red, across(10, 2));
        Assert.Equal(grey, across(30, 2));
    }

    /// <summary>A page of more than one colour, as a chat's wallpaper, with <paramref name="draw"/> on it, cut to <paramref name="area"/>.</summary>
    static PixelImage OnWallpaper(Rect area, Action<Pen> draw) =>
        Canvas(pen =>
        {
            using var blend = SkiaSharp.SKShader.CreateLinearGradient(new(0, 0), new(600, 200),
                [Pen.Srgb(0.86, 0.87, 0.6), Pen.Srgb(0.42, 0.65, 0.53)], SkiaSharp.SKShaderTileMode.Clamp);
            using var paint = new SkiaSharp.SKPaint { Shader = blend };
            pen.Canvas.DrawRect(0, 0, 600, 300, paint);
            draw(pen);
        }).Cropping(area)!;

    static void Fill(Pen pen, Rect rect, double radius, SkiaSharp.SKColor color)
    {
        pen.FillColor = color;
        pen.FillRounded(rect, radius);
    }

    [Fact]
    public void AThingOnAWallpaperLosesThePageButNotItsTailItsWordsOrItsBorder()
    {
        var box = new Rect(60, 60, 400, 90);
        var pale = Pen.Srgb(0.94, 0.99, 0.87);
        var frame = new CaptureFrame(Backgrounds.Adaptive);
        // A bubble whose tail goes past its side, at the bottom right.
        var bubble = OnWallpaper(new Rect(60, 60, 412, 90), pen =>
        {
            Fill(pen, box, 20, pale);
            using var tail = new SkiaSharp.SKPath();
            tail.MoveTo(440, 150);
            tail.LineTo(472, 150);
            tail.QuadTo(460, 146, 460, 120);
            tail.LineTo(440, 120);
            using var paint = new SkiaSharp.SKPaint { Color = pale, IsAntialias = true };
            pen.Canvas.DrawPath(tail, paint);
            pen.FillColor = Pen.Gray(0.1);
            pen.Fill(90, 90, 200, 12);
        });
        foreach (var image in new[] { frame.ExportCutout(bubble)!.Value.Image, frame.SelectionCutout(bubble)!.Value.Image })
        {
            Assert.True(Alpha(image, 1, 1) == 0 && Alpha(image, 1, 88) == 0 && Alpha(image, 408, 20) == 0);
            Assert.True(Alpha(image, 404, 88) == 255 && Alpha(image, 100, 35) == 255 && Alpha(image, 200, 1) == 255);
        }
        // A box with a thin border, with the margin a drag leaves.
        var bordered = OnWallpaper(box.Inset(-10), pen =>
        {
            Fill(pen, box, 14, Pen.Srgb(0.8, 0.1, 0.1));
            Fill(pen, box.Inset(2), 12, pale);
        });
        var cut = frame.ExportCutout(bordered)!.Value;
        Assert.Equal(new Rect(10, 10, 400, 90), cut.Rect);
        Assert.True(Red(cut.Image, 0, 45) > 180 && cut.Image.Pixels[45 * 400 * 4 + 1] < 60);
        // The margin is the person's own until it is shared.
        Assert.Null(frame.SelectionCutout(bordered));
    }

    [Fact]
    public void WhatIsBesideAThingOnAWallpaperIsNeverCutOff()
    {
        var box = new Rect(60, 80, 400, 90);
        var pale = Pen.Gray(1);
        static void Words(Pen pen, double x, double y)
        {
            pen.FillColor = Pen.Gray(0.15);
            for (var i = 0; i < 8; i++) pen.Fill(x + i * 9, y, 5, 10);
        }
        var name = OnWallpaper(new Rect(60, 58, 400, 112), pen => { Fill(pen, box, 16, pale); Words(pen, 62, 62); });
        var reaction = OnWallpaper(new Rect(60, 80, 400, 104), pen =>
        {
            Fill(pen, box, 16, pale);
            Fill(pen, new Rect(80, 160, 90, 24), 12, Pen.Gray(0.8));
            Words(pen, 88, 171);
        });
        var bar = OnWallpaper(new Rect(54, 80, 406, 90), pen =>
        {
            Fill(pen, box, 0, pale);
            Fill(pen, new Rect(54, 80, 6, 90), 0, Pen.Srgb(0.9, 0.2, 0.2));
        });
        foreach (var (what, image) in new[] { ("name", name), ("reaction", reaction), ("bar", bar) })
        {
            // Rounding the outer corners of all of it is fine. Taking a side off is not.
            var rect = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(image)?.Rect;
            Assert.True(rect == null || rect == image.Bounds, what);
            Assert.True(new CaptureFrame(Backgrounds.Adaptive).SelectionCutout(image) == null, what);
        }
    }

    /// <summary>A white card on a white page: past its thin line, white belongs to the card.</summary>
    [Fact]
    public void ThinBorderOnAPageOfTheCardsColourKeepsTheInsideWhole()
    {
        var bounds = new Rect(64, 10, 472, 280);
        foreach (var line in new[] { 1.0, 2, 3 })
        {
            foreach (var radius in new[] { 12.0, 20, 28 })
            {
                var page = Canvas(pen =>
                {
                    Fill(pen, bounds, radius, Pen.Gray(0.88));
                    Fill(pen, bounds.Inset(line), radius - line, Pen.Gray(1));
                    pen.FillColor = Pen.Srgb(0, 0.7, 0.8);
                    pen.Fill(bounds.Inset(60, 100));
                });
                var cut = new CaptureFrame(Backgrounds.Studio).ExportCutout(page.Cropping(bounds)!)!.Value.Image;
                var holes = 0;
                for (var y = 0; y < cut.Height; y++)
                {
                    for (var x = 0; x < cut.Width; x++)
                    {
                        double dx = Math.Max(0, radius - Math.Min(x, cut.Width - 1 - x) - 0.5), dy = Math.Max(0, radius - Math.Min(y, cut.Height - 1 - y) - 0.5);
                        if (Math.Sqrt(dx * dx + dy * dy) < radius - 1.5 && Alpha(cut, x, y) < 255) holes += 1;
                    }
                }
                Assert.True(holes == 0, $"line {line}, radius {radius}: {holes}");
                Assert.Equal(0, Alpha(cut, 0, 0));
            }
        }
    }

    /// <summary>
    /// Prevents a button losing its border on the curves or where the pick cut it off, keeping page
    /// round it, and getting ends it never had.
    /// </summary>
    [Fact]
    public void AButtonKeepsItsWholeBorderHoweverItWasPicked()
    {
        SkiaSharp.SKColor page = Pen.Gray(0.96), white = Pen.Gray(1), line = Pen.Srgb(0.1, 0.3, 0.8);
        var box = new Rect(60, 60, 200, 76);
        PixelImage Pick(Rect area, Action<Pen> draw) =>
            PixelImage.Draw(400, 240, canvas =>
            {
                var pen = new Pen(canvas) { FillColor = page };
                pen.Fill(0, 0, 400, 240);
                draw(pen);
            }).Cropping(area)!;
        void Button(Pen pen, double radius)
        {
            Fill(pen, box, radius, line);
            Fill(pen, box.Inset(2), radius - 2, white);
        }
        foreach (var radius in new[] { 12.0, 38 })
        {
            // Loose and off to one side, exact, and with both ends shaved off.
            foreach (var (name, area) in new[] { ("loose", new Rect(48, 50, 260, 110)), ("exact", box), ("short", box.Inset(2, 0)) })
            {
                var image = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(Pick(area, pen => Button(pen, radius)))!.Value.Image;
                Assert.True(image.Width == 200 && image.Height == 76, $"{name} {radius}");
                bool IsLine(int x, int y) => Alpha(image, x, y) > 250 && Red(image, x, y) < 90;
                Assert.True(Alpha(image, 0, 0) == 0 && IsLine(0, 38) && IsLine(199, 38) && IsLine(100, 0) && IsLine(100, 75), $"{name} {radius}");
                // On the diagonal, the border is met before the inside.
                var first = Enumerable.Range(0, 38).First(i => Alpha(image, i, i) > 250);
                Assert.True(IsLine(first, first), $"{name} {radius}");
            }
        }
        // Cut off in the middle, it goes on there: that side stays square.
        var half = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(Pick(new Rect(60, 60, 120, 76), pen => Button(pen, 12)))!.Value.Image;
        Assert.True(half.Width == 120 && Alpha(half, 0, 0) == 0 && Alpha(half, 119, 0) == 255 && Alpha(half, 119, 75) == 255);
    }

    /// <summary>
    /// Prevents a row of a table becoming a box with made-up ends, a word being cut like a card, and
    /// a stripe along the top of a card being taken for page.
    /// </summary>
    [Fact]
    public void WhatOnlyLooksLikeABoxIsLeftAlone()
    {
        SkiaSharp.SKColor white = Pen.Gray(1), dark = Pen.Gray(0.1);
        static PixelImage Picture(SkiaSharp.SKColor page, Action<Pen> draw) =>
            PixelImage.Draw(220, 90, canvas =>
            {
                var pen = new Pen(canvas) { FillColor = page };
                pen.Fill(0, 0, 220, 90);
                draw(pen);
            });
        var row = Picture(white, pen =>
        {
            pen.FillColor = Pen.Gray(0.85);
            foreach (var y in new[] { 10, 78 }) pen.Fill(0, y, 220, 2);
            pen.FillColor = dark;
            for (var i = 0; i < 6; i++) pen.Fill(60 + i * 14, 36, 9, 18);
        });
        if (new CaptureFrame(Backgrounds.Adaptive).ExportCutout(row) is { } cut)
        {
            Assert.True(cut.Image.Width <= 220);
            Assert.Equal(255, Alpha(cut.Image, 0, 0));
        }
        var word = Picture(white, pen =>
        {
            for (var i = 0; i < 5; i++) Fill(pen, new Rect(30 + i * 32, 20, 26, 50), 13, dark);
        });
        Assert.Null(new CaptureFrame(Backgrounds.Adaptive).ExportCutout(word));
        var card = Picture(Pen.Gray(0.6), pen =>
        {
            Fill(pen, new Rect(0, -20, 220, 110), 10, white);
            pen.FillColor = Pen.Srgb(0.1, 0.7, 0.5);
            pen.Fill(0, 0, 220, 8);
        });
        var rect = new CaptureFrame(Backgrounds.Adaptive).ExportCutout(card)?.Rect;
        Assert.True(rect == null || rect.Value.Height == 90);
    }
}
