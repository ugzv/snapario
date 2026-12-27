using static Snapario.Core.ScreenBox;

namespace Snapario.Core.Tests;

public class SmartSelectTests
{
    static ScreenBox Surface(double x, double y, double width, double height) => new(new Rect(x, y, width, height), Kinds.Surface);

    static ScreenBox Content(double x, double y, double width, double height) => new(new Rect(x, y, width, height), Kinds.Content);

    static ScreenBox Picture(double x, double y, double width, double height) => new(new Rect(x, y, width, height), Kinds.Picture);

    static ScreenBox Group(double x, double y, double width, double height) => new(new Rect(x, y, width, height), Kinds.Group);

    static readonly ScreenBox Card = Surface(100, 100, 600, 300);

    /// <summary>Each case: what is on screen, where the pointer is, and what a click should take.</summary>
    public static IEnumerable<object[]> PickCases()
    {
        static object[] Case(string name, ScreenBox[] boxes, Point point, Rect expected) => [name, boxes, point, expected];
        yield return Case("the whole toolbar does not swallow a distinct item", [Content(150, 40, 85, 24), Content(70, 40, 1040, 24)],
            new(180, 50), new(150, 40, 85, 24));
        yield return Case("a headline stays separate from body copy", [Content(80, 90, 262, 92), Content(80, 90, 270, 180)],
            new(160, 110), new(80, 90, 262, 92));
        yield return Case("a tiny background behind part of a heading is not a button", [Surface(130, 90, 40, 16), Content(50, 90, 175, 18)],
            new(150, 95), new(50, 90, 175, 18));
        yield return Case("a short label does not expand across a wide navigation cell",
            [Surface(80, 0, 204, 42), Content(170, 15, 24, 12)], new(180, 20), new(170, 15, 24, 12));
        yield return Case("a line in the middle of a centered paragraph belongs to the paragraph",
            [Content(60, 110, 510, 100), Content(204, 151, 222, 14)], new(260, 157), new(60, 110, 510, 100));
        yield return Case("a tall texture fragment inside a banner takes the banner",
            [Surface(0, 60, 920, 300), Content(110, 63, 809, 294), Content(601, 62, 316, 296)], new(880, 340), new(0, 60, 920, 300));
        // Prevents: a click on a button's word taking the word alone.
        yield return Case("a label stands for its button", [Card, Surface(500, 330, 90, 32), Content(520, 340, 50, 12)],
            new(540, 346), new(500, 330, 90, 32));
        // Prevents: a click on a paragraph taking one of its lines.
        yield return Case("a line stands for its paragraph", [Card, Content(120, 150, 400, 48), Content(120, 150, 400, 20)],
            new(200, 158), new(120, 150, 400, 48));
        // Prevents: a line of small text being skipped for the card around it.
        yield return Case("a lone line is itself", [Card, Content(120, 150, 400, 12)],
            new(200, 155), new(120, 150, 400, 12));
        yield return Case("a link does not select a whole navigation bar", [Content(380, 78, 43, 11), Content(89, 66, 1068, 26)],
            new(402, 84), new(380, 78, 43, 11));
        yield return Case("a digit stands for a pager button", [Surface(100, 100, 32, 28), Content(113, 109, 6, 10)],
            new(116, 114), new(100, 100, 32, 28));
        yield return Case("a coloured label still selects its button",
            [Surface(100, 100, 92, 32), new ScreenBox(new Rect(119, 109, 54, 14), Kinds.Label)],
            new(142, 117), new(100, 100, 92, 32));
        yield return Case("a column does not expand into its neighbour", [Content(20, 20, 300, 58), Content(20, 20, 680, 58)],
            new(116, 36), new(20, 20, 300, 58));
        yield return Case("a link wins over a word joined to its neighbour",
            [Content(264, 90, 114, 15), new ScreenBox(new Rect(291, 90, 142, 15), Kinds.Label)],
            new(365, 96), new(291, 90, 142, 15));
        yield return Case("a link wins over a similar sized fragment",
            [Content(465, 90, 254, 14), new ScreenBox(new Rect(445, 90, 299, 14), Kinds.Label)],
            new(501, 96), new(445, 90, 299, 14));
        // Prevents: a click on one of a list's short entries taking the whole list.
        yield return Case("a list's entry is itself", [Card, Content(120, 150, 90, 130), Content(120, 150, 60, 14)],
            new(140, 156), new(120, 150, 60, 14));
        // Prevents: a click on a photo taking the caption block it sits in.
        yield return Case("a picture stays itself", [Card, Picture(120, 150, 200, 120), Content(120, 150, 300, 160)],
            new(200, 200), new(120, 150, 200, 120));
        // Prevents: a click on a photo in a soft frame taking only the sharp part.
        yield return Case("a framed picture is the frame", [Surface(100, 140, 300, 140), Picture(150, 140, 200, 140)],
            new(250, 200), new(100, 140, 300, 140));
        yield return Case("a large photo does not select the card and its caption", [Card, Picture(115, 115, 570, 210)],
            new(250, 200), new(115, 115, 570, 210));
        // Prevents: the words of two pills close together being picked across both.
        yield return Case("a pill beside another is itself", [Surface(100, 100, 60, 24), Surface(162, 100, 60, 24), Content(110, 106, 102, 12), Content(110, 106, 40, 12)],
            new(130, 112), new(100, 100, 60, 24));
        // Prevents: one short word picked out of a sentence because it has no tall letters.
        yield return Case("a low word is part of its line", [Content(300, 154, 24, 8), Content(120, 150, 480, 17)],
            new(310, 158), new(120, 150, 480, 17));
        // Prevents: the blank between things taking only some of a small card, or all of a large one.
        yield return Case("the blank in a small card is the card", [Surface(0, 0, 1440, 900), Card, Group(120, 120, 400, 160), Content(120, 120, 150, 12), Content(110, 360, 150, 12)],
            new(300, 200), Card.Rect);
        yield return Case("the blank in a group of a large card is the group", [Surface(0, 0, 1440, 900), Card, Group(120, 120, 200, 60), Content(120, 120, 150, 12), Content(120, 168, 150, 12)],
            new(200, 150), new(120, 120, 200, 60));
        // Prevents: a click on a card's empty space taking something inside it.
        yield return Case("empty space is the card", [Card, Content(120, 150, 400, 12)], new(600, 350), Card.Rect);
    }

