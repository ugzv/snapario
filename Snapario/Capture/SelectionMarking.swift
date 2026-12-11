import AppKit
import SnaparioCore

/// Marking a picked picture: a click puts a box round the thing there, or a spot where there
/// is none, a drag draws one, and each takes a note typed beside its number.
final class SelectionMarking: NSObject, NSTextFieldDelegate {
    /// What was seen on the picture, in the overlay's points.
    var boxes: [ScreenBox]
    private let state: SelectionState
    private unowned let view: NSView
    private let onCopy: () -> Void
    private var press: (point: CGPoint, anchor: CGPoint)?
    private var field: NoteField?

    /// A click boxes the thing under it only when that is a part of the picture, not most of it.
    private static let largestShare: CGFloat = 0.35

    init(state: SelectionState, view: NSView, boxes: [ScreenBox], onCopy: @escaping () -> Void) {
        self.state = state
        self.view = view
        self.boxes = boxes
        self.onCopy = onCopy
    }

    // MARK: Pointer

    func moved(to point: CGPoint) {
        guard let rect = state.marking?.rect else { return }
        let levels = rect.contains(point) && number(at: point) == nil
            ? SmartSelect.levels(at: point, in: boxes, window: nil) : []
        var thing: CGRect?
        if !levels.isEmpty {
            let cut = SmartSelect.cut(SmartSelect.likely(levels), of: levels).intersection(rect)
            if cut.width * cut.height < rect.width * rect.height * Self.largestShare { thing = cut }
        }
        state.marking?.hover = thing
    }

    func pressed(at point: CGPoint, snapping: Bool) {
        if let index = number(at: point) {
            edit(index)
            return
        }
        moved(to: point)
        guard state.marking?.rect.contains(point) == true else { return }
        press = (point, snapping ? SmartSelect.snap(point, from: nil, to: boxes).point : point)
    }

    func dragged(to point: CGPoint, snapping: Bool) {
        guard let press, let (box, guides) = box(from: press, to: point, snapping: snapping) else { return }
        state.marking?.draft = box
        state.marking?.guides = guides
        state.marking?.hover = nil
    }

    func released(at point: CGPoint, snapping: Bool) {
        guard let press, let marking = state.marking else { return }
        self.press = nil
        let drawn = marking.draft != nil ? box(from: press, to: point, snapping: snapping)?.box : nil
        state.marking?.draft = nil
        state.marking?.guides = []
        if let drawn, drawn.width > SelectionView.minSide, drawn.height > SelectionView.minSide {
            add(drawn)
        } else if let index = marking.editing, !marking.marks[index].note.isEmpty {
            // A click away from a written note only finishes it, and drops no stray mark.
            closeNote()
        } else {
            // Too small to be a box is a click: on a thing, or on one spot.
            add(marking.hover ?? CGRect(origin: press.point, size: .zero))
        }
    }

    private func box(
        from press: (point: CGPoint, anchor: CGPoint), to point: CGPoint, snapping: Bool
    ) -> (box: CGRect, guides: [SmartSelect.Guide])? {
        guard let rect = state.marking?.rect,
              hypot(point.x - press.point.x, point.y - press.point.y) >= SelectionView.minSide
        else { return nil }
        let end = snapping ? SmartSelect.snap(point, from: press.anchor, to: boxes) : (point: point, guides: [])
        return (CGRect(from: press.anchor, to: end.point).intersection(rect), end.guides)
    }

    /// The mark whose number is at `point`, the newest first.
    private func number(at point: CGPoint) -> Int? {
        guard let marking = state.marking else { return nil }
        return marking.marks.indices.last { index in
            let centre = marking.numberCentre(of: marking.marks[index].rect)
            return hypot(point.x - centre.x, point.y - centre.y) <= SelectionState.Marking.numberRadius + 3
        }
    }

    // MARK: Marks and notes

    func add(_ rect: CGRect) {
        state.marking?.marks.append(SelectionState.Mark(rect: rect))
        state.marking?.hover = nil
        if let count = state.marking?.marks.count { edit(count - 1) }
    }

    func undo() {
        closeNote()
        _ = state.marking?.marks.popLast()
    }

    private func edit(_ index: Int) {
        closeNote()
        guard let marking = state.marking else { return }
        let mark = marking.marks[index]
        state.marking?.editing = index

        let field = NoteField(text: mark.note)
        field.text.delegate = self
        // Beside the number, on whichever side has room. The overlay counts from the top.
        let centre = marking.numberCentre(of: mark.rect)
        let right = centre.x + 18 + NoteField.size.width < view.bounds.width
        field.setFrameOrigin(NSPoint(
            x: right ? centre.x + 18 : centre.x - 18 - NoteField.size.width,
            y: view.bounds.height - centre.y - NoteField.size.height / 2))
        view.addSubview(field)
        self.field = field
        view.window?.makeFirstResponder(field.text)
        (field.text.currentEditor() as? NSTextView)?.insertionPointColor = .white
    }

    private func closeNote() {
        guard let field else { return }
        self.field = nil
        state.marking?.editing = nil
        view.window?.makeFirstResponder(view)
        field.removeFromSuperview()
    }

    func controlTextDidChange(_ notification: Notification) {
        guard let index = state.marking?.editing, let text = field?.text.stringValue else { return }
        state.marking?.marks[index].note = text
    }

    /// The keys that end a note. The rest are the field's own.
    func control(_ control: NSControl, textView: NSTextView, doCommandBy command: Selector) -> Bool {
        guard let index = state.marking?.editing, let mark = state.marking?.marks[index] else { return false }
        let empty = textView.string.isEmpty
        switch command {
        case #selector(NSResponder.insertNewline(_:)):
            // With nothing typed there is nothing to finish, so ↩ copies as it always did.
            if empty { onCopy() } else { closeNote() }
        case #selector(NSResponder.cancelOperation(_:)):
            // A box was drawn on purpose, so Escape only leaves its note; an empty spot goes.
            let stray = empty && mark.rect.width == 0
            closeNote()
            if stray { state.marking?.marks.remove(at: index) }
        case #selector(NSResponder.deleteBackward(_:)) where empty:
            closeNote()
            state.marking?.marks.remove(at: index)
        default:
            return false
        }
        return true
    }
}

/// The field a note is typed in, in the bubble the finished note has.
final class NoteField: NSView {
    static let size = NSSize(width: 250, height: 32)

    let text = NSTextField(string: "")

    init(text value: String) {
        super.init(frame: NSRect(origin: .zero, size: Self.size))
        wantsLayer = true
        layer?.backgroundColor = Annotator.markerColor.cgColor
        layer?.cornerRadius = 10
        layer?.borderColor = .white
        layer?.borderWidth = 1.5
        let font = NSFont.systemFont(ofSize: NSFont.preferredFont(forTextStyle: .callout).pointSize, weight: .semibold)
        text.stringValue = value
        text.font = font
        text.textColor = .white
        text.isBordered = false
        text.drawsBackground = false
        text.focusRingType = .none
        text.usesSingleLineMode = true
        text.cell?.isScrollable = true
        text.placeholderAttributedString = NSAttributedString(
            string: "What is off here?",
            attributes: [.font: font, .foregroundColor: NSColor.white.withAlphaComponent(0.65)])
        let height = text.intrinsicContentSize.height
        text.frame = NSRect(x: 9, y: (Self.size.height - height) / 2, width: Self.size.width - 18, height: height)
        addSubview(text)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { nil }

    override func resetCursorRects() { addCursorRect(bounds, cursor: .iBeam) }
}
