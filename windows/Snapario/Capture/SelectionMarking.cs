using Microsoft.UI.Dispatching;
using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;
using static Snapario.Capture.CaptureNative;

namespace Snapario.Capture;

/// <summary>
/// Marking a picked picture. Every click leaves a mark: on the thing there, or on the bare spot.
/// A drag draws the shape by hand: an arrow, a box, a highlight or a pencil's line. Each opens a
/// caret, so typing gives it a note, and going on to the next one leaves it without. A click on a
/// mark opens its note again, and a drag moves it or takes it by an end or a corner.
/// </summary>
sealed class SelectionMarking
{
    readonly SelectionState state;
    readonly SelectionView view;
    readonly Action onCopy;
    /// <summary>Asked to keep this part of the overlay in sight.</summary>
    readonly Action<Rect> onOpen;
    readonly MarkingOverlay overlay = new();

    SmartSelect.Targets targets;
    /// <summary>What arrows and notes keep off, in the overlay's points.</summary>
    List<Rect> content;
    PictureView? look;
    /// <summary>The pencil's line under way, and what holding still at its end made of it.</summary>
    List<Point> stroke = [];
    Point[]? tidied;
    Point? press, pointer;
    /// <summary>What a click would leave, shown only once the hand has stopped.</summary>
    SelectionState.Mark? pointed;
    readonly Pause resting = new(), holding = new();
    SmartSelect.Cursor level;
    /// <summary>The box being drawn, and the mark being moved.</summary>
    SmartSelect.BoxDrag box;
    (int Index, MarkerGrip Grip, SelectionState.Mark Was, bool Moved)? held;
    /// <summary>Whether the button went down on the words of the open note, to select them.</summary>
    bool selecting;
    /// <summary>What Undo takes back, newest last: a mark added, or one moved from where it was.</summary>
    readonly List<(int Index, SelectionState.Mark? Was)> history = [];
    DispatcherQueueTimer? blink;

    /// <summary>The note being typed, if one is.</summary>
    public NoteField? Field { get; private set; }
    /// <summary>The pointer's shape changes over a mark that can be taken hold of.</summary>
    public IntPtr Cursor { get; private set; } = IDC_CROSS;

    public SelectionMarking(SelectionState state, SelectionView view, List<ScreenBox> boxes, Action onCopy, Action<Rect> onOpen)
    {
        this.state = state;
        this.view = view;
        targets = new SmartSelect.Targets(boxes);
        content = ArrowPlan.Content(boxes);
        this.onCopy = onCopy;
        this.onOpen = onOpen;
    }

    /// <summary>What was seen on the picture, in the overlay's points.</summary>
    public void See(List<ScreenBox> boxes)
    {
        targets = new SmartSelect.Targets(boxes);
        content = ArrowPlan.Content(boxes);
    }

    /// <summary>The picture being marked, to choose a colour that stands out from it.</summary>
    public void Look(PixelImage? picture)
    {
        if (picture is null) return;
        look = PictureView.Make(picture);
        ChooseColor();
    }

    public void Close()
    {
        blink?.Stop();
        blink = null;
        resting.Cancel();
        holding.Cancel();
        overlay.Close();
    }

    public bool IsAnimating(double now) => overlay.IsAnimating;

    public void Draw(SKCanvas canvas, double now)
    {
        if (state.Marking is { } marking) overlay.Draw(canvas, marking, Field, new Rect(Point.Zero, view.Screen.Points), now);
    }

    // Pointer

    public void Step(int by)
    {
        if (pointer is Point at && press is null) Moved(at, by);
    }

    /// <summary>The pointer went off the picture, to the bar or another screen.</summary>
    public void Left()
    {
        resting.Cancel();
        pointer = null;
        if (press is null && state.Marking is { } marking) marking.Hover = null;
    }

    public void Moved(Point point, int step = 0, bool snapping = true)
    {
        pointer = point;
        if (state.Marking is not { } marking) return;
        pointed = marking.Rect.Contains(point) && MarkAt(point) is null ? Aimed(point, snapping ? ThingAt(point, step) : null) : null;
        Cursor = GripAt(point) is { } grip ? CursorFor(grip.Grip) : IDC_CROSS;
        resting.Cancel();
        if (step != 0) marking.Hover = pointed;
        else
        {
            marking.Hover = null;
            if (pointed is null) return;
            resting.Then(160, () =>
            {
                if (press is not null) return;
                marking.Hover = pointed;
                view.Panel.Invalidate();
            });
        }
    }

