using SkiaSharp;
using Microsoft.UI.Input;
using Snapario.Core;
using Windows.System;
using Windows.UI.Core;

namespace Snapario.Notes;

/// <summary>
/// What is marked on one picture while its editor is open: the numbered notes and the hidden
/// parts. Every change is saved as it is made, and can be taken back. Use it from the UI thread;
/// <see cref="Changed"/> is raised after each change, for the views to draw it.
/// </summary>
sealed class MarkupModel
{
    public enum Tools { Mark, Arrow, Pencil, Hide, Crop, Background }

    public readonly ShelfItem Item;
    public readonly ShelfStore Store;
    public List<Marker> Markers { get; private set; }
    public List<HiddenArea> Hidden { get; private set; }
    /// <summary>The picture's own choice of whether marks carry numbers. Null leaves it to the marks.</summary>
    public Numbering? Numbering { get; private set; }
    /// <summary>What an open note says before it has words.</summary>
    public const string Prompt = "Add a note";
    /// <summary>How far off a mark's line a click still counts as on it, in points on screen.</summary>
    public const double HitReach = 7;
    /// <summary>The shortest drag that draws something. Less is a click.</summary>
    public const double ShortestDrag = 8;
    /// <summary>A second click this close to an arrow's own spot is about that arrow.</summary>
    public const double SameSpot = 16;
    /// <summary>About how much room a note takes beside an arrow's tail, on screen.</summary>
    const double NoteRoom = 120;

    /// <summary>A small copy of the picture, for notes to stay clear of what is in it.</summary>
    public PixelImage? Small { get; private set; }

    public void SetSmall(PixelImage? small)
    {
        Small = small;
        Changed?.Invoke();
    }
    /// <summary>The marks and the hidden parts changed, or anything else a view shows.</summary>
    public event Action? Changed;
    /// <summary>The open note changed. The view saves what was typed a moment later, not in the middle of the change.</summary>
    public event Action? EditingChanged;
    /// <summary>Moves the editor on to the copy just cropped.</summary>
    public Action<ShelfItem>? OnCropped { get; set; }

    Guid? editing;
    /// <summary>
    /// The mark whose note is open. A mark opens its own as it is placed, so there is nothing to
    /// click before saying what is off, and one left empty is simply no note.
    /// </summary>
    public Guid? Editing
    {
        get => editing;
        set
        {
            if (editing == value) return;
            editing = value;
            OpenSide = value is Guid id ? CalmSide(id) : null;
            EditingChanged?.Invoke();
            Changed?.Invoke();
        }
    }

    /// <summary>Where the open note sits, settled as it opens so that it never moves while it is typed.</summary>
    public Marker.Sides? OpenSide { get; private set; }

    Tools tool = Tools.Mark;
    Tools beforeCrop = Tools.Mark;

    public Tools Tool
    {
        get => tool;
        set
        {
            if (tool == value) return;
            var old = tool;
            tool = value;
            editing = null;
            choosingColor = false;
            OpenSide = null;
            if (old == Tools.Crop) Crop = null; else if (value == Tools.Crop) beforeCrop = old;
            KeepLook();
            EditingChanged?.Invoke();
            Changed?.Invoke();
        }
    }

    /// <summary>Whether the marks answer to the pointer while this tool is in use.</summary>
    public bool Marks => tool is Tools.Mark or Tools.Arrow or Tools.Pencil;

    /// <summary>The part to keep, in shares of the picture.</summary>
    public Rect? Crop { get; private set; }

    public void EndCrop() => Tool = beforeCrop;

    /// <summary>How the next box is drawn. A mark switched to a highlight makes the next one a highlight too.</summary>
    public Marker.Styles BoxStyle { get; private set; } = Marker.Styles.Outline;

    /// <summary>The colour the next mark gets. Null for the one that stands out from the picture.</summary>
    public int? Color { get; private set; } = Setting.Get<int?>(Setting.MarkColor);
    SKColor clearest = Annotator.MarkerColor;
    /// <summary>The one that does, as the picture sent will have it.</summary>
    public SKColor Clearest
    {
        get => clearest;
        set
        {
            if (clearest == value) return;
            clearest = value;
            Changed?.Invoke();
        }
    }
    bool choosingColor;
    /// <summary>Whether the colours to choose from are out.</summary>
    public bool ChoosingColor
    {
        get => choosingColor;
        set
        {
            if (choosingColor == value) return;
            choosingColor = value;
            Changed?.Invoke();
        }
    }
    /// <summary>Whether what is hidden next is erased.</summary>
    public bool Erases { get; private set; } = Setting.Get<bool>(Setting.EraseHidden);
    /// <summary>The part hidden last, which Erase is about too.</summary>
    Guid? covered;

