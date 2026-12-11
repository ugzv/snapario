import AppKit
import Observation
import SnaparioCore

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
    /// What a click would take: the thing under the pointer, or in window mode its window.
    var target: Target?
    /// Where an edge being dragged has caught.
    var guides: [SmartSelect.Guide] = []
    /// True while the Mark button is on, or ⌥ is held: what is picked next is marked first.
    var markChosen = false
    var optionHeld = false
    var marksNext: Bool { !recording && (markChosen || optionHeld) }
    /// The pick being marked, once made.
    var marking: Marking?

    struct Marking {
        /// A number's circle, as drawn while marking.
        static let numberRadius: CGFloat = 11

        /// Where the picked picture is.
        var rect: CGRect
        /// A picked window, drawn over whatever else was in front of it.
        var picture: CGImage?
        /// Boxes drawn so far, and spots clicked, which have no size.
        var marks: [Mark] = []
        var draft: CGRect?
        var guides: [SmartSelect.Guide] = []
        /// What a click would put a box round.
        var hover: CGRect?
        /// The mark whose note is being typed.
        var editing: Int?

        /// Where a mark's number sits, as in the finished picture: off a box's corner.
        func numberCentre(of mark: CGRect) -> CGPoint {
            let off = mark.width > 0 ? Self.numberRadius * NoteLayout.numberOffset : 0
            return CGPoint(
                x: max(mark.minX - off, rect.minX + Self.numberRadius),
                y: max(mark.minY - off, rect.minY + Self.numberRadius))
        }
    }

    struct Mark: Equatable {
        var rect: CGRect
        var note = ""
    }

    struct Target: Equatable {
        var rect: CGRect
        /// The window this is, when it is a whole one.
        var window: Window?
        /// True when scrolling goes to something larger or smaller.
        var hasLevels = false
    }

    struct Window: Equatable {
        var id: CGWindowID
        var name: String?
        var pid: pid_t
    }
}