    public void Pressed(Point point, bool snapping)
    {
        if (Field is { } note && note.Holds(point))
        {
            selecting = !note.Press(point, WasDown(VK_SHIFT));
            return;
        }
        Moved(point, snapping: snapping);
        resting.Cancel();
        // A click beside the picture is only done with the note.
        if (state.Marking is not { } marking || !marking.Rect.Contains(point))
        {
            CloseNote();
            return;
        }
        press = point;
        (stroke, tidied) = ([point], null);
        box = new SmartSelect.BoxDrag(point, Clock.Now);
        held = GripAt(point) is { } grip ? (grip.Index, grip.Grip, marking.Marks[grip.Index], false) : null;
    }

    public void Dragged(Point point, bool snapping)
    {
        if (selecting)
        {
            Field?.Click(point, selecting: true);
            return;
        }
        if (press is not Point start || state.Marking is not { } marking) return;
        if (held is not null)
        {
            Move(start, point, snapping);
            return;
        }
        if (marking.Style == Marker.Styles.Pencil) Pencil(point, snapping);
        else if (marking.Style != Marker.Styles.Arrow)
        {
            box.Move(point, Clock.Now, targets, marking.Rect, snapping);
            resting.Then(140, () =>
            {
                if (press is null) return;
                box.Rest(point, targets, marking.Rect, snapping);
                Show(Drawn(start, point, snapping));
                view.Panel.Invalidate();
            });
        }
        Show(Drawn(start, point, snapping));
    }

    /// <summary>Shows what the drag would leave.</summary>
    void Show(SelectionState.Mark? drawn)
    {
        if (drawn is null || state.Marking is not { } marking) return;
        (marking.Draft, marking.DraftHeld, marking.Hover) = (drawn, box.Held, null);
    }

    public void Released(Point point, bool snapping)
    {
        selecting = false;
        if (press is not Point start || state.Marking is not { } marking) return;
        press = null;
        holding.Cancel();
        resting.Cancel();
        marking.Draft = null;
        var was = held;
        held = null;
        if (was is { Moved: true } moved)
        {
            Settle(moved.Index, moved.Was);
            return;
        }
        // Quickly drawn boxes are let go before they have settled.
        box.Rest(point, targets, marking.Rect, snapping);
        if (was is null && Drawn(start, point, snapping) is { } drawn) Add(drawn);
        else if (MarkAt(start) is int index) Edit(index);
        else if (pointed is not null) Add(pointed);
    }

    /// <summary>The drag ended without the button coming up. Nothing new comes of it.</summary>
    public void Dropped()
    {
        if (held is { Moved: true } moved) Settle(moved.Index, moved.Was);
        selecting = false;
        LetGo();
        if (state.Marking is { } marking) marking.Draft = null;
    }

    void LetGo()
    {
        (press, held) = (null, null);
        holding.Cancel();
        resting.Cancel();
    }

    // Moving a mark

    /// <summary>The mark a drag from <paramref name="point"/> moves, and by what. The pencil draws across anything.</summary>
    (int Index, MarkerGrip Grip)? GripAt(Point point)
    {
        if (state.Marking is not { } marking || marking.Style == Marker.Styles.Pencil) return null;
        if (LabelAt(point) is int label)
            return (label, marking.Marks[label].Style == Marker.Styles.Arrow ? MarkerGrip.Tail : MarkerGrip.Whole);
        return LineAt(point) is int index
            && MarkerGrip.At(Local(point), marking.Marks[index].ToMarker(marking.Rect), marking.Rect.Size, MarkupModel.HitReach) is { } grip
                ? (index, grip) : null;
    }

    static IntPtr CursorFor(MarkerGrip grip) =>
        grip.Part != MarkerGrip.Parts.Corner ? IDC_SIZEALL : grip.Right == grip.Bottom ? IDC_SIZENWSE : IDC_SIZENESW;

