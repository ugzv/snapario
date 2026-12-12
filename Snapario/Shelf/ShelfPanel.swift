import AppKit
import AVKit
import SwiftUI
import SnaparioCore

/// Only typing in search takes keyboard focus. A drag leaves the destination active.
final class ShelfPanel: NSPanel {
    private let layout: ShelfLayout
    private var previewKey: HotKey?
    private var previewTimeout: Task<Void, Never>?
    private var previewID: UUID?
    private var preview: NSPanel?
    var onHide: (() -> Void)?

    weak var hoveredRow: DragSurfaceView? {
        didSet {
            if oldValue !== hoveredRow { oldValue?.clearHover() }
        }
    }

    /// A heading can slide past the pointer and stop on a picture in the same row.
    /// No mouse move or row boundary crossing tells us where the scroll ended.
    var scrolling = false {
        didSet {
            guard scrolling != oldValue else { return }
            if scrolling { hoveredRow?.clearHover() }
            else { hoveredRow?.updateHover(at: mouseLocationOutsideOfEventStream) }
        }
    }

    /// Bind Space only while the pointer is over a picture. The shelf must
    /// leave keyboard focus with the destination app during an ordinary drag.
    func point(at item: ShelfItem?) {
        let id = item?.kind == .image && item?.awaitingCheck != true ? item?.id : nil
        guard previewID != id else { return }
        stopPointing()
        guard let id, isShown, !searching, !isKeyWindow, NSApp.keyWindow == nil, preview?.isVisible != true else { return }
        previewID = id
        // A parked pointer must not keep taking spaces from another app.
        previewTimeout = Task { [weak self] in
            try? await Task.sleep(for: .seconds(3))
            if !Task.isCancelled { self?.stopPointing() }
        }
        previewKey = HotKey(.preview) { [weak self] in
            guard let self else { return }
            stopPointing()
            guard isShown, let row = hoveredRow, row.window === self, let store = row.store,
                  let item = store.item(id), row.pointedItemID == id else { return }
            showPreview(item, store: store)
        }
    }

    func stopPointing() {
        previewTimeout?.cancel()
        previewTimeout = nil
        previewKey?.cancel()
        previewKey = nil
        previewID = nil
    }

    func showPreview(_ item: ShelfItem, store: ShelfStore) {
        stopPointing()
        guard item.kind != .file, item.awaitingCheck != true else { return }
        preview?.close()
        let visible = (screen ?? Self.pointerScreen).visibleFrame
        var size = CGSize(width: min(visible.width * 0.84, 1200), height: min(visible.height * 0.86, 900))
        if item.kind == .video, let pixels = item.trueSize(scale: 1) {
            size = AVMakeRect(aspectRatio: pixels, insideRect: CGRect(origin: .zero, size: size)).size
            size.width = max(size.width, 320)
            size.height = max(size.height, 180)
        }
        let panel = PreviewPanel(contentRect: CGRect(origin: .zero, size: size),
                                 styleMask: [.titled, .closable, .resizable, .nonactivatingPanel], backing: .buffered, defer: true)
        panel.title = item.outgoingTitle
        panel.level = .floating
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        if item.kind == .video {
            let view = AVPlayerView()
            view.player = AVPlayer(url: item.url)
            panel.contentView = view
            view.player?.play()
        } else {
            panel.minSize = CGSize(width: 550, height: 330)
            panel.contentView = NSHostingView(rootView: MarkerEditor(item: item, store: store, window: panel, preview: true))
        }
        panel.setContentSize(size)
        panel.setFrameOrigin(NSPoint(x: visible.midX - size.width / 2, y: visible.midY - size.height / 2))
        preview = panel
        panel.makeKeyAndOrderFront(nil)
    }

    var hasPreview: Bool { preview?.isVisible == true }
    /// On a small screen the shelf's top sits this share of the screen's height below the
    /// menu bar: clear of notifications, and of the toolbars along a window's top.
    private static let smallScreenDrop: CGFloat = 0.16
    /// How far from the pointer the window's corner lands. The glass starts a little further in.
    private static let pointerGap: CGFloat = 6
    /// The shelf rises this far as it fades in.
    private static let rise: CGFloat = 8

    /// True from `show` until `hide`, even while the fade-out is still running.
    private(set) var isShown = false
    /// True while the shelf is up because the user asked for it, with the shortcut or the
    /// icon. Such a shelf waits much longer before it leaves unused.
    private(set) var openedByHand = false

