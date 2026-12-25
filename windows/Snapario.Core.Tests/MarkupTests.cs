namespace Snapario.Core.Tests;

public class MarkupTests
{
    static HiddenArea Box(double x, double width) => new(new Rect(x, 0.1, width, 0.1));

    public static TheoryData<int, bool> FoundCases => new()
    {
        { 0, false },
        { 1, false },
        // A small box wholly inside a larger known one is the same spot.
        { 2, false },
        { 3, true },
        { 4, true },
    };

    static readonly HiddenArea[] Found = [Box(0.1, 0.2), Box(0.15, 0.2), Box(0.12, 0.05), Box(0.25, 0.2), Box(0.5, 0.2)];

    [Theory(DisplayName = "A detail found again is not covered twice, and a neighbour is not taken for it")]
    [MemberData(nameof(FoundCases))]
    public void SearchFindsOnlyWhatIsNew(int index, bool isNew)
    {
        Assert.Equal(isNew ? 1 : 0, new[] { Box(0.1, 0.2) }.New([Found[index]]).Length);
    }

    /// <summary>One entry per area on file: true when that area is switched off.</summary>
    public record PrivacyCase(bool[] Off, ShelfItem.PrivacySteps Step, bool Searched = false);

    public static TheoryData<int> PrivacyIndices => new() { 0, 1, 2, 3, 4 };

    static readonly PrivacyCase[] PrivacyCases =
    [
        new([], ShelfItem.PrivacySteps.Search),
        new([], ShelfItem.PrivacySteps.Nothing, Searched: true),
        new([true, true], ShelfItem.PrivacySteps.Hide, Searched: true),
        new([false, true], ShelfItem.PrivacySteps.Show, Searched: true),
        // A box drawn by hand on a picture that was never searched is still shown first.
        new([false], ShelfItem.PrivacySteps.Show),
    ];