    void Move(Point start, Point point, bool snapping)
    {
        if (held is not { } hold || state.Marking is not { } marking) return;
        if (!hold.Moved && point.DistanceTo(start) < SelectionView.MinSide) return;
        held = hold with { Moved = true };
        var size = marking.Rect.Size;
        var was = hold.Was.ToMarker(marking.Rect);
        var now = hold.Grip.Dragged(was, Local(start), Local(point), size);
        var mark = hold.Was;
        if (mark.Style == Marker.Styles.Arrow)
        {
            // Pointed at something else, it catches on it as a new arrow would.
            var found = hold.Grip == MarkerGrip.Tip && snapping ? Marker.Target(point, targets.Boxes, marking.Rect) : null;
            var tip = now.Tip.ScaledTo(size);
            if (hold.Grip != MarkerGrip.Whole && now.ArrowTail?.ScaledTo(size) is Point tail)
            {
                if (tail.DistanceTo(tip) < marking.Radius * 2) return;
                mark = mark with { Arrow = snapping ? Plan(marking, hold.Index).Drawn(tail, tip, found is { } on ? Local(on.Rect) : null) : now };
            }
            else mark = mark with { Arrow = now };
            if (hold.Grip != MarkerGrip.Tail)
                mark = mark with { Rect = found?.Rect ?? Around(tip.Offset(marking.Rect.MinX, marking.Rect.MinY)).Rect, CornerRadius = found?.CornerRadius };
            // The other shapes are made again from where it points now.
            mark = mark with { Stroke = null, Side = null };
        }
        else if (was.Box?.ScaledTo(size) is Rect before && now.Box?.ScaledTo(size) is Rect after)
        {
            double dx = after.MinX - before.MinX, dy = after.MinY - before.MinY;
            mark = mark.Style == Marker.Styles.Pencil
                ? mark with { Rect = mark.Rect.Offset(dx, dy), Stroke = mark.Stroke?.Select(p => p.Offset(dx, dy)).ToArray(), Arrow = null }
                : mark with { Rect = after.Offset(marking.Rect.MinX, marking.Rect.MinY), Arrow = null, Stroke = null };
        }
        marking.Marks[hold.Index] = mark with { Note = marking.Marks[hold.Index].Note };
        marking.Hover = null;
        if (marking.Editing == hold.Index) MoveField();
    }

    /// <summary>A moved mark is let go: its note finds its place, and Undo can put it back.</summary>
    void Settle(int index, SelectionState.Mark was)
    {
        history.Add((index, was));
        if (state.Marking is not { } marking || marking.Editing == index) return;
        var mark = marking.Marks[index];
        if (mark.Note.Length > 0) marking.Marks[index] = mark with { Side = Plan(marking, index).SideFor(mark.ToMarker(marking.Rect), marking.Bubble(mark.Note)) };
    }

    /// <summary>
    /// Adds to the pencil's line. Held still at its end, a rough line or circle becomes a clean
    /// one; going on from there takes that back.
    /// </summary>
    void Pencil(Point to, bool snapping)
    {
        if (state.Marking is not { } marking) return;
        var rect = marking.Rect;
        var point = new Point(Math.Clamp(to.X, rect.MinX, rect.MaxX), Math.Clamp(to.Y, rect.MinY, rect.MaxY));
        var moved = point.DistanceTo(stroke[^1]);
        if (tidied is not null)
        {
            if (moved <= 12) return;
            tidied = null;
        }
        if (moved < 1.5) return;
        stroke.Add(point);
        holding.Cancel();
        if (!snapping) return;
        holding.Then(380, () =>
        {
            if (press is null || Core.Pencil.Tidied(stroke) is not { } clean) return;
            tidied = clean;
            Show(Drawn(point, point, true));
            view.Panel.Invalidate();
        });
    }

    /// <summary>The thing under the pointer, or a larger or smaller one after scrolling.</summary>
    SelectionState.Mark? ThingAt(Point point, int step)
    {
        if (state.Marking?.Rect is not Rect rect) return null;
        var levels = SmartSelect.Levels(point, targets.Boxes, null).Where(b => !b.Rect.Contains(rect)).ToList();
        if (level.Index(levels, step) is not int index) return null;
        var cut = SmartSelect.Cut(index, levels).Intersection(rect);
        return level.Adjusted || Marker.IsPart(new ScreenBox(cut, levels[index].Kind), rect)
            ? new SelectionState.Mark(cut, levels[index].CornerRadius) : null;
    }

