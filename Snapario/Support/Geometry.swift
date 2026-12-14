import AppKit

// AppKit counts points from the bottom left of the main screen. Window bounds, screen
// captures and the overlay's drawing count from the top left.

extension NSScreen {
    /// The height of the main screen, which global top-left-origin points count down from.
    static var primaryHeight: CGFloat { screens.first?.frame.height ?? 0 }

    /// The screen the pointer is on, which is the one being worked on.
    static var underPointer: NSScreen? {
        let pointer = NSEvent.mouseLocation
        // Unlike `contains`, this counts the very top row, where the menu bar is clicked.
        return screens.first { NSMouseInRect(pointer, $0.frame, false) }
    }

    var displayID: CGDirectDisplayID {
        deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID ?? 0
    }

    // This screen's own points count from its bottom left.

    /// All of it, in its own points.
    var whole: CGRect { CGRect(origin: .zero, size: frame.size) }

    /// Its own points as global ones from the top left.
    func global(_ rect: CGRect) -> CGRect {
        rect.offsetBy(dx: frame.minX, dy: frame.minY).flippedOnMainScreen
    }

    /// Global points from the top left as its own.
    func local(_ rect: CGRect) -> CGRect {
        rect.flippedOnMainScreen.offsetBy(dx: -frame.minX, dy: -frame.minY)
    }
}

extension CGPoint {
    /// The same point counted from the other end of the main screen's height.
    var flippedOnMainScreen: CGPoint { CGPoint(x: x, y: NSScreen.primaryHeight - y) }
}

extension CGRect {
    /// The same rect counted from the other end of the main screen's height. It turns global
    /// top-left-origin points into AppKit's bottom-left-origin ones, and back.
    var flippedOnMainScreen: CGRect {
        CGRect(x: minX, y: NSScreen.primaryHeight - maxY, width: width, height: height)
    }
}
