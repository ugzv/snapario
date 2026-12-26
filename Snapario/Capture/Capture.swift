import AppKit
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
    /// The window it was picked in, when the pick says: for a menu, not the window under it.
    var source: WindowProbe.AppWindow?
    /// What was marked while capturing, and whether with numbers.
    var marks: [Marker] = []
    var numbering: Numbering?
    /// What was hidden while capturing.
    var hidden: [HiddenArea] = []
    var frame: CaptureFrame?
    var batch: UUID?
    var correction: PickHistory.Choice?
    /// How the selection it came from was let go, if it came from one.
    var release: Release?
    /// The same place with nothing cut away, for a longer picture to start from.
    var ground: CGImage?
    /// A longer picture of a screenshot already on the shelf, which it takes the place of.
    var longer: Longer?
    /// That selection, which stays on screen until the picture has lifted off it.
    var selection: SelectionPanel?
}

extension Capture {
    struct Longer {
        var png: Data
        var replaces: UUID?
        /// The small picture that was shown while it grew, and where, in global top-left-origin points.
        var small: CGImage
        var place: CGRect
    }

    init(_ shot: Shot, area: CGRect, windowID: CGWindowID? = nil, source: WindowProbe.AppWindow? = nil, frame: CaptureFrame? = nil) {
        self.init(image: shot.image, scale: shot.scale, area: area, windowID: windowID, source: source, frame: frame)
    }
}

extension CGImage {
    /// As a file. A point size below the pixel size marks it as Retina, so it opens at true size.
    nonisolated func png(scale: CGFloat) -> Data? {
        let bitmap = NSBitmapImageRep(cgImage: self)
        bitmap.size = NSSize(width: CGFloat(width) / scale, height: CGFloat(height) / scale)
        return bitmap.representation(using: .png, properties: [:])
    }
}
