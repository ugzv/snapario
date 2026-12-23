import AppKit
import SnaparioCore

/// Marking a picked picture. A click marks the thing there and a drag draws the shape by hand:
/// an arrow, a box, a highlight or a pencil's line. Each opens a caret, so typing gives it a note, and going on
/// to the next one leaves it without.
final class SelectionMarking: NSObject, NSTextFieldDelegate {
    /// What was seen on the picture, in the overlay's points.
    var targets: SmartSelect.Targets { didSet { content = ArrowPlan.content(of: targets.boxes) } }
    /// What arrows and notes keep off, in the same points.
    private var content: [CGRect] = []
    private let state: SelectionState
    private unowned let view: NSView
    private let onCopy: () -> Void
    /// Asked to keep this part of the overlay in sight.
    private let onOpen: (CGRect) -> Void
    /// Told when a rough line became a clean one.
    var onTidy: ((CGRect) -> Void)?
    /// The picture being marked, to choose a colour that stands out from it.
    var look: PictureView? { didSet { chooseColor() } }
    /// The pencil's line under way, and what holding still at its end made of it.
    private var stroke: [CGPoint] = []
    private var tidied: [CGPoint]?
    private var holding: Task<Void, Never>?
    private var press: CGPoint?
    private var pointer: CGPoint?
    /// What a click would leave, shown only once the hand has stopped.
    private var pointed: (mark: SelectionState.Mark, onThing: Bool)?
    private var resting: Task<Void, Never>?
    private var cursor = SmartSelect.Cursor()
    private var field: NoteField?

    /// A click marks the thing under it only when that is a part of the picture, not most of it.
    private static let largestShare: CGFloat = 0.35
    /// A shorter drag with the arrow is a click with an unsteady hand.
    private static let shortestArrow: CGFloat = 8

    init(state: SelectionState, view: NSView, boxes: [ScreenBox], onCopy: @escaping () -> Void, onOpen: @escaping (CGRect) -> Void) {
        self.state = state
        self.view = view
        targets = SmartSelect.Targets(boxes)
        content = ArrowPlan.content(of: boxes)
        self.onCopy = onCopy
        self.onOpen = onOpen
    }

    // MARK: Pointer

    func step(_ by: Int) {
        guard let pointer, press == nil else { return }
        moved(to: pointer, step: by)
    }

    func moved(to point: CGPoint, step: Int = 0, snapping: Bool = true) {
        pointer = point
        guard let rect = state.marking?.rect else { return }
        pointed = rect.contains(point) && mark(at: point) == nil ? aimed(at: point, thing: snapping ? thing(at: point, step: step) : nil) : nil
        resting?.cancel()
        if step != 0 {
            state.marking?.hover = pointed?.mark
        } else if state.marking?.hover != pointed?.mark {
            state.marking?.hover = nil
            guard pointed != nil else { return }
            resting = Task { [weak self] in
                try? await Task.sleep(for: .milliseconds(160))
                guard !Task.isCancelled, let self, press == nil else { return }
                state.marking?.hover = pointed?.mark
            }
        }
    }

    func pressed(at point: CGPoint, snapping: Bool) {
        moved(to: point, snapping: snapping)
        resting?.cancel()
        guard state.marking?.rect.contains(point) == true else { return }
        press = point
        (stroke, tidied) = ([point], nil)
    }

    func dragged(to point: CGPoint, snapping: Bool) {
        guard let press else { return }
        if state.marking?.style == .pencil { draw(to: point, snapping: snapping) }
        guard let drawn = drawn(from: press, to: point, snapping: snapping) else { return }
        state.marking?.draft = drawn
        state.marking?.hover = nil
    }

    func released(at point: CGPoint, snapping: Bool) {
        guard let press, let marking = state.marking else { return }
        self.press = nil
        holding?.cancel()
        state.marking?.draft = nil
        if let drawn = drawn(from: press, to: point, snapping: snapping) {
            add(drawn)
        } else if let index = mark(at: press) {
            edit(index)
        } else if let pointed, pointed.onThing || marking.editing.map({ marking.marks[$0].note.isEmpty }) ?? true {
            add(pointed.mark)
        } else {
            // A click on nothing after a written note only finishes it.
            closeNote()
        }
    }

