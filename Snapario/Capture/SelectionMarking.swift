import AppKit
import SnaparioCore
import SwiftUI

/// Marking a picked picture. Every click leaves a mark: on the thing there, or on the bare spot.
/// A drag draws the shape by hand: an arrow, a box, a highlight or a pencil's line. Each opens a
/// caret, so typing gives it a note, and going on to the next one leaves it without. A click on a
/// mark opens its note again, and a drag moves it or takes it by an end or a corner.
final class SelectionMarking: NSObject, NSTextFieldDelegate {
    /// What was seen on the picture, in the overlay's points.
    var targets: SmartSelect.Targets {
        didSet {
            content = ArrowPlan.content(of: targets.boxes)
            aim.forget()
        }
    }
    /// What arrows and notes keep off, in the same points.
    private var content: [CGRect] = []
    private let state: SelectionState
    private unowned let view: NSView
    private let onCopy: () -> Void
    /// Asked to keep this part of the overlay in sight.
    private let onOpen: (CGRect) -> Void
    /// Told when a rough line became a clean one, or a box caught on something.
    var onFound: ((CGRect) -> Void)?
    /// The pointer's shape changes over a mark that can be taken hold of.
    private(set) var cursor = NSCursor.crosshair {
        didSet { if cursor != oldValue { view.window?.invalidateCursorRects(for: view) } }
    }
    /// The picture being marked, to choose a colour that stands out from it.
    var look: PictureView? { didSet { chooseColor() } }
    /// The same, to measure and hide things in.
    var image: CGImage? {
        didSet {
            aim.image = image
            state.marking?.source = image
        }
    }
    private let aim = HideAim()
    private let pencil = PencilLine()
    private var press: CGPoint?
    private var pointer: CGPoint?
    /// What a click would leave, shown only once the hand has stopped.
    private var pointed: SelectionState.Mark?
    private var resting: Task<Void, Never>?
    private var level = SmartSelect.Cursor()
    /// The box being drawn, and the mark being moved.
    private var box: SmartSelect.BoxDrag?
    private var held: (index: Int, grip: Marker.Grip, was: SelectionState.Mark, moved: Bool)?
    /// What Undo takes back, newest last.
    private var history: [Step] = []
    private enum Step {
        case added(Int), moved(Int, was: SelectionState.Mark), hid([HiddenArea])

        var index: Int? {
            switch self { case .added(let index), .moved(let index, _): index case .hid: nil }
        }
    }
    private var field: NoteField?
    /// Whether a mark is drawn as a box or as a highlight.
    private var boxStyle = Marker.Style.outline


    init(state: SelectionState, view: NSView, boxes: [ScreenBox], onCopy: @escaping () -> Void, onOpen: @escaping (CGRect) -> Void) {
        self.state = state
        self.view = view
        targets = SmartSelect.Targets(boxes)
        content = ArrowPlan.content(of: boxes)
        self.onCopy = onCopy
        self.onOpen = onOpen
        super.init()
        aim.onFound = { [weak self] in
            guard let self, let pointer, press == nil, state.marking?.hiding == true else { return }
            aimToHide(at: pointer, snapping: !NSEvent.modifierFlags.contains(.command))
        }
    }

    // MARK: Pointer

    func step(_ by: Int) {
        guard let pointer, press == nil else { return }
        moved(to: pointer, step: by)
    }

    func moved(to point: CGPoint, step: Int = 0, snapping: Bool = true) {
        pointer = point
        guard let rect = state.marking?.rect else { return }
        if state.marking?.hiding == true { return aimToHide(at: point, snapping: snapping) }
        pointed = rect.contains(point) && mark(at: point) == nil ? aimed(at: point, thing: snapping ? thing(at: point, step: step) : nil) : nil
        cursor = grip(at: point).map { cursor(for: $0.grip) } ?? .crosshair
        resting?.cancel()
        if step != 0 {
            state.marking?.hover = pointed
        } else if state.marking?.hover != pointed {
            state.marking?.hover = nil
            guard pointed != nil else { return }
            resting = Task { [weak self] in
                try? await Task.sleep(for: .milliseconds(160))
                guard !Task.isCancelled, let self, press == nil else { return }
                state.marking?.hover = pointed
            }
        }
    }

