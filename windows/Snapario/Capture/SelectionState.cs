using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;

namespace Snapario.Capture;

/// <summary>
/// What the selection overlay on one screen should show. The input side writes it; the overlay
/// only draws. All rects and points are in the screen's points, origin at its top left.
/// </summary>
sealed class SelectionState
{
    public Collection Batch = new();
    public uint Display;

    public sealed class Collection
    {
        public FrozenPicks Picks = new();
        public bool Collecting;
    }

    /// <summary>The area dragged out so far: where the hand is, or the clean fit it has caught on.</summary>
    public Rect? Area { get; private set; }
    public CaughtFit? Fit { get; private set; }
    public GlideStep Glide { get; private set; } = new();
    /// <summary>Where the pointer is, when it is on this screen.</summary>
    public Point? Pointer;
    /// <summary>True when what is picked will be recorded, not captured.</summary>
    public bool Recording;
    /// <summary>True while the pointer is on the bar, where nothing is being picked.</summary>
    public bool OverBar;
    /// <summary>True while Space is held: the window under the pointer is the selection.</summary>
    public bool WindowMode;
    /// <summary>What a click would take: the thing under the pointer, or in window mode its window.</summary>
    public Pointed? Target;
    /// <summary>
    /// What the target is, and whether scrolling goes to something larger or smaller. Apart
    /// from the target, as these can change while the target stays.
    /// </summary>
    public Thing Thing = Thing.Card;
    public bool HasLevels;
    /// <summary>A possible end for the drag, separate from the area that will be saved.</summary>
    public Point? Suggestion;
    /// <summary>Where the choices along the edge of the screen are, when they show.</summary>
    public Rect? Bar;
    /// <summary>
    /// What is picked next is marked first: with the Mark button on, by the setting, or while Alt is
    /// held. With the setting on, Alt takes one straight away instead.
    /// </summary>
    public bool MarkChosen;
    public bool MarkFirst;
    public bool OptionHeld;
    /// <summary>Alt takes the whole window with the thing in it marked, where it does not skip marking.</summary>
    public bool PointsNext => OptionHeld && MarksNext && !Batch.Collecting && !VanishNext;
    public bool MarksNext => !Recording && !ScrollChosen && (MarkChosen || MarkFirst != OptionHeld);
    /// <summary>True while the Scroll button is on: what is picked next is followed while it scrolls.</summary>
    public bool ScrollChosen { get; private set; }
    /// <summary>
    /// It was turned on with nothing pointed at, so it is about whole pages. Otherwise it goes on
    /// from what is pointed at.
    /// </summary>
    public bool ScrollsWhole { get; private set; }

    /// <summary>
    /// What to do next, after a button that is about what is clicked next and not what was lit before.
    /// Not for the setting or for Alt, which are there all the time.
    /// </summary>
    public (string What, string More)[] Steps
    {
        get
        {
            if (Recording || Batch.Collecting || Marking is not null) return [];
            if (VanishNext) return [("Click what should vanish", "or drag around it")];
            if (!ScrollChosen) return MarkChosen ? [("Click what you want to mark", "or drag over an area")] : [];
            // From the pick to the finished picture.
            var itself = LongCapture.StartsItself;
            return
            [
                ("Click the page", "or drag over part of it"),
                itself ? ("Snapario scrolls it", "keep the pointer on the page") : ("Scroll down", "not too fast"),
                itself ? ("Saved at the end", "Enter stops sooner") : ("Press Enter", "when it has it all"),
            ];
        }
    }

    public void ToggleMarking()
    {
        var on = !ScrollChosen && !VanishNext && (MarkChosen || MarkFirst);
        (MarkChosen, MarkFirst, ScrollChosen, VanishNext) = (!on, false, false, false);
    }

    public void SetScrolling(bool on, bool whole = true)
    {
        (ScrollChosen, ScrollsWhole) = (on, whole);
        if (on) (MarkChosen, VanishNext) = (false, false);
    }

    /// <summary>The Vanish button is on: what is clicked next goes from the screen, instead of being taken.</summary>
    public bool VanishNext;
    /// <summary>
    /// What was made to vanish from the frozen screen, in shares of it, and the screen without it with which
    /// parts those were. For <see cref="SelectionVanish"/>.
    /// </summary>
    public (HiddenArea[] Hidden, (PixelImage Picture, HiddenArea[] Areas)? Covered) Vanished = ([], null);

    /// <summary>The pick being marked, once made.</summary>
    public MarkSession? Marking;

