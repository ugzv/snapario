using System.Diagnostics;
using System.Runtime.InteropServices;
using Snapario.Core;
using Snapario.Platform;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.Storage;
using Windows.Storage.Streams;
using WinRT;

namespace Snapario.Record;

/// <summary>
/// What to ask the system for to record the picked place: a window by itself, or a part of one
/// display. <see cref="Crop"/> is in the item's own pixels, from its top left, and is even in both
/// directions, as the video format wants.
/// </summary>
sealed record CaptureSource(GraphicsCaptureItem Item, RectInt32 Crop, bool WholeItem, double Scale)
{
    /// <summary>Looks the place up anew each time: a window may have moved, a display may have gone.</summary>
    public static CaptureSource? Find(Core.Rect area, IntPtr? window)
    {
        if (window is IntPtr hwnd)
        {
            if (!Native.IsWindow(hwnd) || CaptureInterop.ForWindow(hwnd) is not { } item || item.Size.Width < 2 || item.Size.Height < 2) return null;
            var crop = new RectInt32(0, 0, item.Size.Width / 2 * 2, item.Size.Height / 2 * 2);
            return new CaptureSource(item, crop, WholeItem: true, Screen.Of(hwnd)?.Scale ?? 1);
        }
        var screen = RecordingPlace.ScreenOf(area);
        if (screen is null) return null;
        var inside = area.Intersection(screen.Bounds);
        if (inside.IsEmpty) return null;
        int x = (int)Math.Round(inside.X - screen.Bounds.X), y = (int)Math.Round(inside.Y - screen.Bounds.Y);
        int w = (int)Math.Round(inside.Width) / 2 * 2, h = (int)Math.Round(inside.Height) / 2 * 2;
        if (w < 2 || h < 2 || CaptureInterop.ForMonitor(screen.Handle) is not { } display) return null;
        return new CaptureSource(display, new RectInt32(x, y, w, h), WholeItem: false, screen.Scale);
    }
}

/// <summary>Windows' capture items for a window or a display, which only the Win32 interop interface can make.</summary>
static unsafe class CaptureInterop
{
    static readonly Guid Interop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
    static readonly Guid ItemInterface = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");

    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr className, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string source, int length, out IntPtr text);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr text);

    public static GraphicsCaptureItem? ForWindow(IntPtr window) => Create(window, slot: 3);
    public static GraphicsCaptureItem? ForMonitor(IntPtr monitor) => Create(monitor, slot: 4);

    /// <summary>IGraphicsCaptureItemInterop: CreateForWindow is its first method after IUnknown's, CreateForMonitor its second.</summary>
    static GraphicsCaptureItem? Create(IntPtr handle, int slot)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out var text));
        try
        {
            var iid = Interop;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, ref iid, out var factory));
            try
            {
                var item = ItemInterface;
                IntPtr found;
                var hr = ((delegate* unmanaged<IntPtr, IntPtr, Guid*, IntPtr*, int>)((IntPtr*)*(IntPtr*)factory)[slot])(factory, handle, &item, &found);
                // A window that closed since, or a display that went away.
                if (hr < 0) return null;
                try { return MarshalInspectable<GraphicsCaptureItem>.FromAbi(found); }
                finally { Marshal.Release(found); }
            }
            finally { Marshal.Release(factory); }
        }
        finally { WindowsDeleteString(text); }
    }
}

/// <summary>
/// Writes what a capture item shows into an MP4 file, until told to stop or ended from outside.
///
/// Windows.Graphics.Capture hands over a frame only when the screen changed, but a movie needs
/// steady time. So the frames only update one picture, the latest, and the encoder is fed from
/// that at 30 a second, by the clock: a still screen still makes a movie of the right length.
/// The encoder is Windows' own (MediaTranscoder with a MediaStreamSource): H.264 in MP4, on the
/// graphics card where there is one, with nothing to install on x64 or ARM64.
/// </summary>
sealed class Recorder
{
    /// <summary>A recording left running is stopped after this long.</summary>
    public static readonly int[] Limits = [30, 60, 120, 300];