    [Theory]
    [MemberData(nameof(PickCases))]
    public void LikelyPick(string name, ScreenBox[] boxes, Point point, Rect expected)
    {
        var levels = SmartSelect.Levels(point, boxes, null);
        Assert.True(levels[SmartSelect.Likely(levels)].Rect == expected, name);
    }

    [Fact]
    public void HighlightGlidesBetweenNeighboursButNeverSweepsAcrossTheScreen()
    {
        var button = Surface(114, 147, 68, 32).Rect;
        Assert.True(SmartSelect.CanGlide(button, Surface(16, 147, 86, 32).Rect));
        Assert.True(SmartSelect.CanGlide(button, button.Inset(-38, -16)));
        Assert.False(SmartSelect.CanGlide(button, button.Offset(0, 450)));
        Assert.False(SmartSelect.CanGlide(Card.Rect, button));
        Assert.False(SmartSelect.CanGlide(button.Inset(-430, -230), button));
    }

    /// <summary>
    /// Scrolling up from the top of a thumbnail must reach its card without clipping
    /// the image to a line that happens to overlap it.
    /// </summary>
    [Fact]
    public void LargerLevelsKeepTheWholePicture()
    {
        var photo = Picture(540, 130, 128, 98);
        var header = Content(120, 110, 560, 50);
        var levels = SmartSelect.Levels(new Point(600, 150), [photo, header, Card], null);
        Assert.Equal([photo, Card], levels);
    }

    /// <summary>Prevents: scrolling past the window, or stepping through boxes that look the same.</summary>
    [Fact]
    public void LevelsEndAtTheWindow()
    {
        var window = new Rect(50, 50, 800, 500);
        ScreenBox[] boxes =
        [
            Content(120, 150, 100, 20), Content(120, 150, 104, 21), Card,
            // Reaches out of the window, and all but fills it.
            Surface(0, 0, 900, 700), Surface(52, 52, 796, 496),
        ];
        var levels = SmartSelect.Levels(new Point(130, 160), boxes, window);
        Assert.Equal([boxes[0].Rect, Card.Rect, window], levels.Select(l => l.Rect));
    }

