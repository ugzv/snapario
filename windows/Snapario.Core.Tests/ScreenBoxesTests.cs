using static Snapario.Core.ScreenBox;
using static Snapario.Core.Tests.PictureDrawing;

namespace Snapario.Core.Tests;

public class ScreenBoxesTests
{
    /// <summary>
    /// A made-up screen: a white card with a thin border on a grey page, a button on it, a faint
    /// capsule with soft ends, and a line of letter-like strokes.
    /// </summary>
    static PixelImage Screen() => PixelImage.Draw(400, 300, canvas =>
    {
        var pen = new Pen(canvas);
        void Fill(Rect rect, double grey, double radius = 0)
        {
            pen.FillColor = Pen.Plain(grey);
            pen.FillRounded(rect, radius);
        }
        Fill(new Rect(0, 0, 400, 300), 0.93);
        Fill(new Rect(39, 29, 322, 162), 0.8);
        Fill(new Rect(40, 30, 320, 160), 1);
        Fill(new Rect(260, 140, 80, 30), 0.2, radius: 8);
        Fill(new Rect(40, 220, 160, 44), 0.89, radius: 22);
        for (var letter = 0; letter < 12; letter++) Fill(new Rect(60 + letter * 9, 60, 6, 12), 0.1);
    });

    static List<ScreenBox> Seen(PixelImage image) => ScreenBoxes.Find(image, new Size(600, 300));

