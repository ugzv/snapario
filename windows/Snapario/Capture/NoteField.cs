using System.Runtime.InteropServices;
using SkiaSharp;
using Snapario.Core;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>The field a note is typed in, in the bubble the finished note has.</summary>
sealed class NoteField(string text)
{
    public static readonly Size Size = new(250, 32);
    const double Side = 9;

    public string Text { get; private set; } = text;
    /// <summary>Where it is, in the screen's points.</summary>
    public Point Origin { get; set; }
    public bool CaretOn { get; set; } = true;
    int caret = text.Length;

    public bool Holds(Point point) => new Rect(Origin, Size).Contains(point);

    /// <summary>A character typed. False when it is not one that goes in a note.</summary>
    public bool Type(char character)
    {
        if (char.IsControl(character)) return false;
        Text = Text.Insert(caret, character.ToString());
        caret++;
        CaretOn = true;
        return true;
    }

    /// <summary>The keys that move through the words or take some away. True when the words changed.</summary>
    public bool Key(int key)
    {
        CaretOn = true;
        switch (key)
        {
            case VK_LEFT: caret = Math.Max(0, caret - StepBack()); break;
            case VK_RIGHT: caret = Math.Min(Text.Length, caret + StepOn()); break;
            case VK_HOME: caret = 0; break;
            case VK_END: caret = Text.Length; break;
            case VK_BACK when caret > 0:
                var back = StepBack();
                Text = Text.Remove(caret - back, back);
                caret -= back;
                return true;
            case VK_DELETE when caret < Text.Length:
                Text = Text.Remove(caret, StepOn());
                return true;
            case 'V' when Ctrl:
                if (Pasted() is { Length: > 0 } pasted)
                {
                    Text = Text.Insert(caret, pasted);
                    caret += pasted.Length;
                    return true;
                }
                break;
        }
        return false;
    }

    /// <summary>One letter, which takes two characters when it is beyond the first plane.</summary>
    int StepBack() => caret >= 2 && char.IsLowSurrogate(Text[caret - 1]) && char.IsHighSurrogate(Text[caret - 2]) ? 2 : 1;

    int StepOn() => caret + 1 < Text.Length && char.IsHighSurrogate(Text[caret]) && char.IsLowSurrogate(Text[caret + 1]) ? 2 : 1;

    /// <summary>The text on the clipboard as one line.</summary>
    static string? Pasted()
    {
        if (!OpenClipboard(IntPtr.Zero)) return null;
        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;
            var data = GetClipboardData(CF_UNICODETEXT);
            if (data == IntPtr.Zero) return null;
            var locked = GlobalLock(data);
            if (locked == IntPtr.Zero) return null;
            try { return string.Concat((Marshal.PtrToStringUni(locked) ?? "").Where(c => !char.IsControl(c))); }
            finally { GlobalUnlock(data); }
        }
        finally { CloseClipboard(); }
    }

    public void Draw(SKCanvas canvas)
    {
        var box = new Rect(Origin, Size);
        Drawing.Shadowed(canvas, box, 10, Drawing.Black(0.3), 8, 1);
        using (var fill = Drawing.Fill(Annotator.MarkerColor)) canvas.DrawRoundRect(Drawing.R(box), 10, 10, fill);
        using (var edge = Drawing.Stroke(Drawing.White, 1.5)) canvas.DrawRoundRect(Drawing.R(box.Inset(0.75)), 9.25f, 9.25f, edge);

        var font = Drawing.Font(13, SKFontStyleWeight.SemiBold);
        var room = Size.Width - 2 * Side;
        var caretAt = Drawing.Width(Text[..caret], font);
        // A long note scrolls to keep the caret in sight.
        var shift = Math.Max(0, caretAt - room + 2);
        canvas.Save();
        canvas.ClipRect(Drawing.R(new Rect(box.MinX + Side, box.MinY, room, Size.Height)));
        var baseline = Drawing.Middle(font, box.MinY, Size.Height);
        if (Text.Length == 0) Drawing.Text(canvas, "Add a note", box.MinX + Side, baseline, font, Drawing.White.Fade(0.65));
        else Drawing.Text(canvas, Text, box.MinX + Side - shift, baseline, font, Drawing.White);
        if (CaretOn)
        {
            using var line = Drawing.Fill(Drawing.White);
            canvas.DrawRect((float)(box.MinX + Side + caretAt - shift), (float)(box.MinY + 8), 1.5f, (float)(Size.Height - 16), line);
        }
        canvas.Restore();
    }
}