    /// <summary>Prevents: text cut flush with its letters, or the air round it spilling out of its card.</summary>
    [Fact]
    public void DetailGetsAirInsideItsHolder()
    {
        ScreenBox[] levels = [Content(102, 150, 100, 20), Card];
        Assert.Equal(new Rect(100, 144, 108, 32), SmartSelect.Cut(0, levels));
        Assert.Equal(Card.Rect, SmartSelect.Cut(1, levels));
    }

    static ScreenBox Word(double x, double y, double width = 40) => Content(x, y, width, 12);

    static readonly Rect Window = new(0, 0, 800, 500);

    /// <summary>
    /// Two long lines whose words lie across each other near <paramref name="x"/>, so no straight side there
    /// runs between words on both.
    /// </summary>
    static ScreenBox[] Lines(double x) =>
        [Word(100, 100, 500), Word(100, 120, 500), Word(x - 10, 100), Word(x + 34, 100), Word(x + 10, 120)];

    static readonly ScreenBox[] Video =
    [
        Picture(106, 84, 522, 293), Picture(106, 389, 36, 36), Content(150, 393, 425, 42), Content(150, 438, 255, 14),
    ];

    /// <summary>Each case: what is on screen, the corners dragged, and the area meant.</summary>
    public static IEnumerable<object[]> CropCases()
    {
        static object[] Case(string name, ScreenBox[] boxes, Point from, Point to, Rect expected) => [name, boxes, from, to, expected];
        // Prevents: a crop a few points off the edges it was meant for.
        yield return Case("catches a card's edges", [Card], new(97, 104), new(703, 396), Card.Rect);
        // Prevents: an edge pulled to something it is nowhere near.
        yield return Case("leaves open space alone", [Card], new(40, 40), new(730, 430), new(40, 40, 690, 390));
        // Prevents: a lopsided crop round a thing.
        yield return Case("leaves one margin all round", [Card], new(80, 70), new(724, 427), Card.Rect.Inset(-25, -25));
        yield return Case("leaves one margin round a thumbnail and its caption", Video,
            new(100, 70), new(638, 476), new(96, 74, 542, 388));
        yield return Case("leaves the same margin when dragging up and left", Video,
            new(634, 466), new(96, 60), new(96, 74, 542, 388));
        // Prevents: a margin that takes in part of the thing next to it.
        yield return Case("narrows every margin for a close neighbour", [Card, Word(712, 200)],
            new(80, 70), new(708, 430), Card.Rect.Inset(-11, -11));
        // Prevents: a wide margin the press asked for evened out with a narrow one.
        yield return Case("keeps two margins set well apart", [Card], new(90, 60), new(712, 436), Card.Rect.Inset(-10, -40));
        // Prevents: a table cut at one side because the drag began a little inside its border.
        yield return Case("takes a card pressed inside its edge", [Card], new(112, 96), new(705, 403), Card.Rect);
        yield return Case("takes a table pressed inside its border all round", [Card, Surface(101, 101, 598, 30), Surface(101, 369, 598, 30)],
            new(112, 110), new(689, 391), Card.Rect);
        // Prevents: what lies in a card widened to the card's own edge.
        yield return Case("leaves the inside of a card alone", [Card], new(112, 112), new(688, 388), new(112, 112, 576, 276));
        // Prevents: the blank strip above a photo taken for a neighbour, which left it no margin.
        yield return Case("ignores a blank strip touching the photo", [Picture(100, 100, 300, 200), Surface(110, 40, 280, 60)],
            new(86, 85), new(418, 312), new(85, 85, 330, 230));
        // Prevents: a photo framed on its own widened to the caption it was dragged past.
        yield return Case("keeps a photo framed without its caption", Video,
            new(96, 74), new(636, 386), new(96, 74, 542, 313));
        // Prevents: a word sliced in two by the side that crosses it.
        yield return Case("takes the whole word", [Word(300, 100)], new(80, 80), new(322, 140), new(80, 80, 266, 60));
        // Prevents: an edge caught on one line's word running through the line below.
        yield return Case("catches no edge that cuts another line", [Word(260, 100, 60), Word(300, 120)], new(80, 80), new(322, 160),
            new(80, 80, 266, 80));
        // Prevents: a line of text sliced along its middle.
        yield return Case("takes the whole line", [Word(100, 200, 400)], new(80, 80), new(520, 205), new(80, 80, 440, 138));
        // Prevents: sentences chopped off where lines leave no clean place to stop.
        yield return Case("runs on to the end of lines mostly held", Lines(440), new(80, 80), new(440, 140),
            new(80, 80, 526, 58));
        // Prevents: a narrow crop of a long line widened to all of it.
        yield return Case("leaves a crop of a line's start alone", Lines(240), new(80, 80), new(240, 140),
            new(80, 80, 160, 58));
        // Prevents: a snap that strips the room left beside a line.
        yield return Case("catches writing with room to breathe", [Word(100, 100, 500)], new(91, 70), new(700, 170),
            new(94, 70, 606, 100));
        // Prevents: a crop spilling a sliver of the next window.
        yield return Case("stops at the window", [], new(400, 100), new(818, 300), new(400, 100, 400, 200));
    }

