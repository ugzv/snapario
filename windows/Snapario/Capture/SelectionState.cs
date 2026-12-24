using Snapario.Core;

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
    /// <summary>True while the Mark button is on, or Alt is held: what is picked next is marked first.</summary>
    public bool MarkChosen;
    public bool OptionHeld;
    /// <summary>True while the Scroll button is on: what is picked next is followed while it scrolls.</summary>
    public bool ScrollChosen;
    public bool MarksNext => !Recording && !ScrollChosen && (MarkChosen || OptionHeld);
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

    /// <summary>A mark: a box drawn on the pick, or a spot clicked, which has no size.</summary>
    public sealed class Mark(Rect rect, double? cornerRadius = null)
    {
        public Rect Rect = rect;
        public double? CornerRadius = cornerRadius;
        public string Note = "";
        public Marker.Styles Style = Marker.Styles.Outline;
    }

    public sealed class MarkSession(Rect rect)
    {
        /// <summary>A number's circle, as drawn while marking.</summary>
        public const double NumberRadius = 11;

        /// <summary>Where the picked picture is.</summary>
        public Rect Rect = rect;
        /// <summary>A picked window, drawn over whatever else was in front of it.</summary>
        public PixelImage? Picture;
        /// <summary>Boxes drawn so far, and spots clicked, which have no size.</summary>
        public List<Mark> Marks = [];
        public Marker.Styles Style = Marker.Styles.Outline;
        /// <summary>Whether marks carry numbers, here and in the finished picture.</summary>
        public bool Numbers = Setting.Get<bool>(Setting.MarkNumbers);
        public Rect? Draft;
        /// <summary>What a click would put a box round.</summary>
        public Mark? Hover;
        public bool Stepped;
        /// <summary>The mark whose note is being typed.</summary>
        public int? Editing;

        /// <summary>
        /// Which side of its number, or of where one would be, a note goes, and how high: right of it, or left near the
        /// picture's right edge, and raised so it never lies across its own box.
        /// </summary>
        public (bool Right, Point Centre) NotePlace(Rect mark, double height)
        {
            var number = NumberCentre(mark);
            var right = number.X < Rect.MinX + Rect.Width * 0.62;
            var clear = mark.MinY - 5 - height / 2;
            return (right, new Point(number.X + (right ? 18 : -18),
                mark.Width > 0 && clear - height / 2 > 0 ? Math.Min(number.Y, clear) : number.Y));
        }

        /// <summary>Where a mark's number sits, as in the finished picture: off a box's corner.</summary>
        public Point NumberCentre(Rect mark)
        {
            var off = mark.Width > 0 ? NumberRadius * NoteSpot.NumberOffset : 0;
            return new Point(Math.Max(mark.MinX - off, Rect.MinX + NumberRadius), Math.Max(mark.MinY - off, Rect.MinY + NumberRadius));
        }
    }

    public sealed record Pointed(
        Rect Rect, double? CornerRadius, Window? Window, FrozenPicks.Source? Source, Rect? SourceRect, CaptureFrame? Frame,
        PickHistory.Choice? Correction, bool Learned, bool Stepped)
    {
        /// <summary>The corner its outline is drawn with.</summary>
        public double OutlineRadius => CornerRadius ?? (Window is null ? 7 : 12);
    }

    /// <summary>A whole window that is the target, with the name and program it is shown by.</summary>
    public sealed record Window(uint Id, string? Name, string? Path);
}
