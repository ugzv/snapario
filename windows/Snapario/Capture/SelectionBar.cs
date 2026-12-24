using SkiaSharp;
using Snapario.Core;

namespace Snapario.Capture;

/// <summary>
/// The choices along the edge of the screen while picking: a picture or a video, of an area, a
/// window or the whole screen. Each button shows the key that does the same, and the one in
/// force is filled. The one that finishes the job is orange. A button's name is the one the
/// click-through check finds it by.
///
/// It is drawn with the selection and takes its clicks from the same window, as a bar made of
/// controls would have to be a window of its own, above the selection and out of its keyboard.
/// </summary>
sealed class SelectionBar
{
    /// <summary>One part of the bar.</summary>
    public abstract record Part;
    /// <param name="Title">What it is called, and what the click-through check finds it by.</param>
    /// <param name="Main">The button that finishes the job, in solid orange.</param>
    public sealed record Choice(string Title, string Glyph, string Key, bool On, Action Click, SKColor? Tint = null, bool Enabled = true, bool Main = false) : Part;
    public sealed record Separator : Part;
    /// <summary>Words in the bar: one line, or a heading with a quieter line under it.</summary>
    public sealed record Words(string Heading, string? Hint = null, double? Width = null) : Part;

    const double CellWidth = 76, CellHeight = 60, Gap = 4, Padding = 6, Clear = 12, Corner = 18;
    /// <summary>How tall the bar is, with the room round it.</summary>
    public const double Height = CellHeight + 2 * Padding + 2 * Clear;
    static readonly SKColor Red = new(255, 95, 89);
    static SKFont KeyFont => Drawing.Font(10.5, SKFontStyleWeight.Medium);

    readonly List<(Part Part, Rect Rect)> placed = [];
    double scale = 1;
    /// <summary>The bar with the room round it for its shadow, in the screen's points.</summary>
    public Rect Frame { get; private set; }
    /// <summary>The titles of the choice the pointer is on and the one pressed: a bar is made anew each time, so only a name lasts.</summary>
    string? hovered, pressed;

    /// <summary>What the bar offers while picking.</summary>
    public static List<Part> Picking(SelectionState state, SelectionEvents events, Action screen)
    {
        string keys(ShortcutAction action) => HotKeys.Shared.ShortcutFor(action)?.Label ?? "";
        if (state.Batch.Collecting)
        {
            var count = state.Batch.Picks.Items.Count;
            return
            [
                new Words("Click or drag to add. Click again to remove."),
                new Choice("Undo", "undo", "Backspace", false, () => state.Batch.Picks.Undo(), Enabled: count != 0),
                count == 0
                    ? new Choice("Back", "back", "", false, () => events.Collect(false))
                    : new Choice($"Save {count}", "check", "Enter", false, () => events.FinishBatch(), Main: true),
                new Separator(),
                new Choice("Cancel", "xmark", "Esc", false, () => events.Done(null, [])),
            ];
        }
        var parts = new List<Part>
        {
            new Choice("Screenshot", "camera", keys(ShortcutAction.Capture), !state.Recording, () => events.ChooseRecording(false)),
            new Choice("Video", "video", keys(ShortcutAction.Record), state.Recording, () => events.ChooseRecording(true), Red),
            new Separator(),
            new Choice("Area", "area", "click or drag", !state.WindowMode, () => events.WindowMode(false)),
            new Choice("Window", "window", "hold Space", state.WindowMode, () => events.WindowMode(true)),
            // A whole screen has no page to follow.
            new Choice("Screen", "screen", keys(state.Recording ? ShortcutAction.RecordScreen : ShortcutAction.CaptureScreen), false, screen, Enabled: !state.ScrollChosen),
        };
        if (state.Recording)
            parts.Add(new Words(state.WindowMode ? "Click a window" : "Click or drag an area", "Then press Enter to start", 150));
        else
            parts.Add(new Choice("Long Page", "scroll", "S", state.ScrollChosen, events.ToggleScrolling, Drawing.Orange));
        // In the place of the two buttons it does not go with, so nothing moves.
        if (state.ScrollChosen)
            parts.Add(new Words(state.WindowMode ? "Click a window" : "Click or drag",
                LongCapture.StartsItself ? "Then it scrolls" : "Then scroll down", 2 * CellWidth + Gap));
        else if (!state.Recording)
        {
            parts.Add(new Choice("Several", "stack", "Shift+click", false, () => events.Collect(true)));
            parts.Add(new Choice("Mark", "mark", "Alt", state.MarksNext, events.ToggleMarking));
        }
        parts.Add(new Separator());
        parts.Add(new Choice("Cancel", "xmark", "Esc", false, () => events.Done(null, [])));
        return parts;
    }