    [Theory]
    [MemberData(nameof(CropCases))]
    public void Cropping(string name, ScreenBox[] boxes, Point from, Point to, Rect expected)
    {
        var rect = SmartSelect.CropFor(from, to, boxes, Window).Rect;
        Assert.True(rect == expected, $"{name}: {rect} but wanted {expected}");
    }

    /// <summary>
    /// Prevents: the frame flickering between the hand and the fit at the edge of its reach, or
    /// jumping to a fit the hand is nowhere near.
    /// </summary>
    [Fact]
    public void CatchHoldsOnPastWhereItTookHold()
    {
        Point start = new(80, 80), far = new(720, 420);
        foreach (var (off, fresh, held) in new[] { (4.0, true, true), (12, false, true), (16, false, false) })
        {
            var point = new Point(far.X + off, far.Y);
            var crop = SmartSelect.CropFor(start, point, [Card], Window);
            Assert.True(crop.Held == Card.Rect && crop.Rect == Rect.FromCorners(start, far));
            Assert.Equal(fresh, SmartSelect.Catches(crop, point, caught: false));
            Assert.Equal(held, SmartSelect.Catches(crop, point, caught: true));
        }
    }

    /// <summary>
    /// Prevents: the light on a fresh capture picking out a whole panel or a patch of a photo, or
    /// the same words twice.
    /// </summary>
    [Fact]
    public void ThingsAreEachLineButtonAndPictureOnce()
    {
        ScreenBox line = Word(120, 350, 200), photo = Picture(120, 120, 200, 150), button = Surface(140, 130, 70, 24);
        ScreenBox[] boxes = [Card, line, Word(120, 350, 60), photo, button, Word(150, 136, 40), Word(250, 200, 30), Picture(260, 130, 40, 60), Word(900, 350)];
        Assert.Equal(new[] { line, photo }.Select(b => b.Rect.Offset(-100, -100)).ToHashSet(), SmartSelect.Things(Card.Rect, boxes).ToHashSet());
        ScreenBox[] noPhoto = [Card, line, Surface(140, 130, 70, 24), Word(150, 136, 40), Surface(104, 380, 16, 16)];
        Assert.Equal(new[] { line, button }.Select(b => b.Rect.Offset(-100, -100)).ToHashSet(), SmartSelect.Things(Card.Rect, noPhoto).ToHashSet());
    }

    [Fact]
    public void PredictedCornerDoesNotTakeOverTheDragOrFollowItToAnotherCard()
    {
        Point start = new(80, 70);
        Point early = new(120, 132);
        var result = SmartSelect.CropFor(start, early, [Card], Window, bounds: Window);
        Assert.Equal(new Point(725, 425), result.Suggestion);
        Assert.Equal(Rect.FromCorners(start, early), result.Rect);
        var reverse = SmartSelect.CropFor(new Point(720, 430), new Point(640, 340), [Card], Window, bounds: Window);
        Assert.Equal(new Point(75, 75), reverse.Suggestion);
        foreach (var point in new Point[] { new(770, 350), new(40, 30) })
        {
            Assert.Null(SmartSelect.CropFor(start, point, [Card], Window, bounds: Window).Suggestion);
        }
    }

