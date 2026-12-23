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

    /// A lone mark used to carry a "1" that pointed at nothing.
    [Theory]
    [InlineData(null, 0, false)]
    [InlineData(null, 1, false)]
    [InlineData(null, 2, true)]
    [InlineData(Numbering.Auto, 1, false)]
    [InlineData(Numbering.Always, 1, true)]
    [InlineData(Numbering.Always, 0, false)]
    [InlineData(Numbering.Never, 3, false)]
    public void NumbersShowWhenTheyHelp(Numbering? mode, int marks, bool shown)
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
