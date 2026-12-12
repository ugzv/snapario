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
        didSet {
            if drag != nil, state.area != nil { updateDrag() } else { updateHover() }
        }
    }
    var bar: NSView?
    /// How far above the bottom of the screen the bar goes, clear of the Dock.
    var barBottom: CGFloat = 16
    var still: NSView?
    var frozenImage: CGImage?
    /// This screen's frame in AppKit's global space.
    var screenFrame: NSRect = .zero

    /// A drag: where the button went down, the first corner (which Space moves) and where the
    /// pointer last was.
    private var drag: (press: CGPoint, anchor: CGPoint, corner: CGPoint, snapping: Bool)?
    /// While Space moves a drag, where the pointer last was.
    private var movingFrom: CGPoint?
    /// The window a click would take part of, or all of.
    private var hovered: WindowProbe.AppWindow?
    private var cursor = SmartSelect.Cursor()
    private var requestedScopes = Set<pid_t>()
    private var scopes: [pid_t: String] = [:]
    var acceptedCorrection: PickHistory.Choice?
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
        updateHover()
        placeBar()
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
        // Tracking can exit while the shelf disappears under the live picker.
        let here = state.pointer != nil || (state.recording && NSMouseInRect(NSEvent.mouseLocation, screenFrame, false))
        bar?.isHidden = !here || state.area != nil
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
    func local(_ bounds: CGRect) -> CGRect {
        bounds.offsetBy(dx: -screenFrame.minX, dy: -(NSScreen.primaryHeight - screenFrame.maxY))
    }

    /// Works out what a click would take where the pointer is.
    private func updateHover(step: Int = 0) {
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
        var preference: Int?
        if !state.recording, !state.windowMode, let hovered, hovered.isOrdinary,
           windows.first(where: { $0.pid == hovered.pid && $0.isOrdinary })?.id == hovered.id {
            let pid = hovered.pid
            if requestedScopes.insert(pid).inserted {
                Task { [weak self] in
                    guard let self, let key = await SelectionLearning.scope(for: pid) else { return }
                    scopes[pid] = key
                    if !cursor.adjusted { updateHover() }
                }
            }
            preference = SelectionLearning.preferred(levels, source: scopes[pid])
        }
        guard let index = cursor.index(in: levels, step: step, preferred: preference) else {
            state.target = nil
            return
        }
        let whole = window != nil && index == levels.count - 1
        let candidate = SmartSelect.cut(index, of: levels).intersection(bounds).integral
        let kind = levels[index].kind
        let card = !whole && (kind == .picture || kind == .surface) ? cardBounds(near: candidate, within: window) : nil
        let rect = card?.rect ?? candidate
        var source: FrozenPicks.Source?
        if let hovered, !state.recording {
            if whole {
                source = .window(hovered.id)
            } else if !hovered.isOrdinary || windows.prefix(while: { $0.id != hovered.id }).contains(where: {
                local($0.bounds).intersects(rect)
            }) {
                // Keep the frozen screen for unobstructed content, including transient hover states.
                source = .element(hovered.id)
            }
        }
        state.target = SelectionState.Target(
            rect: rect,
            cornerRadius: card?.radius ?? levels[index].cornerRadius,
            window: whole ? hovered.map { .init(id: $0.id, name: $0.ownerName, pid: $0.pid) } : nil,
            source: source, sourceRect: source == nil ? nil : hovered.map { local($0.bounds) },
            hasLevels: levels.count > 1,
            frame: .selection(levels[index]),
            correction: cursor.adjusted && window != nil ? PickHistory.Choice(levels, selected: index) : nil,
            learned: preference == index, stepped: step != 0)
    }

    private func cardBounds(near rect: CGRect, within window: CGRect?) -> (rect: CGRect, radius: CGFloat)? {
        guard !state.recording, let frozenImage,
              let card = SmartSelect.card(near: rect, in: frozenImage, screen: bounds.size),
              (window ?? bounds).contains(card.rect) else { return nil }
        return card
    }

    /// One level larger, or smaller.
    private func step(_ by: Int) {
        if let marking {
            marking.step(by)
        } else if !state.windowMode {
            updateHover(step: by)
        }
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
    func take(_ pick: AreaCapture.Pick, pointingAt thing: SelectionState.Mark? = nil) {
        guard state.marksNext else {
            events?.done(pick, [])
            return
        }
        switch pick {
        case .area(let rect, _, _):
            mark(pick, in: flipped(rect), clearOf: thing?.rect)
        case .window(let id, let bounds):
            mark(pick, in: local(bounds), clearOf: thing?.rect)
            Task {
                guard let picture = await events?.picture(id)?.image, let rect = state.marking?.rect else { return }
                state.marking?.picture = picture
                // Its own things, without whatever was in front of it.
                let found = await Task.detached(priority: .userInitiated) { ScreenBoxes.find(in: picture, size: rect.size) }.value
                marking?.boxes = found.map { $0.offsetBy(dx: rect.minX, dy: rect.minY) }
            }
        }
        if let thing { marking?.add(thing) }
    }

    private func mark(_ pick: AreaCapture.Pick, in rect: CGRect, clearOf thing: CGRect? = nil) {
        picked = pick
        state.target = nil
        state.guides = []
        state.suggestion = nil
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
            var marker = Marker(mark.rect, on: marking.rect, cornerRadius: mark.cornerRadius)
            marker.style = mark.style
            marker.note = mark.note.trimmingCharacters(in: .whitespacesAndNewlines)
            return marker
        })
    }

    /// A click without a drag takes what is highlighted. With ⌥ or Mark, it points at it:
    /// the window around it is taken, with a box round the thing and its note ready to type.
    private func click() {
        guard let target = state.target else {
            if !state.batch.collecting && !state.recording { events?.done(nil, []) }
            return
        }
        if state.batch.collecting {
            state.batch.picks.toggle(screen: state.display, rect: target.rect, radius: target.cornerRadius,
                                     frame: target.frame, source: target.source, correction: target.correction)
            if let id = target.source?.id, state.batch.picks.items.contains(where: { $0.source?.id == id }) {
                Task { [events] in _ = await events?.picture(id) }
            }
            return
        }
        if !state.marksNext { acceptedCorrection = target.correction }
        if let id = target.window?.id, let hovered, hovered.id == id, hovered.isOrdinary || !state.recording {
            take(.window(id, hovered.bounds))
        } else if state.marksNext, let hovered {
            take(.window(hovered.id, hovered.bounds), pointingAt: .init(rect: target.rect, cornerRadius: target.cornerRadius))
        } else {
            take(.area(flipped(target.rect), target.frame, target.source?.id))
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
    private func snaps(_ event: NSEvent) -> Bool {
        UserDefaults.standard.on(Setting.snapEdges) && !event.modifierFlags.contains(.command)
    }

    private func endDrag() {
        drag = nil
        movingFrom = nil
        state.area = nil
        state.guides = []
        state.suggestion = nil
    }

    override func mouseDown(with event: NSEvent) {
        state.optionHeld = event.modifierFlags.contains(.option)
        if state.marking != nil {
            marking?.pressed(at: place(of: event), snapping: snaps(event))
            return
        }
        if event.modifierFlags.contains(.shift), !state.recording, !state.batch.collecting {
            events?.collect(true)
            guard state.batch.collecting else { return }
        }
        if state.batch.collecting && still == nil { NSSound.beep(); return }
        // A script's click has had no move before it.
        pointerMoved(to: place(of: event))
        if state.windowMode {
            if state.target != nil { click() }
            return
        }
        let point = place(of: event)
        drag = (point, point, point, snaps(event))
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
            drag.anchor = CGPoint(x: drag.anchor.x + point.x - last.x, y: drag.anchor.y + point.y - last.y)
            movingFrom = point
        }
        drag.corner = point
        drag.snapping = snaps(event)
        self.drag = drag
        state.target = nil
        state.pointer = point
        updateDrag()
        placeBar()
    }

    private func updateDrag() {
        guard let drag else { return }
        let area: CGRect
        if movingFrom == nil, drag.snapping {
            let window = windows.lazy.map { self.local($0.bounds) }.first { $0.contains(drag.press) }
            (area, state.guides, state.suggestion) = SmartSelect.crop(
                from: drag.anchor, to: drag.corner, in: boxes, window: window, bounds: bounds)
            if let card = cardBounds(near: area, within: window) {
                state.area = card.rect
                state.guides = []
                state.suggestion = nil
                return
            }
        } else {
            (area, state.guides, state.suggestion) = (CGRect(from: drag.anchor, to: drag.corner), [], nil)
        }
        state.area = area.intersection(bounds).integral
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
        state.suggestion = nil
        if state.batch.collecting {
            if area.width >= Self.minSide, area.height >= Self.minSide {
                state.batch.picks.toggle(screen: state.display, rect: area)
            }
            endDrag()
            pointerMoved(to: place(of: event))
            return
        }
        // A drag back to almost nothing is no pick, and nothing to mark.
        if area.width >= Self.minSide, area.height >= Self.minSide {
            take(.area(flipped(area)))
        } else if state.recording {
            endDrag()
            pointerMoved(to: place(of: event))
        } else {
            events?.done(nil, [])
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        events?.done(nil, [])
    }

    override func flagsChanged(with event: NSEvent) {
        state.optionHeld = event.modifierFlags.contains(.option)
        guard state.area != nil, let drag else { return }
        let snapping = snaps(event)
        guard drag.snapping != snapping else { return }
        self.drag?.snapping = snapping
        updateDrag()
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
        } else if state.recording, Key.returns.contains(event.keyCode), drag == nil {
            click()
        } else if state.batch.collecting && Key.returns.contains(event.keyCode) {
            events?.finishBatch()
        } else if state.batch.collecting && (event.keyCode == Key.backspace ||
            (event.modifierFlags.contains(.command) && event.charactersIgnoringModifiers == "z")) {
            state.batch.picks.undo()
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