    func pressed(at point: CGPoint, time: TimeInterval, snapping: Bool) {
        moved(to: point, snapping: snapping)
        resting?.cancel()
        // A click beside the picture is only done with the note.
        guard let marking = state.marking, marking.rect.contains(point) else { return closeNote() }
        press = point
        if marking.hiding { return }
        pencil.begin(at: point)
        box = SmartSelect.BoxDrag(from: point, time: time)
        held = grip(at: point).map { ($0.index, $0.grip, marking.marks[$0.index], false) }
    }

    func dragged(to point: CGPoint, time: TimeInterval, snapping: Bool) {
        guard let press, let marking = state.marking else { return }
        if marking.hiding {
            let box = local(CGRect(from: press, to: point).intersection(marking.rect))
            state.marking?.hides = HideAim.Thing(spot: HideSpot.Spot(box.shares(of: marking.rect.size)), drawn: true)
            return
        }
        if held != nil { return move(to: point, from: press, snapping: snapping) }
        if marking.style == .pencil { draw(to: point, snapping: snapping) }
        let caught = box?.held
        box?.move(to: point, time: time, in: targets, window: marking.rect, snapping: snapping)
        show(drawn(from: press, to: point, snapping: snapping), caught: caught)
        guard marking.style == .outline || marking.style == .highlight else { return }
        resting?.cancel()
        resting = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(140))
            guard !Task.isCancelled, let self, self.press != nil else { return }
            let caught = box?.held
            box?.rest(at: point, in: targets, window: marking.rect, snapping: snapping)
            show(drawn(from: press, to: point, snapping: snapping), caught: caught)
        }
    }

    /// Shows what the drag would leave. A box glides to what it catches on and back; otherwise it
    /// is under the hand.
    private func show(_ drawn: SelectionState.Mark?, caught before: CGRect?) {
        guard let drawn else { return }
        let glides = box?.held != before && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        withAnimation(glides ? .snappy(duration: 0.16) : nil) { state.marking?.draft = drawn }
        state.marking?.hover = nil
        feel(drawn, caught: before)
    }

    /// Says so when a box has just caught on something.
    private func feel(_ drawn: SelectionState.Mark, caught before: CGRect?) {
        if let now = box?.held, now != before, drawn.style == .outline || drawn.style == .highlight { onFound?(now) }
    }

    func released(at point: CGPoint, snapping: Bool) {
        guard let press, let marking = state.marking else { return }
        self.press = nil
        if marking.hiding { return hide(from: press, to: point, snapping: snapping) }
        pencil.stop()
        resting?.cancel()
        state.marking?.draft = nil
        let held = held
        self.held = nil
        if let held, held.moved { return settle(held.index, from: held.was) }
        // Quickly drawn boxes are let go before they have settled.
        let caught = box?.held
        box?.rest(at: point, in: targets, window: marking.rect, snapping: snapping)
        if held == nil, let drawn = drawn(from: press, to: point, snapping: snapping) {
            feel(drawn, caught: caught)
            add(drawn)
        } else if let index = mark(at: press) {
            edit(index)
        } else if let pointed {
            add(pointed)
        }
    }

    // MARK: Hiding

    private func aimToHide(at point: CGPoint, snapping: Bool) {
        pointed = nil
        state.marking?.hover = nil
        let on = covered(at: point) != nil
        cursor = on ? .pointingHand : .crosshair
        let hides = on || !snapping ? nil : hides(at: point)
        if state.marking?.hides != hides { state.marking?.hides = hides }
    }

    /// The hidden part at `point`.
    private func covered(at point: CGPoint) -> HiddenArea? {
        guard let marking = state.marking else { return nil }
        return marking.hidden.last { $0.rect.scaled(to: marking.rect.size).contains(local(point)) }
    }

    /// The whole thing a click would hide.
    private func hides(at point: CGPoint, now: Bool = false) -> HideAim.Thing? {
        guard let rect = state.marking?.rect, rect.contains(point) else { return nil }
        return aim.thing(at: local(point), in: targets.boxes.map { $0.offsetBy(dx: -rect.minX, dy: -rect.minY) }, size: rect.size, now: now)
    }

    /// Hides what was clicked or drawn over, and shows it again on a second click. ⌘ leaves a
    /// drawn box as it is.
    private func hide(from press: CGPoint, to point: CGPoint, snapping: Bool) {
        guard let marking = state.marking else { return }
        state.marking?.hides = nil
        let before = marking.hidden, box = CGRect(from: press, to: point).intersection(marking.rect)
        let hand = local(point).shares(of: marking.rect.size)
        state.marking?.hand = hand
        if hypot(point.x - press.x, point.y - press.y) < MarkupModel.shortestDrag {
            if let known = covered(at: press) {
                state.marking?.hidden.removeAll { $0.id == known.id }
            } else if snapping, let thing = hides(at: press, now: true) {
                state.marking?.went = thing
                state.marking?.hidden.cover(thing.spot.rect, erasing: marking.erases, shape: thing.mask.flatMap(ShapeMask.init))
            } else { return }
        } else {
            guard box.width > 4, box.height > 4 else { return }
            let drawn = local(box).shares(of: marking.rect.size)
            let area = snapping ? image.map { HideSpot.area(drawn: drawn, in: $0) } ?? drawn : drawn
            state.marking?.hidden.cover(area, erasing: marking.erases)
        }
        history.append(.hid(before))
        cover()
    }

    /// V does what a click with Vanish does, and has it on from then.
    func vanishPointed() {
        let point = pointer
        if state.marking?.hiding != true { choose(.hide) }
        guard press == nil, let point, covered(at: point) == nil else { return }
        hide(from: point, to: point, snapping: true)
        moved(to: point)
    }

    /// Starts with what had vanished before the picture was taken, as `shown`.
    func keep(hidden: [HiddenArea], shown: CGImage?) {
        guard !hidden.isEmpty else { return }
        history = hidden.indices.map { .hid(Array(hidden[..<$0])) }
        state.marking?.hidden = hidden
        state.marking?.covered = shown.map { ($0, hidden) }
        cover()
    }

    /// Draws the picture with its hidden parts covered, as it will be sent.
    func cover() {
        guard let areas = state.marking?.hidden, let image else { return }
        guard !areas.isEmpty else {
            state.marking?.covered = nil
            return
        }
        Task {
            let made = await Task.detached(priority: .userInitiated) { Redactor.hiding(areas, in: image) }.value
            guard let made, state.marking?.hidden == areas, self.image === image else { return }
            state.marking?.covered = (made, areas)
        }
    }

    /// Erases what was hidden last and what is hidden next, or only covers it.
    func toggleErase() {
        guard let marking = state.marking else { return }
        state.marking?.erases = !marking.erases
        Setting.erases = !marking.erases
        guard let last = marking.hidden.indices.last else { return }
        history.append(.hid(marking.hidden))
        state.marking?.hidden[last].erased = marking.erases ? nil : true
        cover()
    }

    // MARK: Moving a mark

    /// The mark a drag from `point` moves, and by what. The pencil draws across anything.
    private func grip(at point: CGPoint) -> (index: Int, grip: Marker.Grip)? {
        guard let marking = state.marking, marking.style != .pencil else { return nil }
        if let index = label(at: point) { return (index, marking.marks[index].style == .arrow ? .tail : .whole) }
        guard let index = line(at: point) else { return nil }
        return marking.marks[index].marker(on: marking.rect).grip(at: local(point), in: marking.rect.size, reach: MarkupModel.hitReach).map { (index, $0) }
    }

    private func cursor(for grip: Marker.Grip) -> NSCursor {
        switch grip {
        case .corner(let right, let bottom):
            .frameResize(position: right ? bottom ? .bottomRight : .topRight : bottom ? .bottomLeft : .topLeft, directions: .all)
        case .whole, .tip, .tail: .openHand
        }
    }

    private func move(to point: CGPoint, from press: CGPoint, snapping: Bool) {
        guard let held, var marking = state.marking, held.moved || hypot(point.x - press.x, point.y - press.y) >= SelectionView.minSide else { return }
        self.held?.moved = true
        cursor = held.grip == .whole ? .closedHand : cursor(for: held.grip)
        let size = marking.rect.size, was = held.was.marker(on: marking.rect)
        let now = was.dragged(held.grip, from: local(press), to: local(point), in: size)
        var mark = held.was
        if held.was.style == .arrow {
            // Pointed at something else, it catches on it as a new arrow would.
            let found = held.grip == .tip && snapping ? Marker.target(at: point, in: targets.boxes, picture: marking.rect) : nil
            if held.grip != .whole, let tail = now.arrowTail?.scaled(to: size) {
                let tip = now.tip.scaled(to: size)
                guard hypot(tail.x - tip.x, tail.y - tip.y) >= marking.radius * 2 else { return }
                mark.arrow = snapping ? plan(without: held.index)?.arrow(from: tail, to: tip, on: found.map { local($0.rect) }) : now
            } else {
                mark.arrow = now
            }
            if held.grip != .tail {
                let tip = now.tip.scaled(to: size)
                mark.rect = found?.rect ?? around(CGPoint(x: tip.x + marking.rect.minX, y: tip.y + marking.rect.minY)).rect
                mark.cornerRadius = found?.cornerRadius
            }
            // The other shapes are made again from where it points now.
            mark.stroke = nil
            mark.side = nil
        } else if let old = was.box?.scaled(to: size), let new = now.box?.scaled(to: size) {
            if held.was.style != .pencil { mark.rect = new.offsetBy(dx: marking.rect.minX, dy: marking.rect.minY) } else {
                mark.rect = mark.rect.offsetBy(dx: new.minX - old.minX, dy: new.minY - old.minY)
                mark.stroke = mark.stroke?.map { CGPoint(x: $0.x + new.minX - old.minX, y: $0.y + new.minY - old.minY) }
            }
            mark.arrow = nil
        }
        mark.note = marking.marks[held.index].note
        marking.hover = nil
        marking.marks[held.index] = mark
        state.marking = marking
        if marking.editing == held.index { moveField() }
    }

    /// A moved mark is let go: its note finds its place, and Undo can put it back.
    private func settle(_ index: Int, from was: SelectionState.Mark) {
        history.append(.moved(index, was: was))
        cursor = .openHand
        guard let marking = state.marking, marking.editing != index, !marking.marks[index].note.isEmpty else { return }
        let side = plan(without: index)?.side(for: marking.marks[index].marker(on: marking.rect), note: marking.bubble(marking.marks[index].note))
        state.marking?.marks[index].side = side
    }

    /// Adds to the pencil's line.
    private func draw(to point: CGPoint, snapping: Bool) {
        guard let rect = state.marking?.rect else { return }
        pencil.move(to: point, in: rect, tidying: snapping) { [weak self] in
            guard let self, press != nil else { return }
            // Worked out before it is stored: both use the marks, and may not at the same time.
            let clean = drawn(from: point, to: point, snapping: true)
            state.marking?.draft = clean
            onFound?(Pencil.bounds(of: pencil.line))
        }
    }

    /// The thing under the pointer, or a larger or smaller one after scrolling.
    private func thing(at point: CGPoint, step: Int) -> SelectionState.Mark? {
        guard let rect = state.marking?.rect else { return nil }
        let levels = SmartSelect.levels(at: point, in: targets.boxes, window: nil).filter { !$0.rect.contains(rect) }
        guard let index = level.index(in: levels, step: step) else { return nil }
        let cut = SmartSelect.cut(index, of: levels).intersection(rect)
        guard level.adjusted || Marker.isPart(ScreenBox(cut, levels[index].kind), of: rect) else { return nil }
        return SelectionState.Mark(rect: cut, cornerRadius: levels[index].cornerRadius)
    }

    /// What a click leaves: a mark on the thing there, or else on the bare spot.
    private func aimed(at point: CGPoint, thing: SelectionState.Mark?) -> SelectionState.Mark? {
        guard let marking = state.marking else { return nil }
        var mark = thing ?? around(point)
        (mark.style, mark.color, mark.spot) = (marking.style, marking.color, point)
        if marking.style == .arrow {
            mark.arrow = plan()?.arrow(at: thing.map { local($0.rect) } ?? CGRect(origin: local(point), size: .zero), spot: local(point), note: marking.fewWords)
            mark.side = mark.arrow?.side
        } else if marking.style == .pencil, thing == nil {
            let dot = Pencil.dot(at: point, unit: marking.radius)
            (mark.stroke, mark.rect) = (dot, Pencil.bounds(of: dot))
        }
        complete(&mark)
        return mark
    }

    private func drawn(from press: CGPoint, to point: CGPoint, snapping: Bool) -> SelectionState.Mark? {
        guard let marking = state.marking else { return nil }
        let rect = marking.rect
        if marking.style == .pencil {
            guard pencil.isLine else { return nil }
            return SelectionState.Mark(rect: Pencil.bounds(of: pencil.line), stroke: pencil.line, color: marking.color, style: .pencil)
        }
        guard hypot(point.x - press.x, point.y - press.y) >= MarkupModel.shortestDrag else { return nil }
        if marking.style == .arrow {
            let found = snapping ? Marker.target(at: point, in: targets.boxes, picture: rect) : nil
            var mark = found.map { SelectionState.Mark(rect: $0.rect, cornerRadius: $0.cornerRadius) } ?? around(point)
            // With ⌘ held the arrow stays exactly as drawn.
            mark.arrow = snapping ? plan()?.arrow(from: local(press), to: local(point), on: found.map { local($0.rect) })
                                  : .pointing(to: local(point), from: local(press), in: rect.size)
            mark.color = marking.color
            return mark
        }
        guard let meant = box?.rect, meant.width > SelectionView.minSide, meant.height > SelectionView.minSide else { return nil }
        let corner = targets.boxes.first { $0.rect.isClose(to: meant, within: 2) }?.cornerRadius
        return SelectionState.Mark(rect: meant, cornerRadius: corner, color: marking.color, style: marking.style)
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

    /// The mark whose note or number is at `point`.
    private func label(at point: CGPoint) -> Int? {
        guard let marking = state.marking else { return nil }
        let marks = marking.marks, spot = local(point), reach = marking.radius + 3
        return marks.indices.last { index in
            let center = marking.spot(of: marks[index]).center
            return !marks[index].note.isEmpty && marking.place(of: marking.bubble(marks[index].note), on: marks[index]).contains(point)
                || marking.numbers && hypot(spot.x - center.x, spot.y - center.y) <= reach
        }
    }

    /// The mark whose line is at `point`.
    private func line(at point: CGPoint) -> Int? {
        guard let marking = state.marking else { return nil }
        let markers = marking.marks.map { $0.marker(on: marking.rect) }
        return Marker.hit(at: local(point), in: marking.rect.size, among: markers, reach: MarkupModel.hitReach)
            .flatMap { hit in markers.firstIndex { $0.id == hit.id } }
    }

    /// The mark a click at `point` is about: by its note, its number, its line, or the thing it
    /// is already on in this shape.
    private func mark(at point: CGPoint) -> Int? {
        if let index = label(at: point) ?? line(at: point) { return index }
        guard let marking = state.marking, let there = Marker.target(at: point, in: targets.boxes, picture: marking.rect)?.rect else { return nil }
        return marking.marks.lastIndex {
            $0.style == marking.style && $0.rect.isClose(to: there, within: 3)
                // One long line or photo can take many arrows, each at its own spot.
                && ($0.style != .arrow || $0.spot.map { hypot($0.x - point.x, $0.y - point.y) <= MarkupModel.sameSpot } == true)
        }
    }

    // MARK: Marks and notes

    /// Marks a thing in the shape in force.
    func add(_ mark: SelectionState.Mark) {
        level = SmartSelect.Cursor()
        (pointer, pointed) = (nil, nil)
        resting?.cancel()
        var mark = mark
        (mark.style, mark.color) = (state.marking?.style ?? .arrow, state.marking?.color)
        complete(&mark)
        state.marking?.marks.append(mark)
        state.marking?.hover = nil
        chooseColor()
        guard let count = state.marking?.marks.count else { return }
        history.append(.added(count - 1))
        edit(count - 1)
    }

    private func remove(_ index: Int) {
        state.marking?.marks.remove(at: index)
        // Later marks move up one.
        history = history.compactMap { step in
            guard let at = step.index else { return step }
            guard at != index else { return nil }
            guard at > index else { return step }
            return switch step {
            case .added(let index): .added(index - 1)
            case .moved(let index, let was): .moved(index - 1, was: was)
            case .hid: step
            }
        }
        chooseColor()
    }

    /// Gives a mark what its shape is drawn from: an arrow that points at its thing, or a
    /// pencil's line round it.
    private func complete(_ mark: inout SelectionState.Mark, without index: Int? = nil) {
        guard let marking = state.marking else { return }
        if mark.style == .arrow, mark.arrow == nil {
            mark.arrow = plan(without: index)?.arrow(at: local(mark.rect), note: marking.fewWords)
            mark.side = mark.arrow?.side
        } else if mark.style == .pencil, mark.stroke == nil {
            mark.stroke = Pencil.circle(round: mark.rect, unit: marking.radius, in: marking.rect)
        }
    }

    func undo() {
        closeNote()
        switch history.popLast() {
        case .added(let index): remove(index)
        case .moved(let index, var was):
            was.note = state.marking?.marks[index].note ?? ""
            state.marking?.marks[index] = was
        case .hid(let before):
            state.marking?.hidden = before
            cover()
        case nil: break
        }
    }

    /// Picks the tool for what comes next. The mark that is open is done with.
    func choose(_ tool: MarkupModel.Tool) {
        closeNote()
        switch tool {
        case .arrow: keep(.arrow)
        case .pencil: keep(.pencil)
        case .hide:
            state.marking?.hiding = true
            HideAim.warmUp()
            state.marking?.hover = nil
            state.marking?.choosingColor = false
        default: keep(boxStyle)
        }
    }

    /// Turns the open box into a highlight or back, and the ones that follow with it.
    func toggleHighlight() { change(to: state.marking?.shape == .highlight ? .outline : .highlight) }

    private func keep(_ style: Marker.Style) {
        if style == .outline || style == .highlight { boxStyle = style }
        state.marking?.style = style
        state.marking?.hiding = false
        state.marking?.hides = nil
        state.marking?.hover = nil
        UserDefaults.standard.set(style.rawValue, forKey: Setting.markStyle)
    }

    /// Changes the shape of the open mark and of those to come.
    func nextShape(back: Bool = false) {
        guard let marking = state.marking else { return }
        // From hiding it goes back to the shape used last.
        change(to: marking.hiding ? marking.style : marking.shape.next(back: back))
    }

    private func change(to style: Marker.Style) {
        guard let marking = state.marking else { return }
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
        Setting.numbersMarks = state.marking?.numbers == true
        moveField()
    }

    /// Nothing more is marked: what is left on screen is the picture.
    func finish() {
        closeNote()
        resting?.cancel()
        state.marking?.hover = nil
        state.marking?.hides = nil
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
            remove(index)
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