    /// <summary>The picture itself, to measure what is hidden in it.</summary>
    PixelImage? picture;
    /// <summary>What a click hides, by the things under the pointer.</summary>
    readonly Dictionary<string, Rect?> spots = [];
    /// <summary>What is in the picture: the things a click can mean. Found once, at <c>scanned</c> size.</summary>
    List<ScreenBox> things = [];
    Size scanned = Size.Zero;
    (Size Size, SmartSelect.Targets Targets, List<Rect> Content)? scaled;
    /// <summary>The arrow last shown under the pointer.</summary>
    Marker? shown;
    /// <summary>The arrow placed by the last click, and where that was, in shares of the picture.</summary>
    (Guid Arrow, Point Spot)? clicked;

    public void Learn(List<ScreenBox> boxes, Size size, PixelImage? of = null)
    {
        (things, scanned, scaled, picture) = (boxes, size, null, of);
        spots.Clear();
        Changed?.Invoke();
    }

    /// <summary>Reads what is in a picture, at no more than 1800 points on its longer side.</summary>
    public static Task<(List<ScreenBox> Boxes, Size Size, PixelImage? Picture)> ThingsIn(string path) => Task.Run(async () =>
    {
        if (Upright.Image(path) is not { } image) return (new List<ScreenBox>(), Size.Zero, (PixelImage?)null);
        var factor = Math.Min(1, 1800.0 / Math.Max(image.Width, image.Height));
        var size = new Size(image.Width * factor, image.Height * factor);
        var boxes = await ScreenBoxes.Read(ScreenBoxes.Find(image, size), image, size);
        return (ThingShape.Sharpen(boxes, image, size), size, (PixelImage?)image);
    });

    /// <summary>
    /// What is in the picture, for a picture that is <paramref name="size"/> on screen. Pointer moves share
    /// it until a zoom, a resize or a new reading.
    /// </summary>
    public SmartSelect.Targets TargetsAt(Size size) => Scaled(size).Targets;

    (Size Size, SmartSelect.Targets Targets, List<Rect> Content) Scaled(Size size)
    {
        if (scaled is { } known && known.Size == size) return known;
        if (!(scanned.Width > 0 && scanned.Height > 0)) return (size, new SmartSelect.Targets([]), []);
        double fx = size.Width / scanned.Width, fy = size.Height / scanned.Height;
        var boxes = things.Select(box =>
        {
            var fitted = box with { Rect = new Rect(box.Rect.MinX * fx, box.Rect.MinY * fy, box.Rect.Width * fx, box.Rect.Height * fy) };
            fitted.CornerRadius = box.CornerRadius is double r ? r * Math.Min(fx, fy) : null;
            return fitted;
        }).ToList();
        var made = (size, new SmartSelect.Targets(boxes), ArrowPlan.Content(boxes));
        scaled = made;
        return made;
    }

    CaptureFrame look;
    CancellationTokenSource? keeping;

    /// <summary>
    /// The background and frame on screen. A change is kept a moment after the last one, so a
    /// slider leaves one step to undo, not fifty.
    /// </summary>
    public CaptureFrame Look
    {
        get => look;
        set
        {
            if (look == value) return;
            look = value;
            keeping?.Cancel();
            var source = keeping = new CancellationTokenSource();
            _ = KeepSoon(source);
            Changed?.Invoke();
        }
    }

    async Task KeepSoon(CancellationTokenSource source)
    {
        try { await Task.Delay(350, source.Token); }
        catch (TaskCanceledException) { return; }
        if (!source.IsCancellationRequested) KeepLook();
    }

    /// <summary>Keeps a change that is still waiting, as one step to undo.</summary>
    public void KeepLook()
    {
        if (keeping is not { } waiting) return;
        waiting.Cancel();
        keeping = null;
        if (Store.Item(Item.Id) is not { } current || (current.Frame ?? new CaptureFrame()) == look) return;
        history.Add(new FrameStep(current.Frame));
        redo.Clear();
        var frame = look;
        Store.Update(Item.Id, (ref ShelfItem i) => i.Frame = frame);
        Edited = true;
    }

    /// <summary>The background was changed on the shelf. One still being chosen here wins.</summary>
    public void Follow(CaptureFrame? frame)
    {
        if (keeping is not null || frame is not { } saved || saved == look) return;
        Look = saved;
    }

    public bool Processing { get; private set; }
    /// <summary>True once anything was changed here, so the finished picture is copied on the way out.</summary>
    public bool Edited { get; private set; }