    /// The area of the capture that is about to land on the shelf, in AppKit screen points.
    /// The shelf then opens beside it instead of on top of it. Used once.
    var justCaptured: NSRect?
    /// Where the shelf's top left was when a drag on its grabber began.
    private var handMoveFrom: NSPoint?
    /// The glass sits this far inside the window, which leaves room for its shadow.
    static let glassInset: CGFloat = 14
    private static let spotsKey = "shelfSpots"

    private static func key(of screen: NSScreen) -> String {
        "\(Int(screen.frame.width))x\(Int(screen.frame.height))"
    }

    /// Where the user last dragged the shelf to on a screen of this size, as shares of it
    /// from its top left. A shelf that was put somewhere by hand comes back there. Each size
    /// of screen keeps its own: a place picked on a wide monitor means nothing on a laptop.
    private static func savedSpot(on screen: NSScreen) -> CGPoint? {
        guard let pair = UserDefaults.standard.dictionary(forKey: spotsKey)?[key(of: screen)] as? [Double], pair.count == 2
        else { return nil }
        return CGPoint(x: pair[0], y: pair[1])
    }

    static var hasSavedSpot: Bool {
        UserDefaults.standard.dictionary(forKey: spotsKey)?.isEmpty == false
    }

    static func forgetSpot() {
        UserDefaults.standard.removeObject(forKey: spotsKey)
    }

    /// Call when a drag on the grabber begins.
    func handMoveBegan() {
        handMoveFrom = NSPoint(x: frame.minX, y: frame.maxY)
    }

    /// Remembers the place once the shelf has really been dragged somewhere. Growing or
    /// shrinking keeps the top left where it is, so that never counts as a move.
    private func rememberSpotIfMovedByHand() {
        guard let from = handMoveFrom, let screen,
              hypot(frame.minX - from.x, frame.maxY - from.y) > 4
        else { return }
        let area = screen.visibleFrame
        var spots = UserDefaults.standard.dictionary(forKey: Self.spotsKey) ?? [:]
        spots[Self.key(of: screen)] = [Double((frame.minX - area.minX) / area.width), Double((area.maxY - frame.maxY) / area.height)]
        UserDefaults.standard.set(spots, forKey: Self.spotsKey)
    }