    /// <summary>What the bar offers once the pick is made and is being marked.</summary>
    public static List<Part> Marking(SelectionState state, Action undo, Action done, Action cancel)
    {
        var parts = new List<Part>();
        foreach (var style in Enum.GetValues<Marker.Styles>())
        {
            parts.Add(new Choice(style.ToString(), Glyphs.Of(style), "", state.Marking?.Style == style, () =>
            {
                if (state.Marking is not { } marking) return;
                marking.Style = style;
                if (marking.Editing is int index) marking.Marks[index].Style = style;
            }, Drawing.Orange));
        }
        var none = state.Marking?.Marks.Count == 0;
        var numbers = state.Marking?.Numbers == true;
        parts.Add(new Separator());
        parts.Add(new Choice("Numbers", "number", numbers ? "on" : "off", numbers, () =>
        {
            if (state.Marking is not { } marking) return;
            marking.Numbers = !marking.Numbers;
            Setting.Set(Setting.MarkNumbers, marking.Numbers);
        }, Drawing.Orange));
        parts.Add(new Choice("Undo", "undo", "Backspace", false, undo, Enabled: !none));
        parts.Add(new Choice("Copy", "check", "Ctrl+Enter", false, done, Main: true));
        // The picture goes with it, so it says so.
        parts.Add(new Choice("Discard", "trash", "Esc", false, cancel));
        return parts;
    }

    static double WidthOf(Part part) => part switch
    {
        Choice choice => Math.Max(CellWidth, Math.Ceiling(Drawing.Width(choice.Key, KeyFont)) + 12),
        Separator => 1 + 2 * Gap,
        Words { Width: double width } => width,
        Words words => Drawing.Width(words.Heading, Drawing.Font(12.5, SKFontStyleWeight.Medium)) + 24,
        _ => 0,
    };

    /// <summary>
    /// Lays the parts out in the middle of a screen, along the bottom with <paramref name="bottom"/> points
    /// clear below it, or along the top.
    /// </summary>
    public void Place(IReadOnlyList<Part> parts, Size screen, double bottom, bool atTop)
    {
        var inner = parts.Sum(WidthOf) + Gap * (parts.Count - 1) + 2 * Padding;
        var width = inner + 2 * Clear;
        // A portrait display at high DPI can have fewer points than the bar. Keep both
        // end buttons on screen, with the same scale for drawing and hit testing.
        scale = Math.Min(1, screen.Width / width);
        var x = (screen.Width - width * scale) / 2;
        var y = atTop ? 40 : screen.Height - bottom - Height * scale;
        Frame = new Rect(x, y, width * scale, Height * scale);
        placed.Clear();
        var left = Clear + Padding;
        foreach (var part in parts)
        {
            var w = WidthOf(part);
            var h = part is Separator ? 36 : CellHeight;
            placed.Add((part, new Rect(left, Clear + Padding + (CellHeight - h) / 2, w, h)));
            left += w + Gap;
        }
    }

    Point Local(Point point) => new((point.X - Frame.X) / scale, (point.Y - Frame.Y) / scale);

    /// <summary>The choice under a point, if there is one.</summary>
    public Choice? At(Point point)
    {
        var local = Local(point);
        return placed.FirstOrDefault(p => p.Part is Choice && p.Rect.Contains(local)).Part as Choice;
    }

    public void Hover(Point? point) => hovered = point is Point p ? At(p)?.Title : null;

    /// <summary>True when the press was on a choice, which then waits for the button to come up on it too.</summary>
    public bool Press(Point point)
    {
        pressed = At(point)?.Title;
        return pressed is not null || Holds(point);
    }

    /// <summary>Runs the choice the button was pressed and let go on, if it is enabled.</summary>
    public void Release(Point point)
    {
        var choice = At(point);
        var was = pressed;
        pressed = null;
        if (choice is not null && choice.Title == was && choice.Enabled) choice.Click();
    }