    [Fact]
    public void ExtendingPastAThumbnailSuggestsItsCaptionButNotTheNextRow()
    {
        Point start = new(100, 78);
        ScreenBox[] boxes = [.. Video, Picture(106, 470, 522, 293)];
        var early = SmartSelect.CropFor(start, new Point(175, 115), boxes, Window, bounds: Window);
        Assert.Equal(new Point(628, 377), early.Suggestion);
        var below = SmartSelect.CropFor(start, new Point(510, 401), boxes, Window, bounds: Window);
        Assert.Equal(new Point(634, 458), below.Suggestion);
        // A taller top gap would put the mirrored corner inside the avatar row.
        var full = SmartSelect.CropFor(new Point(100, 70), new Point(175, 115), boxes, Window, bounds: Window);
        Assert.Equal(new Point(638, 462), full.Suggestion);
    }

    /// <summary>
    /// When another level arrives between hover and click the mark must stay on the
    /// selected card. A new target must not inherit that choice.
    /// </summary>
    [Fact]
    public void ScrollChoiceSurvivesNewLevelsOnlyOnTheSameTarget()
    {
        var cursor = new SmartSelect.Cursor();
        var button = Surface(120, 140, 80, 32);
        ScreenBox[] levels = [button, Card];
        Assert.Equal(0, cursor.Index(levels));
        Assert.Equal(1, cursor.Index(levels, step: 1));
        ScreenBox[] expanded = [button, Surface(110, 125, 220, 72), Card];
        Assert.Equal(2, cursor.Index(expanded));
        Assert.Equal(2, cursor.Index(expanded, preferred: 1));
        Assert.Equal(2, cursor.Index(expanded, step: 1));
        Assert.Equal(0, cursor.Index([Surface(300, 150, 100, 36), Card]));
        Assert.Null(cursor.Index([], step: -1));
    }

    /// <summary>
    /// A long picture must not cut the text under a heading, take in the column beside it, stop
    /// before the page's end, or start from something too small to follow.
    /// </summary>
    [Fact]
    public void LongPictureFollowsTheColumnPointedAt()
    {
        static ScreenBox Text(double x, double y, double width, double height)
        {
            var box = Content(x, y, width, height);
            box.Room = 6;
            return box;
        }
        ScreenBox window = Surface(0, 0, 1000, 800), heading = Text(300, 100, 120, 30);
        ScreenBox[] boxes = [heading, Text(300, 150, 500, 90), Text(40, 300, 200, 400), Text(820, 300, 170, 200)];
        Assert.Equal((0, new Rect(294, 94, 512, 706)), SmartSelect.Column(0, [heading, window], boxes));
        Assert.Equal((1, new Rect(300, 200, 400, 600)), SmartSelect.Column(0, [Surface(320, 220, 60, 30), Surface(300, 200, 400, 120), window], []));
        Assert.Equal((1, window.Rect), SmartSelect.Column(0, [Surface(300, 700, 400, 60), window], []));
    }

    /// <summary>
    /// An area drawn for a long page could miss the page's end, or be too small to follow and quietly
    /// come out as a short screenshot.
    /// </summary>
    [Fact]
    public void DrawnPageCanBeFollowedToItsEnd()
    {
        var window = new Rect(100, 100, 800, 700);
        Assert.Equal(new Rect(300, 200, 400, 600), SmartSelect.Followed(new Rect(300, 200, 400, 100), window, true));
        Assert.Equal(new Rect(250, 200, 160, 600), SmartSelect.Followed(new Rect(300, 200, 60, 100), window, true));
        Assert.Equal(new Rect(100, 640, 160, 160), SmartSelect.Followed(new Rect(110, 750, 60, 20), window, true));
        Assert.Equal(new Rect(300, 200, 400, 300), SmartSelect.Followed(new Rect(300, 200, 400, 300), window, false));
    }