    /// <summary>What a click leaves: a mark on the thing there, or else on the bare spot.</summary>
    SelectionState.Mark? Aimed(Point point, SelectionState.Mark? thing)
    {
        if (state.Marking is not { } marking) return null;
        var mark = (thing ?? Around(point)) with { Style = marking.Style, Color = marking.Color, Spot = point };
        if (marking.Style == Marker.Styles.Arrow)
        {
            var arrow = Plan(marking).Arrow(thing is null ? new Rect(Local(point), Size.Zero) : Local(thing.Rect), marking.FewWords, Local(point));
            mark = mark with { Arrow = arrow, Side = arrow.Side };
        }
        else if (marking.Style == Marker.Styles.Pencil && thing is null)
        {
            // A dot, as a pencil leaves.
            var dot = new Rect(point, Size.Zero).Inset(-marking.Radius * 0.2);
            mark = mark with { Rect = dot, Stroke = Core.Pencil.Circle(dot) };
        }
        return Complete(marking, mark);
    }

    SelectionState.Mark? Drawn(Point start, Point point, bool snapping)
    {
        if (state.Marking is not { } marking) return null;
        var rect = marking.Rect;
        if (marking.Style == Marker.Styles.Pencil)
        {
            IReadOnlyList<Point> line = tidied is { } clean ? clean : stroke.ToArray();
            var around = Core.Pencil.Bounds(line);
            return Math.Max(around.Width, around.Height) < MarkupModel.ShortestDrag ? null
                : new SelectionState.Mark(around) { Stroke = line, Color = marking.Color, Style = marking.Style };
        }
        if (point.DistanceTo(start) < MarkupModel.ShortestDrag) return null;
        if (marking.Style == Marker.Styles.Arrow)
        {
            var found = snapping ? Marker.Target(point, targets.Boxes, rect) : null;
            var mark = found is { } thing ? new SelectionState.Mark(thing.Rect, thing.CornerRadius) : Around(point);
            return mark with
            {
                // With Ctrl held the arrow stays exactly as drawn.
                Arrow = snapping ? Plan(marking).Drawn(Local(start), Local(point), found is { } on ? Local(on.Rect) : null)
                    : Marker.Pointing(Local(point), rect.Size, Local(start)),
                Color = marking.Color,
            };
        }
        var meant = box.Rect;
        if (meant.Width <= SelectionView.MinSide || meant.Height <= SelectionView.MinSide) return null;
        var corner = targets.Boxes.Where(b => b.Rect.IsClose(meant, 2)).Select(b => b.CornerRadius).FirstOrDefault();
        return new SelectionState.Mark(meant, corner) { Color = marking.Color, Style = marking.Style };
    }

    /// <summary>Something to put a box round where an arrow points at nothing in particular.</summary>
    SelectionState.Mark Around(Point point) =>
        new(new Rect(point.X - 32, point.Y - 16, 64, 32).Intersection(state.Marking?.Rect ?? Rect.Zero));

    Point Local(Point point) => state.Marking is { } marking ? point.Offset(-marking.Rect.MinX, -marking.Rect.MinY) : point;

    Rect Local(Rect rect) => new(Local(rect.Origin), rect.Size);

    ArrowPlan Plan(SelectionState.MarkSession marking, int? without = null) => marking.Plan(content.Select(Local).ToList(), without);

    /// <summary>The mark whose note or number is at <paramref name="point"/>.</summary>
    int? LabelAt(Point point)
    {
        if (state.Marking is not { } marking) return null;
        for (var index = marking.Marks.Count - 1; index >= 0; index--)
        {
            var mark = marking.Marks[index];
            if (mark.Note.Length > 0 && marking.PlaceOf(marking.Bubble(mark.Note), mark).Contains(point)
                || marking.Numbers && Local(point).DistanceTo(marking.SpotOf(mark).Center) <= marking.Radius + 3) return index;
        }
        return null;
    }

    /// <summary>The mark whose line is at <paramref name="point"/>.</summary>
    int? LineAt(Point point)
    {
        if (state.Marking is not { } marking) return null;
        var markers = marking.Marks.Select(m => m.ToMarker(marking.Rect)).ToList();
        return Marker.Hit(Local(point), marking.Rect.Size, markers, MarkupModel.HitReach) is Marker hit
            ? markers.FindIndex(m => m.Id == hit.Id) : null;
    }

