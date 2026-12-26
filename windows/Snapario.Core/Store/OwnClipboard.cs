namespace Snapario.Core;

/// <summary>
/// A capture Snapario puts on the clipboard, set up to tell whether it gets pasted.
///
/// The file and the picture are first copied the ordinary way, so a clipboard history keeps
/// them. Shortly after, they are written again marked as not for history, with the picture
/// held back: an app that pastes it has to ask for it. Some apps also ask with nobody
/// pasting, so a request counts only while Ctrl, or Shift and
/// Insert, is held. A paste from a menu goes unnoticed,
/// which is better than the shelf leaving on a paste that never happened.
/// </summary>
public sealed class OwnClipboard
{
    /// <summary>Long enough for a clipboard history to take the ordinary copy first.</summary>
    internal static TimeSpan ArmDelay { get; set; } = TimeSpan.FromSeconds(1.5);
    /// <summary>
    /// After a request that was no paste, the watch is set again this soon, so a paste right
    /// behind it still counts. Only so often, in case something asks after every write.
    /// </summary>
    internal static TimeSpan RearmDelay { get; set; } = TimeSpan.FromMilliseconds(200);
    const int Rearms = 20;

    readonly IBoard board;
    readonly UiContext ui;
    readonly object gate = new();
    string? file;
    /// <summary>Where the picture itself is read from. A lighter file has the exact one beside it.</summary>
    string? picture;
    Action? onPaste;
    /// <summary>The clipboard's change count after the last write.</summary>
    long written = -1;
    long copied = -1;
    int rearmsLeft;
    CancellationTokenSource? arming;

    internal OwnClipboard(IBoard board, UiContext ui)
    {
        this.board = board;
        this.ui = ui;
    }

    /// <summary>The item whose picture was last put on the clipboard.</summary>
    public Guid? Item { get; private set; }
    public bool ForAgent { get; private set; }

    /// <summary>True while the clipboard still holds what was last put on it here.</summary>
    public bool Holds => board.ChangeCount == Volatile.Read(ref written);

    /// <summary>True until it is pasted, or something else is copied.</summary>
    public bool Waits { get { lock (gate) return onPaste is not null && Holds; } }

    /// <summary>Arming the paste watch rewrites the same picture. Keep the original copy's revision.</summary>
    internal long Revision
    {
        get
        {
            var count = board.ChangeCount;
            return count == Volatile.Read(ref written) ? copied : count;
        }
    }

    /// <summary>
    /// Copies the picture as both a named file and an image, so a paste gives the file where
    /// files are taken and the image elsewhere. The clipboard watcher skips anything that
    /// carries a file. Nothing happens when the picture cannot be read.
    /// </summary>
    public bool Put(string path, Guid item, bool forAgent, Action onPaste, byte[]? png = null, string? picture = null)
    {
        try { png ??= File.ReadAllBytes(picture ?? path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        var change = board.SetPicture(path, png);
        if (change < 0) return false;
        lock (gate)
        {
            Item = item;
            file = path;
            this.picture = picture ?? path;
            ForAgent = forAgent;
            this.onPaste = onPaste;
            rearmsLeft = Rearms;
        }
        copied = change;
        Volatile.Write(ref written, copied);
        Arm(ArmDelay);
        return true;
    }

    /// <summary>Call before quitting: the system then asks for what is on the clipboard, which is no paste.</summary>
    public void StopWatching()
    {
        lock (gate) onPaste = null;
    }

    /// <summary>Writes the same entry again with the picture held back, unless something else was copied meanwhile.</summary>
    void Arm(TimeSpan delay)
    {
        CancellationTokenSource source;
        lock (gate)
        {
            arming?.Cancel();
            source = arming = new CancellationTokenSource();
        }
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(delay, source.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            await ui.Switch();
            string? current;
            lock (gate) current = file;
            if (source.IsCancellationRequested || !Holds || current is null) return;
            Volatile.Write(ref written, board.SetHeldPicture(current, HeldPictureAsked));
        });
    }

    /// <summary>
    /// Someone wants the picture that was held back. Counts the request as a paste, or sets the
    /// watch again. May be called on any thread.
    /// </summary>
    byte[]? HeldPictureAsked()
    {
        string? current;
        Action? paste;
        lock (gate)
        {
            current = picture;
            paste = onPaste;
        }
        if (current is null) return null;
        byte[] png;
        try { png = File.ReadAllBytes(current); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        if (paste is null) return png;
        if (board.PasteKeyHeld)
        {
            lock (gate) onPaste = null;
            // Marking it used can write the clipboard, which must wait until this paste has its data.
            Task.Run(async () =>
            {
                await Task.Yield();
                ui.Post(paste);
            });
        }
        else
        {
            var again = false;
            lock (gate) if (rearmsLeft > 0) { rearmsLeft--; again = true; }
            if (again) Arm(RearmDelay);
        }
        return png;
    }
}