    /// <summary>A drag that has caught: what it holds with the same room all round, and the outline.</summary>
    public readonly record struct CaughtFit(Rect Held, double CornerRadius = 0);

    /// <summary>The way from where the frame was to where it is. A new turn starts each glide.</summary>
    public readonly record struct GlideStep(Point Origin = default, Size Size = default, int Turn = 0);

    /// <summary>
    /// Shows the frame at <paramref name="rect"/>. It is under the hand at every move, and glides only
    /// to a fit and back.
    /// </summary>
    public void Drag(Rect? rect, CaughtFit? fit = null, bool gliding = false)
    {
        if (gliding && Area is Rect area && rect is Rect to && area != to)
        {
            Glide = new GlideStep(new Point(area.MinX - to.MinX, area.MinY - to.MinY),
                new Size(area.Width - to.Width, area.Height - to.Height), Glide.Turn + 1);
        }
        Area = rect;
        Fit = fit;
        if (rect is null || fit is not null) Suggestion = null;
    }

    /// <summary>
    /// One mark, which can take any shape and go back to the one it had. All of it is in the
    /// overlay's points, but <see cref="Arrow"/>, which is saved as it is.
    /// </summary>
    /// <param name="Rect">The thing it is about, or the box drawn.</param>
    public sealed record Mark(Rect Rect, double? CornerRadius = null)
    {
        /// <summary>Where it was clicked, so a second click there is about this mark.</summary>
        public Point? Spot { get; init; }
        /// <summary>The arrow as it was drawn or planned. Null until the mark is one.</summary>
        public Marker? Arrow { get; init; }
        /// <summary>The line as it was drawn by hand. Null until the mark has one.</summary>
        public IReadOnlyList<Point>? Stroke { get; init; }
        /// <summary>Null for the colour that stands out from the picture.</summary>
        public int? Color { get; init; }
        public Marker.Styles Style { get; init; } = Marker.Styles.Arrow;
        public string Note { get; init; } = "";
        /// <summary>The side its note was opened on, so it does not jump while it is typed.</summary>
        public Marker.Sides? Side { get; init; }

        /// <summary>The mark as it is saved with a picture that lies at <paramref name="picture"/>.</summary>
        public Marker ToMarker(Rect picture)
        {
            Marker marker;
            if (Style == Marker.Styles.Arrow && Arrow is Marker arrow) marker = arrow;
            else if (Style == Marker.Styles.Pencil && Stroke is { } stroke) marker = Marker.Drawn(stroke, picture);
            else marker = new Marker(Rect, picture, CornerRadius) { Style = Style };
            (marker.Side, marker.Color, marker.Note) = (Side, Color, Note.Trim());
            return marker;
        }
    }

    /// <summary>A pick held still to be marked.</summary>
    public sealed class MarkSession
    {
        /// <summary>Where the picked picture is.</summary>
        public Rect Rect { get; }
        /// <summary>
        /// The size words have in the finished picture, in points here. Everything drawn while
        /// marking is measured from it, so what is seen is what the picture gets.
        /// </summary>
        public double Font { get; }
        /// <summary>A number's circle.</summary>
        public double Radius => Font * 0.95;
        /// <summary>Room left between a note and the picture's edge.</summary>
        double Margin => Font * 0.4;
        /// <summary>The room a note of a few words takes, before there are any.</summary>
        public Size FewWords => new(Font * 8, Bubble("").Height);

        /// <summary>A picked window, drawn over whatever else was in front of it.</summary>
        public PixelImage? Picture;
        public List<Mark> Marks = [];
        /// <summary>The shape the next mark gets.</summary>
        public Marker.Styles Style;
        /// <summary>Whether marks carry numbers, here and in the finished picture.</summary>
        public bool Numbers = Setting.Get<bool>(Setting.MarkNumbers);
        /// <summary>The colour the next mark gets, or null for <see cref="Clearest"/>.</summary>
        public int? Color = Setting.Get<int?>(Setting.MarkColor);
        /// <summary>The colour that stands out from this picture, as the finished one will have it.</summary>
        public SKColor Clearest = Annotator.MarkerColor;
        /// <summary>Whether the colours to choose from are out.</summary>
        public bool ChoosingColor;
        /// <summary>What the drag under way would leave, and what its box has caught on.</summary>
        public Mark? Draft;
        public Rect? DraftHeld;
        /// <summary>What a click would leave, once the hand has stopped.</summary>
        public Mark? Hover;
        /// <summary>The mark whose note is being typed.</summary>
        public int? Editing;
        /// <summary>True while Hide is the tool.</summary>
        public bool Hiding;
        /// <summary>Whether what is hidden is also erased.</summary>
        public bool Erases = Setting.On(Setting.EraseHidden);
        public HiddenArea[] Hidden = [];
        /// <summary>The picture with its hidden parts covered, and which parts those were.</summary>
        public (PixelImage Picture, HiddenArea[] Areas)? Covered;
        /// <summary>What a click or the drag under way would hide.</summary>
        public Rect? Hides;

