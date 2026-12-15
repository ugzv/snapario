using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>What the shelf's own buttons ask the app to do.</summary>
sealed record ShelfActions(Action Capture, Action Record, Action More);

/// <summary>The floating shelf. STUB: the shelf port replaces this file, keeping this API.</summary>
sealed class ShelfPanel(ShelfStore store, ShelfActions actions)
{
    public bool IsShown { get; private set; }
    /// <summary>True when the person opened it, rather than a new item.</summary>
    public bool OpenedByHand { get; private set; }
    /// <summary>Where on the desktop, in pixels, the capture that just arrived was taken: the shelf opens beside it, not on top.</summary>
    public Core.Rect? JustCaptured { get; set; }
    /// <summary>Called when the shelf goes away.</summary>
    public event Action? Hidden;

    public void Show(bool byHand = false) { IsShown = true; OpenedByHand = byHand; }
    public void Hide() { IsShown = false; Hidden?.Invoke(); }
    public void Toggle() { if (IsShown) Hide(); else Show(byHand: true); }
    /// <summary>A large look at one item, as Space does on the shelf.</summary>
    public void Preview(ShelfItem item) { }
    /// <summary>The pointer is on it, or it scrolls: the wait before it leaves starts over.</summary>
    public event Action? PointedAt;
    internal ShelfStore Store => store;
    internal ShelfActions Actions => actions;
    void Unused() => PointedAt?.Invoke();
}
