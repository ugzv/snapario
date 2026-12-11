import AppKit
import SnaparioCore
import SwiftUI

/// Takes the pointer and keyboard for the selection and records it in `state`; the SwiftUI
/// overlay draws from that.
final class SelectionView: NSView {
    let state = SelectionState()
    var events: SelectionEvents?
    /// Other apps' windows, menus and popovers, front to back.
    var windows: [WindowProbe.AppWindow] = []
    /// What was seen on this screen's frozen picture, in the overlay's points. It arrives a
    /// moment after the overlay opens.
    var boxes: [ScreenBox] = [] {
        didSet { updateHover() }
    }
    var bar: NSView?
    /// How far above the bottom of the screen the bar goes, clear of the Dock.
    var barBottom: CGFloat = 16
    var still: NSView?
    /// This screen's frame in AppKit's global space.
    var screenFrame: NSRect = .zero

    /// A drag: where the button went down, the first corner and the one following the pointer.
    private var drag: (press: CGPoint, anchor: CGPoint, corner: CGPoint)?
    /// While Space moves a drag, where the pointer last was.
    private var movingFrom: CGPoint?
    /// The window a click would take part of, or all of.
    private var hovered: WindowProbe.AppWindow?
    /// The pick scrolling counts from, and how many levels it has been scrolled from it.
    private var likely: CGRect?
    private var steps = 0
    private var scrolled: CGFloat = 0
    /// The pick being marked, once made, and what is marked on it.
    private var picked: AreaCapture.Pick?
    private var marking: SelectionMarking?