    /// <summary>Copy &amp; Close says it copies, also when nothing was changed.</summary>
    public void CopyOnClose() => Edited = true;

    abstract record Step;
    sealed record MarkupStep(Marker[] Markers, HiddenArea[] Hidden) : Step;
    sealed record FrameStep(CaptureFrame? Frame) : Step;
    sealed record NumberingStep(Numbering? Numbering) : Step;

    /// <summary>The notes and hidden parts as they were before each change, newest last.</summary>
    readonly List<Step> history = [];
    /// <summary>What Undo took back, newest last, for Redo. A new change forgets it.</summary>
    readonly List<Step> redo = [];
    /// <summary>
    /// Leaves a cropped copy for the picture it was cut from. Undo does this once there is
    /// nothing else to take back.
    /// </summary>
    readonly Action? uncrop;

    /// <param name="uncrop">Given for a copy that was just cropped here, which is a change to copy on the way out.</param>
    public MarkupModel(ShelfItem item, ShelfStore store, Action? uncrop = null)
    {
        Item = item;
        Store = store;
        this.uncrop = uncrop;
        Edited = uncrop is not null;
        look = item.Frame ?? new CaptureFrame();
        Markers = [.. item.Markers ?? []];
        Hidden = [.. item.Hidden ?? []];
        Numbering = item.Numbering;
    }

    /// <summary>Whether the marks carry numbers in this picture right now.</summary>
    public bool ShowsNumbers => NumberingRules.Shows(Numbering, Markers.Count);

    /// <summary>Shows or leaves out the numbers, here and in the next picture that gets marked.</summary>
    public void ToggleNumbers()
    {
        var wanted = !ShowsNumbers;
        history.Add(new NumberingStep(Numbering));
        redo.Clear();
        Numbering = wanted ? Core.Numbering.Always : Core.Numbering.Never;
        Setting.Set(Setting.MarkNumbers, wanted);
        var numbering = Numbering;
        Store.Update(Item.Id, (ref ShelfItem i) => i.Numbering = numbering);
        Edited = true;
        Changed?.Invoke();
    }

    public bool CanUndo => history.Count > 0 || uncrop is not null || look != (Store.Item(Item.Id)?.Frame ?? new CaptureFrame());

    public void Save()
    {
        MarkupStep? before = Store.Item(Item.Id) is { } stored ? new MarkupStep(stored.Markers ?? [], stored.Hidden ?? []) : null;
        if (!Store.SetMarkup(Markers, Hidden, Item.Id)) return;
        Edited = true;
        if (before is not null)
        {
            history.Add(before);
            redo.Clear();
        }
        // The first mark on a picture goes by the last choice.
        if (Numbering is null && Markers.Count != 0 && before is { Markers.Length: 0 } && Setting.Get<bool>(Setting.MarkNumbers))
        {
            Numbering = Core.Numbering.Always;
            Store.Update(Item.Id, (ref ShelfItem i) => i.Numbering = Core.Numbering.Always);
        }
        Changed?.Invoke();
    }

    /// <summary>Take back only the edited layer. Undoing a style never changes privacy covers.</summary>
    public void Undo()
    {
        KeepLook();
        if (history.Count == 0)
        {
            if (uncrop is null) return;
            Edited = false;
            uncrop();
            return;
        }
        var step = history[^1];
        history.RemoveAt(history.Count - 1);
        Editing = null;
        Apply(step, redo);
    }

    /// <summary>Puts back what Undo took back, until something new is changed.</summary>
    public void Redo()
    {
        KeepLook();
        if (redo.Count == 0) return;
        var step = redo[^1];
        redo.RemoveAt(redo.Count - 1);
        Editing = null;
        Apply(step, history);
    }

    /// <summary>Goes to a state, and leaves the state it was in on <paramref name="other"/>, to go back to.</summary>
    void Apply(Step step, List<Step> other)
    {
        switch (step)
        {
            case FrameStep f:
                other.Add(new FrameStep(Store.Item(Item.Id)?.Frame));
                Store.Update(Item.Id, (ref ShelfItem i) => i.Frame = f.Frame);
                look = f.Frame ?? new CaptureFrame();
                break;
            case NumberingStep n:
                other.Add(new NumberingStep(Numbering));
                Numbering = n.Numbering;
                Store.Update(Item.Id, (ref ShelfItem i) => i.Numbering = n.Numbering);
                break;
            case MarkupStep m:
                other.Add(new MarkupStep([.. Markers], [.. Hidden]));
                (Markers, Hidden) = ([.. m.Markers], [.. m.Hidden]);
                Store.SetMarkup(Markers, Hidden, Item.Id);
                break;
        }
        Changed?.Invoke();
    }

