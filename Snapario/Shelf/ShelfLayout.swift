import AppKit
import Observation

/// How the shelf adapts to the screen it is on.
@Observable final class ShelfLayout {
    /// True on a small screen, such as a MacBook's own display, where space is short: the
    /// shelf is narrower, its pictures smaller, and it keeps to the screen's edge.
    var small = false
    /// The usable height of the screen the shelf is on.
    var screenHeight: CGFloat = 900

    /// The shelf's glass.
    var width: CGFloat { small ? 236 : 328 }
    /// The space between the shelf's edge and everything in it.
    static let inset: CGFloat = 8
    /// The tallest a row of pictures may be.
    /// Tall enough on either size that an ordinary screenshot fills the row's width.
    var thumbnailHeight: CGFloat { small ? 128 : Self.largestCell.height }
    /// The list shows more sets on a taller screen, up to a point.
    var listHeight: CGFloat { min(small ? 440 : 640, (screenHeight * 0.55).rounded()) }
    /// No picture is drawn larger than this: a row's full width, which is the shelf less the
    /// space round the list and inside the row, and its tallest height. Previews are made
    /// sharp for it.
    static let largestCell = CGSize(width: 296, height: 176)

    /// Screens narrower than this, in points, count as small. A 16-inch MacBook at its
    /// default scaling is 1728 wide; external monitors start around 1920.
    static let smallBelowWidth: CGFloat = 1800

    static func isSmall(_ screen: NSScreen) -> Bool {
        #if DEBUG
        // SNAPARIO_SMALL=1 treats every screen as small, for checks without a MacBook display.
        if ProcessInfo.processInfo.environment["SNAPARIO_SMALL"] != nil { return true }
        #endif
        return screen.visibleFrame.width < smallBelowWidth
    }
}