    /// <summary>
    /// A circular button used to be lost among the details of its icon. Its empty
    /// corners belong to the card behind it.
    /// </summary>
    [Fact]
    public void RoundButtonIsSelectableWithoutItsEmptyCorners()
    {
        var button = new Rect(120, 80, 48, 48);
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.15);
            pen.FillEllipse(button.X, button.Y, button.Width, button.Height);
            pen.FillColor = Pen.Gray(1);
            pen.Fill(134, 102, 20, 4);
            pen.Fill(142, 94, 4, 20);
        });
        var boxes = Seen(image);
        var centre = SmartSelect.Levels(new Point(144, 104), boxes, null);
        var pick = centre.First(b => b.Kind == Kinds.Surface && b.Rect.IsClose(button, 2));
        Assert.Equal(pick, centre[SmartSelect.Likely(centre)]);
        var corner = SmartSelect.Levels(new Point(122, 82), boxes, null);
        Assert.DoesNotContain(pick, corner);
    }

    /// <summary>A short pill with an icon has too little straight border to look rectangular.</summary>
    [Fact]
    public void CompactPillKeepsBothEndsAtRetinaScale()
    {
        var image = Canvas(pen =>
        {
            var pill = new Rect(80, 80, 84, 64);
            pen.FillColor = Pen.Gray(0.9);
            pen.FillRounded(pill, 32);
            pen.FillColor = Pen.Gray(0.1);
            pen.Fill(110, 100, 24, 24);
        });
        var boxes = ScreenBoxes.Find(image, new Size(300, 150));
        var levels = SmartSelect.Levels(new Point(60, 56), boxes, null);
        var pick = levels.First(b => b.Kind == Kinds.Surface && b.Rect.Width == 42);
        Assert.Equal(16, pick.CornerRadius);
        Assert.Equal(pick, levels[SmartSelect.Likely(levels)]);
    }

    /// <summary>
    /// A fixed highlight radius would round off a square card and cut across the ends
    /// of a pill. Moving the result into screen coordinates must keep the same curve.
    /// </summary>
    [Fact]
    public void CornerRadiusFollowsTheOutline()
    {
        var boxes = ScreenBoxes.Find(Screen(), new Size(400, 300));
        foreach (var (rect, radius) in new[]
        {
            (new Rect(39, 29, 322, 162), 0.0), (new Rect(260, 140, 80, 30), 8.0), (new Rect(40, 220, 160, 44), 22.0),
        })
        {
            var box = boxes.First(b => b.Rect.IsClose(rect, 2));
            var measured = box.Offset(30, 40).CornerRadius!.Value;
            Assert.True(Math.Abs(measured - radius) <= 2);
        }
    }

    /// <summary>Each case: what should be seen, and where.</summary>
    public static IEnumerable<object[]> SeenCases()
    {
        yield return ["the card, with its border", new Rect(39, 29, 322, 162), Kinds.Surface];
        yield return ["the button", new Rect(260, 140, 80, 30), Kinds.Surface];
        // Prevents: a faint pill running into the page and never being found.
        yield return ["the faint capsule", new Rect(40, 220, 160, 44), Kinds.Surface];
        // Prevents: letters seen one by one instead of as a line.
        yield return ["the line of text", new Rect(60, 60, 105, 12), Kinds.Content];
    }

    /// <summary>
    /// Prevents: a window behind lending its things to the one in front, or being read at all
    /// when none of it shows.
    /// </summary>
    [Fact]
    public void WindowsAreReadByThemselves()
    {
        var screen = new Rect(0, 0, 400, 300);
        var front = new Rect(0, 0, 200, 300);
        var covered = new Rect(20, 20, 100, 100);
        var beside = new Rect(150, 0, 600, 300);
        var parts = ScreenBoxes.Parts(screen, [front, covered, beside]);
        Assert.Equal([front, new Rect(150, 0, 250, 300), screen], parts.Select(p => p.Rect));
        Assert.Equal([front, covered], parts[1].Front);
    }

    [Theory]
    [MemberData(nameof(SeenCases))]
    public void ThingsOnScreen(string name, Rect rect, Kinds kind)
    {
        var found = ScreenBoxes.Find(Screen(), new Size(400, 300));
        Assert.True(found.Any(b => b.Kind == kind && b.Rect.IsClose(rect, 2)), $"{name}: {string.Join(", ", found.Select(b => b.Rect))}");
    }

    // MARK: Photos and rows

    /// <summary>Prevents: a photo cut in two by the soft margin beside it, which gave a capture of half a face.</summary>
    [Fact]
    public void APhotoIsOneThing()
    {
        var image = Canvas(pen =>
        {
            // A card with a thin border and a soft backdrop, as a carousel has, on a white page.
            pen.FillColor = Pen.Gray(0.8);
            pen.Fill(39, 39, 302, 202);
            pen.FillColor = Pen.Srgb(0.93, 0.92, 0.91);
            pen.Fill(40, 40, 300, 200);
            pen.Grain(new Rect(120, 40, 150, 200), baseLevel: 0.66);
        });
        var found = Seen(image);
        var photo = new Rect(120, 40, 150, 200);
        var all = string.Join(", ", found.Select(b => b.Rect));
        // The photo, or its soft frame, is one picture.
        Assert.True(found.Any(b => b.Kind == Kinds.Picture && b.Rect.Inset(-3, -3).Contains(photo)), all);
        // Nothing is left of its margins or runs from them part-way into it.
        Assert.False(found.Any(b => b.Kind != Kinds.Picture && photo.Inset(-40, 0).Intersects(b.Rect) && b.Rect.Width < 300), all);
    }

    /// <summary>
    /// Prevents: a photo with a smooth half, such as a bed with white sheets, picked as the half
    /// that has detail. Writing over the plain page beside a picture must not be taken into it.
    /// </summary>
    [Fact]
    public void APhotoWithASmoothHalfIsWhole()
    {
        Rect photo = new(60, 60, 240, 160), drawing = new(380, 60, 80, 160);
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Srgb(0.86, 0.84, 0.8);
            pen.Fill(photo);
            pen.Grain(new Rect(60, 60, 136, 160));
            // A soft fold across the smooth part, as a sheet has.
            pen.FillColor = Pen.Srgb(0.8, 0.78, 0.75);
            pen.Fill(196, 130, 104, 40);
            // A drawing with grain and no edge, and words right beside it.
            pen.Grain(drawing);
            for (var line = 0; line < 6; line++) Write(pen, 464, 70 + line * 24, words: 2);
        });
        var pictures = Seen(image).Where(b => b.Kind == Kinds.Picture).Select(b => b.Rect).ToList();
        var all = string.Join(", ", pictures);
        Assert.True(pictures.Any(p => p.IsClose(photo, 2)), all);
        Assert.True(pictures.Any(p => p.IsClose(drawing, 2)), all);
    }

    /// <summary>
    /// A thumbnail with smooth sky and ground used to give two different crops depending
    /// on which half the pointer was over. Only the small button has edges of its own.
    /// </summary>
    [Fact]
    public void ThumbnailBandsAreNotButtons()
    {
        var photo = new Rect(80, 80, 128, 96);
        var button = new Rect(130, 118, 28, 20);
        var image = Canvas(pen =>
        {
            pen.Grain(photo);
            pen.FillColor = Pen.Gray(0.1);
            foreach (var y in new[] { 80, 146 }) pen.Fill(84, y, 120, 30);
            pen.FillColor = Pen.Gray(0.95);
            pen.Fill(button);
        });
        var boxes = Seen(image);
        foreach (var (point, expected) in new[]
        {
            (new Point(100, 90), photo), (new Point(100, 165), photo), (new Point(button.MidX, button.MidY), button),
        })
        {
            var levels = SmartSelect.Levels(point, boxes, null);
            Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(expected, 2), string.Join(", ", levels.Select(l => l.Rect)));
        }
    }

    /// <summary>
    /// Without a hover background, scrolling up from a thumbnail used to skip the post
    /// and go straight to the page. A divider in the other column must not cut the post.
    /// </summary>
    [Fact]
    public void FeedPostsBetweenDividersAreReachable()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.75);
            pen.Fill(0, 29, 600, 1);
            foreach (var y in new[] { 145, 260 }) pen.Fill(50, y, 320, 1);
            // Closely spaced rules in a table lower down must not reach up to the header.
            foreach (var y in new[] { 160, 190, 220, 250 }) pen.Fill(75, y, 130, 1);
            pen.Fill(390, 80, 180, 1);
            foreach (var y in new[] { 50, 165 })
            {
                pen.Fill(65, y, 140, 12);
                pen.Grain(new Rect(250, y, 96, 72));
            }
        });
        var boxes = Seen(image);
        Assert.DoesNotContain(boxes, b => b.Rect.IsClose(new Rect(75, 30, 130, 130), 2));
        foreach (var y in new[] { 30, 146 })
        {
            var levels = SmartSelect.Levels(new Point(300, y + 50), boxes, null);
            var post = new Rect(50, y, 320, 114);
            Assert.Equal(Kinds.Picture, levels[SmartSelect.Likely(levels)].Kind);
            Assert.True(levels.Count > 1 && levels[1].Rect.IsClose(post, 2));
        }
    }

    /// <summary>A product image next to a label used to select the entire pill or its curved end.</summary>
    [Fact]
    public void LargeIconInAPillIsSelectable()
    {
        var pill = new Rect(60, 80, 220, 48);
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.9);
            pen.FillRounded(pill, 24);
            pen.FillColor = Pen.Gray(0.3);
            pen.FillEllipse(80, 87, 26, 34);
            pen.FillColor = Pen.Gray(0.1);
            for (var i = 0; i < 14; i++) pen.Fill(124 + i * 9, 98, 6, 12);
        });
        var boxes = Seen(image);
        var levels = SmartSelect.Levels(new Point(92, 105), boxes, null);
        Assert.Equal(Kinds.Picture, levels[SmartSelect.Likely(levels)].Kind);
        Assert.Contains(levels, l => l.Rect.IsClose(pill, 2));
        var text = SmartSelect.Levels(new Point(155, 105), boxes, null);
        Assert.True(text[SmartSelect.Likely(text)].Rect.IsClose(pill, 2));
    }

    /// <summary>A tilted print should keep the whole frame even when its photo fills only the middle.</summary>
    [Fact]
    public void PhotoKeepsItsTiltedBorder()
    {
        var image = Canvas(pen =>
        {
            pen.Canvas.Save();
            pen.Canvas.Translate(200, 150);
            pen.Canvas.RotateRadians(0.15f);
            pen.StrokeColor = Pen.Gray(0.3);
            pen.Stroke(new Rect(-80, -80, 160, 160), 4);
            pen.Canvas.Restore();
            pen.Grain(new Rect(140, 90, 120, 120));
        });
        var boxes = Seen(image);
        var levels = SmartSelect.Levels(new Point(200, 150), boxes, null);
        var frame = new Rect(107, 57, 186, 186);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(frame, 3), string.Join(", ", levels.Select(l => l.Rect)));
    }

    /// <summary>Prevents: a row of photos taken as one thing.</summary>
    [Fact]
    public void PhotosApartAreApart()
    {
        var image = Canvas(pen =>
        {
            foreach (var x in new[] { 40, 190, 340 }) pen.Grain(new Rect(x, 60, 130, 130));
        });
        Assert.Equal(3, Seen(image).Count(b => b.Kind == Kinds.Picture));
    }

    /// <summary>Prevents: a gentle gradient taken for a photo, which hid the writing laid over it.</summary>
    [Fact]
    public void AGradientIsNoPicture()
    {
        var image = Canvas(pen =>
        {
            for (var x = 0; x < 600; x++)
            {
                pen.FillColor = Pen.Gray(0.1 + (double)x / 600 * 0.15);
                pen.Fill(x, 40, 1, 200);
            }
            pen.FillColor = Pen.Gray(1);
            for (var letter = 0; letter < 10; letter++) pen.Fill(100 + letter * 9, 100, 6, 14);
        });
        var found = Seen(image);
        Assert.DoesNotContain(found, b => b.Kind == Kinds.Picture);
        Assert.True(found.Any(b => b.Kind == Kinds.Content && b.Rect.IsClose(new Rect(100, 100, 87, 14), 3)), string.Join(", ", found.Select(b => b.Rect)));
    }

    /// <summary>A lightly textured background used to hide every line of text on the page.</summary>
    [Fact]
    public void GrainOnAPageDoesNotHideItsHeading()
    {
        var title = new Rect(180, 120, 220, 32);
        var image = Canvas(pen =>
        {
            var page = new Rect(0, 0, 600, 300);
            pen.Grain(page);
            pen.FillColor = Pen.Gray(1, 0.8);
            pen.Fill(page);
            pen.FillColor = Pen.Gray(0.1);
            for (var i = 0; i < 10; i++) pen.Fill(180 + i * 22, 120, 20, 32);
        });
        Assert.Contains(Seen(image), b => b.Kind == Kinds.Content && b.Rect.IsClose(title, 3));
    }

    /// <summary>Prevents: a bar of separate links taken as one line, because one button on it is taller.</summary>
    [Fact]
    public void SeparateLinksAreSeparate()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            for (var link = 0; link < 5; link++) pen.Fill(40 + link * 90, 50, 50, 11);
            pen.Fill(500, 42, 60, 28);
        });
        var contents = Seen(image).Where(b => b.Kind == Kinds.Content).Select(b => b.Rect.Width).ToList();
        var widest = contents.Count > 0 ? contents.Max() : 0;
        Assert.True(widest < 120, $"widest {widest}");
    }

    /// <summary>Strokes the size of letters. Every word has one letter more than the last, from two to seven.</summary>
    static void Write(Pen pen, int x, int y, int words, double letter = 7, double space = 5)
    {
        pen.FillColor = Pen.Gray(0.1);
        double at = x;
        for (var word = 0; word < words; word++)
        {
            for (var i = 0; i < 2 + word % 6; i++)
            {
                pen.Fill(at.Rounded(), y, 5, 11);
                at += letter;
            }
            at += space;
        }
    }

    /// <summary>Prevents: a photo and its caption on a plain page only being reachable as the whole page.</summary>
    [Fact]
    public void PhotoWithItsCaptionIsReachable()
    {
        var image = Canvas(pen =>
        {
            foreach (var x in new[] { 40, 230, 420 })
            {
                pen.Grain(new Rect(x, 40, 140, 100));
                Write(pen, x, 152, 3);
            }
        });
        var levels = SmartSelect.Levels(new Point(300, 90), Seen(image), null);
        Assert.Equal(Kinds.Picture, levels[0].Kind);
        Assert.True(levels.Any(l => l.Rect.IsClose(new Rect(230, 40, 140, 123), 3)), string.Join(", ", levels));
    }

    /// <summary>Prevents: a product on a plain tile picked as one piece of the product.</summary>
    [Fact]
    public void ProductOnAPlainTileIsThePicture()
    {
        var tile = new Rect(60, 40, 200, 200);
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.95);
            pen.FillRounded(tile, 12);
            // A box seen from its corner: a top and two sides, each of one colour.
            foreach (var (grey, corners) in new (double, (double, double)[])[]
            {
                (0.75, [(100, 90), (170, 70), (225, 95), (150, 120)]),
                (0.35, [(100, 90), (150, 120), (152, 215), (104, 180)]),
                (0.2, [(150, 120), (225, 95), (220, 185), (152, 215)]),
            })
            {
                pen.FillColor = Pen.Gray(grey);
                pen.FillPolygon(corners);
            }
        });
        var levels = SmartSelect.Levels(new Point(160, 140), Seen(image), null);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(tile, 2), string.Join(", ", levels));
    }

    /// <summary>
    /// Prevents: two neighbouring rows of a list, or the whole list, picked for one of them. Rows
    /// with no capitals or no descenders leave uneven blanks between evenly set lines.
    /// </summary>
    [Fact]
    public void RowsOfAListAreApart()
    {
        int[] rows = [3, 6, 2, 4, 3, 6];
        var image = Canvas(pen =>
        {
            for (var row = 0; row < rows.Length; row++)
            {
                Write(pen, 60, 40 + row * 20, rows[row]);
                if (row % 2 == 0) pen.Fill(74, 40 + row * 20, 4, 15);
            }
        });
        var boxes = Seen(image);
        for (var row = 0; row < rows.Length; row++)
        {
            var levels = SmartSelect.Levels(new Point(70, 45 + row * 20), boxes, null);
            Assert.True(levels[SmartSelect.Likely(levels)].Rect.Height <= 16, $"row {row}: {string.Join(", ", levels)}");
        }
    }

    /// <summary>
    /// Prevents: a line in a terminal picked one word at a time. Its spaces are as wide as a
    /// letter, which on a page is enough to part two links.
    /// </summary>
    [Fact]
    public void TerminalLineIsWhole()
    {
        var image = Canvas(pen =>
        {
            for (var line = 0; line < 8; line++) Write(pen, 24 + line % 3 * 8, 20 + line * 34, 10 - line % 2, letter: 8, space: 8);
        });
        var boxes = Seen(image);
        foreach (var x in new[] { 40, 120, 300 })
        {
            var levels = SmartSelect.Levels(new Point(x, 25), boxes, null);
            Assert.True(levels[SmartSelect.Likely(levels)].Rect.Width > 380, $"{x}: {string.Join(", ", levels)}");
        }
    }

    /// <summary>
    /// A link in prose, a title beside a muted source, and a time beside a separator
    /// should each be selectable without the rest of the line.
    /// </summary>
    [Fact]
    public void InlineLabelsKeepTheirOwnBoundaries()
    {
        var image = Canvas(pen =>
        {
            void Words(int x, int y, int count, SkiaSharp.SKColor colour)
            {
                pen.FillColor = colour;
                for (var i = 0; i < count; i++) pen.Fill(x + i * 8, y, 5, 12);
            }
            var black = Pen.Gray(0.1);
            var muted = Pen.Gray(0.55);
            Words(40, 40, 8, black);
            Words(108, 40, 8, Pen.Srgb(0.1, 0.3, 0.85));
            Words(176, 40, 10, black);
            Words(40, 90, 14, black);
            Words(156, 90, 9, muted);
            Words(40, 140, 7, muted);
            pen.Fill(100, 138, 1, 16);
            Words(108, 140, 6, muted);
        });
        var boxes = Seen(image);
        foreach (var (x, y, width) in new[] { (108, 40, 61), (40, 90, 109), (156, 90, 69), (40, 140, 53) })
        {
            var rect = new Rect(x, y, width, 12);
            var levels = SmartSelect.Levels(new Point(rect.MidX, rect.MidY), boxes, null);
            Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(rect, 2), string.Join(", ", levels));
        }
    }

    [Fact]
    public void ParagraphKeepsShortLastLineAcrossWiderLeading()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            var row = 0;
            foreach (var length in new[] { 36, 34, 36, 8 })
            {
                for (var i = 0; i < length; i++) pen.Fill(80 + i * 8, 40 + row * 24, 5, 12);
                row += 1;
            }
        });
        var levels = SmartSelect.Levels(new Point(150, 70), Seen(image), null);
        Assert.NotEmpty(levels);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(new Rect(80, 40, 285, 84), 3));
    }

    [Fact]
    public void SlantedPanelEdgeDoesNotSwallowItsLabel()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.2);
            pen.FillPolygon((310, 50), (600, 50), (600, 270), (220, 270));
            pen.FillColor = Pen.Gray(1);
            for (var i = 0; i < 15; i++) pen.Fill(360 + i * 9, 115, 5, 16);
        });
        Assert.Contains(Seen(image), b => b.Rect.IsClose(new Rect(360, 115, 131, 16), 2));
    }

    [Fact]
    public void IllustrationStraddlingACardIsOneTarget()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.9);
            pen.Fill(125, 145, 350, 155);
            pen.FillColor = Pen.Srgb(0.2, 0.4, 0.85);
            pen.FillEllipse(210, 55, 180, 180);
            pen.FillColor = Pen.Srgb(0.9, 0.4, 0.1);
            pen.FillEllipse(245, 100, 115, 100);
            // Detail wider than the silhouette where it crosses the panel.
            pen.Fill(195, 88, 210, 15);
        });
        var boxes = Seen(image);
        foreach (var y in new[] { 90, 145, 190 })
        {
            var levels = SmartSelect.Levels(new Point(300, y), boxes, null);
            Assert.NotEmpty(levels);
            Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(new Rect(195, 55, 210, 180), 4), $"{y}: {string.Join(", ", levels)}");
        }
    }

    [Fact]
    public void PairedLinkAndSubtitleRemainSeparateInsideACompactPanel()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.93);
            pen.Fill(120, 50, 168, 60);
            var row = 0;
            foreach (var ink in new[] { Pen.Srgb(0.1, 0.3, 1), Pen.Gray(0.1) })
            {
                pen.FillColor = ink;
                for (var i = 0; i < 15; i++) pen.Fill(145 + i * 8, 60 + row * 26, 5, 14);
                row += 1;
            }
        });
        var boxes = Seen(image);
        foreach (var y in new[] { 67, 93 })
        {
            var levels = SmartSelect.Levels(new Point(180, y), boxes, null);
            Assert.NotEmpty(levels);
            var pick = levels[SmartSelect.Likely(levels)];
            Assert.True(pick.Rect.Height < 37 && pick.Rect.Width >= 155);
            Assert.Contains(levels, l => l.Rect.Height >= 57 && l.Rect.Width < 175);
        }
    }

    [Fact]
    public void PhotoCaptionRequiresTwoAlignedLinesAndKeepsPhotoReachable()
    {
        var photo = new Rect(60, 30, 320, 245);
        var image = Canvas(pen =>
        {
            pen.Grain(photo, baseLevel: 0.3);
            pen.FillColor = Pen.Gray(1);
            var row = 0;
            foreach (var count in new[] { 18, 14 })
            {
                for (var i = 0; i < count; i++) pen.Fill(80 + i * 10, 208 + row * 26, 6, 17);
                row += 1;
            }
        });
        var boxes = Seen(image);
        var levels = SmartSelect.Levels(new Point(110, 220), boxes, null);
        Assert.NotEmpty(levels);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect.Width < 220);
        Assert.Contains(levels, l => l.Kind == Kinds.Picture && l.Rect.IsClose(photo, 3));
        var above = SmartSelect.Levels(new Point(90, 100), boxes, null);
        Assert.Equal(Kinds.Picture, above[SmartSelect.Likely(above)].Kind);
    }

    [Fact]
    public void BorderlessHeaderStaysSeparateFromPageAndKeepsItsControls()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.3);
            foreach (var x in new[] { 20, 200, 470, 520 })
            {
                for (var i = 0; i < 4; i++) pen.Fill(x + i * 9, 17, 6, 20);
            }
            pen.Fill(60, 82, 170, 20);
        });
        var boxes = Seen(image);
        var header = SmartSelect.Levels(new Point(12, 6), boxes, null);
        Assert.Contains(header, l => l.Rect.Width == 600 && l.Rect.Height >= 50 && l.Rect.Height <= 60);
        var link = SmartSelect.Levels(new Point(208, 23), boxes, null);
        Assert.True(link.Count > 0 && link[0].Rect.Width < 80);
    }

    [Fact]
    public void PanelConnectedToHeaderCanBePickedByItsEmptyMargin()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            pen.Fill(0, 0, 600, 40);
            pen.Fill(30, 40, 150, 114);
            // A decoration touching the lower corner extends the bottom rule.
            pen.Fill(180, 154, 25, 30);
            pen.FillColor = Pen.Gray(1);
            pen.Fill(60, 80, 84, 26);
        });
        var boxes = Seen(image);
        Assert.Contains(boxes, b => b.Rect.IsClose(new Rect(30, 40, 150, 114), 3));
    }

    [Fact]
    public void ClippedCardsEndAtFloatingFooterEvenWithOpenBottomEdges()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.45);
            foreach (var x in new[] { 32, 212, 392 })
            {
                pen.Fill(x, 140, 155, 1);
                foreach (var side in new[] { x, x + 154 }) pen.Fill(side, 143, 1, 102);
            }
            pen.FillColor = Pen.Gray(0.8);
            pen.Fill(0, 245, 600, 55);
        });
        var boxes = Seen(image);
        Assert.Contains(boxes, b => b.Rect.IsClose(new Rect(212, 140, 155, 105), 3));
        Assert.DoesNotContain(boxes, b => b.Rect.MinY >= 139 && b.Rect.MinY <= 142 && b.Rect.MaxY > 245);
    }

    [Fact]
    public void ChecklistKeepsEachMarkerWithItsOwnLine()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            foreach (var y in new[] { 70, 96, 122 })
            {
                pen.FillEllipse(30, y + 3, 9, 9);
                for (var i = 0; i < 28; i++) pen.Fill(55 + i * 9, y, 6, 15);
            }
        });
        var boxes = Seen(image);
        var levels = SmartSelect.Levels(new Point(150, 102), boxes, null);
        Assert.NotEmpty(levels);
        var row = levels[SmartSelect.Likely(levels)].Rect;
        Assert.True(row.Contains(new Point(34, 103)));
        Assert.True(row.MaxY < 122 && row.MinY > 85);
    }

    [Fact]
    public void SpaceBetweenDisplayWordsStillSelectsTheHeading()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            // Draw two words in thick H-shaped strokes. A row of filled rectangles is a toolbar.
            foreach (var start in new[] { 46, 234 })
            {
                for (var i = 0; i < 4; i++)
                {
                    var x = start + i * 41;
                    pen.Fill(x, 58, 9, 55);
                    pen.Fill(x + 26, 58, 9, 55);
                    pen.Fill(x, 80, 35, 10);
                }
            }
        });
        var boxes = Seen(image);
        var levels = SmartSelect.Levels(new Point(218, 80), boxes, null);
        Assert.NotEmpty(levels);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(new Rect(46, 58, 346, 55), 3), string.Join(", ", boxes));
    }

    [Fact]
    public void WideButtonOnLargePhotoIsNotMistakenForAStripOfBackground()
    {
        var button = new Rect(126, 180, 248, 40);
        var image = Canvas(pen =>
        {
            pen.Grain(new Rect(0, 0, 600, 300), baseLevel: 0.45);
            pen.FillColor = Pen.Gray(0.9);
            pen.Fill(button);
        });
        var levels = SmartSelect.Levels(new Point(210, 200), Seen(image), null);
        Assert.NotEmpty(levels);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect.IsClose(button, 3));
    }
}
