using System.Runtime.InteropServices;
using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// The field a note is typed in: a caret alone until there are words, then the bubble the
/// finished note has, as wide as they are.
/// </summary>
sealed class NoteField(string text, double size, SKColor color)
{
    /// <summary>How long the caret shows, and how long it does not, in milliseconds.</summary>
    public const int Blink = 550;

    public string Text { get; private set; } = text;
    /// <summary>Where it is, in the screen's points.</summary>
    public Rect Frame { get; set; }
    public SKColor Color { get; set; } = color;
    public bool CaretOn { get; set; } = true;
    /// <summary>Where the next letter goes, and the other end of what is selected.</summary>
    int caret = text.Length, anchor = text.Length;
    /// <summary>What it held before each change, for Ctrl+Z. Letters typed in a row are one change.</summary>
    readonly List<(string Text, int Caret)> earlier = [];
    int typedTo = -1;
    double pressedAt = double.NegativeInfinity;
    Point pressed;

    (int From, int To) Selected => (Math.Min(caret, anchor), Math.Max(caret, anchor));
    double Inset => size * 0.6;
    SKFont Font => Drawing.Font(size, SKFontStyleWeight.SemiBold);

    /// <summary>The bubble round these words, on one line. Words past the widest scroll.</summary>
    public static Size SizeFor(string note, double size, double widest)
    {
        var font = Drawing.Font(size, SKFontStyleWeight.SemiBold);
        // A little room after the last word, for the caret.
        return new Size(Math.Min(Math.Ceiling(Drawing.Width(note, font)) + 4, widest) + size * 1.2,
            Math.Max(Math.Ceiling(TextBox.LineHeight(font)) + size * 0.7, size * 1.9));
    }

    /// <summary>Whether a point is on its words. A bare caret is not in anyone's way.</summary>
    public bool Holds(Point point) => Text.Length > 0 && Frame.Contains(point);

    /// <summary>Puts the caret by the letter at <paramref name="point"/>, or selects as far as there.</summary>
    public void Click(Point point, bool selecting)
    {
        var x = point.X - Frame.MinX - Inset + Shift;
        var at = 0;
        for (var next = Next(0); at < Text.Length && Drawing.Width(Text[..at], Font) + Drawing.Width(Text[at..next], Font) / 2 < x; next = Next(at)) at = next;
        MoveTo(at, selecting);
    }

    /// <summary>A press on the words. The second in a row selects the word, and is then done.</summary>
    public bool Press(Point point, bool selecting)
    {
        var twice = Clock.Now - pressedAt < GetDoubleClickTime() / 1000.0 && point.DistanceTo(pressed) < 4;
        (pressedAt, pressed) = (twice ? double.NegativeInfinity : Clock.Now, point);
        Click(point, selecting);
        if (!twice) return false;
        while (anchor > 0 && Text[anchor - 1] != ' ') anchor--;
        while (caret < Text.Length && Text[caret] != ' ') caret++;
        return true;
    }

    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();

    /// <summary>Takes back the last change. False when there is none left.</summary>
    public bool Undo()
    {
        if (earlier.Count == 0) return false;
        var (was, at) = earlier[^1];
        earlier.RemoveAt(earlier.Count - 1);
        (Text, typedTo) = (was, -1);
        MoveTo(at, selecting: false);
        return true;
    }

    /// <summary>Where the next letter goes on the screen, at the foot of the line.</summary>
    public Point Caret => new(Frame.MinX + Inset - Shift + Drawing.Width(Text[..caret], Font), Frame.MaxY);

    void MoveTo(int at, bool selecting)
    {
        caret = at;
        if (!selecting) anchor = at;
        CaretOn = true;
    }

    /// <summary>A character typed. False when it is not one that goes in a note.</summary>
    public bool Type(char character)
    {
        if (char.IsControl(character)) return false;
        // One change to take back, until the caret goes elsewhere.
        var goesOn = caret == typedTo && anchor == caret;
        Insert(character.ToString(), goesOn);
        typedTo = caret;
        return true;
    }

    void Insert(string words, bool goesOn = false)
    {
        if (!goesOn) earlier.Add((Text, caret));
        typedTo = -1;
        var (from, to) = Selected;
        Text = Text[..from] + words + Text[to..];
        MoveTo(from + words.Length, selecting: false);
    }

