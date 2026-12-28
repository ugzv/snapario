using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;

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
    public abstract record Button(string Title, Action Click, bool Enabled = true) : Part;
    /// <param name="Key">Empty for one that has no key now, which keeps its line. Null for one that never has: it is centred.</param>
    /// <param name="Main">The button that finishes the job, in solid orange, or in its tint.</param>
    /// <param name="Label">What it shows, when that is not its title.</param>
    /// <param name="Busy">Under way: room for a spinner in place of the icon, and no longer something to press, so without a box.</param>
    /// <param name="Boxed">Has a faint box at rest, for a bar whose buttons are not a row of choices.</param>
    public sealed record Choice(string Title, Glyph Glyph, string? Key, bool On, Action Click, SKColor? Tint = null, bool Enabled = true,
        bool Main = false, string? Label = null, bool Busy = false, bool Boxed = false) : Button(Title, Click, Enabled);
    /// <summary>A small choice in the line above the buttons, with a glyph or a dot of a colour.</summary>
    public sealed record Pill(string Title, bool On, Action Click, Glyph? Glyph = null, SKColor? Dot = null) : Button(Title, Click);
    /// <summary>One colour to mark with.</summary>
    public sealed record Swatch(string Title, SKColor Color, string Letter, bool On, Action Click) : Button(Title, Click);
    public sealed record Separator : Part;
    /// <summary>Words in the bar: one line, or a heading with a quieter line under it.</summary>
    public sealed record Words(string Heading, string? Hint = null, double? Width = null, bool Small = false) : Part;

    /// <summary>The size of a button and the room round it, which the recording bar shares.</summary>
    public const double CellWidth = 76, CellHeight = 60, Gap = 4, Padding = 6, Corner = 18, IconSize = 20;
    const double Clear = 12;
    /// <summary>The line above the buttons, with the room under it.</summary>
    const double LineHeight = 24, LineGap = 5, SwatchSize = 24, SwatchGap = 8, PillGap = 10, PillInset = 9, PillIcon = 13;
    /// <summary>How tall the bar is, with the room round it.</summary>
    const double PickingHeight = CellHeight + 2 * Padding + 2 * Clear;
    public const double MarkingHeight = PickingHeight + LineGap + LineHeight;
    static readonly SKColor Red = new(255, 95, 89);
    static SKFont KeyFont => Drawing.Font(10.5, SKFontStyleWeight.Medium);
    static SKFont HintFont => Drawing.Font(11.5);

    readonly List<(Part Part, Rect Rect)> placed = [];
    double scale = 1, height = PickingHeight;
    /// <summary>Where its top is, which glides when it has to make way.</summary>
    Eased? top;
    /// <summary>The bar with the room round it for its shadow, in the screen's points.</summary>
    public Rect Frame { get; private set; }
    /// <summary>The titles of the choice the pointer is on and the one pressed: a bar is made anew each time, so only a name lasts.</summary>
    string? hovered, pressed;
    /// <summary>How far each choice that was pointed at is lit.</summary>
    readonly Dictionary<string, Eased> lights = [];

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
                new Choice("Undo", Glyph.Undo, "Backspace", false, () => state.Batch.Picks.Undo(), Enabled: count != 0),
                count == 0
                    ? new Choice("Back", Glyph.Back, "", false, () => events.Collect(false))
                    : new Choice($"Save {count}", Glyph.Check, "Enter", false, () => events.FinishBatch(), Main: true),
                new Separator(),
                new Choice("Cancel", Glyph.Close, "Esc", false, () => events.Done(null, [])),
            ];
        }
        var parts = new List<Part>
        {
            new Choice("Screenshot", Glyph.Camera, keys(ShortcutAction.Capture), !state.Recording, () => events.ChooseRecording(false)),
            new Choice("Video", Glyph.Video, keys(ShortcutAction.Record), state.Recording, () => events.ChooseRecording(true), Red),
            new Separator(),
            new Choice("Window", Glyph.Window, "hold Space", state.WindowMode, () => events.WindowMode(!state.WindowMode)),
            // A whole screen has no page to follow.
            new Choice("Screen", Glyph.Screen, keys(state.Recording ? ShortcutAction.RecordScreen : ShortcutAction.CaptureScreen), false, screen, Enabled: !state.ScrollChosen),
        };
        if (state.Recording)
            parts.Add(new Words(state.WindowMode ? "Click a window" : "Click or drag an area", "Then press Enter to start", 150));
        else
            parts.Add(new Choice("Long Page", Glyph.Page, "S", state.ScrollChosen, events.ToggleScrolling, Drawing.Orange));
        if (!state.Recording)
        {
            // A page is followed live, so it goes with none of these.
            parts.Add(new Choice("Several", Glyph.Several, "Shift+click", false, () => events.Collect(true), Enabled: !state.ScrollChosen));
            parts.Add(new Choice("Mark", Glyph.Mark, "Alt+click", state.MarksNext && !state.VanishNext, events.ToggleMarking, Drawing.Orange, Enabled: !state.ScrollChosen));
            parts.Add(new Choice(MarkupModel.Tools.Hide.Title(), MarkupModel.Tools.Hide.Glyph(), state.Vanished.Hidden.Length == 0 ? "V" : "V, Ctrl+Z",
                state.VanishNext, events.ToggleVanishing, Drawing.Orange, Enabled: !state.ScrollChosen));
        }
        parts.Add(new Separator());
        parts.Add(new Choice("Cancel", Glyph.Close, "Esc", false, () => events.Done(null, [])));
        return parts;
    }

    /// <summary>What the bar offers once the pick is made and is being marked: the tools of the editor.</summary>
    public static List<Part> Marking(SelectionState.MarkSession session, SelectionMarking marking, Action done, Action cancel)
    {
        // The tool Tab goes to next. It goes through the highlight too, which is no tool of its own.
        var next = session.Hiding ? session.Style : session.Shape.Next();
        var parts = new List<Part>();
        foreach (var tool in MarkPills.Shared)
        {
            var tabs = tool == next switch
            {
                Marker.Styles.Arrow => MarkupModel.Tools.Arrow,
                Marker.Styles.Pencil => MarkupModel.Tools.Pencil,
                _ => MarkupModel.Tools.Mark,
            };
            parts.Add(new Choice(tool == MarkupModel.Tools.Mark ? "Box" : tool.Title(), tool.Glyph(), tool == MarkupModel.Tools.Hide ? "V" : tabs ? "Tab" : "", tool == session.Tool,
                () => marking.Choose(tool), Drawing.Orange, Label: tool.Title()));
        }
        parts.Add(new Separator());
        parts.Add(new Choice("Undo", Glyph.Undo, "Backspace", false, marking.Undo, Enabled: !session.IsBare));
        parts.Add(new Choice("Copy", Glyph.Check, "Ctrl+Enter", false, done, Main: true));
        // The picture goes with it, so it says so.
        parts.Add(new Choice("Discard", Glyph.Trash, "Esc", false, cancel));
        return parts;
    }

    /// <summary>
    /// The line above those buttons: what to do now and the choices of the tool in use, or the colours
    /// to choose from in their place, so the bar keeps its size.
    /// </summary>
    public static List<Part> Line(SelectionState.MarkSession session, SelectionMarking marking)
    {
        var ink = session.Ink;
        if (session.ChoosingColor)
        {
            void Pick(int? color)
            {
                marking.Choose(color);
                session.ChoosingColor = false;
            }
            return
            [
                new Swatch("Color Auto", session.Clearest, "A", ink is null, () => Pick(null)),
                .. Marker.Palette.Select((color, index) =>
                    new Swatch($"Color {MarkPills.Colors[index]}", NoteLayout.ColorOf(color), "", ink == color, () => Pick(color))),
            ];
        }
        var parts = new List<Part> { new Words(Hint(session), Small: true) };
        if (session.Hiding) parts.Add(new Pill("Just Cover", !session.Erases, marking.ToggleErase, Glyph.Cover));
        else
        {
            if (session.Tool == MarkupModel.Tools.Mark)
                parts.Add(new Pill("Highlight", session.Shape == Marker.Styles.Highlight, marking.ToggleHighlight, Glyph.Highlighter));
            parts.Add(new Pill("Color", false, () => session.ChoosingColor = true, Dot: ink is int own ? NoteLayout.ColorOf(own) : session.Clearest));
            if (session.Marks.Count > 0) parts.Add(new Pill("Numbers", session.Numbers, marking.ToggleNumbers, Glyph.Number));
        }
        return parts;
    }

    static string Hint(SelectionState.MarkSession session)
    {
        if (session.Editing is not null) return "Type a note, or carry on.";
        // How to change a mark, once there is one.
        var first = session.Marks.Count == 0;
        return session.Tool switch
        {
            MarkupModel.Tools.Arrow => first ? "Click where it should point, or drag there." : "Drag an end to move it.",
            MarkupModel.Tools.Pencil => first ? "Draw, or click a thing to circle it." : "Hold still at the end to tidy it.",
            MarkupModel.Tools.Hide => session.Hidden.Length == 0 ? MarkPills.VanishHint(session.Erases) : "Click it again to bring it back.",
            _ => first ? "Click a thing, or drag around it." : "Drag an edge or a corner to change it.",
        };
    }

    static double WidthOf(Part part) => part switch
    {
        Choice choice => Math.Max(CellWidth, Math.Ceiling(Drawing.Width(choice.Key ?? "", KeyFont)) + 12),
        Separator => 1 + 2 * Gap,
        Swatch => SwatchSize,
        Pill pill => Drawing.Width(pill.Title, HintFont) + 2 * PillInset + PillIcon + 5,
        Words { Width: double width } => width,
        Words { Small: true } small => Drawing.Width(small.Heading, HintFont),
        Words words => Drawing.Width(words.Heading, Drawing.Font(12.5, SKFontStyleWeight.Medium)) + 24,
        _ => 0,
    };

    /// <summary>
    /// Lays the parts out in the middle of a screen, along the bottom with <paramref name="bottom"/> points
    /// clear below it, or along the top. <paramref name="above"/> goes in a line over them. A bar that is
    /// <paramref name="gliding"/> goes there over a moment.
    /// </summary>
    public void Place(IReadOnlyList<Part> parts, IReadOnlyList<Part>? above, Size screen, double bottom, bool atTop, bool gliding = false)
    {
        double across = parts.Sum(WidthOf) + Gap * (parts.Count - 1);
        var between = above?.Any(p => p is Swatch) == true ? SwatchGap : PillGap;
        var line = above is null ? 0 : above.Sum(WidthOf) + between * (above.Count - 1);
        var width = Math.Max(across, line) + 2 * Padding + 2 * Clear;
        height = above is null ? PickingHeight : MarkingHeight;
        // A portrait display at high DPI can have fewer points than the bar. Keep both
        // end buttons on screen, with the same scale for drawing and hit testing.
        scale = Math.Min(1, screen.Width / width);
        var now = Clock.Now;
        var y = TopAt(screen, bottom, atTop);
        (top ??= new Eased(y)).To(y, now, gliding && !Calm.On ? 0.2 : 0);
        Frame = new Rect((screen.Width - width * scale) / 2, top.At(now), width * scale, height * scale);
        placed.Clear();
        Row(parts, (width - across) / 2, Clear + Padding + (above is null ? 0 : LineHeight + LineGap), CellHeight, Gap);
        if (above is not null) Row(above, (width - line) / 2, Clear + Padding, LineHeight, between);

        void Row(IReadOnlyList<Part> row, double left, double y, double tall, double gap)
        {
            foreach (var part in row)
            {
                var w = WidthOf(part);
                var h = part is Separator ? 36 : tall;
                placed.Add((part, new Rect(left, y + (tall - h) / 2, w, h)));
                left += w + gap;
            }
        }
    }

    double TopAt(Size screen, double bottom, bool atTop) => atTop ? 40 : screen.Height - bottom - height * scale;

    /// <summary>The buttons and where their middles are, for the click-through check, which cannot see inside this window.</summary>
    public IEnumerable<(string Title, Point Middle)> Buttons =>
        placed.Where(p => p.Part is Button).Select(p =>
            (((Button)p.Part).Title, new Point(Frame.X + p.Rect.MidX * scale, (top?.Target ?? Frame.Y) + p.Rect.MidY * scale)));

    /// <summary>Where it would be at the other end of the screen, or here.</summary>
    public Rect FrameAt(Size screen, double bottom, bool atTop) => new(Frame.X, TopAt(screen, bottom, atTop), Frame.Width, Frame.Height);

    public bool IsAnimating(double now) => top?.Active(now) == true || lights.Values.Any(l => l.Active(now));

    Point Local(Point point) => new((point.X - Frame.X) / scale, (point.Y - Frame.Y) / scale);

    /// <summary>The choice under a point, if there is one.</summary>
    public Button? At(Point point)
    {
        var local = Local(point);
        return placed.FirstOrDefault(p => p.Part is Button && p.Rect.Contains(local)).Part as Button;
    }

    public void Hover(Point? point)
    {
        var title = point is Point p ? At(p)?.Title : null;
        if (title == hovered) return;
        Light(hovered, 0);
        Light(hovered = title, 1);
    }

    void Light(string? title, double level)
    {
        if (title is null) return;
        if (!lights.TryGetValue(title, out var light)) lights[title] = light = new Eased();
        light.To(level, Clock.Now, Calm.On ? 0 : 0.12);
    }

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
        if (placed.Select(p => p.Part).OfType<Button>().FirstOrDefault(c => c.Title == title && c.Enabled) is not { } choice) return false;
        choice.Click();
        return true;
    }

    public bool Holds(Point point) => Frame.Inset(Clear * scale).Contains(point);

    public void Draw(SKCanvas canvas)
    {
        canvas.Save();
        canvas.Translate((float)Frame.X, (float)Frame.Y);
        canvas.Scale((float)scale);
        var glass = new Rect(0, 0, Frame.Width / scale, height).Inset(Clear);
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
                    DrawChoice(canvas, choice, rect, lights.TryGetValue(choice.Title, out var light) ? light.At(Clock.Now) : 0,
                        down: choice.Title == pressed && choice.Title == hovered);
                    break;
                case Pill pill:
                    DrawPill(canvas, pill, rect);
                    break;
                case Swatch swatch:
                    DrawSwatch(canvas, swatch, rect);
                    break;
            }
        }
        canvas.Restore();
    }

    void DrawSwatch(SKCanvas canvas, Swatch swatch, Rect rect)
    {
        using (var fill = Drawing.Fill(swatch.Color)) canvas.DrawCircle((float)rect.MidX, (float)rect.MidY, 9, fill);
        var letter = Drawing.Font(10, SKFontStyleWeight.Bold);
        Drawing.Text(canvas, swatch.Letter, rect.MidX, Drawing.Middle(letter, rect.MinY, rect.Height), letter, Drawing.White, centered: true);
        if (!swatch.On && swatch.Title != hovered) return;
        using var ring = Drawing.Stroke(Drawing.White.Fade(swatch.On ? 1 : 0.5), 1.5);
        canvas.DrawCircle((float)rect.MidX, (float)rect.MidY, 11.25f, ring);
    }

    void DrawPill(SKCanvas canvas, Pill pill, Rect rect)
    {
        var lit = lights.TryGetValue(pill.Title, out var light) ? light.At(Clock.Now) : 0;
        var back = rect.Inset(0, 1);
        using (var fill = Drawing.Fill(pill.On ? Drawing.Orange.Fade(0.25 + lit * 0.08) : Drawing.White.Fade(0.1 + lit * 0.08)))
            canvas.DrawRoundRect(Drawing.R(back), (float)back.Height / 2, (float)back.Height / 2, fill);
        var ink = pill.On ? Drawing.Orange : Drawing.White;
        var at = rect.MinX + PillInset + PillIcon / 2;
        if (pill.Glyph is Glyph glyph) Icons.Draw(canvas, glyph, at, rect.MidY, PillIcon, ink);
        if (pill.Dot is SKColor color)
        {
            using var dot = Drawing.Fill(color);
            canvas.DrawCircle((float)at, (float)rect.MidY, 5.5f, dot);
            using var ring = Drawing.Stroke(Drawing.White, 1);
            canvas.DrawCircle((float)at, (float)rect.MidY, 5f, ring);
        }
        Drawing.Text(canvas, pill.Title, rect.MinX + PillInset + PillIcon + 5, Drawing.Middle(HintFont, rect.MinY, rect.Height), HintFont, ink);
    }

    static void DrawWords(SKCanvas canvas, Words words, Rect rect)
    {
        if (words.Small)
        {
            Drawing.Text(canvas, words.Heading, rect.MidX, Drawing.Middle(HintFont, rect.MinY, rect.Height), HintFont, Drawing.White.Fade(0.7), centered: true);
            return;
        }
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

    /// <summary>How far down a button the middle of its icon is.</summary>
    public static double IconMiddle(Choice choice) => choice.Key is null ? 23 : 15;

    /// <param name="lit">How far it is lit by the pointer, from 0 to 1.</param>
    public static void DrawChoice(SKCanvas canvas, Choice choice, Rect rect, double lit, bool down)
    {
        if (!choice.Enabled) lit = 0;
        var opacity = choice.Enabled ? 1 : 0.35;
        var back = choice.Busy ? 0 : choice.Main ? 1 - lit * (down ? 0.2 : 0.1)
            : ((choice.On ? 0.17 : lit * (down ? 0.16 : 0.1)) + (choice.Boxed ? 0.1 : 0)) * opacity;
        if (back > 0)
        {
            using var fill = Drawing.Fill((choice.Main ? choice.Tint ?? Drawing.Orange : Drawing.White).Fade(back));
            canvas.DrawRoundRect(Drawing.R(rect), 12, 12, fill);
        }
        var ink = choice.On ? choice.Tint ?? Drawing.White : Drawing.White.Fade(choice.Main ? 1 : 0.85);
        var icon = rect.MinY + IconMiddle(choice);
        if (!choice.Busy) Icons.Draw(canvas, choice.Glyph, rect.MidX, icon, IconSize, ink.Fade(ink.Alpha / 255.0 * opacity), bold: true);
        var title = Drawing.Font(12, choice.On || choice.Main ? SKFontStyleWeight.SemiBold : SKFontStyleWeight.Medium);
        Drawing.Text(canvas, choice.Label ?? choice.Title, rect.MidX, icon + 23, title, Drawing.White.Fade(opacity), centered: true);
        Drawing.Text(canvas, choice.Key ?? "", rect.MidX, icon + 37, KeyFont, Drawing.White.Fade((choice.Main ? 0.85 : 0.6) * opacity), centered: true);
    }
}
