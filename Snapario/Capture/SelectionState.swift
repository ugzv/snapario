import AppKit
import Observation

/// What the selection overlay on one screen should show. The input view writes it; the
/// overlay only draws. All rects and points are in the screen's points, origin at its top left.
@Observable
final class SelectionState {
    /// The area dragged out so far.
    var area: CGRect?
    /// Where the pointer is, when it is on this screen.
    var pointer: CGPoint?
    /// True when what is picked will be recorded, not captured.
    var recording = false
    /// True while the pointer is on the bar, where nothing is being picked.
    var overBar = false
    /// True while Space is held: the window under the pointer is the selection.
    var windowMode = false
    /// The window under the pointer in window mode.
    var window: Target?
    /// True while the Mark button is on, or ⌥ is held: what is picked next is marked first.
    var markChosen = false
    var optionHeld = false
    var marksNext: Bool { !recording && (markChosen || optionHeld) }
    /// The pick being marked, once made.
    var marking: Marking?

    struct Marking {
        /// Where the picked picture is.
        var rect: CGRect
        /// A picked window, drawn over whatever else was in front of it.
        var picture: CGImage?
        /// Boxes drawn so far, and spots clicked, which have no size.
        var marks: [CGRect] = []
        var draft: CGRect?
    }

    struct Target: Equatable {
        var id: CGWindowID
        var rect: CGRect
        var name: String?
        var pid: pid_t
    }
}
