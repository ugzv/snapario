using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Record;

namespace Snapario;

/// <summary>
/// The icon in the notification area. A click shows or hides the shelf, the thing wanted most; a
/// right-click opens the menu with everything else. A dot says a capture waits unused, and while
/// recording the icon is red, its tooltip has the time and a click on it stops.
/// </summary>
sealed class Tray : IDisposable
{
    enum Looks { Plain, Dotted, Recording }

    readonly App app;
    readonly TaskbarIcon icon;
    readonly Dictionary<Looks, Icon> icons;
    readonly DispatcherQueueTimer clock;
    /// <summary>Takes the dot off the icon when the last waiting set grows old.</summary>
    readonly DispatcherQueueTimer dotExpiry;
    Looks look = Looks.Plain;
    DateTimeOffset? since;
    bool refreshing;

    public Tray(App app)
    {
        this.app = app;
        var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Snapario.ico");
        // As large as this screen shows it, so Windows does not scale it and blur the dot.
        const int smallIcon = 49;
        var size = Math.Max(GetSystemMetrics(smallIcon), 16);
        icons = new()
        {
            [Looks.Plain] = new Icon(file, size, size),
            [Looks.Dotted] = Draw(size, canvas => Dot(canvas, file, size)),
            [Looks.Recording] = Draw(size, canvas => Record(canvas, size)),
        };
        clock = app.Queue.CreateTimer();
        clock.Interval = TimeSpan.FromSeconds(1);
        clock.Tick += (_, _) => ShowElapsed();
        dotExpiry = app.Queue.CreateTimer();
        dotExpiry.IsRepeating = false;
        dotExpiry.Tick += (_, _) => Refresh();

        icon = new TaskbarIcon
        {
            ToolTipText = Usual,
            Icon = icons[Looks.Plain],
            NoLeftClickDelay = true,
            LeftClickCommand = new Command(Clicked),
            // Once the icon is done with the click: the menu holds up whoever opens it.
            RightClickCommand = new Command(() => app.Queue.TryEnqueue(app.ShowMenu)),
        };
        try { icon.ForceCreate(); }
        catch (InvalidOperationException) when (!icon.IsCreated)
        {
            // Explorer may not have a notification area yet. TaskbarIcon listens for
            // TaskbarCreated and tries again. Setup and the shelf can open without it.
        }
        app.Store.Changed += RefreshSoon;
        app.Capture.RecordingChanged += Refresh;
        Refresh();
    }

    const string Usual = "Snapario. Click for the shelf, right-click for more.";

    void Clicked()
    {
        if (app.Capture.Phase == RecordingPhase.Recording) app.Capture.ToggleRecording();
        else app.ToggleShelf();
    }

    /// <summary>The shelf can change many times in one go. One look after it is enough.</summary>
    void RefreshSoon()
    {
        if (refreshing) return;
        refreshing = app.Queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            refreshing = false;
            Refresh();
        });
    }

    void Refresh()
    {
        dotExpiry.Stop();
        if (app.Capture.Phase == RecordingPhase.Recording)
        {
            since ??= DateTimeOffset.Now;
            Show(Looks.Recording);
            ShowElapsed();
            clock.Start();
            return;
        }
        clock.Stop();
        since = null;
        // A dot while a set waits unused, so a shelf that hid itself does not mean a forgotten capture.
        var now = DateTimeOffset.Now;
        var until = Grouper.WaitsUntil(app.Store.Sets, now);
        Show(until is null ? Looks.Plain : Looks.Dotted);
        Say(Usual);
        // Nothing changes on the shelf when a set grows old, so look again at that moment.
        if (until is not DateTimeOffset end || end == DateTimeOffset.MaxValue) return;
        dotExpiry.Interval = end - now + TimeSpan.FromSeconds(1);
        dotExpiry.Start();
    }

    void ShowElapsed()
    {
        if (since is DateTimeOffset start) Say($"{RecordingBar.AsClock(DateTimeOffset.Now - start)}. Stop and save the video");
    }

    void Show(Looks next)
    {
        if (next == look) return;
        // Not through the Icon property, which throws the old one away. False while Explorer is busy.
        if (icon.UpdateIcon(icons[next])) look = next;
    }

    void Say(string text)
    {
        if (icon.ToolTipText == text) return;
        try { icon.ToolTipText = text; }
        // Explorer is busy or gone. The next change says it again.
        catch (InvalidOperationException) { }
    }

    // The pictures

    static Icon Draw(int size, Action<Graphics> draw)
    {
        using var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var canvas = Graphics.FromImage(bitmap))
        {
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            canvas.PixelOffsetMode = PixelOffsetMode.HighQuality;
            draw(canvas);
        }
        // Kept for as long as the app runs, so the handle is never given back.
        return Icon.FromHandle(bitmap.GetHicon());
    }

    /// <summary>The icon with a dot in its top right corner, and a gap round the dot.</summary>
    static void Dot(Graphics canvas, string file, int size)
    {
        using (var plain = new Icon(file, size, size))
        using (var picture = plain.ToBitmap())
            canvas.DrawImage(picture, 0, 0, size, size);
        float dot = size * 0.42f, gap = size * 0.09f;
        canvas.CompositingMode = CompositingMode.SourceCopy;
        canvas.FillEllipse(Brushes.Transparent, size - dot - gap, -gap, dot + gap * 2, dot + gap * 2);
        canvas.CompositingMode = CompositingMode.SourceOver;
        using var orange = new SolidBrush(Color.FromArgb(255, 84, 36));
        canvas.FillEllipse(orange, size - dot, 0, dot, dot);
    }

    static void Record(Graphics canvas, int size)
    {
        using var red = new SolidBrush(Color.FromArgb(232, 17, 35));
        canvas.FillEllipse(red, 0.5f, 0.5f, size - 1, size - 1);
        var middle = size * 0.4f;
        canvas.FillEllipse(Brushes.White, (size - middle) / 2, (size - middle) / 2, middle, middle);
    }

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    public void Dispose()
    {
        app.Store.Changed -= RefreshSoon;
        app.Capture.RecordingChanged -= Refresh;
        clock.Stop();
        dotExpiry.Stop();
        icon.Dispose();
    }

    sealed class Command(Action action) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
