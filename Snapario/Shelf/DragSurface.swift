import AppKit
import SnaparioCore
import SwiftUI

/// What the pointer is over in a set's row.
enum RowHover: Equatable {
    case outside
    /// On the heading, above the pictures: a drag takes the whole set.
    case row
    /// On one picture: a drag takes that one.
    case item(UUID)
}

/// A clear layer on top of a whole set row that handles every pointer action there: hover,
/// drag, double-click and the menu. It works out by position whether the pointer is on one
/// picture or on the row.
///
/// One AppKit view does all of this because layered SwiftUI views left dead zones (a drag
/// started on the label went nowhere), and SwiftUI's own drag cannot carry several files with
/// a preview for each or report whether the drop was accepted.
struct DragSurface: NSViewRepresentable {
    let items: [ShelfItem]
    let store: ShelfStore
    let onHover: (RowHover) -> Void

    func makeNSView(context: Context) -> DragSurfaceView {
        let view = DragSurfaceView()
        // Without clipping, every row's visibleRect can span the whole scroll view.
        // Let AppKit move one tracking area with the row, preserving enter/exit pairs.
        view.clipsToBounds = true
        view.addTrackingArea(NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: view))
        return view
    }

    func updateNSView(_ view: DragSurfaceView, context: Context) {
        view.items = items
        view.store = store
        view.onHover = onHover
        // Said until it has been done once.
        let known = UserDefaults.standard.bool(forKey: items.count > 1 ? Setting.draggedSet : Setting.draggedOne)
        view.toolTip = known ? nil : items.count > 1
            ? "Drag one into any app, or drag the heading for all \(items.count)."
            : items.first?.kind == .image ? "Drag it into any app. Double-click to edit." : "Drag it into any app."
    }
}

final class DragSurfaceView: NSView, NSDraggingSource {
    var items: [ShelfItem] = []
    var store: ShelfStore?
    var onHover: ((RowHover) -> Void)?

    private var mouseDownEvent: NSEvent?
    /// What the current press would drag: one picture, or the whole set.
    private var pressed: [ShelfItem] = []
    /// Turns the thumbnails into the pictures in the hand, as a drag begins.
    private struct Gathering {
        let link: CADisplayLink
        let session: NSDraggingSession
        let lifts: [String: DragLift]
        let grabbed: CGPoint
        let began = CACurrentMediaTime()
    }
    private var gathering: Gathering? {
        didSet { oldValue?.link.invalidate() }
    }
    private(set) var hover: RowHover = .outside

    private static let cornerRadius: CGFloat = 7
    private static let fallbackSize: CGFloat = 52
    /// The pointer must travel this far before a press becomes a drag.
    private static let dragThreshold: CGFloat = 3

    // The panel never becomes the active window, so the first click must count.
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override var mouseDownCanMoveWindow: Bool { false }

    // MARK: Finding what is under the pointer

    /// The frame of an item's picture, or of its line, in this view's coordinates, if it is
    /// on screen in this window.
    private func frame(of item: ShelfItem, line: Bool = false) -> NSRect? {
        guard let cell = CellMarker.view(of: item.id, line: line, in: window) else { return nil }
        return convert(cell.bounds, from: cell)
    }

    /// The picture the pointer is on, or the nearest one when it is in a gap, beside a short
    /// row or in the margin under the pictures. Only above them, on the heading, is it on no
    /// picture, so what lights up is what a press would take.
    private func item(at point: NSPoint) -> ShelfItem? {
        // A file's whole line stands for it, and holds its small picture.
        let placed = items.compactMap { item in (frame(of: item, line: true) ?? frame(of: item)).map { (item, $0) } }
        return Cells.cell(at: point, in: placed.map(\.1), yUp: !isFlipped).map { placed[$0].0 }
    }

    #if DEBUG
    /// For the click-through check: true when a press at this window point would take one picture.
    func wouldDragOne(at windowPoint: NSPoint) -> Bool {
        item(at: convert(windowPoint, from: nil)) != nil
    }
    #endif

    // MARK: Hover

    private func setHover(_ new: RowHover) {
        guard new != hover else { return }
        hover = new
        onHover?(new)
    }

    func clearHover() {
        (window as? ShelfPanel)?.preview.stopPointing()
        setHover(.outside)
    }