    [Fact]
    public void LoupeKeepsSnappedCornerUnderCrosshairAtRetinaEdges()
    {
        var area = new Rect(0, 30, 120, 70);
        var screen = new Size(200, 100);
        var pixels = new Size(400, 200);
        var sample = SmartSelect.Loupe(area, new Point(2, 98), screen, pixels, 12)!.Value;
        Assert.Equal(new Rect(0, 176, 24, 24), sample.Crop);
        Assert.Equal(new Point(12, 0), sample.Offset);
        var interior = SmartSelect.Loupe(area, new Point(124, 29), screen, pixels, 12)!.Value;
        Assert.Equal(new Rect(216, 36, 48, 48), interior.Crop);
        Assert.Equal(Point.Zero, interior.Offset);
    }

    [Fact]
    public void CorrectionsStayLocalAndNeverExpandIntoTheWindow()
    {
        var line = Content(16, 20, 244, 18);
        var paragraph = Content(16, 20, 266, 96);
        ScreenBox[] levels = [line, paragraph, Surface(0, 0, 700, 500)];
        var history = new PickHistory();
        var smaller = PickHistory.Choice.Make(levels, 0)!.Value;
        var source = "scope A";
        history.Learn(smaller, source);
        Assert.Null(history.Preferred(levels, source));
        history.Learn(smaller, source);
        var restored = Json.Read<PickHistory>(Json.Write(history));
        Assert.Equal(0, restored.Preferred(levels, source));
        Assert.Null(restored.Preferred(levels, "scope B"));
        Assert.Null(restored.Preferred([paragraph, levels[2]], source));
        Assert.Null(restored.Preferred([Picture(16, 20, 244, 18), paragraph, levels[2]], source));
        Assert.Null(PickHistory.Choice.Make(levels, 2));
        Assert.Null(history.Preferred(levels, source, DateTimeOffset.Now.AddSeconds(PickHistory.Lifetime + 1)));
        history.Learn(PickHistory.Choice.Make(levels, 1)!.Value, source);
        Assert.Null(history.Preferred(levels, source));
    }

    [Fact]
    public void ChangingScreenOrUndoingAPickKeepsBatchOrder()
    {
        var picks = new FrozenPicks();
        var rect = new Rect(0, 1, 120, 110);
        picks.Toggle(1, rect);
        picks.Toggle(2, rect);
        picks.Toggle(1, rect);
        Assert.Equal([2u], picks.Items.Select(p => p.Screen));
        picks.Toggle(2, Rect.Zero);
        picks.Toggle(1, rect);
        Assert.Equal([2u, 1u], picks.Items.Select(p => p.Screen));
        picks.Undo();
        Assert.Equal([2u], picks.Items.Select(p => p.Screen));
    }

    /// <summary>The foot of a card is picked as the card, while one half of a switch stays itself.</summary>
    [Fact]
    public void BlankStripOfACardMeansTheWholeCard()
    {
        var screen = Surface(0, 0, 1440, 900);
        ScreenBox foot = Surface(100, 400, 280, 70), body = Surface(100, 270, 280, 200), card = Surface(100, 100, 280, 370);
        Assert.Equal(2, SmartSelect.Likely([foot, body, card, screen]));
        Assert.Equal(0, SmartSelect.Likely([Surface(100, 100, 60, 32), Surface(100, 100, 120, 32), screen]));
        Assert.Equal(0, SmartSelect.Likely([Surface(0, 0, 240, 900), screen]));
    }

