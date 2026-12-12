import Foundation
import CoreGraphics
import SnaparioCore

/// A picture just taken, with what the shelf wants to know about it. A video's is `Recording`.
struct Capture {
    var image: CGImage
    /// Its pixels to a point.
    var scale: CGFloat
    /// Where on the screens it was taken, in global top-left-origin points.
    var area: CGRect
    /// The window that was picked, if one was: with the area, what it takes to capture the
    /// same place again.
    var windowID: CGWindowID?
    /// The boxes drawn while capturing.
    var marks: [Marker]
    var frame: CaptureFrame?
    var batch: UUID?
    var correction: PickHistory.Choice?
}
