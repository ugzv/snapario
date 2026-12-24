using System.Diagnostics;
using Snapario.Core;
using Snapario.Platform;
using Snapario.Record;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// Reads the place off the screen while it scrolls, and puts the long picture together, on the
/// frame pool's own threads. Frames come only when something changed.
/// </summary>
sealed class ScrollReader : IDisposable
{
    /// <summary>How it goes, and the small picture as it is now.</summary>
    /// <param name="Grown">Rows beyond the first screenful.</param>
    /// <param name="Place">How far down the page is from where it began, in rows.</param>
    public sealed record Update(LongPicture.Progress Progress, int Grown, int Place, bool GrowsUp, PixelImage Preview);

    public sealed record Finished(PixelImage Image, byte[] Png);

    /// <summary>Pixels across in the small picture, roughly.</summary>
    const int Small = 300;
    /// <summary>By then a scroll bar that comes and goes has gone.</summary>
    const double Settled = 0.8;
    /// <summary>Often enough to look like it runs.</summary>
    const double Between = 0.03;

    /// <summary>The page was taken away: its window closed, or its display went.</summary>
    public event Action? Stopped;
    public event Action<Update>? Updated;

    readonly object gate = new();
    readonly LongPicture picture;
    readonly int width, height, every, most;
    /// <summary>Where the page is, in desktop pixels.</summary>
    readonly Rect area;
    readonly System.Threading.Timer rest;

    Task ready = Task.CompletedTask;
    Direct3D? d3d;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? session;
    GraphicsCaptureItem? item;
    IntPtr staging;
    int cropX, cropY;

    ScrollFrame? latest;
    double movedAt, shownAt;
    LongPicture.Progress shown, going;
    bool closed, reads;
    /// <summary>How many frames it has taken in, and the finished picture as it was after so many of them.</summary>
    int frames;
    (int Frames, Task<Finished?> Picture)? made;
    // What a check reads in its log.
    int followed;
    double spent, slowest;

    /// <summary>
    /// <paramref name="first"/> is the place as it was when captured, <paramref name="area"/> where it is, and
    /// <paramref name="shownRows"/> how many times its width the small picture may be high.
    /// </summary>
    public ScrollReader(PixelImage first, double scale, Rect area, double shownRows)
    {
        (width, height, this.area) = (first.Width, first.Height, area);
        every = Math.Max(1, width / Small);
        most = Math.Max(1, (int)(width / every * shownRows));
        picture = new LongPicture(new ScrollFrame(first), scale);
        rest = new System.Threading.Timer(_ => AtRest(), null, Timeout.Infinite, Timeout.Infinite);
    }

    static int warmed;