    /// <summary>
    /// The mark a click at <paramref name="point"/> is about: by its note, its number, its line, or the thing it
    /// is already on in this shape.
    /// </summary>
    int? MarkAt(Point point)
    {
        if ((LabelAt(point) ?? LineAt(point)) is int index) return index;
        if (state.Marking is not { } marking || Marker.Target(point, targets.Boxes, marking.Rect)?.Rect is not Rect there) return null;
        var same = marking.Marks.FindLastIndex(m => m.Style == marking.Style && m.Rect.IsClose(there, 3)
            // One long line or photo can take many arrows, each at its own spot.
            && (m.Style != Marker.Styles.Arrow || m.Spot is Point spot && spot.DistanceTo(point) <= MarkupModel.SameSpot));
        return same < 0 ? null : same;
    }

    // Marks and notes

    /// <summary>Marks a thing in the shape in force.</summary>
    public void Add(SelectionState.Mark mark)
    {
        if (state.Marking is not { } marking) return;
        CloseNote();
        level = new SmartSelect.Cursor();
        (pointer, pointed) = (null, null);
        resting.Cancel();
        marking.Marks.Add(Complete(marking, mark with { Style = marking.Style, Color = marking.Color }));
        marking.Hover = null;
        ChooseColor();
        history.Add((marking.Marks.Count - 1, null));
        Edit(marking.Marks.Count - 1);
    }

    void Remove(SelectionState.MarkSession marking, int index)
    {
        // A key can take a mark away while it is being dragged.
        LetGo();
        marking.Draft = null;
        marking.Marks.RemoveAt(index);
        // Later marks move up one.
        history.RemoveAll(step => step.Index == index);
        for (var at = 0; at < history.Count; at++)
            if (history[at].Index > index) history[at] = history[at] with { Index = history[at].Index - 1 };
        ChooseColor();
    }

    /// <summary>
    /// Gives a mark what its shape is drawn from: an arrow that points at its thing, or a
    /// pencil's line round it.
    /// </summary>
    SelectionState.Mark Complete(SelectionState.MarkSession marking, SelectionState.Mark mark, int? without = null)
    {
        if (mark is { Style: Marker.Styles.Arrow, Arrow: null })
        {
            var arrow = Plan(marking, without).Arrow(Local(mark.Rect), marking.FewWords);
            return mark with { Arrow = arrow, Side = arrow.Side };
        }
        if (mark is { Style: Marker.Styles.Pencil, Stroke: null })
        {
            // An oval has to be larger than what it goes round, more so sideways.
            var room = marking.Radius * 0.5;
            return mark with { Stroke = Core.Pencil.Circle(mark.Rect.Inset(-room - mark.Rect.Width * 0.08, -room).Intersection(marking.Rect)) };
        }
        return mark;
    }

    public void Undo()
    {
        CloseNote();
        if (state.Marking is not { } marking || history.Count == 0) return;
        var (index, was) = history[^1];
        history.RemoveAt(history.Count - 1);
        if (was is null) Remove(marking, index);
        else marking.Marks[index] = was with { Note = marking.Marks[index].Note };
    }

    /// <summary>Picks the shape of the marks to come. The one that is open is done with.</summary>
    public void Choose(Marker.Styles style)
    {
        CloseNote();
        Keep(style);
    }

    void Keep(Marker.Styles style)
    {
        if (state.Marking is not { } marking) return;
        marking.Style = style;
        marking.Hover = null;
        Setting.Set(Setting.MarkStyle, style.ToString().ToLowerInvariant());
    }

    /// <summary>Changes the shape of the open mark and of those to come.</summary>
    public void NextShape(bool back = false)
    {
        if (state.Marking is not { } marking) return;
        var style = marking.Shape.Next(back);
        Keep(style);
        if (marking.Editing is not int index) return;
        marking.Marks[index] = Complete(marking, marking.Marks[index] with { Style = style }, index);
        MoveField();
    }

    /// <summary>Picks the colour of the open mark and of those to come. Null is the one that stands out.</summary>
    public void Choose(int? color)
    {
        if (state.Marking is not { } marking) return;
        (marking.Color, marking.Hover) = (color, null);
        Setting.Set(Setting.MarkColor, color);
        if (marking.Editing is int index) marking.Marks[index] = marking.Marks[index] with { Color = color };
        ChooseColor();
    }

    /// <summary>Asks the picture which colour stands out from it, as the finished picture will.</summary>
    void ChooseColor()
    {
        if (state.Marking is not { } marking) return;
        if (look is not null) marking.Clearest = look.ClearestColor(marking.Marks.Select(m => m.ToMarker(marking.Rect)).ToList());
        if (Field is not null && marking.Editing is int index) Field.Color = marking.ColorOf(marking.Marks[index]);
    }

