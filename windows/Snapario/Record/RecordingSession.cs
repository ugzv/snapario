using Snapario.Capture;
using Snapario.Core;
using Snapario.Services;

namespace Snapario.Record;

enum RecordingPhase { Ready, Recording, Saving }

/// <summary>A finished recording, with where it was made: the area in desktop pixels, and the window under it.</summary>
sealed record Recording(ShelfRecording File, Rect Area, CapturedWindow? Window);

/// <summary>
/// One recording, from the moment its place is picked until its file is handed over: ready with
/// a Start button, then recording with the time and Stop, then saving.
/// </summary>
/// <param name="area">What to record, in desktop pixels.</param>
/// <param name="window">The picked window, when one was picked: it is recorded by itself, wherever it moves.</param>
/// <param name="onEnd">The recording, or null when there is none; and whether the person meant to keep it.
/// It is called once, and false for "kept" means the person threw it away or never started. A kept recording that is null could not be saved.</param>
sealed class RecordingSession(Rect area, CapturedWindow? window, IntPtr? windowHandle, Action onChange, Action<Recording?, bool> onEnd)
{
    public RecordingPhase Phase { get; private set; } = RecordingPhase.Ready;
    /// <summary>The picked place, in desktop pixels.</summary>
    public Rect Area => area;
    /// <summary>When recording began, while it is under way.</summary>
    public DateTimeOffset? Since { get; private set; }
    /// <summary>How long it ran, once it is over.</summary>
    public TimeSpan Recorded { get; private set; }
    /// <summary>True from the press of Start until recording runs or fails.</summary>
    public bool Starting { get; private set; }

    readonly Recorder recorder = new();
    RecordingOutline? outline;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? limit;
    bool ended;

    /// <summary>Outlines the place and puts the bar beside it, ready to start.</summary>
    public void Present(IntPtr keyboard)
    {
        outline = new RecordingOutline(area);
        RecordingBar.Present(area, this, keyboard);
        onChange();
    }

    /// <summary>The one key and button that carries on: starts when ready, stops when recording.</summary>
    public void Advance()
    {
        switch (Phase)
        {
            case RecordingPhase.Ready: Start(); break;
            case RecordingPhase.Recording: Stop(); break;
        }
    }

    public void Start()
    {
        if (Phase != RecordingPhase.Ready || Starting || ended) return;
        Starting = true;
        recorder.OnEnded = () => Queue.TryEnqueue(Stop);
        RecordingBar.Refresh(this);
        _ = StartAsync();
    }

    static Microsoft.UI.Dispatching.DispatcherQueue Queue => App.Current!.Queue;

    async Task StartAsync()
    {
        try
        {
            if (CaptureSource.Find(area, windowHandle) is not { } source)
            {
                Fail("Could not find what to record");
                return;
            }
            var file = App.Current!.Store.Disk.NewRecording(DateTimeOffset.Now);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await recorder.Start(source, file);
        }
        catch (Exception e)
        {
            Fail($"Could not start recording: {e.Message}");
            return;
        }
        finally
        {
            Starting = false;
        }
        Since = DateTimeOffset.Now;
        outline?.Draw(dashed: false);
        Set(RecordingPhase.Recording);
        limit = Queue.CreateTimer();
        limit.Interval = Recorder.Limit;
        limit.IsRepeating = false;
        limit.Tick += (_, _) => Stop();
        limit.Start();
    }

    public void Stop()
    {
        if (Phase != RecordingPhase.Recording) return;
        _ = Finish(keeping: true);
    }

    /// <summary>Leaves without recording, or throws away what is being recorded.</summary>
    public void Cancel()
    {
        switch (Phase)
        {
            case RecordingPhase.Ready when !Starting: Close(null, kept: false); break;
            case RecordingPhase.Recording: _ = Finish(keeping: false); break;
        }
    }

    Task finishing = Task.CompletedTask;

    /// <summary>Stops and keeps the recording, or drops it, returning once it is handed over. One
    /// that is being saved already goes on as it was, and is waited for.</summary>
    public Task Finish(bool keeping)
    {
        if (Phase == RecordingPhase.Recording) finishing = Save(keeping);
        return finishing;
    }

    async Task Save(bool keeping)
    {
        limit?.Stop();
        limit = null;
        Recorded = DateTimeOffset.Now - (Since ?? DateTimeOffset.Now);
        // Nothing is saved when it is thrown away, so the bar does not say so.
        if (!keeping) TakeDown();
        Set(RecordingPhase.Saving);
        try
        {
            var file = await recorder.Stop();
            if (!keeping)
            {
                // To the Recycle Bin, in case the button was pressed by mistake.
                if (file is not null) new RecycleBin().MoveToTrash(file);
                Close(null, kept: false);
                return;
            }
            if (file is null || await Measure(file) is not { } found)
            {
                Close(null, kept: true);
                return;
            }
            var found_window = window is null ? null : new ShelfWindow(window.AppName, window.AppId, window.Title);
            Close(new Recording(new ShelfRecording(file, found.Size, found.Seconds, found_window), area, window), kept: true);
        }
        catch (Exception e)
        {
            // Whatever went wrong, the bar must go and the shortcut must work again.
            Trail.Note($"[record] Saving failed: {e.Message}");
            Close(null, kept: keeping);
        }
    }

    /// <summary>
    /// How long a movie file runs and how large its picture is. Null when it cannot be read, such
    /// as one that was never finished. The file may take a moment to be readable once written.
    /// </summary>
    static async Task<(Size Size, double Seconds)?> Measure(string file)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (await new RecordingFiles().Measure(file) is { } found) return found;
            await Task.Delay(200);
        }
        Trail.Note("[record] The recording's file was never completed");
        return null;
    }

    void Set(RecordingPhase phase)
    {
        Phase = phase;
        RecordingBar.Refresh(this);
        onChange();
    }

    void Fail(string reason)
    {
        Trail.Note($"[record] {reason}");
        Close(null, kept: true);
    }

    void Close(Recording? recording, bool kept)
    {
        if (ended) return;
        ended = true;
        limit?.Stop();
        TakeDown();
        onEnd(recording, kept);
    }

    /// <summary>Takes the bar and the outline off the screen.</summary>
    void TakeDown()
    {
        RecordingBar.Dismiss(this);
        outline?.Dispose();
        outline = null;
    }
}
