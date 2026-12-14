import AppKit
import Observation
import SnaparioCore

/// What the selection overlay on one screen should show. The input view writes it; the
/// overlay only draws. All rects and points are in the screen's points, origin at its top left.
@Observable
final class SelectionState {
    var batch = Batch()
    var display: UInt32 = 0

    @Observable final class Batch {
        var picks = FrozenPicks()
        var collecting = false
    }

    /// The area dragged out so far: where the hand is, or the clean fit it has caught on.
    private(set) var area: CGRect?
    private(set) var fit: Fit?
    private(set) var glide = Glide()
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
    /// What the target is, and whether scrolling goes to something larger or smaller. Apart
    /// from the target, as these can change while the target stays.
    var thing = Thing.card
    var hasLevels = false
    /// A possible end for the drag, separate from the area that will be saved.
    var suggestion: CGPoint?
    /// Where the choices along the edge of the screen are, when they show.
    var bar: CGRect?
    /// True while the Mark button is on, or ⌥ is held: what is picked next is marked first.
    var markChosen = false
    var optionHeld = false
    var marksNext: Bool { !recording && (markChosen || optionHeld) }
    /// The pick being marked, once made.
    var marking: Marking?

    /// A drag that has caught: what it holds with the same room all round, and the outline.
    struct Fit: Equatable {
        var held: CGRect
        var cornerRadius: CGFloat = 0
    }

    /// The way from where the frame was to where it is. A new turn starts each glide.
    struct Glide {
        var origin = CGPoint.zero
        var size = CGSize.zero
        var turn = 0
    }

    /// Shows the frame at `rect`. It is under the hand at every move, and glides only to a fit
    /// and back.
    func drag(to rect: CGRect?, fit: Fit? = nil, gliding: Bool = false) {
        if gliding, let area, let rect, area != rect {
            glide = Glide(origin: CGPoint(x: area.minX - rect.minX, y: area.minY - rect.minY),
                          size: CGSize(width: area.width - rect.width, height: area.height - rect.height), turn: glide.turn + 1)
        }
        area = rect
        self.fit = fit
        if rect == nil || fit != nil { suggestion = nil }
    }

    struct Marking {
        /// A number's circle, as drawn while marking.
        static let numberRadius: CGFloat = 11

        /// Where the picked picture is.
        var rect: CGRect
        /// A picked window, drawn over whatever else was in front of it.
        var picture: CGImage?
        /// Boxes drawn so far, and spots clicked, which have no size.
        var marks: [Mark] = []
        var style: Marker.Style = .outline
        var draft: CGRect?
        /// What a click would put a box round.
        var hover: Mark?
        var stepped = false
        /// The mark whose note is being typed.
        var editing: Int?

        /// Which side of its number a note goes, and how high: right of it, or left near the
        /// picture's right edge, and raised so it never lies across its own box.
        func notePlace(of mark: CGRect, height: CGFloat) -> (right: Bool, centre: CGPoint) {
            let number = numberCentre(of: mark)
            let right = number.x < rect.minX + rect.width * 0.62
            let clear = mark.minY - 5 - height / 2
            return (right, CGPoint(
                x: number.x + (right ? 18 : -18),
                y: mark.width > 0 && clear - height / 2 > 0 ? min(number.y, clear) : number.y))
        }

        /// Where a mark's number sits, as in the finished picture: off a box's corner.
        func numberCentre(of mark: CGRect) -> CGPoint {
            let off = mark.width > 0 ? Self.numberRadius * NoteSpot.numberOffset : 0
            return CGPoint(
                x: max(mark.minX - off, rect.minX + Self.numberRadius),
                y: max(mark.minY - off, rect.minY + Self.numberRadius))
        }
    }

    struct Mark: Equatable {
        var rect: CGRect
        var cornerRadius: CGFloat?
        var note = ""
        var style: Marker.Style = .outline
    }

    struct Target: Equatable {
        var rect: CGRect
        var cornerRadius: CGFloat?
        /// The window this is, when it is a whole one.
        var window: Window?
        var source: FrozenPicks.Source?
        var sourceRect: CGRect?
        var frame: CaptureFrame?
        var correction: PickHistory.Choice?
        var learned = false
        var stepped = false
        /// The corner its outline is drawn with.
        var outlineRadius: CGFloat { cornerRadius ?? (window == nil ? 7 : 12) }
    }

    struct Window: Equatable {
        var id: CGWindowID
        var name: String?
        var pid: pid_t
    }
}