    /// <summary>Back here from a cropped copy: what was changed before the crop still counts.</summary>
    public void ComeBack() => Edited = history.Count > 0;

    public void Clear()
    {
        editing = null;
        OpenSide = null;
        Markers = [];
        // Boxes drawn by hand go. Found details stay known, switched off.
        var found = Hidden.Where(a => a.WasFound).ToArray();
        Hidden = [.. found.Switching(found, off: true)];
        Save();
        EditingChanged?.Invoke();
        Changed?.Invoke();
    }

    // Notes

    /// <summary>
    /// What a click does. The preview under the pointer is drawn from the same answer, so a click
    /// never does anything else than what was shown.
    /// </summary>
    public abstract record Click
    {
        /// <summary>Opens the note of a mark that is already there.</summary>
        public sealed record Write(Guid Id) : Click;
        public sealed record Box(ScreenBox Target) : Click;
        public sealed record Arrow(Marker Mark) : Click;
        public sealed record Pin(Marker Mark) : Click;
        public sealed record Line(Marker Mark) : Click;
        public sealed record Hide(Rect Area) : Click;
        public sealed record HideAgain(Guid Id) : Click;
        public sealed record Keep(ScreenBox Target) : Click;
        public sealed record Nothing : Click;
    }

    /// <summary>True while Ctrl is held, which takes the click off the things found in the picture.</summary>
    public static bool FreeHand => InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);

    public Click Meaning(Point point, Size size)
    {
        // A click on an arrow or a box is about that mark, not a second one beside it. Every other
        // click leaves a mark.
        if (Marks && Marker.Hit(point, size, Markers, HitReach) is { } hit) return new Click.Write(hit.Id);
        var target = FreeHand ? null : Marker.Target(point, TargetsAt(size).Boxes, new Rect(Point.Zero, size));
        switch (tool)
        {
            case Tools.Mark:
                if (target is { } box && Marker.Around(box.Rect, size, Markers) is { } around) return new Click.Write(around.Id);
                if (target is { } thing) return new Click.Box(thing);
                return new Click.Pin(new Marker(point.X / size.Width, point.Y / size.Height));
            case Tools.Arrow:
                if (clicked is { } last && Markers.Exists(m => m.Id == last.Arrow) && last.Spot.ScaledTo(size).DistanceTo(point) <= SameSpot)
                    return new Click.Write(last.Arrow);
                var arrow = Plan(size).Arrow(target?.Rect ?? new Rect(point, Size.Zero), new Size(NoteRoom, MarkViews.Radius * 2), point, shown);
                shown = arrow;
                return new Click.Arrow(arrow);
            case Tools.Pencil:
                var frame = new Rect(Point.Zero, size);
                if (target?.Rect is not Rect about) return new Click.Line(Marker.Drawn(Core.Pencil.Dot(point, MarkViews.Radius), frame));
                var circle = Marker.Drawn(Core.Pencil.Circle(about, MarkViews.Radius, frame), frame);
                if (circle.Box is Rect there && Marker.Around(there.ScaledTo(size), size, Markers) is { } circled) return new Click.Write(circled.Id);
                return new Click.Line(circle);
            case Tools.Hide:
                var spot = point.SharesOf(size);
                var known = Hidden.FindIndex(a => a.Off == true && a.Rect.Contains(spot));
                if (known >= 0) return new Click.HideAgain(Hidden[known].Id);
                return !FreeHand && Hides(point, size) is Rect part ? new Click.Hide(part) : new Click.Nothing();
            case Tools.Crop:
                return target is { } kept ? new Click.Keep(kept) : new Click.Nothing();
            default:
                return new Click.Nothing();
        }
    }

    /// <summary>The whole thing a click would hide.</summary>
    Rect? Hides(Point point, Size size)
    {
        if (picture is null) return null;
        var boxes = TargetsAt(size).Boxes;
        var under = string.Join(";", SmartSelect.Levels(point, boxes, null).Select(b => b.Rect));
        if (spots.TryGetValue(under, out var known)) return known?.ScaledTo(size);
        if (spots.Count > 400) spots.Clear();
        var found = HideSpot.Area(point, boxes, size, picture);
        spots[under] = found;
        return found?.ScaledTo(size);
    }

    public void ClickAt(Point point, Size size)
    {
        switch (Meaning(point, size))
        {
            case Click.Write w: Editing = w.Id; break;
            case Click.Box b: AddBox(b.Target.Rect, b.Target.CornerRadius, size); break;
            case Click.Arrow a:
                clicked = (a.Mark.Id, point.SharesOf(size));
                Place(a.Mark);
                break;
            case Click.Pin p: Place(p.Mark); break;
            case Click.Line l: Place(l.Mark); break;
            case Click.Hide h: Cover(h.Area, size); break;
            case Click.HideAgain h:
                var index = Hidden.FindIndex(a => a.Id == h.Id);
                if (index >= 0)
                {
                    var area = Hidden[index];
                    area.Off = null;
                    Hidden[index] = area;
                    Save();
                }
                break;
            case Click.Keep k: KeepPart(k.Target.Rect, size); break;
        }
    }

    /// <summary>Adds a mark and opens its note.</summary>
    void Place(Marker marker)
    {
        marker.Color = Color;
        Markers.Add(marker);
        Save();
        Editing = marker.Id;
    }

    /// <summary>The side where a mark's note covers the least. An arrow's follows the arrow instead.</summary>
    Marker.Sides? CalmSide(Guid id)
    {
        var index = Markers.FindIndex(m => m.Id == id);
        if (Small is not { } small || index < 0 || Markers[index].ArrowTail is not null) return null;
        var copy = new List<Marker>(Markers);
        if (copy[index].Note.Length == 0)
        {
            var marker = copy[index];
            marker.Note = Prompt;
            copy[index] = marker;
        }
        return Annotator.NoteLayout(copy, ShowsNumbers, Item, small, Store.Exports.Options)?.Notes[index].Side;
    }

    /// <summary>Picks the part a crop keeps.</summary>
    public void KeepPart(Rect rect, Size size)
    {
        var part = rect.Intersection(new Rect(Point.Zero, size));
        if (!(part.Width > 4 && part.Height > 4)) return;
        Crop = part.SharesOf(size);
        Changed?.Invoke();
    }

    /// <summary>How to point at things on this picture, clear of what is in it and of the other marks.</summary>
    ArrowPlan Plan(Size size, Guid? without = null) =>
        new(size, MarkViews.Radius, Scaled(size).Content, Markers.Where(m => m.Id != without).ToList(), numbered: ShowsNumbers);

    /// <summary>The arrow a drag leaves, tidied unless Ctrl is held.</summary>
    public Marker ArrowFrom(Point from, Point tip, Size size, Guid? without = null)
    {
        if (FreeHand) return Marker.Pointing(tip, size, from);
        var thing = Marker.Target(tip, TargetsAt(size).Boxes, new Rect(Point.Zero, size));
        return Plan(size, without).Drawn(from, tip, thing?.Rect);
    }

    public void AddArrow(Point tip, Point from, Size size) => Place(ArrowFrom(from, tip, size));

    public void AddLine(IReadOnlyList<Point> points, Size size) => Place(Marker.Drawn(points, new Rect(Point.Zero, size)));

    public void AddBox(Rect rect, double? corner, Size size)
    {
        var bounds = new Rect(Point.Zero, size);
        var cut = rect.Intersection(bounds);
        if (cut.IsEmpty) return;
        var marker = new Marker(cut, bounds, corner);
        marker.Style = BoxStyle;
        Place(marker);
    }

    /// <summary>Whether the open box, or the next one, is a highlight.</summary>
    public bool Highlights
    {
        get
        {
            var index = Markers.FindIndex(m => m.Id == editing && m.IsBox);
            return (index >= 0 ? Markers[index].Style ?? BoxStyle : BoxStyle) == Marker.Styles.Highlight;
        }
    }

    /// <summary>The open mark, when there is one.</summary>
    public Marker? Open
    {
        get
        {
            var index = Markers.FindIndex(m => m.Id == editing);
            return index >= 0 ? Markers[index] : null;
        }
    }

    /// <summary>Turns the open box into a highlight or back, and the ones that follow with it.</summary>
    public void ToggleHighlight()
    {
        BoxStyle = Highlights ? Marker.Styles.Outline : Marker.Styles.Highlight;
        var index = Markers.FindIndex(m => m.Id == editing && m.IsBox);
        if (index >= 0)
        {
            var marker = Markers[index];
            marker.Style = BoxStyle;
            Markers[index] = marker;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>The colour in force: the open mark's, or else the next one's.</summary>
    public int? Ink => Open is { } open ? open.Color : Color;

    /// <summary>Colours the open mark, and the ones that follow with it.</summary>
    public void Choose(int? color)
    {
        Color = color;
        Setting.Set(Setting.MarkColor, color);
        var index = Markers.FindIndex(m => m.Id == editing);
        if (index >= 0)
        {
            var marker = Markers[index];
            marker.Color = color;
            Markers[index] = marker;
            Save();
        }
        Changed?.Invoke();
    }

    public void Remove(Marker marker)
    {
        Markers.RemoveAll(m => m.Id == marker.Id);
        Save();
        Editing = null;
    }

    /// <summary>
    /// Escape ends the note being typed. Escape or Backspace in an empty note takes the note away,
    /// so a number dropped by mistake is gone with one key. False for any other key, which is the
    /// text field's own.
    /// </summary>
    public bool EndNote(VirtualKey key)
    {
        if (Open is not { } marker || key is not (VirtualKey.Escape or VirtualKey.Back or VirtualKey.Delete)) return false;
        // A box was drawn on purpose, so Escape only leaves its note; Backspace and Delete remove it.
        if (marker.Note.Length == 0 && ((marker.Width == null && marker.ArrowTail == null) || key != VirtualKey.Escape))
            Remove(marker);
        else if (key == VirtualKey.Escape) Editing = null;
        else return false;
        return true;
    }

    /// <summary>The words of a note, as typed. The field also sets its text as it opens, which changes nothing.</summary>
    public void SetText(Guid id, string text)
    {
        text = Marker.Lines(text);
        var index = Markers.FindIndex(m => m.Id == id);
        if (index < 0 || Markers[index].Note == text) return;
        var marker = Markers[index];
        marker.Note = text;
        // The note stays on the side it was typed on, in the picture sent too.
        if (marker.Side is null && id == editing) marker.Side = OpenSide;
        Markers[index] = marker;
        Changed?.Invoke();
    }

    /// <summary>Puts a note on the side of its mark that the pointer is on.</summary>
    public void Pull(Guid id, Marker.Sides side)
    {
        var index = Markers.FindIndex(m => m.Id == id);
        if (index < 0) return;
        var marker = Markers[index];
        marker.Side = side;
        Markers[index] = marker;
        if (id == editing) OpenSide = side;
        Changed?.Invoke();
    }

    /// <summary>Moves a pin, a box, or an arrow's tail with its note. The arrow goes on pointing at the same thing.</summary>
    public void Move(Guid id, Point to, Size size)
    {
        var index = Markers.FindIndex(m => m.Id == id);
        if (index < 0) return;
        var marker = Markers[index];
        double x = to.X / size.Width, y = to.Y / size.Height;
        if (marker.ArrowTail is not null)
        {
            var tail = new Point(Math.Min(Math.Max(x, 0), 1), Math.Min(Math.Max(y, 0), 1));
            if (!Clears(tail, marker.Tip, size)) return;
            marker.ArrowTail = tail;
            marker.Side = null;
        }
        else
        {
            // A box stays on the picture.
            marker.X = Math.Min(Math.Max(x, 0), 1 - (marker.Width ?? 0));
            marker.Y = Math.Min(Math.Max(y, 0), 1 - (marker.Height ?? 0));
        }
        Markers[index] = marker;
        Changed?.Invoke();
    }

    /// <summary>The mark a drag from <paramref name="point"/> moves, and by what: an arrow, or a box by its edge or corner.</summary>
    public (Marker Mark, MarkerGrip Grip)? GripAt(Point point, Size size) =>
        // The pencil draws across anything.
        tool is Tools.Mark or Tools.Arrow && Marker.Hit(point, size, Markers, HitReach) is { } marker && MarkerGrip.At(point, marker, size, HitReach) is { } grip ? (marker, grip) : null;

    /// <summary>
    /// Moves what was gripped of a mark, which was <paramref name="marker"/> when the drag began. An arrow's tip
    /// catches on what it is pointed at, as a new arrow's does.
    /// </summary>
    public void Drag(Marker marker, MarkerGrip grip, Point from, Point to, Size size)
    {
        var index = Markers.FindIndex(m => m.Id == marker.Id);
        if (index < 0) return;
        var now = grip.Dragged(marker, from, to, size);
        var mark = Markers[index];
        if (now.ArrowTail is Point tail)
        {
            if (!Clears(tail, now.Tip, size)) return;
            if (grip != MarkerGrip.Whole) now = ArrowFrom(tail.ScaledTo(size), now.Tip.ScaledTo(size), size, marker.Id);
            (mark.X, mark.Y, mark.ArrowTail, mark.Side) = (now.X, now.Y, now.ArrowTail, null);
        }
        else (mark.X, mark.Y, mark.Width, mark.Height) = (now.X, now.Y, now.Width, now.Height);
        Markers[index] = mark;
        Changed?.Invoke();
    }

    /// <summary>Points an arrow at something else. Its tail and its note stay.</summary>
    public void Aim(Guid id, Point at, Size size)
    {
        var index = Markers.FindIndex(m => m.Id == id);
        if (index < 0 || Markers[index].ArrowTail is not Point tail) return;
        var tip = new Point(Math.Min(Math.Max(at.X / size.Width, 0), 1), Math.Min(Math.Max(at.Y / size.Height, 0), 1));
        if (!Clears(tail, tip, size)) return;
        var marker = Markers[index];
        (marker.X, marker.Y) = (tip.X, tip.Y);
        marker.Side = null;
        Markers[index] = marker;
        Changed?.Invoke();
    }

    /// <summary>An arrow shorter than this on screen is only a head.</summary>
    static bool Clears(Point tail, Point tip, Size size) =>
        Math.Sqrt(Math.Pow((tail.X - tip.X) * size.Width, 2) + Math.Pow((tail.Y - tip.Y) * size.Height, 2)) > 30;

    // Hiding

    /// <summary>
    /// Hides or shows what was found at one level. A cover drawn by hand stays: a click on it
    /// takes it away. The change comes back through the store.
    /// </summary>
    public void ToggleHiding(PrivacyLevel level = PrivacyLevel.Details)
    {
        Save();
        Store.TogglePrivateDetails(Item.Id, level, onlyFound: true);
    }

    /// <summary>The shelf can hide and show details too, while this window is open.</summary>
    public void FollowHidden(HiddenArea[]? saved)
    {
        var wanted = saved ?? [];
        if (Hidden.SequenceEqual(wanted)) return;
        Hidden = [.. wanted];
        Changed?.Invoke();
    }

    /// <summary>
    /// Shows a covered part again. A found detail stays known, so it can be hidden again; a box
    /// drawn by hand just goes.
    /// </summary>
    public void Show(HiddenArea area)
    {
        var index = Hidden.FindIndex(a => a.Id == area.Id);
        if (index < 0) return;
        if (area.WasFound)
        {
            var kept = Hidden[index];
            kept.Off = true;
            Hidden[index] = kept;
        }
        else Hidden.RemoveAt(index);
        Save();
    }

    /// <summary>
    /// Hides what a box was drawn over: whole letters, and the whole button or card it is round.
    /// Ctrl leaves it as drawn.
    /// </summary>
    public void Hide(Rect box, Size size)
    {
        if (!(box.Width > 4 && box.Height > 4) || picture is null || FreeHand)
        {
            Cover(box, size);
            return;
        }
        box = box.Intersection(new Rect(Point.Zero, size));
        Cover(HideSpot.Area(box.SharesOf(size), picture).ScaledTo(size), size);
    }

    /// <summary>Erases what was hidden last and what is hidden next, or only covers it.</summary>
    public void ToggleErase()
    {
        Erases = !Erases;
        Setting.Set(Setting.EraseHidden, Erases);
        var index = Hidden.FindIndex(a => a.Id == covered && !a.WasFound);
        if (index >= 0)
        {
            var area = Hidden[index];
            area.Erased = Erases ? true : null;
            Hidden[index] = area;
            Save();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Hides what a drawn box is over. A box drawn just around known private details switches
    /// those back on, so they get their natural stand-in text. Any other box becomes a new hidden
    /// area of its own, and everything inside it goes.
    /// </summary>
    public void Cover(Rect box, Size size)
    {
        box = box.Intersection(new Rect(Point.Zero, size));
        if (!(box.Width > 4 && box.Height > 4)) return;
        var before = Hidden.Select(a => a.Id).ToHashSet();
        Hidden = [.. Hidden.Covering(box.SharesOf(size), Erases)];
        var added = Hidden.FindLastIndex(a => !before.Contains(a.Id));
        covered = added < 0 ? null : Hidden[added].Id;
        Save();
    }

    // The whole picture

    public void SaveCrop()
    {
        Save();
        var crop = Crop;
        if (crop is not { } region || Store.Item(Item.Id) is not { } latest || Processing || latest.AwaitingCheck == true) return;
        Processing = true;
        Changed?.Invoke();
        _ = CropAsync(latest, region);
    }

    async Task CropAsync(ShelfItem latest, Rect region)
    {
        try
        {
            var result = await Task.Run(() => CroppedImage(latest, region));
            if (result is null || Store.Item(Item.Id) is not { } current
                || current.AwaitingCheck == true || !current.Covered.SequenceEqual(latest.Covered))
            {
                Store.Show("Couldn’t crop this picture. Try again.");
                return;
            }
            var (png, kept, width, height) = result.Value;
            if (Store.Disk.Keep(png, width, height) is not { } copy)
            {
                Store.Show("Couldn’t save the crop.");
                return;
            }
            copy.SourceApp = current.SourceApp;
            copy.Project = current.Project;
            copy.ProjectFrom = current.ProjectFrom;
            copy.SourceBundleID = current.SourceBundleID;
            copy.SourceHost = current.SourceHost;
            copy.Guarded = current.KeepsWordsIn;
            if (!current.KeepsWordsIn)
            {
                copy.Title = current.Title;
                copy.PageURL = current.PageURL;
            }
            copy.Markers = current.Markers?.Select(m => m.Cropped(kept)).OfType<Marker>().ToArray();
            copy.Numbering = current.Numbering;
            copy.Frame = current.Frame?.Applying(null);
            Store.Add(copy);
            Store.Show("Cropped. The original is still on the shelf.");
            EndCrop();
            // The copy is what gets shared from here, so the original is not put on the clipboard.
            Edited = false;
            OnCropped?.Invoke(Store.Item(copy.Id) ?? copy);
        }
        finally
        {
            Processing = false;
            Changed?.Invoke();
        }
    }

    /// <summary>Cover first, then crop. No original hidden pixels get copied into the new file.</summary>
    static (byte[] Png, Rect Region, int Width, int Height)? CroppedImage(ShelfItem item, Rect region)
    {
        if (Redactor.Picture(item.Url, item.Covered) is not { } image) return null;
        var size = image.Size;
        var pixels = region.ScaledTo(size).Integral().Intersection(new Rect(Point.Zero, size));
        if (pixels.IsNull || !(pixels.Width > 1 && pixels.Height > 1) || image.Cropping(pixels) is not { } cropped
            || cropped.Encoded(ImageFormat.Png) is not { } data) return null;
        return (Density.Tagged(data, Density.Of(item.Url)), pixels.SharesOf(size), cropped.Width, cropped.Height);
    }

    /// <summary>
    /// Saves the finished picture to a file. The shelf is left as it is. <paramref name="path"/> is where
    /// the person chose, and the file's type is read from its ending.
    /// </summary>
    public async Task SaveAs(string path)
    {
        Editing = null;
        Save();
        KeepLook();
        if (Store.Item(Item.Id) is not { } latest) return;
        var target = Path.GetFullPath(path);
        var library = Path.GetFullPath(Store.Disk.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (target.StartsWith(library, StringComparison.OrdinalIgnoreCase)
            || Store.Items.Any(i => string.Equals(Path.GetFullPath(i.Url), target, StringComparison.OrdinalIgnoreCase)))
        {
            Store.Show("That file is on the shelf. Choose another place.");
            return;
        }
        var options = await Store.Exports.Presentation(latest);
        var format = Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" ? ImageFormat.Jpeg : ImageFormat.Png;
        var data = await Task.Run(() => Annotator.Render(latest, options)?.Image.Encoded(format) is { } made ? PackedPng.Pack(made) ?? made : null);
        try
        {
            if (data is null) throw new IOException();
            data = Density.Tagged(data, Density.Of(latest.Url));
            var temp = path + ".tmp";
            await File.WriteAllBytesAsync(temp, data);
            File.Move(temp, path, overwrite: true);
            var folder = Path.GetDirectoryName(target) ?? target;
            Store.Show($"Saved to {(Path.GetFileName(folder) is { Length: > 0 } name ? name : folder)}.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Store.Show("Couldn’t save the picture. " + e.Message);
        }
    }

    /// <summary>Puts the words in the picture on the clipboard, unless the picture is protected.</summary>
    public async Task CopyText()
    {
        Save();
        if (Store.Item(Item.Id) is not { } latest || Processing || latest.KeepsWordsIn) return;
        Processing = true;
        Changed?.Invoke();
        var board = new Services.Board();
        var revision = board.ChangeCount;
        try
        {
            var text = await Task.Run(() => PrivateDetails.Text(latest.Url));
            if (Store.Item(Item.Id) is not { } current || current.KeepsWordsIn || Hidden.Covered().Length != 0 || board.ChangeCount != revision)
            {
                Store.Show("Picture or clipboard changed. Try again.");
                return;
            }
            if (string.IsNullOrEmpty(text))
            {
                Store.Show("No text found.");
                return;
            }
            if (!board.SetText(text))
            {
                Store.Show("The clipboard is busy. Try copying again.");
                return;
            }
            Edited = false;
            Store.Show("Text copied.");
        }
        finally
        {
            Processing = false;
            Changed?.Invoke();
        }
    }
}