    /// Adds to the pencil's line. Held still at its end, a rough line or circle becomes a clean
    /// one; going on from there takes that back.
    private func draw(to point: CGPoint, snapping: Bool) {
        guard let rect = state.marking?.rect, let last = stroke.last else { return }
        let point = CGPoint(x: min(max(point.x, rect.minX), rect.maxX), y: min(max(point.y, rect.minY), rect.maxY))
        let moved = hypot(point.x - last.x, point.y - last.y)
        if tidied != nil {
            guard moved > 12 else { return }
            tidied = nil
        }
        guard moved >= 1.5 else { return }
        stroke.append(point)
        holding?.cancel()
        guard snapping else { return }
        holding = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(380))
            guard !Task.isCancelled, let self, press != nil, let clean = Pencil.tidied(stroke) else { return }
            tidied = clean
            let drawn = drawn(from: point, to: point, snapping: true)
            state.marking?.draft = drawn
            onTidy?(Pencil.bounds(of: clean))
        }
    }

    /// The thing under the pointer, or a larger or smaller one after scrolling.
    private func thing(at point: CGPoint, step: Int) -> SelectionState.Mark? {
        guard let rect = state.marking?.rect else { return nil }
        let levels = SmartSelect.levels(at: point, in: targets.boxes, window: nil).filter { !$0.rect.contains(rect) }
        guard let index = cursor.index(in: levels, step: step) else { return nil }
        let cut = SmartSelect.cut(index, of: levels).intersection(rect)
        guard cut.width * cut.height < rect.width * rect.height * (cursor.adjusted ? 1 : Self.largestShare) else { return nil }
        return SelectionState.Mark(rect: cut, cornerRadius: levels[index].cornerRadius)
    }

    /// What a click leaves. An arrow can point anywhere; the other shapes need a thing.
    private func aimed(at point: CGPoint, thing: SelectionState.Mark?) -> (mark: SelectionState.Mark, onThing: Bool)? {
        guard let marking = state.marking else { return nil }
        var mark = thing ?? around(point)
        (mark.style, mark.color) = (marking.style, marking.color)
        if marking.style == .arrow {
            let plan = plan(), at = local(mark.rect)
            mark.arrow = plan?.arrow(at: at, spot: thing == nil || plan?.stopsAtEdge(of: at) == false ? local(point) : nil, note: marking.fewWords)
            mark.side = mark.arrow?.side
        } else if thing == nil {
            return nil
        }
        complete(&mark)
        return (mark, thing != nil)
    }

    private func drawn(from press: CGPoint, to point: CGPoint, snapping: Bool) -> SelectionState.Mark? {
        guard let marking = state.marking else { return nil }
        let rect = marking.rect
        if marking.style == .pencil {
            let line = tidied ?? stroke, box = Pencil.bounds(of: line)
            guard max(box.width, box.height) >= Self.shortestArrow else { return nil }
            return SelectionState.Mark(rect: box, stroke: line, color: marking.color, style: .pencil)
        }
        if marking.style == .arrow {
            guard hypot(point.x - press.x, point.y - press.y) >= Self.shortestArrow else { return nil }
            let found = snapping ? Marker.target(at: point, in: targets.boxes, picture: rect) : nil
            var mark = found.map { SelectionState.Mark(rect: $0.rect, cornerRadius: $0.cornerRadius) } ?? around(point)
            // With ⌘ held the arrow stays exactly as drawn.
            mark.arrow = snapping ? plan()?.arrow(from: local(press), to: local(point), on: found.map { local($0.rect) })
                                  : .pointing(to: local(point), from: local(press), in: rect.size)
            mark.color = marking.color
            return mark
        }
        let meant = (snapping ? SmartSelect.crop(from: press, to: point, in: targets, window: rect).rect : CGRect(from: press, to: point)).intersection(rect)
        guard meant.width > SelectionView.minSide, meant.height > SelectionView.minSide else { return nil }
        return SelectionState.Mark(rect: meant, color: marking.color, style: marking.style)
    }

    /// Something to put a box round where an arrow points at nothing in particular.
    private func around(_ point: CGPoint) -> SelectionState.Mark {
        let rect = state.marking?.rect ?? .zero
        return SelectionState.Mark(rect: CGRect(x: point.x - 32, y: point.y - 16, width: 64, height: 32).intersection(rect))
    }

    private func local(_ point: CGPoint) -> CGPoint {
        let origin = state.marking?.rect.origin ?? .zero
        return CGPoint(x: point.x - origin.x, y: point.y - origin.y)
    }

    private func local(_ rect: CGRect) -> CGRect { CGRect(origin: local(rect.origin), size: rect.size) }

    private func plan(without index: Int? = nil) -> ArrowPlan? {
        guard let marking = state.marking else { return nil }
        return marking.plan(over: content.map(local), without: index)
    }

    /// The mark a click at `point` is about: by its note, its number, its line, or the thing it
    /// is already on.
    private func mark(at point: CGPoint) -> Int? {
        guard let marking = state.marking else { return nil }
        let marks = marking.marks, spot = local(point), reach = marking.radius + 3
        if let index = marks.indices.last(where: { index in
            let center = marking.spot(of: marks[index]).center
            return !marks[index].note.isEmpty && marking.place(of: marking.bubble(marks[index].note), on: marks[index]).contains(point)
                || marking.numbers && hypot(spot.x - center.x, spot.y - center.y) <= reach
        }) { return index }
        let markers = marks.map { $0.marker(on: marking.rect) }
        if let hit = Marker.hit(at: spot, in: marking.rect.size, among: markers, reach: MarkupModel.hitReach) {
            return markers.firstIndex { $0.id == hit.id }
        }
        guard let there = Marker.target(at: point, in: targets.boxes, picture: marking.rect)?.rect else { return nil }
        // Something large can take many arrows, each at its own spot.
        if marking.style == .arrow, plan()?.stopsAtEdge(of: there) == false { return nil }
        return marks.lastIndex { ($0.style == .arrow) == (marking.style == .arrow) && $0.rect.isClose(to: there, within: 3) }
    }

    // MARK: Marks and notes

    /// Marks a thing in the shape in force.
    func add(_ mark: SelectionState.Mark) {
        cursor = SmartSelect.Cursor()
        (pointer, pointed) = (nil, nil)
        resting?.cancel()
        var mark = mark
        (mark.style, mark.color) = (state.marking?.style ?? .arrow, state.marking?.color)
        complete(&mark)
        state.marking?.marks.append(mark)
        state.marking?.hover = nil
        chooseColor()
        if let count = state.marking?.marks.count { edit(count - 1) }
    }

    /// Gives a mark what its shape is drawn from: an arrow that points at its thing, or a
    /// pencil's line round it.
    private func complete(_ mark: inout SelectionState.Mark, without index: Int? = nil) {
        guard let marking = state.marking else { return }
        if mark.style == .arrow, mark.arrow == nil {
            mark.arrow = plan(without: index)?.arrow(at: local(mark.rect), note: marking.fewWords)
            mark.side = mark.arrow?.side
        } else if mark.style == .pencil, mark.stroke == nil {
            // An oval has to be larger than what it goes round, more so sideways.
            let room = marking.radius * 0.5
            mark.stroke = Pencil.circle(in: mark.rect.insetBy(dx: -room - mark.rect.width * 0.08, dy: -room).intersection(marking.rect))
        }
    }

    func undo() {
        closeNote()
        _ = state.marking?.marks.popLast()
        chooseColor()
    }

    /// Picks the shape of the marks to come. The one that is open is done with.
    func choose(_ style: Marker.Style) {
        closeNote()
        keep(style)
    }

    private func keep(_ style: Marker.Style) {
        state.marking?.style = style
        state.marking?.hover = nil
        UserDefaults.standard.set(style.rawValue, forKey: Setting.markStyle)
    }

    /// Changes the shape of the open mark and of those to come.
    func nextShape(back: Bool = false) {
        guard let marking = state.marking else { return }
        let style = marking.shape.next(back: back)
        keep(style)
        guard let index = marking.editing else { return }
        var mark = marking.marks[index]
        mark.style = style
        complete(&mark, without: index)
        state.marking?.marks[index] = mark
        moveField()
    }

    /// Picks the colour of the open mark and of those to come. Nil is the one that stands out.
    func choose(color: Int?) {
        state.marking?.color = color
        state.marking?.hover = nil
        UserDefaults.standard.set(color, forKey: Setting.markColor)
        if let index = state.marking?.editing { state.marking?.marks[index].color = color }
        chooseColor()
    }

    /// Asks the picture which colour stands out from it, as the finished picture will.
    private func chooseColor() {
        guard let marking = state.marking else { return }
        if let color = look?.clearestColor(for: marking.marks.map { $0.marker(on: marking.rect) }), color != marking.clearest {
            state.marking?.clearest = color
        }
        if let index = marking.editing, let marking = state.marking { field?.color = marking.color(of: marking.marks[index]) }
    }

    func toggleNumbers() {
        state.marking?.numbers.toggle()
        UserDefaults.standard.set(state.marking?.numbers == true, forKey: Setting.markNumbers)
        moveField()
    }

    /// Nothing more is marked: what is left on screen is the picture.
    func finish() {
        closeNote()
        resting?.cancel()
        state.marking?.hover = nil
    }

    private func edit(_ index: Int) {
        closeNote()
        guard let marking = state.marking else { return }
        state.marking?.editing = index
        let field = NoteField(text: marking.marks[index].note, size: marking.bubble(marking.marks[index].note), font: marking.font)
        field.color = marking.color(of: marking.marks[index])
        field.text.delegate = self
        view.addSubview(field)
        self.field = field
        moveField()
        view.window?.makeFirstResponder(field.text)
        field.showCaret()
    }

    /// Puts the open note on the side of its mark with room for a few words, and keeps it there.
    private func moveField() {
        guard let field, var marking = state.marking, let index = marking.editing else { return }
        let mark = marking.marks[index]
        let size = marking.bubble(mark.note)
        let room = CGSize(width: max(size.width, marking.fewWords.width), height: size.height)
        let planned = mark.style == .arrow && mark.note.isEmpty ? mark.arrow?.side : nil
        marking.marks[index].side = planned ?? plan(without: index)?.side(for: mark.marker(on: marking.rect), note: room)
        state.marking = marking
        let marker = mark.marker(on: marking.rect)
        let shape = marker.arrowPath(in: marking.rect.size, unit: marking.radius)?.boundingBoxOfPath
            .offsetBy(dx: marking.rect.minX, dy: marking.rect.minY) ?? mark.rect
        onOpen(shape.union(marking.place(of: room, on: marking.marks[index])))
        fit(field, to: index)
    }

    private func fit(_ field: NoteField, to index: Int) {
        guard let marking = state.marking else { return }
        let place = marking.place(of: marking.bubble(marking.marks[index].note), on: marking.marks[index])
        // The overlay counts from the top.
        field.frame = NSRect(x: place.minX, y: view.bounds.height - place.maxY, width: place.width, height: place.height)
    }

    private func closeNote() {
        guard let field else { return }
        self.field = nil
        // Words that outgrew their side of the mark find a better one now that they are done.
        if let marking = state.marking, let index = marking.editing, case let mark = marking.marks[index], let side = mark.side, !mark.note.isEmpty,
           case let size = marking.bubble(mark.note), !marking.fits(size, on: side, of: mark) {
            // Worked out before it is stored: both use the marks, and may not at the same time.
            let better = plan(without: index)?.side(for: mark.marker(on: marking.rect), note: size)
            state.marking?.marks[index].side = better
        }
        state.marking?.editing = nil
        view.window?.makeFirstResponder(view)
        field.removeFromSuperview()
    }

    func controlTextDidChange(_ notification: Notification) {
        guard let index = state.marking?.editing, let field else { return }
        state.marking?.marks[index].note = field.text.stringValue
        field.dress()
        fit(field, to: index)
    }

    /// The keys that end a note or change its mark. The rest are the field's own.
    func control(_ control: NSControl, textView: NSTextView, doCommandBy command: Selector) -> Bool {
        guard let index = state.marking?.editing else { return false }
        let empty = textView.string.isEmpty
        switch command {
        case #selector(NSResponder.insertTab(_:)): nextShape()
        case #selector(NSResponder.insertBacktab(_:)): nextShape(back: true)
        case #selector(NSResponder.insertNewline(_:)):
            // With nothing typed there is nothing to finish, so ↩ copies.
            if empty { onCopy() } else { closeNote() }
        case #selector(NSResponder.cancelOperation(_:)):
            closeNote()
        case #selector(NSResponder.deleteBackward(_:)) where empty:
            closeNote()
            state.marking?.marks.remove(at: index)
            chooseColor()
        default:
            return false
        }
        return true
    }
}

