using Snapario.Core;
using Snapario.Platform;

namespace Snapario.Shelf;

/// <summary>How the shelf adapts to the screen it is on. Sizes are in points.</summary>
sealed class ShelfLayout
{
    /// <summary>
    /// True on a small screen, such as a laptop's own display, where space is short: the
    /// shelf is narrower and its pictures smaller.
    /// </summary>
    public bool Small { get; set; }
    /// <summary>The usable height of the screen the shelf is on.</summary>
    public double ScreenHeight { get; set; } = 900;

    /// <summary>The shelf's glass.</summary>
    public double Width => Small ? 288 : 328;
    /// <summary>The space between the shelf's edge and everything in it.</summary>
    public const double Inset = 8;
    /// <summary>
    /// The tallest a row of pictures may be: tall enough on either size that an ordinary
    /// screenshot fills the row's width.
    /// </summary>
    public double ThumbnailHeight => Small ? 152 : LargestCell.Height;
    /// <summary>The list shows more sets on a taller screen, up to a point.</summary>
    public double ListHeight => Math.Min(Small ? 440 : 640, (ScreenHeight * (Small ? 0.62 : 0.55)).Rounded());
    /// <summary>
    /// No picture is drawn larger than this: a row's full width, which is the shelf less the
    /// space round the list and inside the row, and its tallest height. Previews are made
    /// sharp for it.
    /// </summary>
    public static readonly Size LargestCell = new(296, 176);

    /// <summary>
    /// Leave room for the full shelf on a 1920-wide screen at 125% scale. At 150% use the
    /// compact layout, with room for three pictures and a second line for selection tools.
    /// </summary>
    public const double SmallBelowWidth = 1440;

    public static bool IsSmall(Screen screen) => screen.WorkArea.Width / screen.Scale < SmallBelowWidth;
}
