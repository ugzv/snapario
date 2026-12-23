using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using SkiaSharp;
using Snapario.Core;
using static Snapario.Platform.Native;
using static Snapario.Capture.CaptureNative;

namespace Snapario.Capture;

/// <summary>
/// Marking a picked picture: a click puts a box round the thing there, or a spot where there is
/// none, a drag draws one, and each takes a note typed beside its number.
/// </summary>
sealed class SelectionMarking
{
    /// <summary>What was seen on the picture, in the overlay's points.</summary>
    public List<ScreenBox> Boxes { get; set; }
    readonly SelectionState state;
    readonly SelectionView view;
    readonly Action onCopy;
    readonly MarkingOverlay overlay = new();
    Point? press, pointer;
    SmartSelect.Cursor cursor;
    DispatcherQueueTimer? blink;

    /// <summary>The note being typed, if one is.</summary>
    public NoteField? Field { get; private set; }

    /// <summary>A click boxes the thing under it only when that is a part of the picture, not most of it.</summary>
    const double LargestShare = 0.35;

    public SelectionMarking(SelectionState state, SelectionView view, List<ScreenBox> boxes, Action onCopy)
    {
        this.state = state;
        this.view = view;
        Boxes = boxes;
        this.onCopy = onCopy;
    }

    public void Close()
    {
        blink?.Stop();
        blink = null;
        overlay.Close();
    }

    public void Draw(SKCanvas canvas, double now)
    {
        if (state.Marking is not { } marking) return;
        overlay.Draw(canvas, marking, Field, new Rect(Point.Zero, view.Screen.Points));
    }

    // Pointer

    public void Step(int by)
    {
        if (pointer is not Point at || press is not null) return;
        Moved(at, by);
    }

    public void Moved(Point point, int step = 0)
    {
        pointer = point;
        if (state.Marking is not { } marking) return;
        var rect = marking.Rect;
        var levels = rect.Contains(point) && LabelAt(point) is null
            ? SmartSelect.Levels(point, Boxes, null).Where(b => !b.Rect.Contains(rect)).ToList() : [];
        SelectionState.Mark? thing = null;
        if (cursor.Index(levels, step) is int index)
        {
            var cut = SmartSelect.Cut(index, levels).Intersection(rect);
            var limit = cursor.Adjusted ? 1 : LargestShare;
            if (cut.Width * cut.Height < rect.Width * rect.Height * limit)
                thing = new SelectionState.Mark(cut, levels[index].CornerRadius);
        }
        marking.Stepped = step != 0;
        marking.Hover = thing;
    }

    public void Pressed(Point point, bool snapping)
    {
        if (LabelAt(point) is int index)
        {
            Edit(index);
            return;
        }
        if (snapping) Moved(point);
        else if (state.Marking is { } marking) marking.Hover = null;
        if (state.Marking?.Rect.Contains(point) != true) return;
        press = point;
    }

    public void Dragged(Point point, bool snapping)
    {
        if (press is not Point start || Box(start, point, snapping) is not Rect box || state.Marking is not { } marking) return;
        marking.Draft = box;
        marking.Hover = null;
    }

    public void Released(Point point, bool snapping)
    {
        if (press is not Point start || state.Marking is not { } marking) return;
        press = null;
        var drawn = Box(start, point, snapping);
        marking.Draft = null;
        if (drawn is Rect box && box.Width > SelectionView.MinSide && box.Height > SelectionView.MinSide)
        {
            Add(new SelectionState.Mark(box));
        }
        else if (marking.Editing is int index && marking.Marks[index].Note.Length > 0)
        {
            // A click away from a written note only finishes it, and drops no stray mark.
            CloseNote();
        }
        else
        {
            // Too small to be a box is a click: on a thing, or on one spot.
            Add(marking.Hover ?? new SelectionState.Mark(new Rect(start, Size.Zero)));
        }
    }