    /// A drag smaller than this is a slip of the hand: a click, and a mark on one spot.
    static let minSide: CGFloat = 4

    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: .crosshair)
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        // Always active: only one screen's panel is key, but each must follow the pointer.
        addTrackingArea(NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    /// The overlay draws from the top left; AppKit counts from the bottom left.
    private func flipped(_ point: NSPoint) -> CGPoint {
        CGPoint(x: point.x, y: bounds.height - point.y)
    }

    private func flipped(_ rect: NSRect) -> CGRect {
        CGRect(x: rect.minX, y: bounds.height - rect.maxY, width: rect.width, height: rect.height)
    }

    /// An event's place in the overlay's points.
    private func place(of event: NSEvent) -> CGPoint {
        flipped(convert(event.locationInWindow, from: nil))
    }

    /// Puts a bar in the middle, along the bottom or the top, in place of the one there.
    func add<Bar: View>(bar host: SelectionBarHost<Bar>, atTop: Bool) {
        bar?.removeFromSuperview()
        let size = host.fittingSize
        host.frame = NSRect(
            x: (bounds.width - size.width) / 2, y: atTop ? bounds.height - size.height - 40 : barBottom,
            width: size.width, height: size.height)
        addSubview(host)
        bar = host
    }

    /// A video has to see the screen live, so the frozen one is put aside for it.
    func setRecording(_ recording: Bool) {
        state.recording = recording
        still?.isHidden = recording
    }

    // MARK: Pointing

    func setWindowMode(_ on: Bool) {
        guard state.marking == nil else { return }
        state.windowMode = on
        endDrag()
        updateHover()
        placeBar()
    }

    /// The bar is on the screen the pointer is on, and out of the way of a drag.
    func placeBar() {
        guard state.marking == nil else { return }
        bar?.isHidden = state.pointer == nil || state.area != nil
    }

    /// The pointer is at `point`, in the overlay's points, or on another screen.
    func pointerMoved(to point: CGPoint?) {
        guard state.marking == nil else { return }
        state.pointer = point
        state.overBar = point.map { bar?.frame.contains(CGPoint(x: $0.x, y: bounds.height - $0.y)) == true } ?? false
        updateHover()
        placeBar()
    }

    /// A window's bounds, in global top-left-origin points, in this screen's own.
    private func local(_ bounds: CGRect) -> CGRect {
        bounds.offsetBy(dx: -screenFrame.minX, dy: -(NSScreen.primaryHeight - screenFrame.maxY))
    }

    /// Works out what a click would take where the pointer is.
    private func updateHover() {
        guard state.marking == nil, drag == nil, !state.overBar, let point = state.pointer else {
            state.target = nil
            return
        }
        let global = CGPoint(x: point.x + screenFrame.minX, y: point.y + NSScreen.primaryHeight - screenFrame.maxY)
        hovered = windows.first { $0.bounds.contains(global) }
        let window = hovered.map { local($0.bounds).intersection(bounds) }
        let levels = state.windowMode
            ? window.map { [ScreenBox($0, .surface)] } ?? []
            : SmartSelect.levels(at: point, in: boxes, window: window)
        guard !levels.isEmpty else {
            state.target = nil
            return
        }
        let first = SmartSelect.likely(levels)
        if levels[first].rect != likely {
            likely = levels[first].rect
            steps = 0
        }
        steps = min(max(steps, -first), levels.count - 1 - first)
        let index = first + steps
        let whole = window != nil && index == levels.count - 1
        state.target = SelectionState.Target(
            rect: SmartSelect.cut(index, of: levels).intersection(bounds).integral,
            window: whole ? hovered.map { .init(id: $0.id, name: $0.ownerName, pid: $0.pid) } : nil,
            hasLevels: levels.count > 1)
    }

    /// One level larger, or smaller.
    private func step(_ by: Int) {
        guard state.marking == nil, !state.windowMode else { return }
        steps += by
        updateHover()
    }

    override func mouseMoved(with event: NSEvent) {
        if state.marking != nil {
            marking?.moved(to: place(of: event))
        } else {
            pointerMoved(to: place(of: event))
        }
    }

    override func mouseEntered(with event: NSEvent) {
        mouseMoved(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        pointerMoved(to: nil)
    }

    override func scrollWheel(with event: NSEvent) {
        // Fingers up, or the wheel rolled away, is larger, whichever way scrolling is set.
        let delta = event.isDirectionInvertedFromDevice ? -event.scrollingDeltaY : event.scrollingDeltaY
        guard event.momentumPhase == [] else { return }
        // A trackpad sends many small steps, a wheel one for each notch.
        guard event.hasPreciseScrollingDeltas else {
            if delta != 0 { step(delta > 0 ? 1 : -1) }
            return
        }
        scrolled += delta
        if abs(scrolled) >= 24 {
            step(scrolled > 0 ? 1 : -1)
            scrolled = 0
        }
    }

    // MARK: Picking

    /// Hands the pick over, or holds it to be marked first, with a box round `thing` if given.
    func take(_ pick: AreaCapture.Pick, pointingAt thing: CGRect? = nil) {
        guard state.marksNext else {
            events?.done(pick, [])
            return
        }
        switch pick {
        case .area(let rect):
            mark(pick, in: flipped(rect), clearOf: thing)
        case .window(let id, let bounds):
            mark(pick, in: local(bounds))
            Task {
                guard let picture = await events?.picture(id), let rect = state.marking?.rect else { return }
                state.marking?.picture = picture
                // Its own things, without whatever was in front of it.
                let found = await Task.detached(priority: .userInitiated) { ScreenBoxes.find(in: picture, size: rect.size) }.value
                marking?.boxes = found.map { ScreenBox($0.rect.offsetBy(dx: rect.minX, dy: rect.minY), $0.kind) }
            }
        }
        if let thing { marking?.add(thing) }
    }

    private func mark(_ pick: AreaCapture.Pick, in rect: CGRect, clearOf thing: CGRect? = nil) {
        picked = pick
        state.target = nil
        state.guides = []
        state.marking = SelectionState.Marking(rect: rect)
        marking = SelectionMarking(
            state: state, view: self, boxes: boxes.filter { rect.insetBy(dx: -3, dy: -3).contains($0.rect) },
            onCopy: { [weak self] in self?.copyMarked() })
        events?.marking(self)
        let bar = SelectionBarHost(rootView: MarkingBar(
            state: state, onUndo: { [weak self] in self?.marking?.undo() }, onDone: { [weak self] in self?.copyMarked() },
            onCancel: { [weak self] in self?.events?.done(nil, []) }))
        // Along the far side from what is pointed at, or else along the bottom unless the
        // pick reaches down there.
        add(bar: bar, atTop: thing.map { $0.midY > bounds.height / 2 } ?? (rect.maxY > bounds.height - barBottom - bar.fittingSize.height))
        window?.makeFirstResponder(self)
    }

    private func copyMarked() {
        guard let picked, let marking = state.marking else { return }
        events?.done(picked, marking.marks.map { mark in
            var marker = Marker(mark.rect, on: marking.rect)
            marker.note = mark.note.trimmingCharacters(in: .whitespacesAndNewlines)
            return marker
        })
    }

    /// A click without a drag takes what is highlighted. With ⌥ or Mark, it points at it:
    /// the window around it is taken, with a box round the thing and its note ready to type.
    private func click() {
        guard let target = state.target else {
            events?.done(nil, [])
            return
        }
        if let id = target.window?.id, let hovered, hovered.id == id, hovered.isOrdinary {
            take(.window(id, hovered.bounds))
        } else if state.marksNext, target.window == nil, let hovered {
            let around = local(hovered.bounds).intersection(bounds)
            take(.area(flipped(around)), pointingAt: target.rect)
        } else {
            take(.area(flipped(target.rect)))
        }
    }

    #if DEBUG
    func markWindow(_ window: WindowProbe.AppWindow) {
        state.markChosen = true
        take(.window(window.id, window.bounds))
    }
    #endif

    // MARK: Input

    /// ⌘ held lets an edge go anywhere.
    private func snaps(_ event: NSEvent) -> Bool { !event.modifierFlags.contains(.command) }

    private func endDrag() {
        drag = nil
        movingFrom = nil
        state.area = nil
        state.guides = []
    }

    override func mouseDown(with event: NSEvent) {
        state.optionHeld = event.modifierFlags.contains(.option)
        if state.marking != nil {
            marking?.pressed(at: place(of: event), snapping: snaps(event))
            return
        }
        // A script's click has had no move before it.
        pointerMoved(to: place(of: event))
        if state.windowMode {
            if state.target != nil { click() }
            return
        }
        let point = place(of: event)
        let anchor = snaps(event) ? SmartSelect.snap(point, from: nil, to: boxes).point : point
        drag = (point, anchor, anchor)
    }

    override func mouseDragged(with event: NSEvent) {
        if state.marking != nil {
            marking?.dragged(to: place(of: event), snapping: snaps(event))
            return
        }
        guard var drag else { return }
        let point = place(of: event)
        if state.area == nil, hypot(point.x - drag.press.x, point.y - drag.press.y) < Self.minSide { return }
        if let last = movingFrom {
            let (dx, dy) = (point.x - last.x, point.y - last.y)
            drag.anchor = CGPoint(x: drag.anchor.x + dx, y: drag.anchor.y + dy)
            drag.corner = CGPoint(x: drag.corner.x + dx, y: drag.corner.y + dy)
            movingFrom = point
            state.guides = []
        } else if snaps(event) {
            (drag.corner, state.guides) = SmartSelect.snap(point, from: drag.anchor, to: boxes)
        } else {
            (drag.corner, state.guides) = (point, [])
        }
        self.drag = drag
        state.area = CGRect(from: drag.anchor, to: drag.corner).intersection(bounds).integral
        state.target = nil
        state.pointer = point
        placeBar()
    }

    override func mouseUp(with event: NSEvent) {
        if state.marking != nil {
            marking?.released(at: place(of: event), snapping: snaps(event))
            return
        }
        guard !state.windowMode, drag != nil else { return }
        state.optionHeld = event.modifierFlags.contains(.option)
        guard let area = state.area else {
            drag = nil
            updateHover()
            click()
            return
        }
        drag = nil
        movingFrom = nil
        state.guides = []
        // A drag back to almost nothing is no pick, and nothing to mark.
        if area.width >= Self.minSide, area.height >= Self.minSide {
            take(.area(flipped(area)))
        } else {
            events?.done(nil, [])
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        events?.done(nil, [])
    }

    override func flagsChanged(with event: NSEvent) {
        state.optionHeld = event.modifierFlags.contains(.option)
    }

    /// ⌘↩ copies at once, also while a note is being typed.
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        guard state.marking != nil, Key.returns.contains(event.keyCode), event.modifierFlags.contains(.command)
        else { return super.performKeyEquivalent(with: event) }
        copyMarked()
        return true
    }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == Key.escape {
            events?.done(nil, [])
        } else if state.marking != nil {
            let undoes = event.keyCode == Key.backspace
                || event.modifierFlags.contains(.command) && event.charactersIgnoringModifiers == "z"
            if Key.returns.contains(event.keyCode) { copyMarked() } else if undoes { marking?.undo() }
        } else if event.keyCode == Key.space {
            // Pressed during a drag it moves the area, as it does in macOS. Repeats count:
            // Space may have gone down before the screen was frozen.
            if state.area != nil {
                movingFrom = movingFrom ?? state.pointer
            } else if !state.windowMode {
                events?.windowMode(true)
            }
        } else if event.keyCode == Key.up {
            step(1)
        } else if event.keyCode == Key.down {
            step(-1)
        } else {
            super.keyDown(with: event)
        }
    }

    override func keyUp(with event: NSEvent) {
        guard event.keyCode == Key.space else { return super.keyUp(with: event) }
        if movingFrom != nil { movingFrom = nil } else { events?.windowMode(false) }
    }
}