    /// <summary>The keys that move through the words or take some away. True when the words changed.</summary>
    public bool Key(int key)
    {
        var (selecting, words) = (WasDown(VK_SHIFT), WasDown(VK_CONTROL));
        var (from, to) = Selected;
        switch (key)
        {
            case VK_LEFT: MoveTo(from != to && !selecting ? from : words ? WordBefore(caret) : Before(caret), selecting); break;
            case VK_RIGHT: MoveTo(from != to && !selecting ? to : words ? WordAfter(caret) : Next(caret), selecting); break;
            case VK_HOME: MoveTo(0, selecting); break;
            case VK_END: MoveTo(Text.Length, selecting); break;
            case 'A' when Command: (anchor, caret) = (0, Text.Length); break;
            case VK_BACK or VK_DELETE:
                if (from == to) anchor = key == VK_BACK ? words ? WordBefore(caret) : Before(caret) : words ? WordAfter(caret) : Next(caret);
                if (anchor == caret) break;
                Insert("");
                return true;
            case 'C' or 'X' when Command && from != to:
                if (!Copied(Text[from..to]) || key == 'C') break;
                Insert("");
                return true;
            case 'V' when Command && Pasted() is { Length: > 0 } pasted:
                Insert(pasted);
                return true;
        }
        return false;
    }

    /// <summary>One letter on, which takes two characters when it is beyond the first plane.</summary>
    int Next(int at) => at + 1 < Text.Length && char.IsSurrogatePair(Text, at) ? at + 2 : Math.Min(at + 1, Text.Length);

    int Before(int at) => at >= 2 && char.IsSurrogatePair(Text, at - 2) ? at - 2 : Math.Max(at - 1, 0);

    int WordBefore(int at)
    {
        while (at > 0 && Text[at - 1] == ' ') at--;
        while (at > 0 && Text[at - 1] != ' ') at--;
        return at;
    }

    int WordAfter(int at)
    {
        while (at < Text.Length && Text[at] != ' ') at++;
        while (at < Text.Length && Text[at] == ' ') at++;
        return at;
    }

    static bool Copied(string words)
    {
        try
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(words);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            Windows.ApplicationModel.DataTransfer.Clipboard.Flush();
            return true;
        }
        catch (COMException) { return false; }
    }

    /// <summary>The text on the clipboard as one line.</summary>
    static string? Pasted()
    {
        // The app that copied it may be busy, and must not hold up the picker. Snapario's own answers only from here.
        GetWindowThreadProcessId(GetClipboardOwner(), out var owner);
        if (owner == Environment.ProcessId) return Read();
        var reading = Task.Run(Read);
        return reading.Wait(500) ? reading.Result : null;
    }

    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();

    static string? Read()
    {
        if (!OpenClipboard(IntPtr.Zero)) return null;
        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;
            var data = GetClipboardData(CF_UNICODETEXT);
            if (data == IntPtr.Zero) return null;
            var locked = GlobalLock(data);
            if (locked == IntPtr.Zero) return null;
            try { return string.Concat((Marshal.PtrToStringUni(locked) ?? "").ReplaceLineEndings(" ").Where(c => !char.IsControl(c))); }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    /// <summary>How far long words are moved left, to keep the caret in sight.</summary>
    double Shift => Math.Max(0, Drawing.Width(Text[..caret], Font) - (Frame.Width - Inset * 2) + 4);

    public void Draw(SKCanvas canvas)
    {
        var tall = size * 1.35;
        if (Text.Length == 0)
        {
            if (!CaretOn) return;
            var bar = new Rect(Frame.MinX + Inset, Frame.MidY - tall / 2, Math.Max(2.5, size * 0.14), tall);
            // A white glow sets the lone caret apart from what is under it.
            using (var glow = Drawing.Fill(Drawing.White).Blurred(1.5)) canvas.DrawRoundRect(Drawing.R(bar.Inset(-1)), 2, 2, glow);
            using var ink = Drawing.Fill(Color);
            canvas.DrawRoundRect(Drawing.R(bar), 1.25f, 1.25f, ink);
            return;
        }
        MarkViews.NoteBubble(canvas, Frame, Color, MarkViews.NoteLook.Finished(size));
        var left = Frame.MinX + Inset - Shift;
        double At(int index) => left + Drawing.Width(Text[..index], Font);
        canvas.Save();
        canvas.ClipRect(Drawing.R(Frame.Inset(Inset - 2, 0)));
        var (from, to) = Selected;
        if (from != to)
        {
            using var chosen = Drawing.Fill(Drawing.White.Fade(0.35));
            canvas.DrawRect(Drawing.R(new Rect(At(from), Frame.MidY - tall / 2, At(to) - At(from), tall)), chosen);
        }
        Drawing.Text(canvas, Text, left, Drawing.Middle(Font, Frame.MinY, Frame.Height), Font, Drawing.White);
        if (CaretOn)
        {
            using var line = Drawing.Fill(Drawing.White);
            canvas.DrawRect((float)At(caret), (float)(Frame.MidY - tall / 2), 1.5f, (float)tall, line);
        }
        canvas.Restore();
    }
}