    /// <summary>The click-through check clicks a choice by its name.</summary>
    public bool Click(string title)
    {
        if (placed.Select(p => p.Part).OfType<Choice>().FirstOrDefault(c => c.Title == title && c.Enabled) is not { } choice) return false;
        choice.Click();
        return true;
    }

    public bool Holds(Point point) => Frame.Inset(Clear * scale).Contains(point);

    public void Draw(SKCanvas canvas)
    {
        canvas.Save();
        canvas.Translate((float)Frame.X, (float)Frame.Y);
        canvas.Scale((float)scale);
        var glass = new Rect(0, 0, Frame.Width / scale, Height).Inset(Clear);
        Drawing.Shadowed(canvas, glass, Corner, Drawing.Black(0.32), 14, 4);
        using (var fill = Drawing.Fill(new SKColor(26, 27, 31, 237)))
            canvas.DrawRoundRect(Drawing.R(glass), (float)Corner, (float)Corner, fill);
        using (var edge = Drawing.Stroke(Drawing.White.Fade(0.2), 1))
            canvas.DrawRoundRect(Drawing.R(glass.Inset(0.5)), (float)Corner - 0.5f, (float)Corner - 0.5f, edge);

        foreach (var (part, rect) in placed)
        {
            switch (part)
            {
                case Separator:
                    using (var line = Drawing.Fill(Drawing.White.Fade(0.18)))
                        canvas.DrawRect((float)rect.MidX - 0.5f, (float)rect.MinY, 1, (float)rect.Height, line);
                    break;
                case Words words:
                    DrawWords(canvas, words, rect);
                    break;
                case Choice choice:
                    DrawChoice(canvas, choice, rect);
                    break;
            }
        }
        canvas.Restore();
    }

    static void DrawWords(SKCanvas canvas, Words words, Rect rect)
    {
        if (words.Hint is null)
        {
            var font = Drawing.Font(12.5, SKFontStyleWeight.Medium);
            Drawing.Text(canvas, words.Heading, rect.MidX, Drawing.Middle(font, rect.MinY, rect.Height), font, Drawing.White, centered: true);
            return;
        }
        var head = Drawing.Font(12, SKFontStyleWeight.SemiBold);
        var hint = Drawing.Font(10.5);
        Drawing.Text(canvas, words.Heading, rect.MidX, Drawing.Middle(head, rect.MinY + 8, 18), head, Drawing.White, centered: true);
        Drawing.Text(canvas, words.Hint, rect.MidX, Drawing.Middle(hint, rect.MinY + 28, 16), hint, Drawing.White.Fade(0.6), centered: true);
    }

    void DrawChoice(SKCanvas canvas, Choice choice, Rect rect)
    {
        var lit = choice.Enabled && choice.Title == hovered;
        var back = choice.On ? 0.17 : lit ? (choice.Title == pressed ? 0.16 : 0.1) : 0;
        if (choice.Main || back > 0)
        {
            using var fill = Drawing.Fill(choice.Main
                ? Drawing.Orange.Fade(lit ? (choice.Title == pressed ? 0.8 : 0.9) : 1)
                : Drawing.White.Fade(back));
            canvas.DrawRoundRect(Drawing.R(rect), 12, 12, fill);
        }
        var opacity = choice.Enabled ? 1 : 0.35;
        var ink = choice.On ? choice.Tint ?? Drawing.White : Drawing.White.Fade(choice.Main ? 1 : 0.85);
        var top = rect.MinY + (choice.Key.Length == 0 ? 7 : 0);
        Glyphs.Draw(canvas, choice.Glyph, rect.MidX, top + 15, 17, ink.Fade(ink.Alpha / 255.0 * opacity));
        var title = Drawing.Font(12, choice.On || choice.Main ? SKFontStyleWeight.SemiBold : SKFontStyleWeight.Medium);
        Drawing.Text(canvas, choice.Title, rect.MidX, top + 38, title, Drawing.White.Fade(opacity), centered: true);
        Drawing.Text(canvas, choice.Key, rect.MidX, top + 52, KeyFont, Drawing.White.Fade((choice.Main ? 0.85 : 0.72) * opacity), centered: true);
    }
}
