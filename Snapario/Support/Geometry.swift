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

    /// The box with these two points as opposite corners.
    init(from start: CGPoint, to end: CGPoint) {
        self.init(x: min(start.x, end.x), y: min(start.y, end.y), width: abs(end.x - start.x), height: abs(end.y - start.y))
    }
}