    func updateHover(at location: NSPoint) {
        guard let panel = window as? ShelfPanel, panel.isShown else { return }
        let point = convert(location, from: nil)
        guard visibleRect.contains(point) else { return leaveRow() }
        panel.hoveredRow = self
        guard !panel.scrolling else { return }
        let hit = item(at: point)
        panel.preview.point(at: hit)
        setHover(hit.map { .item($0.id) } ?? .row)
    }

    var pointedItemID: UUID? {
        guard let window else { return nil }
        let point = convert(window.mouseLocationOutsideOfEventStream, from: nil)
        return visibleRect.contains(point) ? item(at: point)?.id : nil
    }

    private func leaveRow() {
        if let panel = window as? ShelfPanel, panel.hoveredRow === self { panel.hoveredRow = nil }
    }

    override func viewWillMove(toWindow newWindow: NSWindow?) {
        if newWindow == nil {
            gathering = nil
            leaveRow()
        }
        super.viewWillMove(toWindow: newWindow)
    }

    override func mouseEntered(with event: NSEvent) { updateHover(at: event.locationInWindow) }
    override func mouseMoved(with event: NSEvent) { updateHover(at: event.locationInWindow) }
    override func mouseExited(with event: NSEvent) { leaveRow() }

    // MARK: Press and drag

    override func mouseDown(with event: NSEvent) {
        (window as? ShelfPanel)?.preview.stopPointing()
        let hit = item(at: convert(event.locationInWindow, from: nil))
        if let hit, let store, event.modifierFlags.contains(.command) {
            store.toggleSelection(hit.id)
            mouseDownEvent = nil
            pressed = []
            return
        }
        mouseDownEvent = event
        if let hit, let store, store.selected.contains(hit.id) {
            pressed = store.selection
        } else {
            pressed = hit.map { [$0] } ?? items
        }
    }

    override func mouseUp(with event: NSEvent) {
        // A drag or Command-click already consumed the press.
        guard let down = mouseDownEvent, let store else { return }
        mouseDownEvent = nil
        let hit = item(at: convert(event.locationInWindow, from: nil))
        let clicked = event.clickCount == 1 && hit != nil && item(at: convert(down.locationInWindow, from: nil))?.id == hit?.id
        if let hit, clicked, !store.selected.isEmpty {
            // With one picked, a plain click picks more.
            store.toggleSelection(hit.id)
        } else if let hit, hit.kind == .video {
            if clicked { store.onPreview?(hit) }
        } else if event.clickCount == 2, let first = hit ?? pressed.first {
            MarkerEditor.open(store.item(first.id) ?? first, store: store)
        }
    }

