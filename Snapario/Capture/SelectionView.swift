import AppKit
import SnaparioCore
import SwiftUI

/// Takes the pointer and keyboard for the selection and records it in `state`; the SwiftUI
/// overlay draws from that.
final class SelectionView: NSView {
    let state = SelectionState()
    var events: SelectionEvents?
    var windows: [WindowProbe.AppWindow] = []
    var bar: NSView?
    /// How far above the bottom of the screen the bar goes, clear of the Dock.
    var barBottom: CGFloat = 16
    var still: NSView?
    /// This screen's frame in AppKit's global space.
    var screenFrame: NSRect = .zero

    private var start: NSPoint?
    /// The dragged area in this view's points, origin at the bottom left.
    private var selection: NSRect?
    private var hovered: WindowProbe.AppWindow?
    /// The pick being marked, and where the box now being drawn started.
    private var picked: AreaCapture.Pick?
    private var markStart: CGPoint?

    /// A drag smaller than this is a slip of the hand: no capture, and a mark on one spot.
    private static let minSide: CGFloat = 4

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

    // MARK: Window mode

    func setWindowMode(_ on: Bool) {
        guard state.marking == nil else { return }
        state.windowMode = on
        start = nil
        selection = nil
        state.area = nil
        updateHover()
        placeBar()
    }

    /// The bar is on the screen the pointer is on, and out of the way of a drag.
    func placeBar() {
        guard state.marking == nil else { return }
        bar?.isHidden = state.pointer == nil || state.area != nil
    }

    /// A window's bounds, in global top-left-origin points, in this screen's own.
    private func local(_ bounds: CGRect) -> CGRect {
        bounds.offsetBy(dx: -screenFrame.minX, dy: -(NSScreen.primaryHeight - screenFrame.maxY))
    }

    /// Finds the frontmost window under the pointer, if the pointer is on this screen.
    private func updateHover() {
        let pointer = NSEvent.mouseLocation
        let quartz = pointer.flippedOnMainScreen
        hovered = state.windowMode && !state.overBar && screenFrame.contains(pointer) ? windows.first { $0.bounds.contains(quartz) } : nil
        state.window = hovered.map { window in
            SelectionState.Target(id: window.id, rect: local(window.bounds), name: window.ownerName, pid: window.pid)
        }
    }

    override func mouseMoved(with event: NSEvent) {
        guard state.marking == nil else { return }
        let point = convert(event.locationInWindow, from: nil)
        state.pointer = flipped(point)
        state.overBar = bar?.frame.contains(point) == true
        updateHover()
        placeBar()
    }

    override func mouseEntered(with event: NSEvent) {
        mouseMoved(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        state.pointer = nil
        updateHover()
        placeBar()
    }

    // MARK: Picking

    /// Hands the pick over, or holds it to be marked first.
    func take(_ pick: AreaCapture.Pick) {
        guard state.marksNext else {
            events?.done(pick, [])
            return
        }
        switch pick {
        case .area(let rect): mark(pick, in: flipped(rect))
        case .window(let id, let bounds):
            mark(pick, in: local(bounds))
            Task { state.marking?.picture = await events?.picture(id) }
        }
    }

    private func mark(_ pick: AreaCapture.Pick, in rect: CGRect) {
        picked = pick
        state.marking = SelectionState.Marking(rect: rect)
        events?.marking(self)
        let bar = SelectionBarHost(rootView: MarkingBar(
            state: state, onUndo: { [weak self] in self?.undo() }, onDone: { [weak self] in self?.copyMarked() },
            onCancel: { [weak self] in self?.events?.done(nil, []) }))
        // Along the bottom, unless the pick reaches down there.
        add(bar: bar, atTop: rect.maxY > bounds.height - barBottom - bar.fittingSize.height)
        window?.makeFirstResponder(self)
    }

    private func copyMarked() {
        guard let picked, let marking = state.marking else { return }
        events?.done(picked, marking.marks.map { Marker($0, on: marking.rect) })
    }

    private func undo() {
        _ = state.marking?.marks.popLast()
    }

    #if DEBUG
    func markWindow(_ window: WindowProbe.AppWindow) {
        state.markChosen = true
        take(.window(window.id, window.bounds))
    }
    #endif

    // MARK: Input

    /// The box from where a mark was begun to the pointer, kept on the picture.
    private func box(from start: CGPoint, to event: NSEvent, in rect: CGRect) -> CGRect {
        let end = flipped(convert(event.locationInWindow, from: nil))
        return CGRect(from: start, to: end).intersection(rect)
    }

    override func mouseDown(with event: NSEvent) {
        if let marking = state.marking {
            let point = flipped(convert(event.locationInWindow, from: nil))
            markStart = marking.rect.contains(point) ? point : nil
            return
        }
        if state.windowMode {
            state.optionHeld = event.modifierFlags.contains(.option)
            if let hovered { take(.window(hovered.id, hovered.bounds)) }
            return
        }
        start = convert(event.locationInWindow, from: nil)
    }

    override func mouseDragged(with event: NSEvent) {
        if let marking = state.marking {
            if let markStart { state.marking?.draft = box(from: markStart, to: event, in: marking.rect) }
            return
        }
        guard let start else { return }
        let point = convert(event.locationInWindow, from: nil)
        let rect = NSRect(from: start, to: point).intersection(bounds).integral
        selection = rect
        state.area = flipped(rect)
        state.pointer = flipped(point)
        placeBar()
    }

    override func mouseUp(with event: NSEvent) {
        if let marking = state.marking {
            guard let begun = markStart else { return }
            markStart = nil
            state.marking?.draft = nil
            // Too small to be a box is a click on one spot.
            let drawn = box(from: begun, to: event, in: marking.rect)
            let spot = CGRect(origin: begun, size: .zero)
            state.marking?.marks.append(drawn.width > Self.minSide && drawn.height > Self.minSide ? drawn : spot)
            return
        }
        guard !state.windowMode, start != nil else { return }
        start = nil
        state.optionHeld = event.modifierFlags.contains(.option)
        // A slip of the hand is no pick, and nothing to mark.
        if let selection, selection.width >= Self.minSide, selection.height >= Self.minSide {
            take(.area(selection))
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

    override func keyDown(with event: NSEvent) {
        if event.keyCode == Key.escape {
            events?.done(nil, [])
        } else if state.marking != nil {
            let undoes = event.keyCode == Key.backspace
                || event.modifierFlags.contains(.command) && event.charactersIgnoringModifiers == "z"
            if Key.returns.contains(event.keyCode) { copyMarked() } else if undoes { undo() }
        } else if event.keyCode == Key.space {
            // Repeats count: Space may have gone down before the screen was frozen.
            if !state.windowMode { events?.windowMode(true) }
        } else {
            super.keyDown(with: event)
        }
    }

    override func keyUp(with event: NSEvent) {
        if event.keyCode == Key.space { events?.windowMode(false) } else { super.keyUp(with: event) }
    }
}
