using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>How a selection was let go. STUB: the shelf port replaces this file, keeping this API.</summary>
/// <param name="Hand">Where the hand was, in desktop pixels.</param>
/// <param name="Things">What was found in it: lines of writing, buttons, pictures, in desktop pixels.</param>
sealed record Release(Point Hand, IReadOnlyList<Rect>? Things = null, double Corner = 0);

/// <summary>A captured picture flying from where it was taken into its cell on the shelf. STUB: the shelf port replaces this file, keeping this API.</summary>
sealed class CaptureFlight
{
    /// <summary>Lifts the picture off <paramref name="area"/> (desktop pixels). Null when flights are off or the shelf won't open for it.</summary>
    public static CaptureFlight? Lift(PixelImage image, double scale, Rect area, Release? from = null) => null;

    /// <summary>Flies it to the item's cell once the item is on the shelf; with no item it fades where it is.</summary>
    public void Land(Guid? id, ShelfStore store, ShelfPanel panel) { }
}
