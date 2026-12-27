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
    /// What is picked next is marked first: with the Mark button on, by the setting, or while
    /// ⌥ is held. With the setting on, ⌥ takes one straight away instead.
    var markChosen = false
    var markFirst = false
    var optionHeld = false
    /// ⌥ takes the whole window with the thing in it marked, where it does not skip marking.
    var pointsNext: Bool { optionHeld && marksNext && !batch.collecting && !vanishNext }
    var marksNext: Bool { !recording && !scrollChosen && (markChosen || markFirst != optionHeld) }
    /// The Scroll button is on: what is picked next is followed while its page is scrolled.
    private(set) var scrollChosen = false
    /// It was turned on with nothing pointed at, so it is about whole pages. Otherwise it goes on
    /// from what is pointed at.
    private(set) var scrollsWhole = false

    /// What to do next, after a button that is about what is clicked next and not what was lit
    /// before. Not for the setting or for ⌥, which are there all the time.
    var steps: [Step] {
        if recording || batch.collecting || marking != nil { return [] }
        if vanishNext { return [Step("Click what should vanish", "or drag around it")] }
        if scrollChosen { return Step.scrolling(itself: AutoScroll.isReady) }
        return markChosen ? [Step("Click what you want to mark", "or drag over an area")] : []
    }

    struct Step: Hashable {
        let what: String
        let more: String

        init(_ what: String, _ more: String) { (self.what, self.more) = (what, more) }

        /// From the pick to the finished picture.
        static func scrolling(itself: Bool) -> [Step] {
            [Step("Click the page", "or drag over part of it"),
             itself ? Step("Snapario scrolls it", "keep the pointer on the page") : Step("Scroll down", "not too fast"),
             itself ? Step("Saved at the end", "↩ stops sooner") : Step("Press ↩", "when it has it all")]
        }
    }

    func toggleMarking() {
        let on = !scrollChosen && !vanishNext && (markChosen || markFirst)
        (markChosen, markFirst, scrollChosen, vanishNext) = (!on, false, false, false)
    }

    func setScrolling(_ on: Bool, whole: Bool = true) {
        (scrollChosen, scrollsWhole) = (on, whole)
        if on { (markChosen, vanishNext) = (false, false) }
    }

    /// The Vanish button is on: what is clicked next goes from the screen, instead of being taken.
    var vanishNext = false
    var vanishing = Vanishing()

    /// What was made to vanish from the frozen screen, for `SelectionVanish`. All in shares of it.
    struct Vanishing {
        var hidden: [HiddenArea] = []
        /// The screen without them, and which they were.
        var covered: (picture: CGImage, areas: [HiddenArea])?
        /// Where the hand was, and what was found there.
        var hand: CGPoint?
        var went: HideAim.Thing?
        /// The thing in a photo a click would take, with the button on.
        var aim: HideAim.Thing?
    }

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
        /// The size words have in the finished picture, in points here. Everything drawn while
        /// marking is measured from it, so what is seen is what the picture gets.
        var font: CGFloat {
            let pixels = CGSize(width: rect.width * scale, height: rect.height * scale)
            return NoteLayout.fontSize(width: pixels.width, scale: Annotator.finishedScale(capture: pixels)) / scale
        }
        /// A number's circle.
        var radius: CGFloat { font * 0.95 }
        /// Room left between a note and the picture's edge.
        private var margin: CGFloat { font * 0.4 }
        /// The room a note of a few words takes, before there are any.
        var fewWords: CGSize { CGSize(width: font * 8, height: bubble("").height) }

        /// Where the picked picture is.
        var rect: CGRect
        /// How many pixels a point is.
        var scale: CGFloat = 2
        /// A picked window, drawn over whatever else was in front of it.
        var picture: CGImage?
        var marks: [Mark] = []
        /// The shape the next mark gets.
        var style = Marker.Style.arrow
        /// Whether marks carry numbers, here and in the finished picture.
        var numbers = false
        /// The colour the next mark gets, or nil for `clearest`.
        var color: Int?
        /// The colour that stands out from this picture, as the finished one will have it.
        var clearest = Annotator.markerColor
        /// Whether the colours to choose from are out.
        var choosingColor = false
        /// Hiding, instead of marking.
        var hiding = false
        /// Whether what is hidden next is erased.
        var erases = Setting.erases
        /// What is hidden, in shares of the picture.
        var hidden: [HiddenArea] = []
        /// The picture with those parts hidden, and which they were.
        var covered: (picture: CGImage, areas: [HiddenArea])?
        /// The picture as it was taken, to show what is hidden going from it.
        var source: CGImage?
        /// Where the hand was when something was hidden last, in shares of the picture.
        var hand: CGPoint?
        /// What was found there. Nil for a box drawn by hand.
        var went: HideAim.Thing?
        /// What a click or the drag under way would hide.
        var hides: HideAim.Thing?
        /// What the drag under way would leave.
        var draft: Mark?
        /// What a click would leave, once the hand has stopped.
        var hover: Mark?
        /// The mark whose note is being typed.
        var editing: Int?

        /// Whether nothing was done to the picture yet.
        var isBare: Bool { marks.isEmpty && hidden.isEmpty }

        /// The tool in force. A box and a highlight are both a mark.
        var tool: MarkupModel.Tool {
            if hiding { return .hide }
            return switch shape {
            case .arrow: .arrow
            case .pencil: .pencil
            case .outline, .highlight: .mark
            }
        }

        /// The shape in force: the open mark's, or else the next one's.
        var shape: Marker.Style { editing.map { marks[$0].style } ?? style }

        /// The bubble round these words.
        func bubble(_ note: String) -> CGSize {
            NoteField.size(for: note, font: font, widest: NoteLayout.widest(width: rect.width, fontSize: font))
        }

        func color(of mark: Mark) -> NSColor { mark.color.map(NoteLayout.color) ?? clearest }
        /// The colour in force: the open mark's, or else the next one's.
        var ink: Int? { editing.map { marks[$0].color } ?? color }

        func spot(of mark: Mark) -> NoteSpot {
            NoteSpot(mark.marker(on: rect), in: rect.size, radius: radius, numbered: numbers)
        }

        /// How to point at things on this picture, clear of what is in it and of every mark but
        /// the one at `index`.
        func plan(over content: [CGRect], without index: Int? = nil) -> ArrowPlan {
            let others = marks.indices.filter { $0 != index }.map { marks[$0] }
            return ArrowPlan(
                size: rect.size, unit: radius, content: content, markers: others.map { $0.marker(on: rect) },
                notes: others.filter { !$0.note.isEmpty }.map { place(of: bubble($0.note), on: $0).offsetBy(dx: -rect.minX, dy: -rect.minY) },
                numbered: numbers)
        }

        func side(of mark: Mark, for note: CGSize) -> Marker.Side {
            mark.side ?? spot(of: mark).side(for: note, margin: margin)
        }

        /// Whether a note there stays off its own mark.
        func fits(_ note: CGSize, on side: Marker.Side, of mark: Mark) -> Bool { spot(of: mark).fits(note, on: side, margin: margin) }

        /// Where a mark's note goes, in the overlay's points.
        func place(of note: CGSize, on mark: Mark) -> CGRect {
            spot(of: mark).place(note, on: side(of: mark, for: note), margin: margin).offsetBy(dx: rect.minX, dy: rect.minY)
        }
    }

    /// One mark, which can take any shape and go back to the one it had.
    struct Mark: Equatable {
        /// The thing it is about, or the box drawn, in the overlay's points.
        var rect: CGRect
        var cornerRadius: CGFloat?
        /// Where it was clicked, so a second click there is about this mark.
        var spot: CGPoint?
        /// The arrow as it was drawn or planned. Nil until the mark is one.
        var arrow: Marker?
        /// The line as it was drawn by hand, in the overlay's points. Nil until the mark has one.
        var stroke: [CGPoint]?
        /// Nil for the colour that stands out from the picture.
        var color: Int?
        var style = Marker.Style.arrow
        var note = ""
        /// The side its note was opened on, so it does not jump while it is typed.
        var side: Marker.Side?

        /// The mark as it is saved with a picture that lies at `picture`.
        func marker(on picture: CGRect) -> Marker {
            var marker: Marker
            if style == .arrow, let arrow {
                marker = arrow
            } else if style == .pencil, let stroke {
                marker = Marker(stroke: stroke, on: picture)
            } else {
                marker = Marker(rect, on: picture, cornerRadius: cornerRadius)
                marker.style = style
            }
            marker.side = side
            marker.color = color
            marker.note = note.trimmingCharacters(in: .whitespacesAndNewlines)
            return marker
        }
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
        /// It goes on below what is pointed at, down to the window's bottom.
        var isColumn = false
        /// With ⌥ held: the thing in this window that a click points at.
        var points: Part?
        /// The thing itself, or the one that is pointed at.
        var thing: CGRect { points?.rect ?? rect }
        /// The corner its outline is drawn with.
        var outlineRadius: CGFloat { cornerRadius ?? (window == nil ? 7 : 12) }
    }

    struct Part: Equatable {
        var rect: CGRect
        var cornerRadius: CGFloat?
    }

    struct Window: Equatable {
        var id: CGWindowID
        var name: String?
        var pid: pid_t
    }
}