    /// <summary>A right first pick must be felt, and slipping off it and back must not keep tapping.</summary>
    [Fact]
    public void TrackpadTapsForWhatIsFoundChangedAndTaken()
    {
        Rect a = new(0, 0, 100, 40), b = new(0, 60, 100, 40);
        var feel = new Feel();
        bool Tap(Rect rect, double time, Feel.Moment moment) => feel.Taps(rect, time, moment);

        Assert.True(Tap(a, 1, Feel.Moment.Found));
        Assert.False(Tap(a, 9, Feel.Moment.Found));
        // Slipped off and back, then truly gone and back.
        feel.Leaves(a, 10);
        Assert.False(Tap(a, 10.5, Feel.Moment.Found));
        feel.Leaves(a, 11);
        Assert.True(Tap(a, 13, Feel.Moment.Found));
        // Too soon after the last one, but not lost.
        Assert.False(Tap(b, 13.1, Feel.Moment.Found));
        Assert.True(Tap(b, 13.3, Feel.Moment.Found));
        // Each step is felt, also back to what was felt before.
        Assert.True(Tap(a, 14, Feel.Moment.Stepped));
        Assert.True(Tap(b, 14.1, Feel.Moment.Stepped));
        // Taken at once it was already felt. Taken later, or before it was felt, it is confirmed.
        Assert.False(Tap(b, 14.3, Feel.Moment.Taken));
        Assert.True(Tap(b, 15, Feel.Moment.Taken));
        feel.StartAgain();
        Assert.True(Tap(a, 15.1, Feel.Moment.Taken));
    }

    /// <summary>The label names what a click takes. The sizes are from real pages where it was easy to be wrong.</summary>
    [Fact]
    public void ThingsAreNamedByHowTheyWereSeenAndTheirSize()
    {
        static Thing ThingOf(Kinds kind, double width, double height) => Things.Of(new ScreenBox(new Rect(0, 0, width, height), kind));
        Assert.Equal(Thing.Text, ThingOf(Kinds.Content, 36, 18));
        Assert.Equal(Thing.Icon, ThingOf(Kinds.Content, 20, 18));
        Assert.Equal(Thing.Text, ThingOf(Kinds.Content, 600, 480));
        Assert.Equal(Thing.Button, ThingOf(Kinds.Surface, 120, 40));
        Assert.Equal(Thing.Bar, ThingOf(Kinds.Surface, 1440, 48));
        Assert.Equal(Thing.Card, ThingOf(Kinds.Surface, 300, 200));
        Assert.Equal(Thing.Icon, ThingOf(Kinds.Picture, 32, 32));
        Assert.Equal(Thing.Image, ThingOf(Kinds.Picture, 400, 300));
        // Once the picture is read, three dots are an icon and a short word is text, whatever their shape.
        static Thing Read(double width, double height, bool writing) =>
            Things.Of(new ScreenBox(new Rect(0, 0, width, height), Kinds.Content) { IsWriting = writing });
        Assert.Equal(Thing.Icon, Read(16, 4, writing: false));
        Assert.Equal(Thing.Icon, Read(8, 12, writing: false));
        Assert.Equal(Thing.Image, Read(100, 110, writing: false));
        Assert.Equal(Thing.Text, Read(240, 14, writing: false));
        Assert.Equal(Thing.Text, Read(18, 16, writing: true));
    }

    /// <summary>
    /// A box being drawn jumped to every word it passed, or never settled on what it was drawn
    /// round. In the Mac tests this is with the marks.
    /// </summary>
    [Fact]
    public void ADrawnBoxSettlesOnlyWhereTheHandDoes()
    {
        Rect window = new(0, 0, 800, 500), card = new(200, 100, 200, 120);
        var targets = new SmartSelect.Targets([new ScreenBox(card, Kinds.Surface)]);
        var fast = new SmartSelect.BoxDrag(new Point(197, 97), 0);
        fast.Move(new Point(300, 160), 0.02, targets, window, snapping: true);
        fast.Move(new Point(404, 223), 0.04, targets, window, snapping: true);
        Assert.Null(fast.Held);
        Assert.Equal(new Rect(197, 97, 207, 126), fast.Rect);
        fast.Rest(new Point(404, 223), targets, window, snapping: true);
        Assert.Equal(card, fast.Held);
        Assert.Equal(card, fast.Rect);
        var free = new SmartSelect.BoxDrag(new Point(197, 97), 0);
        free.Move(new Point(404, 223), 2, targets, window, snapping: false);
        free.Rest(new Point(404, 223), targets, window, snapping: false);
        Assert.Null(free.Held);
        Assert.Equal(207, free.Rect.Width);
    }
}