    public void ToggleNumbers()
    {
        if (state.Marking is not { } marking) return;
        marking.Numbers = !marking.Numbers;
        Setting.Set(Setting.MarkNumbers, marking.Numbers);
        MoveField();
    }

    /// <summary>Nothing more is marked: what is left on screen is the picture.</summary>
    public void Finish()
    {
        CloseNote();
        resting.Cancel();
        if (state.Marking is { } marking) marking.Hover = null;
    }

    void Edit(int index)
    {
        CloseNote();
        if (state.Marking is not { } marking) return;
        marking.Editing = index;
        var mark = marking.Marks[index];
        Field = new NoteField(mark.Note, marking.Font, marking.ColorOf(mark));
        MoveField();
        if (Calm.On) return;
        blink = App.Current!.Queue.CreateTimer();
        blink.Interval = TimeSpan.FromMilliseconds(NoteField.Blink);
        blink.Tick += (_, _) =>
        {
            if (Field is null) return;
            Field.CaretOn = !Field.CaretOn;
            view.Panel.Invalidate();
        };
        blink.Start();
    }

    /// <summary>Puts the open note on the side of its mark with room for a few words, and keeps it there.</summary>
    void MoveField()
    {
        if (Field is null || state.Marking is not { Editing: int index } marking) return;
        var mark = marking.Marks[index];
        var marker = mark.ToMarker(marking.Rect);
        var size = marking.Bubble(mark.Note);
        var room = new Size(Math.Max(size.Width, marking.FewWords.Width), size.Height);
        var planned = mark is { Style: Marker.Styles.Arrow, Note.Length: 0 } ? mark.Arrow?.Side : null;
        marking.Marks[index] = mark = mark with { Side = planned ?? Plan(marking, index).SideFor(marker, room) };
        using var arrow = marker.ArrowPath(marking.Rect.Size, marking.Radius);
        var shape = arrow is null ? mark.Rect
            : new Rect(arrow.TightBounds.Left, arrow.TightBounds.Top, arrow.TightBounds.Width, arrow.TightBounds.Height).Offset(marking.Rect.MinX, marking.Rect.MinY);
        onOpen(shape.Union(marking.PlaceOf(room, mark)));
        Fit(marking, index);
    }

    void Fit(SelectionState.MarkSession marking, int index)
    {
        var mark = marking.Marks[index];
        if (Field is not null) Field.Frame = marking.PlaceOf(marking.Bubble(mark.Note), mark);
    }

    void CloseNote()
    {
        blink?.Stop();
        blink = null;
        if (Field is null) return;
        Field = null;
        if (state.Marking is not { } marking) return;
        // Words that outgrew their side of the mark find a better one now that they are done.
        if (marking.Editing is int index && marking.Marks[index] is { Side: Marker.Sides side, Note.Length: > 0 } mark
            && marking.Bubble(mark.Note) is var size && !marking.Fits(size, side, mark))
            marking.Marks[index] = mark with { Side = Plan(marking, index).SideFor(mark.ToMarker(marking.Rect), size) };
        marking.Editing = null;
    }

    /// <summary>Writes what the field holds into the mark it is for.</summary>
    void Store()
    {
        if (state.Marking is not { Editing: int index } marking || Field is null) return;
        marking.Marks[index] = marking.Marks[index] with { Note = Field.Text };
        Fit(marking, index);
    }

    public void Type(char character)
    {
        if (Field?.Type(character) == true) Store();
    }

    /// <summary>The keys that end a note or change its mark. The rest are the field's own.</summary>
    public void Key(int key)
    {
        if (Field is null || state.Marking is not { Editing: int index } marking) return;
        var empty = Field.Text.Length == 0;
        switch (key)
        {
            case VK_TAB:
                NextShape(back: WasDown(VK_SHIFT));
                break;
            case VK_RETURN:
                // With nothing typed there is nothing to finish, so Enter copies.
                if (empty) onCopy(); else CloseNote();
                break;
            case VK_ESCAPE:
                CloseNote();
                break;
            case VK_BACK when empty:
                CloseNote();
                Remove(marking, index);
                break;
            case 'Z' when Command:
                if (Field.Undo()) Store();
                else if (empty) Undo();
                break;
            default:
                if (Field.Key(key)) Store();
                break;
        }
    }
}
