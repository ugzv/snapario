namespace Snapario.Core;

/// <summary>Several things picked from one frozen screen, to be captured together. All rectangles are in the frozen display's local, top-left coordinate space.</summary>
public record struct FrozenPicks
{
    public abstract record Source(uint Id)
    {
        public sealed record Window(uint Id) : Source(Id);
        public sealed record Element(uint Id) : Source(Id);
    }

    public readonly record struct Pick(
        Source? Source, uint Screen, Rect Rect, double? Radius, CaptureFrame? Frame, PickHistory.Choice? Correction);

    /// <summary>Replaced on every change, never edited, so a copy of the picks stays a copy.</summary>
    Pick[] items = [];

    public FrozenPicks() { }

    public readonly IReadOnlyList<Pick> Items => items ?? [];

    public void Toggle(uint screen, Rect rect, double? radius = null, CaptureFrame? frame = null, Source? source = null, PickHistory.Choice? correction = null)
    {
        // CGRect.infinite is the one box that is infinite to CoreGraphics.
        if (rect.IsEmpty || rect == SelectionExtensions.Infinite) return;
        var all = items ?? [];
        var index = Array.FindIndex(all, p => p.Screen == screen && p.Rect == rect);
        items = index >= 0
            ? all.Where((_, i) => i != index).ToArray()
            : [.. all, new Pick(source, screen, rect, radius, frame, correction)];
    }

    public void Undo()
    {
        var all = items ?? [];
        if (all.Length > 0) items = all[..^1];
    }
}