    /// <summary>
    /// Loads what following needs while a place is still being picked. The first time takes so long
    /// that the page could be a screen further by then. Nothing is captured.
    /// </summary>
    public static void Warm(Rect screen)
    {
        if (Interlocked.Exchange(ref warmed, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var size = new Rect(screen.X, screen.Y, 320, 320);
                using var reader = new ScrollReader(new PixelImage(320, 320, new byte[320 * 320 * 4]), 1, size, 5);
                await reader.Open(null);
            }
            catch (Exception e) { Trail.Note($"[scroll] Could not get ready early: {e.Message}"); }
        });
    }

    /// <summary>
    /// Gets ready to follow, in the background, for opening the graphics device takes longer than the
    /// first turn of the wheel: the window by itself when one was picked, as its picture was, or
    /// else the part of the display. It reads from then on, so a quick scroll is not missed while the
    /// app is busy. Where Windows draws a line round what is captured, it waits for <see cref="Start"/>.
    /// </summary>
    public void Prepare(IntPtr? window) => ready = Task.Run(async () =>
    {
        if (await Open(window)) Begin();
    });

    /// <summary>Whether it can read without a line round the place.</summary>
    async Task<bool> Open(IntPtr? window)
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("This PC cannot capture the screen.");
        var from = Clock.Now;
        GraphicsCaptureItem? found = null;
        if (window is IntPtr hwnd && CaptureInterop.ForWindow(hwnd) is { } own
            && own.Size.Width >= width && own.Size.Height >= height && own.Size.Width - width <= 1 && own.Size.Height - height <= 1)
            found = own;
        if (found is null)
        {
            var screen = RecordingPlace.ScreenOf(area) ?? throw new InvalidOperationException("The display is gone.");
            (cropX, cropY) = ((int)Math.Round(area.X - screen.Bounds.X), (int)Math.Round(area.Y - screen.Bounds.Y));
            found = CaptureInterop.ForMonitor(screen.Handle) ?? throw new InvalidOperationException("The display cannot be captured.");
        }

        // Not under the gate, where closing would have to wait for it.
        var device = new Direct3D();
        GraphicsCaptureSession opened;
        lock (gate)
        {
            if (closed)
            {
                device.Dispose();
                return false;
            }
            d3d = device;
            item = found;
            item.Closed += (_, _) => Stopped?.Invoke();
            staging = d3d.CreateStaging(width, height);
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(d3d.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
            pool.FrameArrived += OnFrame;
            session = opened = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
        }
        var unseen = await Recorder.HideBorder(opened);
        Trail.Note($"[scroll] Ready to follow in {(Clock.Now - from) * 1000:0} ms");
        return unseen;
    }

    /// <summary>Starts following.</summary>
    public Task Start() => Task.Run(async () =>
    {
        await ready;
        Begin();
    });

    void Begin()
    {
        lock (gate)
        {
            if (closed || reads) return;
            reads = true;
            session?.StartCapture();
        }
    }

    void OnFrame(Direct3D11CaptureFramePool sender, object args)
    {
        Update update;
        try
        {
            lock (gate)
            {
                if (closed || d3d is null) return;
                // Only the newest counts: an older one is already gone from the screen.
                Direct3D11CaptureFrame? newest = null;
                while (sender.TryGetNextFrame() is { } next)
                {
                    newest?.Dispose();
                    newest = next;
                }
                if (newest is null) return;
                var started = Clock.Now;
                ScrollFrame? frame = null;
                using (newest)
                {
                    var size = newest.ContentSize;
                    // A window made smaller has nothing left to read here. The watch ends it.
                    if (cropX + width > size.Width || cropY + height > size.Height) return;
                    var texture = d3d.TextureOf(newest.Surface);
                    try
                    {
                        lock (d3d.Gate)
                        {
                            d3d.Copy(staging, texture, cropX, cropY, cropX + width, cropY + height);
                            d3d.Read(staging, (data, stride) => frame = ScrollFrame.FromBgra(data, stride, width, height));
                        }
                    }
                    finally { Direct3D.Release(texture); }
                }
                if (frame is null) return;
                // Painted again with nothing new, so the finished picture still holds. A page that was
                // lost is looked for with each frame.
                if (latest is not null && going != LongPicture.Progress.Lost && frame.Same(latest)) return;
                var now = Clock.Now;
                var progress = picture.Add(frame, now, Pointer());
                (latest, frames, going) = (frame, frames + 1, progress);
                if (progress != LongPicture.Progress.Still) movedAt = now;
                if (progress == LongPicture.Progress.Followed)
                {
                    followed++;
                    made = null;
                    rest.Change(TimeSpan.FromSeconds(Settled + 0.02), Timeout.InfiniteTimeSpan);
                }
                var took = Clock.Now - started;
                (spent, slowest) = (spent + took, Math.Max(slowest, took));
                if (now - shownAt < Between && progress == shown) return;
                (shownAt, shown) = (now, progress);
                update = Now(progress);
            }
        }
        catch (Exception e)
        {
            Trail.Note($"[scroll] A frame was lost: {e.Message}");
            return;
        }
        Updated?.Invoke(update);
    }

    Update Now(LongPicture.Progress progress) =>
        new(progress, picture.Grown, picture.Place, picture.GrowsUp, picture.Picture(every, finished: false, most));

    /// <summary>Where the pointer is in the frame.</summary>
    Point? Pointer()
    {
        if (!GetCursorPos(out var at)) return null;
        var point = new Point(at.X, at.Y);
        return area.Contains(point) ? new Point(point.X - area.X, point.Y - area.Y) : null;
    }

    double TimeToRest => Settled - (Clock.Now - movedAt);

    /// <summary>The page has stopped: the finished picture is made now, so it is there when Done is pressed.</summary>
    void AtRest()
    {
        Update update;
        lock (gate)
        {
            if (closed) return;
            if (TimeToRest > 0)
            {
                rest.Change(TimeSpan.FromSeconds(TimeToRest + 0.02), Timeout.InfiniteTimeSpan);
                return;
            }
            _ = Make();
            // Resting where it was lost is still lost.
            update = Now(going == LongPicture.Progress.Followed ? LongPicture.Progress.Still : going);
        }
        Updated?.Invoke(update);
    }

    /// <summary>The picture as it is now, made only once. Called with <see cref="gate"/> held.</summary>
    Task<Finished?> Make()
    {
        if (made is { } ready && ready.Frames == frames) return ready.Picture;
        var started = Clock.Now;
        // It has been at rest, which it can only be told by being asked again.
        if (latest is not null && going != LongPicture.Progress.Lost) picture.Add(latest, Clock.Now, Pointer());
        var image = picture.Picture();
        var drawn = Clock.Now - started;
        var packing = Task.Run(() =>
        {
            var from = Clock.Now;
            var png = image.CapturePng();
            Trail.Note($"[scroll] {image.Width}x{image.Height}: put together in {drawn * 1000:0} ms, packed in {(Clock.Now - from) * 1000:0} ms");
            return png is null ? null : new Finished(image, png);
        });
        made = (frames, packing);
        return packing;
    }

    /// <summary>The whole picture, once the page has come to rest.</summary>
    public async Task<Finished?> Finish()
    {
        for (var i = 0; i < 20; i++)
        {
            double wait;
            lock (gate) wait = TimeToRest;
            if (wait <= 0) break;
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(wait, 0.2)));
        }
        return await Task.Run(() =>
        {
            lock (gate)
            {
                if (closed) return Task.FromResult<Finished?>(null);
                return Make();
            }
        });
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            if (frames > 0) Trail.Note($"[scroll] {frames} frames, {followed} followed, {spent / frames * 1000:0.0} ms each, {slowest * 1000:0} ms at most");
            rest.Dispose();
            try
            {
                session?.Dispose();
                pool?.Dispose();
            }
            catch (Exception e)
            {
                Debug.WriteLine($"[scroll] Letting the capture go failed: {e.Message}");
            }
            Direct3D.Release(staging);
            d3d?.Dispose();
            (session, pool, d3d, item, staging) = (null, null, null, null, IntPtr.Zero);
        }
    }
}