    public static TimeSpan Limit
    {
        get
        {
            var saved = Setting.Get<int>(Setting.RecordingLimit);
            return TimeSpan.FromSeconds(Limits.Contains(saved) ? saved : 120);
        }
    }

    const int FramesPerSecond = 30;
    static readonly TimeSpan Interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / FramesPerSecond);
    static readonly TimeSpan FirstPictureWait = TimeSpan.FromSeconds(5), PrepareWait = TimeSpan.FromSeconds(15), FinishWait = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Called, from any thread, when the recording ends without <see cref="Stop"/>: a window that
    /// closed, a display that went away, an encoder that failed. What was recorded is still there to be kept.
    /// </summary>
    public Action? OnEnded { get; set; }

    readonly object gate = new();
    readonly CancellationTokenSource stopping = new();
    readonly TaskCompletionSource firstPicture = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Stopwatch clock = new();
    Direct3D? d3d;
    GraphicsCaptureItem? item;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? capture;
    /// <summary>The latest frame, cut to the recorded place. Used with <see cref="gate"/> held.</summary>
    IntPtr latest;
    SizeInt32 poolSize;
    RectInt32 crop;
    bool wholeItem, closed;
    TimeSpan lastStamp = TimeSpan.MinValue;
    IAsyncActionWithProgress<double>? encoding;
    Task? transcoding;
    string? file;

    /// <summary>Starts recording. Throws when it cannot; nothing is left running then, and no file is left.</summary>
    public async Task Start(CaptureSource source, string path)
    {
        file = path;
        try
        {
            if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("This PC cannot capture the screen.");
            d3d = new Direct3D();
            item = source.Item;
            crop = source.Crop;
            wholeItem = source.WholeItem;
            item.Closed += OnItemClosed;
            lock (gate) latest = d3d.CreateTexture(crop.Width, crop.Height);

            poolSize = item.Size;
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(d3d.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, poolSize);
            pool.FrameArrived += OnFrame;
            capture = pool.CreateCaptureSession(item);
            capture.IsCursorCaptureEnabled = Setting.On(Setting.ShowCursor);
            await HideBorder(capture);
            capture.StartCapture();

            // The encoder starts once there is something to show it.
            if (await Task.WhenAny(firstPicture.Task, Task.Delay(FirstPictureWait)) != firstPicture.Task)
                throw new TimeoutException("Nothing came from the screen.");

            var output = OutputSize(source);
            var stream = await OpenFile(path);
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            // There is no sound.
            profile.Audio = null;
            profile.Video.Width = (uint)output.Width;
            profile.Video.Height = (uint)output.Height;
            profile.Video.FrameRate.Numerator = FramesPerSecond;
            profile.Video.FrameRate.Denominator = 1;
            // Enough for text to stay sharp: about a tenth of a bit for each pixel of each frame.
            profile.Video.Bitrate = (uint)Math.Clamp(output.Width * output.Height * FramesPerSecond * 0.1, 2_000_000, 40_000_000);

            var properties = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)crop.Width, (uint)crop.Height);
            properties.FrameRate.Numerator = FramesPerSecond;
            properties.FrameRate.Denominator = 1;
            var movie = new MediaStreamSource(new VideoStreamDescriptor(properties)) { BufferTime = TimeSpan.Zero };
            movie.Starting += (_, args) =>
            {
                args.Request.SetActualStartPosition(TimeSpan.Zero);
                clock.Restart();
            };
            movie.SampleRequested += OnSampleRequested;

            PrepareTranscodeResult prepared;
            try
            {
                var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
                var preparing = transcoder.PrepareMediaStreamSourceTranscodeAsync(movie, stream, profile).AsTask();
                if (await Task.WhenAny(preparing, Task.Delay(PrepareWait)) != preparing) throw new TimeoutException("The video encoder did not answer.");
                prepared = await preparing;
                if (!prepared.CanTranscode) throw new NotSupportedException($"The video encoder cannot be used: {prepared.FailureReason}.");
            }
            catch
            {
                stream.Dispose();
                throw;
            }
            transcoding = Transcode(prepared, stream);
            _ = transcoding.ContinueWith(_ =>
            {
                // An encoder that stops by itself has failed: the session takes it from here.
                if (!stopping.IsCancellationRequested) OnEnded?.Invoke();
            }, TaskScheduler.Default);
        }
        catch
        {
            await Release();
            DeleteFile(path);
            file = null;
            throw;
        }
    }

    /// <summary>
    /// Stops, if it has not stopped already, and returns the file once it is whole. Nil when
    /// nothing usable was recorded: the file is deleted then.
    /// </summary>
    public async Task<string?> Stop()
    {
        var path = file;
        if (path is null) return null;
        file = null;
        stopping.Cancel();
        StopCapture();
        var whole = false;
        if (transcoding is { } running)
        {
            // The end of the pictures is what finishes the file: its index is written then.
            if (await Task.WhenAny(running, Task.Delay(FinishWait)) == running) whole = running.IsCompletedSuccessfully;
            else
            {
                Trail.Note("[record] The encoder did not finish.");
                try { encoding?.Cancel(); } catch (Exception) { }
            }
            if (!whole && running.Exception is { } error) Trail.Note($"[record] {error.GetBaseException().Message}");
        }
        await Release();
        if (whole)
        {
            if (!await Task.Run(() => QuickStart.Apply(path))) Trail.Note("[record] The index stays at the end of the file.");
            return path;
        }
        DeleteFile(path);
        return null;
    }

    async Task Transcode(PrepareTranscodeResult prepared, IRandomAccessStream stream)
    {
        try
        {
            encoding = prepared.TranscodeAsync();
            await encoding;
        }
        finally
        {
            // Closing it is what lets other programs open the file.
            stream.Dispose();
        }
    }

    /// <summary>The recorded picture's size: the place's own pixels when they fit, otherwise what <see cref="RecordingSize"/> allows.</summary>
    Core.Size OutputSize(CaptureSource source)
    {
        var place = new Core.Size(crop.Width, crop.Height);
        var own = RecordingSize.Pixels(place, 1);
        if (own == place) return place;
        var points = RecordingSize.Pixels(new Core.Size(place.Width / source.Scale, place.Height / source.Scale), source.Scale);
        if (points.Width < 2 || points.Height < 2) throw new InvalidOperationException("The place to record is too small.");
        return points;
    }

    static async Task<IRandomAccessStream> OpenFile(string path)
    {
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
        var created = await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
        return await created.OpenAsync(FileAccessMode.ReadWrite);
    }

    static volatile bool mayHideBorder;

    /// <summary>Windows 11 can leave out the yellow line round what is captured. Where it cannot, the line stays, and this says false.</summary>
    internal static async Task<bool> HideBorder(GraphicsCaptureSession session)
    {
        try
        {
            if (!ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired")) return false;
            // Asking takes a while, and a yes holds as long as the app runs.
            mayHideBorder = mayHideBorder || await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless) == AppCapabilityAccessStatus.Allowed;
            if (mayHideBorder) session.IsBorderRequired = false;
            return mayHideBorder;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[record] The capture border stays: {e.Message}");
            return false;
        }
    }

    // Capture, on the frame pool's thread

    void OnFrame(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null) return;
            var size = frame.ContentSize;
            var resized = size.Width != poolSize.Width || size.Height != poolSize.Height;
            lock (gate)
            {
                if (closed || d3d is null) return;
                int left = wholeItem ? 0 : crop.X, top = wholeItem ? 0 : crop.Y;
                int right = Math.Min(left + crop.Width, Math.Min(size.Width, poolSize.Width)), bottom = Math.Min(top + crop.Height, Math.Min(size.Height, poolSize.Height));
                // What the smaller window no longer covers must not stay in the picture.
                if (resized) lock (d3d.Gate) d3d.Clear(latest);
                if (right > left && bottom > top)
                {
                    var texture = d3d.TextureOf(frame.Surface);
                    try
                    {
                        lock (d3d.Gate) d3d.Copy(latest, texture, left, top, right, bottom);
                    }
                    finally { Direct3D.Release(texture); }
                    firstPicture.TrySetResult();
                }
            }
            // The display or the window changed size: the pool must be made for the new one.
            if (resized)
            {
                poolSize = size;
                lock (gate)
                {
                    if (!closed && d3d is not null) sender.Recreate(d3d.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, size);
                }
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[record] A frame was lost: {e.Message}");
        }
    }

    void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        if (!stopping.IsCancellationRequested) OnEnded?.Invoke();
    }

    // Encoding, on the encoder's threads

    async void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var deferral = args.Request.GetDeferral();
        try
        {
            args.Request.Sample = await NextSample();
        }
        catch (Exception e)
        {
            // No sample is the end of the movie.
            Debug.WriteLine($"[record] No more pictures: {e.Message}");
            args.Request.Sample = null;
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>The latest picture at the next tick of the clock, or null once recording has stopped.</summary>
    async Task<MediaStreamSample?> NextSample()
    {
        TimeSpan due;
        lock (gate)
        {
            if (stopping.IsCancellationRequested && lastStamp != TimeSpan.MinValue) return null;
            due = lastStamp == TimeSpan.MinValue ? TimeSpan.Zero : lastStamp + Interval;
        }
        var wait = due - clock.Elapsed;
        if (wait > TimeSpan.Zero)
        {
            try { await Task.Delay(wait, stopping.Token); }
            catch (OperationCanceledException) { return null; }
        }
        IntPtr picture;
        TimeSpan stamp;
        lock (gate)
        {
            // Stop can arrive before a cold encoder asks for its first frame. We already
            // have a picture. Deliver it at time zero before signalling end of stream.
            if (closed || d3d is null || (stopping.IsCancellationRequested && lastStamp != TimeSpan.MinValue)) return null;
            stamp = lastStamp == TimeSpan.MinValue ? TimeSpan.Zero : clock.Elapsed;
            if (lastStamp != TimeSpan.MinValue && stamp <= lastStamp) stamp = lastStamp + TimeSpan.FromMilliseconds(1);
            lastStamp = stamp;
            // A copy of its own: the encoder may hold it while the next frame is cut into the latest.
            lock (d3d.Gate) picture = d3d.Duplicate(latest, crop.Width, crop.Height);
        }
        try
        {
            var surface = Direct3D.SurfaceOf(picture);
            var sample = MediaStreamSample.CreateFromDirect3D11Surface(surface, stamp);
            sample.Duration = Interval;
            sample.Processed += (_, _) =>
            {
                try { (surface as IDisposable)?.Dispose(); }
                catch (Exception) { }
            };
            return sample;
        }
        finally
        {
            // The surface holds its own reference.
            Direct3D.Release(picture);
        }
    }

    // Letting go

    void StopCapture()
    {
        try
        {
            if (pool is not null) pool.FrameArrived -= OnFrame;
            if (item is not null) item.Closed -= OnItemClosed;
            capture?.Dispose();
            pool?.Dispose();
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[record] The capture did not close cleanly: {e.Message}");
        }
        capture = null;
        pool = null;
    }

    async Task Release()
    {
        stopping.Cancel();
        StopCapture();
        // A frame being cut right now finishes first.
        await Task.Yield();
        lock (gate)
        {
            if (closed) return;
            closed = true;
            Direct3D.Release(latest);
            latest = IntPtr.Zero;
        }
        d3d?.Dispose();
        d3d = null;
        item = null;
    }

    static void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