    /// Prevents the hide button from showing details when asked to hide them, and prevents an
    /// area that is switched off from being covered in the picture that is sent.
    [Theory(DisplayName = "One press hides or shows private details, whichever is the opposite of now")]
    [MemberData(nameof(PrivacyIndices))]
    public void PrivacyToggle(int index)
    {
        var example = PrivacyCases[index];
        var item = new ShelfItem("/tmp/a.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now);
        var areas = example.Off.Select(off => new HiddenArea(new Rect(0, 0, 0.1, 0.1), off: off ? true : null)).ToArray();
        item.Hidden = areas.Length == 0 ? null : areas;
        item.Searched = example.Searched ? PrivacyLevel.Details : PrivacyLevel.None;
        Assert.Equal(example.Step, item.PrivacyStep());
        Assert.Equal(example.Off.Count(off => !off), item.Covered.Length);
        Assert.Equal(areas.Length, areas.Switching(areas, off: false).Covered().Length);
        Assert.Empty(areas.Switching(areas, off: true).Covered());

        // Prevents: the main hide button covering or uncovering other people's names, which are
        // a level of their own.
        var person = new HiddenArea(new Rect(0.5, 0.5, 0.1, 0.1), "Person 1", off: true, person: true);
        var all = areas.Append(person).ToArray();
        item.Hidden = all;
        Assert.Equal(example.Step, item.PrivacyStep());
        Assert.Equal(ShelfItem.PrivacySteps.Hide, item.PrivacyStep(PrivacyLevel.People));
        Assert.Equal(true, all.Switching(all.At(PrivacyLevel.Details), off: false).Last().Off);
        Assert.Equal(item.Covered.Length + 1, all.Switching(all.At(PrivacyLevel.People), off: false).Covered().Length);
        // Covers drawn by hand are not what was found.
        Assert.Empty(all.At(PrivacyLevel.Details, onlyFound: true));
        Assert.Equal([person], all.At(PrivacyLevel.People, onlyFound: true));
    }

    /// Export and resizing a saved capture must all preserve the marked pill.
    [Fact]
    public void MarkedCornersScaleWithTheirBox()
    {
        var picture = new Rect(20, 30, 400, 300);
        var pill = new Rect(80, 90, 90, 32);
        var marker = new Marker(pill, picture, cornerRadius: 16);
        var restored = Json.Read<Marker>(Json.Write(marker));
        Assert.Equal(32, restored.CornerRadius(new Size(180, 64)));
        var plain = Json.Read<Marker>(Json.Write(new Marker(pill, picture)));
        Assert.Null(plain.CornerRadius(pill.Size));
    }

    [Fact]
    public void CropRemovesNotesOutsideAndRelocatesClippedBoxes()
    {
        var picture = new Rect(0, 0, 100, 100);
        var crop = new Rect(0.25, 0.25, 0.5, 0.5);
        var point = new Marker(0.5, 0.5);
        Assert.Equal(point, point.Cropped(crop));
        Assert.Null(new Marker(0, 0).Cropped(crop));
        var mark = new Marker(new Rect(50, 0, 50, 50), picture);
        mark.Note = "inside";
        var clipped = mark.Cropped(crop)!.Value;
        Assert.True(clipped.X == 0.5 && clipped.Y == 0);
        Assert.True(clipped.Width == 0.5 && clipped.Height == 0.5);
        Assert.Equal(mark.Note, clipped.Note);
        Assert.Null(mark.Cropped(Rect.Zero));
    }

    [Fact]
    public void SnappedArrowStaysOnThePillAfterSaveAndCrop()
    {
        var frame = new Rect(0, 0, 400, 200);
        var target = new Rect(250, 20, 120, 40);
        var pill = new ScreenBox(target, ScreenBox.Kinds.Surface);
        pill.CornerRadius = target.Height / 2;
        var snap = Marker.Target(new Point(322, 35), [pill, new ScreenBox(frame, ScreenBox.Kinds.Surface)], frame)!.Value;
        var marker = new Marker(snap.Rect, frame, snap.CornerRadius);
        marker.Style = Marker.Styles.Arrow;
        var saved = Json.Read<Marker>(Json.Write(marker));
        var copy = saved.Cropped(new Rect(0.5, 0, 0.5, 0.5))!.Value;
        Assert.Equal(Marker.Styles.Arrow, copy.Style);
        Assert.Equal(target.Height / 2, copy.CornerRadius(target.Size));
        using var arrow = Marker.ArrowTo(target, frame, 12)!;
        var bounds = arrow.Bounds;
        Assert.True(frame.Contains(new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height)));
        Assert.Equal(target.MinX, bounds.Right);
        Assert.Null(Marker.Target(new Point(2, 4), [new ScreenBox(frame, ScreenBox.Kinds.Surface)], frame));
    }

    [Fact]
    public void DirectedArrowKeepsItsTipAndDirectionAcrossSaveAndCrop()
    {
        var size = new Size(800, 400);
        var arrow = Marker.Pointing(new Point(300, 200), size, new Point(700, 200));
        var shortArrow = Marker.Pointing(new Point(300, 200), size, new Point(290, 200));
        var tail = shortArrow.ArrowTail!.Value;
        Assert.True(tail.X < shortArrow.X && tail.Y == shortArrow.Y);
        var saved = Json.Read<Marker>(Json.Write(arrow));
        var copy = saved.Cropped(new Rect(0.25, 0, 0.5, 1))!.Value;
        Assert.True(copy.X == 0.25 && copy.Y == 0.5);
        Assert.Equal(new Point(1, 0.5), copy.ArrowTail);
        Assert.Null(copy.Width);
        Assert.Null(saved.Cropped(new Rect(0.5, 0, 0.5, 1)));
        using var path = copy.ArrowPath(new Size(400, 400), 12)!;
        Assert.Equal(100, path.Bounds.Left);
        Assert.Equal(400, path.Bounds.Right);
    }

