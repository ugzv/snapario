namespace Snapario.ClickCheck;

/// <summary>
/// A second window of the check's own, with a page to scroll: a bar that stays at the top, and
/// lines of made-up words under it, each line unlike the others. A turn of the wheel moves it by
/// the same amount every time, so how long a picture of it must be is known.
/// </summary>
sealed class Page : Form
{
    const int Bar = 48, Line = 26, Lines = 90, Notch = 100;
    int offset;

    public Page()
    {
        Text = "Snapario check page";
        StartPosition = FormStartPosition.Manual;
        Location = new Point(60, 60);
        ClientSize = new Size(460, 440);
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
    }

    /// <summary>How much further down it goes, in pixels, from the top.</summary>
    public int Most => Bar + Lines * Line - ClientSize.Height;

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        offset = Math.Clamp(offset - e.Delta * Notch / 120, 0, Math.Max(0, Most));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var font = new Font("Segoe UI", 12, GraphicsUnit.Pixel);
        var random = new Random(7);
        string[] words = ["shelf", "picture", "window", "scroll", "page", "arrow", "note", "stitch", "corner", "frame", "light", "river"];
        for (var line = 0; line < Lines; line++)
        {
            var text = $"{line + 1:00}  " + string.Join(" ", Enumerable.Range(0, 6).Select(_ => words[random.Next(words.Length)]));
            var shade = Color.FromArgb(random.Next(150), random.Next(150), random.Next(150));
            var y = Bar + line * Line - offset;
            var width = 40 + random.Next(300);
            if (y < -Line || y > ClientSize.Height) continue;
            using var brush = new SolidBrush(shade);
            g.DrawString(text, font, brush, 20, y);
            g.FillRectangle(brush, 20, y + 18, width, 4);
        }
        using var bar = new SolidBrush(Color.FromArgb(32, 34, 48));
        g.FillRectangle(bar, 0, 0, ClientSize.Width, Bar);
        using var title = new Font("Segoe UI", 16, GraphicsUnit.Pixel);
        g.DrawString("A page to scroll", title, Brushes.White, 20, 14);
    }
}