    init(rootView: some View, layout: ShelfLayout) {
        self.layout = layout
        super.init(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        isFloatingPanel = true
        level = .floating
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        hidesOnDeactivate = false
        // The SwiftUI content draws the glass shape, so the window itself is clear.
        makeClear()
        animationBehavior = .none

        // The panel sizes itself from the content (see `fit`).
        let host = NSHostingView(rootView: rootView.onGeometryChange(for: CGSize.self, of: \.size) { [weak self] size in
            self?.fit(size)
        }.frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading))
        host.leaveWindowAlone()
        contentView = host
        setContentSize(host.fittingSize)
        NotificationCenter.default.addObserver(forName: NSWindow.didMoveNotification, object: self, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.rememberSpotIfMovedByHand() }
        }
        // A screen was unplugged, or the lid shut, with the shelf up.
        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.fitScreen() }
        }
    }

    /// The screen being worked on.
    private static var pointerScreen: NSScreen { NSScreen.underPointer ?? NSScreen.screens[0] }

    /// True while the shelf is up on a screen other than the one being worked on.
    private var isElsewhere: Bool { isShown && screen?.frame != Self.pointerScreen.frame }

    /// Takes on the sizes that suit this screen, and lays the content out for them at once,
    /// so a place can be worked out from the size the shelf will really have.
    private func adopt(_ screen: NSScreen) {
        layout.small = ShelfLayout.isSmall(screen)
        layout.screenHeight = screen.visibleFrame.height
        contentView?.layoutSubtreeIfNeeded()
        applyContentSize()
    }

    private func fitScreen() {
        guard isShown else { return }
        adopt(screen ?? NSScreen.screens[0])
        setFrame(frame(topLeft: NSPoint(x: frame.minX, y: frame.maxY), size: frame.size), display: true)
    }

    private var searching = false
    override var canBecomeKey: Bool { searching }

    func focusSearch(_ active: Bool) {
        stopPointing()
        if !active, isKeyWindow { resignKey() }
        searching = active
        if active { makeKey() }
    }
    override var canBecomeMain: Bool { false }

    /// The size the content last asked for.
    private var contentSize: CGSize = .zero
    /// A little longer than the content's own animations run.
    private static let settle: TimeInterval = 0.3

    /// Keeps the window the size of the content. The window is clear and has no shadow, so
    /// its own edge never shows: the glass inside does the gliding. So the window never
    /// animates, which would lay the content out again on every frame. It grows at once, to
    /// give the glass room to grow into, and shrinks only after the glass has settled.
    private func fit(_ size: CGSize) {
        contentSize = size
        if !isShown || size.width > frame.width || size.height > frame.height {
            applyContentSize()
        } else {
            DispatchQueue.main.asyncAfter(deadline: .now() + Self.settle) { [weak self] in self?.applyContentSize() }
        }
    }

    /// Resizes to the content while keeping the top edge in place.
    private func applyContentSize() {
        let size = contentSize
        guard size.width > 0, size.height > 0, size != frame.size else { return }
        // A shelf resting against the screen's right edge stays there as its width changes.
        let atRightEdge = screen.map { abs(frame.maxX - $0.visibleFrame.maxX) < 1 } ?? false
        let left = atRightEdge ? frame.maxX - size.width : frame.minX
        setFrame(frame(topLeft: NSPoint(x: left, y: frame.maxY), size: size), display: isShown)
    }

    /// Shows the shelf. One that is already up stays where it is, unless it was left on a
    /// screen you have since moved away from: then it comes over, when no button is held.
    ///
    /// Asked for with the shortcut, it lands beside the pointer, where your hand already is.
    /// When it opens by itself because something arrived, it keeps out of the way: where
    /// you last dragged it, or else beside the area just captured, or else at the nearer
    /// side of the screen. On a small screen it always keeps to the right edge.
    func show(asked: Bool = false) {
        let captured = justCaptured
        justCaptured = nil
        guard !isShown || (isElsewhere && (asked || NSEvent.pressedMouseButtons == 0)) else { return }
        // A picture may have been edited or replaced while the shelf was away.
        ThumbnailCache.shared.filesMayHaveChanged()
        // One opened by hand keeps its long wait when it only changes screens.
        openedByHand = asked || (isShown && openedByHand)
        isShown = true
        isFading = false
        handMoveFrom = nil
        alphaValue = 0
        let pointer = NSEvent.mouseLocation
        let screen = Self.pointerScreen
        let area = screen.visibleFrame
        adopt(screen)
        let target: NSRect, start: NSRect
        if !asked, let spot = Self.savedSpot(on: screen) {
            target = frame(topLeft: NSPoint(x: area.minX + spot.x * area.width, y: area.maxY - spot.y * area.height), size: frame.size)
            start = target.offsetBy(dx: 0, dy: -Self.rise)
        } else if layout.small {
            target = frame(topLeft: NSPoint(x: area.maxX - frame.width, y: area.maxY - area.height * Self.smallScreenDrop), size: frame.size)
            start = target.offsetBy(dx: Self.rise, dy: 0)
        } else if asked {
            target = frame(topLeft: NSPoint(x: pointer.x + Self.pointerGap, y: pointer.y - Self.pointerGap), size: frame.size)
            start = target.offsetBy(dx: 0, dy: -Self.rise)
        } else if let captured, let beside = spot(beside: captured, near: pointer, in: area) {
            target = beside
            start = target.offsetBy(dx: 0, dy: -Self.rise)
        } else {
            let onLeft = pointer.x < area.midX
            target = frame(topLeft: NSPoint(x: onLeft ? area.minX : area.maxX - frame.width, y: area.maxY - area.height * Self.smallScreenDrop), size: frame.size)
            start = target.offsetBy(dx: onLeft ? -Self.rise : Self.rise, dy: 0)
        }
        setFrame(start, display: false)
        orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.2
            context.timingFunction = CAMediaTimingFunction(name: .easeOut)
            animator().alphaValue = 1
            animator().setFrame(target, display: true)
        }
    }

    /// True while the shelf is faded as a warning that it is about to leave.
    private(set) var isFading = false

    /// Fades the shelf part of the way out, or brings it back.
    func fade(_ fading: Bool) {
        guard isShown, fading != isFading else { return }
        isFading = fading
        NSAnimationContext.runAnimationGroup { context in
            context.duration = fading ? 0.6 : 0.12
            animator().alphaValue = fading ? 0.55 : 1
        }
    }

    func hide() {
        guard isShown else { return }
        hoveredRow = nil
        scrolling = false
        stopPointing()
        preview?.close()
        preview = nil
        onHide?()
        isShown = false
        isFading = false
        NSAnimationContext.runAnimationGroup({ context in
            context.duration = 0.14
            context.timingFunction = CAMediaTimingFunction(name: .easeIn)
            animator().alphaValue = 0
        }, completionHandler: { [weak self] in
            MainActor.assumeIsolated {
                // Shown again during the fade: leave it up.
                guard let self, !self.isShown else { return }
                self.orderOut(nil)
            }
        })
    }

    #if DEBUG
    /// Writes a text map of what a mouse press would land on at each point of the shelf:
    /// C a thumbnail (drags one), R a row (drags the set), W moves the shelf, + another
    /// control, . nothing. Dragging cannot be scripted, so this checks its starting points.
    func writeHitMap(to url: URL) {
        guard let contentView else { return }
        let step: CGFloat = 6
        var lines: [String] = []
        var y = contentView.bounds.height - step / 2
        while y > 0 {
            var line = ""
            var x = step / 2
            while x < contentView.bounds.width {
                let hit = contentView.hitTest(NSPoint(x: x, y: y))
                if let surface = hit as? DragSurfaceView {
                    line += surface.wouldDragOne(at: NSPoint(x: x, y: y)) ? "C" : "R"
                } else if hit == nil || hit === contentView {
                    line += "."
                } else {
                    line += String(describing: type(of: hit!)).contains("DragView") ? "W" : "+"
                }
                x += step
            }
            lines.append(line)
            y -= step
        }
        try? lines.joined(separator: "\n").write(to: url, atomically: true, encoding: .utf8)
    }
    #endif

    /// Hides the shelf in front of you. One that is up on another screen comes over instead.
    func toggle() {
        if isShown, !isElsewhere { hide() } else { show(asked: true) }
    }

    /// A place right next to a captured area that does not cover it: to its right or left,
    /// whichever fits on the screen and is nearer the pointer, or else below it. Nil when the
    /// capture leaves no room, as a whole window or screen does.
    private func spot(beside captured: NSRect, near pointer: NSPoint, in area: NSRect) -> NSRect? {
        let size = frame.size
        // The glass, not the window's clear margin, lines up with the capture.
        let top = min(captured.maxY + Self.glassInset, area.maxY)
        let below = min(max(pointer.x - size.width / 2, area.minX), area.maxX - size.width)
        let sides = [
            NSRect(x: captured.maxX, y: top - size.height, width: size.width, height: size.height),
            NSRect(x: captured.minX - size.width, y: top - size.height, width: size.width, height: size.height),
        ]
        // A side first, level with the capture's top: the pointer usually rests at a bottom
        // corner after a capture, and right under it is the one place it would be in the way.
        return sides
            .filter { area.contains($0) }
            .min { abs($0.midX - pointer.x) < abs($1.midX - pointer.x) }
            ?? [NSRect(x: below, y: captured.minY - size.height, width: size.width, height: size.height)].first { area.contains($0) }
    }

    /// The frame for a top-left corner and size, pushed back inside the screen it is on.
    private func frame(topLeft: NSPoint, size: CGSize) -> NSRect {
        let screen = NSScreen.screens.first { $0.frame.contains(topLeft) }
            ?? NSScreen.screens.first { $0.frame.contains(NSEvent.mouseLocation) }
            ?? NSScreen.screens[0]
        let area = screen.visibleFrame
        let x = max(area.minX, min(topLeft.x, area.maxX - size.width))
        let top = min(area.maxY, max(topLeft.y, area.minY + size.height))
        return NSRect(x: x, y: top - size.height, width: size.width, height: size.height)
    }
}

/// A clear area that moves the window when dragged, used behind the shelf's grabber.
struct WindowDragArea: NSViewRepresentable {
    func makeNSView(context: Context) -> NSView { DragView() }
    func updateNSView(_ view: NSView, context: Context) {}

    private final class DragView: NSView {
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func mouseDown(with event: NSEvent) {
            (window as? ShelfPanel)?.handMoveBegan()
            window?.performDrag(with: event)
        }
    }
}

private final class PreviewPanel: NSPanel {
    override func close() {
        if let view = contentView as? AVPlayerView {
            view.player?.pause()
            view.player = nil
        }
        super.close()
    }

    override func cancelOperation(_ sender: Any?) { close() }
}