    override func mouseDragged(with event: NSEvent) {
        guard let down = mouseDownEvent, !pressed.isEmpty else { return }
        let from = down.locationInWindow, to = event.locationInWindow
        guard hypot(to.x - from.x, to.y - from.y) >= Self.dragThreshold else { return }
        mouseDownEvent = nil

        let pointer = convert(to, from: nil)
        // The dressed-up picture when there is one: markers, notes and the context strip. A
        // picture whose hidden parts could not be covered stays behind.
        guard let store else { return }
        let handed = pressed.compactMap { entry in
            store.item(entry.id).flatMap { item in store.fileURL(for: item).map { (item: item, url: $0) } }
        }
        guard handed.count == pressed.count else {
            store.show(toast: "Not ready yet. Try again in a moment.")
            return
        }
        pressed = handed.map(\.item)
        let scale = window?.backingScaleFactor ?? 2
        let lifts = handed.enumerated().map { place, entry in
            // Each starts on top of its own thumbnail, so it lifts from where it sits.
            let size = Self.fallbackSize
            let start = frame(of: entry.item)
                ?? NSRect(x: pointer.x - size / 2, y: pointer.y - size / 2, width: size, height: size)
            return DragLift(file: entry.url, start: start, thumbnail: Self.preview(of: entry.item, size: start.size, scale: scale),
                            face: store.face(of: entry.item), place: place, count: handed.count, grabbedAt: pointer, scale: scale)
        }
        let calm = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        let start: CGFloat = calm ? 1 : 0
        let dragItems = lifts.map { lift in
            let dragItem = NSDraggingItem(pasteboardWriter: lift.file as NSURL)
            dragItem.setDraggingFrame(lift.frame(at: start, pointer: pointer, grabbed: pointer, flipped: isFlipped), contents: lift.image(at: start))
            return dragItem
        }
        let session = beginDraggingSession(with: dragItems, event: event, source: self)
        session.animatesToStartingPositionsOnCancelOrFail = !calm
        store.dragging = Set(pressed.map(\.id))
        guard !calm else { session.draggingFormation = .none; return }
        // The pile macOS makes holds several together until `gather` has them.
        session.draggingFormation = lifts.count > 1 ? .pile : .none
        let link = displayLink(target: self, selector: #selector(gather(_:)))
        let byPath = Dictionary(lifts.map { ($0.file.path, $0) }, uniquingKeysWith: { first, _ in first })
        gathering = Gathering(link: link, session: session, lifts: byPath, grabbed: pointer)
        link.add(to: .main, forMode: .common)
    }

    /// Turns the thumbnails into the pictures being handed over, gathered under the pointer.
    /// Should the drag not hand its items back, it goes on with the thumbnails as macOS piles them.
    @objc private func gather(_ link: CADisplayLink) {
        guard let drag = gathering, let window else { gathering = nil; return }
        let progress = min(1, max(0, (link.targetTimestamp - drag.began) / DragLift.time))
        let eased = 1 - pow(1 - progress, 3)
        let pointer = convert(window.mouseLocationOutsideOfEventStream, from: nil)
        var reached = false
        drag.session.enumerateDraggingItems(options: [], for: self, classes: [NSURL.self], searchOptions: [:]) { item, _, _ in
            guard let file = item.item as? URL, let lift = drag.lifts[file.path] else { return }
            reached = true
            let frame = lift.frame(at: eased, pointer: pointer, grabbed: drag.grabbed, flipped: self.isFlipped)
            item.setDraggingFrame(frame, contents: lift.image(at: eased))
        }
        if reached { drag.session.draggingFormation = .none }
        // A picture that goes out as it is did not change in the hand.
        if reached, progress >= 1, drag.lifts.values.contains(where: { $0.face != nil }) { Trackpad.dressed() }
        if !reached || progress >= 1 { gathering = nil }
    }

    /// The thumbnail drawn the way the shelf shows it: the same part of the picture, corners
    /// rounded. `scale` is the screen's pixels to a point.
    static func preview(of item: ShelfItem, size: NSSize, scale: CGFloat) -> NSImage {
        let made = ThumbnailCache.shared.cached(for: item.url, hiding: item.covered)
        let source = made?.image ?? NSWorkspace.shared.icon(forFile: item.url.path)
        let frame = made.flatMap { $0.isIcon ? nil : Cells.frame(of: CellShape(aspect: $0.aspect, trueSize: item.trueSize(scale: scale)), in: size) }
            ?? Cells.iconFrame(in: size)
        // Flipped, so the frame's top left origin means the same here as on the shelf.
        return NSImage(size: size, flipped: true) { rect in
            NSBezierPath(roundedRect: rect, xRadius: cornerRadius, yRadius: cornerRadius).addClip()
            NSColor.quaternarySystemFill.setFill()
            rect.fill()
            source.draw(in: frame, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: [.interpolation: NSImageInterpolation.high.rawValue])
            return true
        }
    }

    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        .copy
    }

    func draggingSession(_ session: NSDraggingSession, endedAt screenPoint: NSPoint, operation: NSDragOperation) {
        gathering = nil
        store?.dragging = []
        let dragged = pressed
        pressed = []
        guard !operation.isEmpty else { return }
        // A drop back onto the shelf is not a use.
        if let window, window.frame.contains(screenPoint) { return }
        Trackpad.delivered()
        UserDefaults.standard.set(true, forKey: dragged.count > 1 ? Setting.draggedSet : Setting.draggedOne)
        store?.selected.removeAll { id in dragged.contains { $0.id == id } }
        store?.didDragOut(dragged, into: WindowProbe.app(at: screenPoint))
    }

    // MARK: Menu, the way to do the same without dragging

    override func menu(for event: NSEvent) -> NSMenu? {
        guard let store, !items.isEmpty else { return nil }
        guard let hit = item(at: convert(event.locationInWindow, from: nil)) else { return ItemMenu.of(items, store: store) }
        return ItemMenu.of(store.selected.contains(hit.id) ? store.selection : [hit], store: store)
    }
}