    [Fact]
    public void ClickArrowHasAShaftEvenAtTheImageCorners()
    {
        var size = new Size(640, 480);
        foreach (var point in new[] { Point.Zero, new Point(639, 479) })
        {
            var marker = Marker.Pointing(point, size);
            var tail = marker.ArrowTail!.Value;
            Assert.True(tail.X > 0 && tail.X < 1 && tail.Y > 0 && tail.Y < 1);
            using var path = marker.ArrowPath(size, 12)!;
            var bounds = path.Bounds;
            Assert.True(new Rect(Point.Zero, size).Contains(new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height)));
        }
    }

    /// Marks used to get numbers nobody asked for from the second one on.
    [Theory]
    [InlineData(null, 0, false)]
    [InlineData(null, 2, false)]
    [InlineData(Numbering.Auto, 1, false)]
    [InlineData(Numbering.Always, 1, true)]
    [InlineData(Numbering.Always, 0, false)]
    [InlineData(Numbering.Never, 3, false)]
    public void NumbersShowWhenAskedFor(Numbering? mode, int marks, bool shown)
    {
        Assert.Equal(shown, NumberingRules.Shows(mode, marks));
    }

    /// With the Note tool, a click on an arrow dropped a second mark beside it and left the arrow
    /// empty.
    [Fact]
    public void ANoteClickFindsTheMarkItIsAbout()
    {
        var size = new Size(400, 200);
        var picture = new Rect(Point.Zero, size);
        var arrow = Marker.Pointing(new Point(100, 100), size, new Point(300, 100));
        var outline = new Marker(new Rect(20, 20, 100, 60), picture);
        outline.Style = Marker.Styles.Outline;
        var highlight = new Marker(new Rect(250, 20, 100, 40), picture);
        highlight.Style = Marker.Styles.Highlight;
        Marker[] marks = [arrow, outline, highlight];
        Guid? Hit(double x, double y) => Marker.Hit(new Point(x, y), size, marks, 12)?.Id;

        Assert.Equal(arrow.Id, Hit(200, 104));
        Assert.Equal(outline.Id, Hit(20, 50));
        Assert.Equal(highlight.Id, Hit(300, 40));
        // Inside an outline, away from its edge, is a spot that can have a note of its own.
        Assert.Null(Hit(70, 50));
        Assert.Null(Hit(350, 180));
        // Where an arrow and a box both answer, the arrow wins.
        var under = new Marker(new Rect(80, 80, 60, 40), picture);
        under.Style = Marker.Styles.Highlight;
        Assert.Equal(arrow.Id, Marker.Hit(new Point(110, 100), size, [under, arrow], 12)?.Id);
    }

    public static TheoryData<Point, Point, Marker.Sides> NoteCases => new()
    {
        // Tip, tail, and the side that carries on from the tail.
        { new Point(300, 150), new Point(250, 190), Marker.Sides.Left },
        { new Point(200, 150), new Point(250, 190), Marker.Sides.Right },
        { new Point(250, 60), new Point(252, 150), Marker.Sides.Below },
        { new Point(250, 240), new Point(252, 150), Marker.Sides.Above },
        // No room to the left of this tail: below it, still clear of the arrow.
        { new Point(90, 80), new Point(50, 120), Marker.Sides.Below },
    };

    /// A note beside an arrow's tail lay across the arrow, or ran off the picture's edge.
    [Theory]
    [MemberData(nameof(NoteCases))]
    public void AnArrowsNoteLiesPastItsTail(Point tip, Point tail, Marker.Sides side)
    {
        Size size = new(500, 300), bubble = new(120, 30);
        var spot = new NoteSpot(Marker.Pointing(tip, size, tail), size, 13, numbered: false);
        Assert.Equal(side, spot.SideFor(bubble, 5));
        var place = spot.Place(bubble, side, 5);
        Assert.True(new Rect(Point.Zero, size).Contains(place) && !place.Contains(tip) && !place.Contains(spot.Center));
    }

    public static TheoryData<bool, Point> BoxCases
    {
        get
        {
            var data = new TheoryData<bool, Point>();
            foreach (var numbered in new[] { false, true })
                foreach (var corner in new[] { new Point(200, 120), new Point(2, 2), new Point(398, 2), new Point(398, 258), new Point(2, 258) })
                    data.Add(numbered, corner);
            return data;
        }
    }

    /// A box's note covered the box, or its number, when the box was near an edge.
    [Theory]
    [MemberData(nameof(BoxCases))]
    public void ABoxesNoteStaysClearOfIt(bool numbered, Point corner)
    {
        Size size = new(500, 300), bubble = new(120, 30);
        var box = new Rect(corner, new Size(100, 40));
        var spot = new NoteSpot(new Marker(box, new Rect(Point.Zero, size)), size, 13, numbered);
        var place = spot.Place(bubble, spot.SideFor(bubble, 5), 5);
        Assert.True(new Rect(Point.Zero, size).Contains(place) && !place.Intersects(box));
        Assert.True(!numbered || !place.Contains(spot.Center));
    }

    /// A click near the left edge put the arrow's tail, and the note with it, against that edge.
    [Fact]
    public void AClickArrowLeavesRoomForItsNote()
    {
        var size = new Size(1000, 600);
        var tail = Marker.Pointing(new Point(150, 300), size, note: 120).ArrowTail!.Value;
        Assert.True(tail.X * size.Width > 150);
        var free = Marker.Pointing(new Point(500, 300), size, note: 120).ArrowTail!.Value;
        Assert.True(free.X < 0.5);
    }

    static bool Near(Point a, Point b) => a.DistanceTo(b) < 0.01;

    static Rect BoundsOf(SkiaSharp.SKPath path) => new(path.TightBounds.Left, path.TightBounds.Top, path.TightBounds.Width, path.TightBounds.Height);

    /// A click in the middle of a long line put the arrow at the line's far end.
    [Theory]
    [InlineData(60)]
    [InlineData(300)]
    [InlineData(500)]
    [InlineData(940)]
    public void AnArrowIsWhereTheClickWas(double x)
    {
        Size size = new(1000, 600), note = new(120, 22);
        var plan = new ArrowPlan(size, 11, []);
        Rect line = new(40, 300, 920, 24), column = new(480, 10, 40, 580);
        foreach (var (thing, spot) in new[] { (line, new Point(x, 312)), (column, new Point(500, x * 0.6)) })
        {
            var arrow = plan.Arrow(thing, note, spot);
            Assert.True(arrow.Tip.ScaledTo(size).DistanceTo(spot) < 80);
            using var path = arrow.ArrowPath(size, 11)!;
            Assert.False(BoundsOf(path).Intersects(thing));
        }
    }

    /// A mark could only be taken away and made again, never moved.
    [Fact]
    public void AMarkMovesByWhatWasGripped()
    {
        var size = new Size(400, 200);
        var arrow = Marker.Pointing(new Point(100, 100), size, new Point(300, 100));
        MarkerGrip? Grip(Marker marker, double x, double y) => MarkerGrip.At(new Point(x, y), marker, size, 7);
        Assert.Equal([MarkerGrip.Tip, MarkerGrip.Whole, MarkerGrip.Tail], new[] { Grip(arrow, 104, 100), Grip(arrow, 200, 103), Grip(arrow, 295, 98) });
        var box = new Marker(new Rect(100, 50, 100, 60), new Rect(Point.Zero, size)) { Style = Marker.Styles.Highlight };
        Assert.Equal([MarkerGrip.Corner(true, true), MarkerGrip.Whole, null], new[] { Grip(box, 198, 112), Grip(box, 150, 50), Grip(box, 150, 80) });

        Marker Moved(Marker marker, MarkerGrip grip, double x, double y) => grip.Dragged(marker, Point.Zero, new Point(x, y), size);
        Assert.Equal(arrow.ArrowTail, Moved(arrow, MarkerGrip.Tip, 0, 40).ArrowTail);
        Assert.Equal(arrow.Tip, Moved(arrow, MarkerGrip.Tail, 0, 40).Tip);
        // Pushed past the edge, a mark keeps its size and an arrow its direction.
        var pushed = Moved(arrow, MarkerGrip.Whole, 300, 0);
        Assert.True(pushed.ArrowTail!.Value.X == 1 && Math.Abs(pushed.X - 0.5) < 0.001);
        Assert.True(Moved(box, MarkerGrip.Whole, -300, 0).Box!.Value.ScaledTo(size).IsClose(new Rect(0, 50, 100, 60), 0.01));
        // A corner dragged past the opposite one turns the box over.
        Assert.True(Moved(box, MarkerGrip.Corner(true, true), -150, 0).Box!.Value.ScaledTo(size).IsClose(new Rect(50, 50, 50, 60), 0.01));
    }

    /// An arrow let go on a word lay across it, and one let go on a face in a photo must not be
    /// moved to the photo's edge.
    [Fact]
    public void AnArrowStopsAtASmallThingAndGoesIntoALargeOne()
    {
        var size = new Size(1000, 600);
        var plan = new ArrowPlan(size, 10, []);
        Rect word = new(200, 100, 120, 20), photo = new(200, 100, 300, 200);
        Point start = new(60, 110), end = new(260, 110);
        Point Tip(Point from, Rect thing) => plan.Drawn(from, end, thing).Tip.ScaledTo(size);
        Assert.True(Near(Tip(start, word), new Point(196.5, 110)));
        Assert.True(Near(Tip(start, photo), end));
        // Drawn within the thing, it goes where it was let go.
        Assert.True(Near(Tip(new Point(210, 110), word), end));
    }

    /// A hand is a few degrees off level. A clear slant is meant.
    [Fact]
    public void ANearlyLevelArrowIsMadeLevel()
    {
        var size = new Size(1000, 600);
        var plan = new ArrowPlan(size, 10, []);
        var level = plan.Drawn(new Point(100, 310), new Point(300, 300), null);
        Assert.Equal(level.Y, level.ArrowTail!.Value.Y);
        var slanted = plan.Drawn(new Point(100, 350), new Point(300, 300), null);
        Assert.True(Near(slanted.ArrowTail!.Value.ScaledTo(size), new Point(100, 350)));
    }

    /// Arrows lay across the words beside what they pointed at, and across each other.
    [Fact]
    public void AnArrowGoesRoundWhatIsInTheWay()
    {
        Size size = new(1000, 600), note = new(80, 20);
        var thing = new Rect(450, 280, 100, 30);
        // Words everywhere but to the right.
        Rect[] words = [new(0, 0, 1000, 270), new(0, 320, 1000, 280), new(0, 280, 440, 30)];
        var arrow = new ArrowPlan(size, 10, words).Arrow(thing, note);
        Assert.True(arrow.ArrowTail!.Value.X > 0.55 && arrow.Side == Marker.Sides.Right);

        var first = new ArrowPlan(size, 10, []).Arrow(thing, note);
        var second = new ArrowPlan(size, 10, [], [first]).Arrow(thing.Offset(-20, 40), note);
        using var a = first.ArrowPath(size, 10)!;
        using var b = second.ArrowPath(size, 10)!;
        using var both = a.Op(b, SkiaSharp.SKPathOp.Intersect);
        Assert.True(both.IsEmpty);
    }

    public static TheoryData<Rect> ArrowTargets => new()
    {
        new Rect(400, 200, 120, 30), new Rect(0, 0, 120, 30), new Rect(880, 570, 120, 30),
        new Rect(0, 570, 1000, 30), new Rect(0, 0, 1000, 30), new Rect(10, 300, 980, 30),
    };

    /// A clicked thing's arrow ran across the thing or off the picture.
    [Theory]
    [MemberData(nameof(ArrowTargets))]
    public void AnArrowAtAThingStaysClearOfIt(Rect thing)
    {
        var size = new Size(1000, 600);
        using var path = new ArrowPlan(size, 11, []).Arrow(thing, new Size(120, 22)).ArrowPath(size, 11)!;
        var shaft = BoundsOf(path);
        Assert.True(new Rect(Point.Zero, size).Contains(shaft) && !shaft.Intersects(thing));
    }

    static List<Point> Wobbly(int count, Func<double, Point> at) => Enumerable.Range(0, count + 1).Select(step =>
        at(step / (double)count).Offset(step % 3 == 0 ? 1.5 : -1, step % 4 == 0 ? -1.5 : 1)).ToList();

    /// Holding still turned a scribble, a tick or a square into a circle or a line.
    [Fact]
    public void OnlyARoughLineOrCircleIsTidied()
    {
        var line = Pencil.Tidied(Wobbly(30, t => new Point(20 + t * 200, 60 + t * 6)))!;
        Assert.True(line.Length == 2 && line[0].Y == line[1].Y);
        var circle = Pencil.Tidied(Wobbly(40, t => new Point(100 + Math.Cos(t * 6.1) * 60, 80 + Math.Sin(t * 6.1) * 25)))!;
        Assert.True(circle.Length > 20 && Near(circle[0], circle[^1]));

        Assert.Null(Pencil.Tidied(Wobbly(60, t => new Point(20 + t * 160, 60 + Math.Sin(t * 25) * 14))));
        Assert.Null(Pencil.Tidied(Wobbly(30, t => t < 0.3 ? new Point(20 + t * 60, 60 + t * 60) : new Point(38 + (t - 0.3) * 90, 78 - (t - 0.3) * 90))));
        Assert.Null(Pencil.Tidied(Wobbly(80, t => new Point(100 + Math.Cos(t * 12.4) * 60, 80 + Math.Sin(t * 12.4) * 40))));
        Assert.Null(Pencil.Tidied(Wobbly(40, t =>
        {
            var side = Math.Min((int)(t * 4), 3);
            var along = (t * 4 - side) * 80;
            return new[] { new Point(along, 0), new Point(80, along), new Point(80 - along, 80), new Point(0, 80 - along) }[side];
        })));
    }

    /// The text box in Windows ends a line with "\r", so a note's lines ran together in the picture.
    [Fact]
    public void ANoteKeepsItsLineBreaks()
    {
        var typed = new Marker(0, 0) { Note = "One\rtwo\r\nthree\nfour" };
        Assert.Equal("One\ntwo\nthree\nfour", typed.Note);
        // A note saved with them is put right as it is read.
        Assert.Equal(typed, Json.Read<Marker>(Json.Write(typed).Replace("\\n", "\\r")));
    }

    /// A version from before the pencil could not read the whole shelf once one was on it.
    [Fact]
    public void APencilsLineIsReadByOldVersionsAndSurvives()
    {
        var page = new Rect(0, 0, 400, 200);
        var mark = Marker.Drawn([new Point(100, 100), new Point(200, 50), new Point(300, 100)], page);
        mark.Color = Marker.Palette[1];
        var saved = Json.Write(mark);
        Assert.Contains("\"style\":\"outline\"", saved);
        Assert.Contains("\"stroke\":[[", saved);
        Assert.Equal(Marker.Styles.Pencil, mark.Style);
        Assert.Equal(mark, Json.Read<Marker>(saved));

        // It answers on its line, not inside its box, and a crop leaves what is left in place.
        Assert.NotNull(Marker.Hit(new Point(200, 54), page.Size, [mark], 6));
        Assert.Null(Marker.Hit(new Point(200, 90), page.Size, [mark], 6));
        using var path = mark.Cropped(new Rect(0.5, 0, 0.5, 1))!.Value.StrokePath(new Size(200, 200))!;
        Assert.True(new Point(path.LastPoint.X, path.LastPoint.Y).DistanceTo(new Point(100, 100)) < 0.1);

        mark.Style = Marker.Styles.Highlight;
        Assert.True(mark.Style == Marker.Styles.Highlight && mark.StrokePath(page.Size) is null);
    }

    // A cover drawn over a found detail and what is beside it shrank to the detail.
    [Fact]
    public void ADrawnCoverHidesAllOfItsBox()
    {
        HiddenArea[] found = [new HiddenArea(new Rect(0.1, 0.1, 0.3, 0.1), "name@example.com", off: true)];
        var wide = new Rect(0.1, 0.1, 0.45, 0.1);
        Assert.Equal([new HiddenArea(wide).Rect], found.Covering(wide).Covered().Select(a => a.Rect));
        Assert.Equal([found[0].Id], found.Covering(new Rect(0.15, 0.12, 0.1, 0.05)).Covered().Select(a => a.Id));
    }
}
