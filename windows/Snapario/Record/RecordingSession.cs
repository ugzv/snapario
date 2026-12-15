using Snapario.Capture;
using Snapario.Core;

namespace Snapario.Record;

enum RecordingPhase { Ready, Recording, Saving }

/// <summary>A finished recording, with where it was made: the area in desktop pixels, and the window under it.</summary>
sealed record Recording(ShelfRecording File, Rect Area, CapturedWindow? Window);

/// <summary>
/// One recording, from its bar on screen to the saved file. STUB: the recording port replaces this
/// file, keeping this API.
/// </summary>
/// <param name="area">What to record, in desktop pixels.</param>
/// <param name="window">The picked window, when one was picked: it is recorded by itself, wherever it moves.</param>
/// <param name="onEnd">The recording, or null when there is none; and whether the person meant to keep it.</param>
sealed class RecordingSession(Rect area, CapturedWindow? window, IntPtr? windowHandle, Action onChange, Action<Recording?, bool> onEnd)
{
    public RecordingPhase Phase { get; private set; } = RecordingPhase.Ready;
    /// <summary>Puts up the bar and the outline, ready to start.</summary>
    public void Present() { }
    /// <summary>The shortcut or the bar's button: start when ready, stop and save when recording.</summary>
    public void Advance() { }
    public void Cancel() => onEnd(null, false);
    /// <summary>Stops, and saves or drops what was recorded.</summary>
    public Task Finish(bool keeping) => Task.CompletedTask;
    internal (Rect, CapturedWindow?, IntPtr?, Action) Unused => (area, window, windowHandle, onChange);
}
