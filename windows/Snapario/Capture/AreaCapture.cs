using Snapario.Core;

namespace Snapario.Capture;

enum RecordingPhase { Ready, Recording, Saving }

/// <summary>
/// Snapario's own screenshot and recording: the frozen screen to pick on, and the recording bar.
/// STUB: the capture port replaces this file, keeping this API.
/// </summary>
sealed class AreaCapture(ShelfStore store, Shelf.ShelfPanel panel)
{
    /// <summary>Called when a recording moves from one phase to the next.</summary>
    public event Action? RecordingChanged;
    /// <summary>Called when a recording the person meant to keep could not be saved.</summary>
    public event Action? RecordingFailed;
    /// <summary>From the moment the screen freezes until the capture or recording is over.</summary>
    public bool IsBusy => false;
    /// <summary>True once there is a place to capture again.</summary>
    public bool CanRepeat => false;
    /// <summary>The recording being set up or made, if any.</summary>
    public RecordingPhase? Phase => null;

    public void Begin(bool forRecording = false) { }
    public void CaptureScreen() { }
    public void RepeatLast() { }
    /// <summary>A place captured earlier: <paramref name="area"/> in desktop pixels, and its window if one was picked.</summary>
    public void RepeatCapture(Rect area, uint? window, CaptureFrame? frame) { }
    public void ToggleRecording(bool wholeScreen = false) { }
    public void CancelRecording() { }
    /// <summary>Stops and keeps a recording under way, before the app quits.</summary>
    public Task FinishRecording() => Task.CompletedTask;
    internal ShelfStore Store => store;
    internal Shelf.ShelfPanel Panel => panel;
    void Unused() { RecordingChanged?.Invoke(); RecordingFailed?.Invoke(); }
}
