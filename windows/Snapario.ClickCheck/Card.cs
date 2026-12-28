using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Snapario.ClickCheck;

/// <summary>
/// The check's own window, the only thing it captures and records: a white window with an indigo
/// badge, as on the Mac, and a line of text. It takes dropped files, so a drag out of the shelf
/// can be seen to land. It runs on a thread of its own, so reach it through <see cref="Run{T}"/>.
/// </summary>
sealed class Card : Form
{
    public const string Title = "Snapario check card";
    public readonly Panel Badge = new() { Location = new Point(170, 40), Size = new Size(180, 72), BackColor = Color.Indigo };
    readonly Label words = new()
    {
        Text = "Snapario clicks through this window",
        Location = new Point(40, 150), AutoSize = true, Font = new Font("Segoe UI", 16), ForeColor = Color.FromArgb(40, 40, 40),
    };
    /// <summary>The files dropped on it, newest last.</summary>
    public readonly List<string> Dropped = [];
    public readonly ManualResetEventSlim AcceptsDrop = new();
    /// <summary>How often the right button came up on it, which is when Windows opens a menu.</summary>
    public volatile int RightClicks;

    Card()
    {
        Text = Title;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(40, 40);
        ClientSize = new Size(520, 300);
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        using (var path = new GraphicsPath())
        {
            const int r = 36;
            path.AddArc(0, 0, r, r, 180, 90);
            path.AddArc(Badge.Width - r, 0, r, r, 270, 90);
            path.AddArc(Badge.Width - r, Badge.Height - r, r, r, 0, 90);
            path.AddArc(0, Badge.Height - r, r, r, 90, 90);
            path.CloseFigure();
            Badge.Region = new Region(path);
        }
        Controls.Add(Badge);
        Controls.Add(words);
        foreach (Control target in new Control[] { this, Badge, words })
        {
            target.AllowDrop = true;
            target.MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) RightClicks++; };
            target.DragEnter += (_, e) =>
            {
                Console.WriteLine($"A drag over the card offers {string.Join(", ", e.Data?.GetFormats() ?? [])} for {e.AllowedEffect}");
                e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
                if (e.Effect == DragDropEffects.Copy) AcceptsDrop.Set();
            };
            target.DragOver += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += (_, e) =>
            {
                var files = e.Data?.GetData(DataFormats.FileDrop) as string[];
                Console.WriteLine($"Dropped on the card: {(files is null ? "no files" : string.Join(", ", files))}");
                if (files is not null) lock (Dropped) Dropped.AddRange(files);
            };
        }
    }

    /// <summary>Opens the card on a thread of its own and returns once it is on screen.</summary>
    public static Card Open()
    {
        Card? card = null;
        using var shown = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            card = new Card();
            card.Shown += (_, _) => shown.Set();
            Application.Run(card);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        shown.Wait();
        return card!;
    }

    public T Run<T>(Func<T> work) => (T)Invoke(work);
    public void Run(Action work) => Invoke(work);

    /// <summary>A place in the window's client area, on the desktop.</summary>
    public Point At(int x, int y) => Run(() => PointToScreen(new Point(x, y)));
    public bool Covers(Point point) => Run(() => FromChildHandle(Native.WindowFromPoint(point))?.FindForm() == this);
    public Rectangle BadgeOnScreen => Run(() => RectangleToScreen(Badge.Bounds));
    /// <summary>The window as Windows draws it, without the invisible resize border.</summary>
    public Rectangle Outer => Run(() => Native.VisibleBounds(Handle));
    public double PixelsPerPoint => Run(() => DeviceDpi / 96.0);

    /// <summary>Puts the card in front of other windows, so captures see it.</summary>
    public void Front() => Run(() =>
    {
        TopMost = true;
        TopMost = false;
        Activate();
    });

    /// <summary>Changes colour, so a recording has something that moves.</summary>
    public void Turn(int step) => Run(() =>
    {
        BackColor = step % 2 == 0 ? Color.White : Color.FromArgb(255, 236, 200);
        Badge.BackColor = step % 2 == 0 ? Color.Indigo : Color.OrangeRed;
    });

    public void ClearClipboard() => Run(Clipboard.Clear);

    public bool ClipboardHasPicture() => Run(() => Clipboard.ContainsImage() || Clipboard.ContainsFileDropList());

    public bool CanPastePng() => Run(() =>
    {
        try
        {
            var files = Clipboard.GetFileDropList();
            if (files.Count != 1 || files[0] is not string path || !File.Exists(path)) return false;
            using var picture = Image.FromFile(path);
            return picture.Width > 0 && picture.Height > 0;
        }
        catch (ExternalException) { return false; }
    });

    // Keep the card visible but unable to answer PrintWindow or process focus changes.
    public void WhileBusy(Action test)
    {
        using var busy = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        BeginInvoke(() =>
        {
            busy.Set();
            release.Wait(Check.Deadline(10));
        });
        try
        {
            if (!busy.Wait(Check.Deadline(2))) throw new TimeoutException("The card never paused.");
            test();
        }
        finally
        {
            release.Set();
            Run(() => { }); // The card has left its wait before the events are disposed.
        }
    }

    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll")] static extern bool CloseClipboard();

    public void WithClipboardOpen(Action test)
    {
        if (!Run(() => OpenClipboard(Handle))) throw new InvalidOperationException("The card couldn't lock the clipboard.");
        try { test(); }
        finally { Run(() => CloseClipboard()); }
    }

    readonly ManualResetEventSlim asked = new(), resume = new();

    // Promise a bitmap, then keep Windows waiting for it until the check has tried the shortcut.
    public bool DelayPicture()
    {
        Run(() =>
        {
            if (!OpenClipboard(Handle)) return;
            try
            {
                EmptyClipboard();
                SetClipboardData(8 /* CF_DIB */, IntPtr.Zero);
            }
            finally { CloseClipboard(); }
        });
        return asked.Wait(Check.Deadline(4));
    }

    public void Resume() => resume.Set();

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0305 /* WM_RENDERFORMAT */)
        {
            asked.Set();
            resume.Wait(Check.Deadline(8));
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>Copies a plain picture, as another app's copy would.</summary>
    public void CopyPicture() => Run(() =>
    {
        using var picture = new Bitmap(300, 200);
        using (var g = Graphics.FromImage(picture)) g.Clear(Color.SeaGreen);
        // Another app, Snapario too, may hold the clipboard for a moment.
        Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap, picture), copy: true, retryTimes: 20, retryDelay: 100);
    });
}