        /// <param name="scale">How many pixels a point is.</param>
        public MarkSession(Rect rect, double scale)
        {
            Rect = rect;
            var pixels = new Size(rect.Width * scale, rect.Height * scale);
            Font = NoteLayout.FontSizeFor(pixels.Width, Annotator.FinishedScale(pixels, Setting.On(Setting.ShrinkCaptures))) / scale;
            Style = Enum.TryParse<Marker.Styles>(Setting.Get<string>(Setting.MarkStyle), ignoreCase: true, out var style) ? style : Marker.Styles.Arrow;
        }

        /// <summary>The shape in force: the open mark's, or else the next one's.</summary>
        public Marker.Styles Shape => Editing is int index ? Marks[index].Style : Style;
        /// <summary>True when nothing is marked or hidden.</summary>
        public bool IsBare => Marks.Count == 0 && Hidden.Length == 0;
        public MarkupModel.Tools Tool => Hiding ? MarkupModel.Tools.Hide : Shape switch
        {
            Marker.Styles.Arrow => MarkupModel.Tools.Arrow,
            Marker.Styles.Pencil => MarkupModel.Tools.Pencil,
            _ => MarkupModel.Tools.Mark,
        };
        /// <summary>The colour in force: the open mark's, or else the next one's.</summary>
        public int? Ink => Editing is int index ? Marks[index].Color : Color;
        public SKColor ColorOf(Mark mark) => mark.Color is int own ? NoteLayout.ColorOf(own) : Clearest;

        /// <summary>The bubble round these words.</summary>
        public Size Bubble(string note) => NoteField.SizeFor(note, Font, NoteLayout.WidestFor(Rect.Width, Font));

        public NoteSpot SpotOf(Mark mark) => new(mark.ToMarker(Rect), Rect.Size, Radius, Numbers);

        /// <summary>
        /// How to point at things on this picture, clear of what is in it and of every mark but
        /// the one at <paramref name="without"/>. <paramref name="content"/> is in the picture's own points.
        /// </summary>
        public ArrowPlan Plan(IReadOnlyList<Rect> content, int? without = null)
        {
            var others = Marks.Where((_, index) => index != without).ToList();
            return new ArrowPlan(Rect.Size, Radius, content, others.Select(m => m.ToMarker(Rect)).ToList(),
                others.Where(m => m.Note.Length > 0).Select(m => PlaceOf(Bubble(m.Note), m).Offset(-Rect.MinX, -Rect.MinY)), Numbers);
        }

        Marker.Sides SideOf(Mark mark, Size note) => mark.Side ?? SpotOf(mark).SideFor(note, Margin);

        /// <summary>Whether a note there stays off its own mark.</summary>
        public bool Fits(Size note, Marker.Sides side, Mark mark) => SpotOf(mark).Fits(note, side, Margin);

        /// <summary>Where a mark's note goes, in the overlay's points.</summary>
        public Rect PlaceOf(Size note, Mark mark) => SpotOf(mark).Place(note, SideOf(mark, note), Margin).Offset(Rect.MinX, Rect.MinY);
    }

    public sealed record Pointed(
        Rect Rect, double? CornerRadius, Window? Window, FrozenPicks.Source? Source, Rect? SourceRect, CaptureFrame? Frame,
        PickHistory.Choice? Correction, bool Learned, bool Stepped)
    {
        /// <summary>It goes on below what is pointed at, down to the window's bottom.</summary>
        public bool IsColumn { get; init; }
        /// <summary>With Alt held: the thing in this window that a click points at.</summary>
        public (Rect Rect, double? CornerRadius)? Points { get; init; }
        /// <summary>The thing itself, or the one that is pointed at.</summary>
        public Rect Itself => Points?.Rect ?? Rect;
        /// <summary>The corner its outline is drawn with.</summary>
        public double OutlineRadius => CornerRadius ?? (Window is null ? 7 : 12);
    }

    /// <summary>A whole window that is the target, with the name and program it is shown by.</summary>
    public sealed record Window(uint Id, string? Name, string? Path);
}