/// The field a note is typed in: a caret alone until there are words, then the bubble the
/// finished note has, as wide as they are.
final class NoteField: NSView {
    let text = NSTextField(string: "")
    /// Stands in for the field's own, which is thin and easily lost on a picture.
    private let caret = CALayer()
    var color = Annotator.markerColor { didSet { dress() } }

    /// The bubble round these words, on one line. Words past the widest scroll.
    static func size(for note: String, font: CGFloat, widest: CGFloat) -> CGSize {
        let words = NSAttributedString(string: note.isEmpty ? " " : note, attributes: [.font: NSFont.systemFont(ofSize: font, weight: .semibold)]).size()
        // The field keeps a little room of its own beside the words.
        return CGSize(width: min(ceil(words.width) + 4, widest) + font * 1.2, height: max(ceil(words.height) + font * 0.7, font * 1.9))
    }

    init(text value: String, size: CGSize, font: CGFloat) {
        super.init(frame: NSRect(origin: .zero, size: size))
        wantsLayer = true
        layer?.cornerRadius = font * 0.57
        layer?.borderColor = .white
        text.stringValue = value
        text.font = NSFont.systemFont(ofSize: font, weight: .semibold)
        text.textColor = .white
        text.isBordered = false
        text.drawsBackground = false
        text.focusRingType = .none
        text.usesSingleLineMode = true
        text.cell?.isScrollable = true
        text.setAccessibilityLabel("Note")
        // As wide as it gets, so the words never scroll while the bubble grows round them.
        let height = text.intrinsicContentSize.height
        text.frame = NSRect(x: font * 0.6 - 2, y: (bounds.height - height) / 2, width: font * 30, height: height)
        addSubview(text)
        let tall = font * 1.35
        caret.frame = CGRect(x: font * 0.6, y: (bounds.height - tall) / 2, width: max(2.5, font * 0.14), height: tall)
        caret.cornerRadius = 1.25
        layer?.addSublayer(caret)
        if !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            let blink = CAKeyframeAnimation(keyPath: "opacity")
            (blink.values, blink.keyTimes, blink.duration, blink.repeatCount) = ([1, 1, 0.15, 0.15, 1], [0, 0.5, 0.6, 0.9, 1], 1.1, .infinity)
            caret.add(blink, forKey: "blink")
        }
        dress()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { nil }

    /// The bubble comes with the first letter and goes with the last.
    func dress() {
        let empty = text.stringValue.isEmpty
        caret.backgroundColor = color.cgColor
        layer?.backgroundColor = empty ? nil : color.cgColor
        layer?.borderWidth = empty ? 0 : 1.5
        // A white glow sets the lone caret apart from what is under it.
        layer?.shadowColor = empty ? .white : .black
        layer?.shadowOpacity = empty ? 1 : 0.3
        layer?.shadowRadius = empty ? 1.5 : 4
        layer?.shadowOffset = .zero
        caret.isHidden = !empty
        (text.currentEditor() as? NSTextView)?.insertionPointColor = empty ? .clear : .white
    }

    /// Ready to type after the words already there.
    func showCaret() {
        text.currentEditor()?.selectedRange = NSRange(location: text.stringValue.utf16.count, length: 0)
        dress()
    }

    override func resetCursorRects() { addCursorRect(bounds, cursor: .iBeam) }
}