    Rect? Box(Point from, Point to, bool snapping)
    {
        if (state.Marking?.Rect is not Rect rect || from.DistanceTo(to) < SelectionView.MinSide) return null;
        var meant = snapping ? SmartSelect.CropFor(from, to, Boxes, rect).Rect : Rect.FromCorners(from, to);
        return meant.Intersection(rect);
    }

    /// <summary>
    /// The mark that a press at <paramref name="point"/> opens again, the newest first: by its written note,
    /// or its number, or without numbers its pin or the line of its box.
    /// </summary>
    int? LabelAt(Point point)
    {
        if (state.Marking is not { } marking) return null;
        var reach = SelectionState.MarkSession.NumberRadius + 3;
        for (var index = marking.Marks.Count - 1; index >= 0; index--)
        {
            var mark = marking.Marks[index];
            var rect = mark.Rect;
            if (mark.Note.Length > 0 && MarkingOverlay.Bubble(mark.Note, marking.NotePlace(rect, NoteField.Size.Height)).Contains(point)) return index;
            var there = marking.Numbers || rect.Width == 0
                ? point.DistanceTo(marking.NumberCentre(rect)) <= reach
                : rect.Inset(-6, -6).Contains(point) && !rect.Inset(6, 6).Contains(point);
            if (there) return index;
        }
        return null;
    }

    // Marks and notes

    public void Add(SelectionState.Mark mark)
    {
        if (state.Marking is not { } marking) return;
        cursor = new SmartSelect.Cursor();
        pointer = null;
        mark.Style = marking.Style;
        marking.Marks.Add(mark);
        marking.Hover = null;
        Edit(marking.Marks.Count - 1);
    }

    public void Undo()
    {
        CloseNote();
        if (state.Marking is { Marks.Count: > 0 } marking) marking.Marks.RemoveAt(marking.Marks.Count - 1);
    }

    void Edit(int index)
    {
        CloseNote();
        if (state.Marking is not { } marking) return;
        var mark = marking.Marks[index];
        marking.Editing = index;
        var place = marking.NotePlace(mark.Rect, NoteField.Size.Height);
        var x = place.Right ? place.Centre.X : place.Centre.X - NoteField.Size.Width;
        var bounds = view.Screen.Points;
        Field = new NoteField(mark.Note)
        {
            Origin = new Point(Math.Min(Math.Max(x, 0), bounds.Width - NoteField.Size.Width), place.Centre.Y - NoteField.Size.Height / 2),
        };
        blink = App.Current!.Queue.CreateTimer();
        blink.Interval = TimeSpan.FromMilliseconds(530);
        blink.Tick += (_, _) =>
        {
            if (Field is null) return;
            Field.CaretOn = !Field.CaretOn;
            view.Panel.Invalidate();
        };
        blink.Start();
    }

    void CloseNote()
    {
        blink?.Stop();
        blink = null;
        Field = null;
        if (state.Marking is { } marking) marking.Editing = null;
    }

    /// <summary>Writes what the field holds into the mark it is for.</summary>
    void Store()
    {
        if (state.Marking is { Editing: int index } marking && Field is not null) marking.Marks[index].Note = Field.Text;
    }

    public void Type(char character)
    {
        if (Field is null || !Field.Type(character)) return;
        Store();
    }

    /// <summary>The keys that end a note. The rest are the field's own.</summary>
    public void Key(int key)
    {
        if (Field is null || state.Marking is not { Editing: int index } marking) return;
        var mark = marking.Marks[index];
        var empty = Field.Text.Length == 0;
        switch (key)
        {
            case VK_RETURN:
                // With nothing typed there is nothing to finish, so Enter copies as it always did.
                if (empty) onCopy(); else CloseNote();
                break;
            case VK_ESCAPE:
                // A box was drawn on purpose, so Escape only leaves its note; an empty spot goes.
                var stray = empty && mark.Rect.Width == 0;
                CloseNote();
                if (stray) marking.Marks.RemoveAt(index);
                break;
            case VK_BACK when empty:
                CloseNote();
                marking.Marks.RemoveAt(index);
                break;
            default:
                if (Field.Key(key)) Store();
                break;
        }
    }
}
