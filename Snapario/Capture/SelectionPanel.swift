import AppKit
import SnaparioCore
import SwiftUI

/// What the selection on one screen asks of whoever opened it.
struct SelectionEvents {
    /// A picture or a video was chosen.
    var chooseRecording: (_ recording: Bool) -> Void
    var windowMode: (Bool) -> Void
    /// The Mark button was pressed.
    var toggleMarking: () -> Void
    /// The Scroll button was pressed.
    var toggleScrolling: () -> Void
    /// The Vanish button was pressed.
    var toggleVanishing: () -> Void = {}
    /// This screen's pick is now being marked.
    var marking: (SelectionView) -> Void
    /// The same isolated window for hover, marking and capture.
    var picture: (_ window: CGWindowID) async -> Shot?
    /// Finds out where a window is clear, once it is pointed at.
    var look: (WindowProbe.AppWindow) async -> Void = { _ in }
    /// It is over, with the pick and what was marked on it, or nil when it was dropped.
    var done: (AreaCapture.Pick?, [Marker]) -> Void
    var collect: (Bool) -> Void
    var finishBatch: () -> Void
}

/// A clear window over one screen that takes the selection.
final class SelectionPanel: NSPanel {
    let selectionView: SelectionView

    init(screen: NSScreen, windows: [WindowProbe.AppWindow], still: CGImage?, batch: SelectionState.Batch, events: SelectionEvents) {
        let bounds = NSRect(origin: .zero, size: screen.frame.size)
        selectionView = SelectionView(frame: bounds)
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        makeOverlay()
        // macOS sends clicks through fully transparent pixels. Keep the live
        // cutout clickable when Video hides the frozen screenshot.
        backgroundColor = NSColor.black.withAlphaComponent(0.01)
        animationBehavior = .none
        selectionView.state.display = screen.displayID
        selectionView.state.batch = batch
        selectionView.windows = windows
        selectionView.screenFrame = screen.frame
        selectionView.events = events
        contentView = selectionView

        // The frozen screen lies underneath everything.
        if let still {
            let view = StillView(frame: bounds)
            view.layer = CALayer()
            view.wantsLayer = true
            view.layer?.contents = still
            selectionView.addSubview(view)
            selectionView.still = view
            selectionView.frozenImage = still
        }

        // The drawing sits on top and lets every click through to the input view.
        let drawing = PassthroughHostingView(rootView: SelectionOverlay(state: selectionView.state, still: still, picture: { [weak selectionView] in await selectionView?.seen($0) }))
        drawing.frame = bounds
        drawing.autoresizingMask = [.width, .height]
        drawing.safeAreaRegions = []
        selectionView.addSubview(drawing)

        // Above the drawing.
        let bar = SelectionBarHost(rootView: SelectionBar(
            state: selectionView.state, onKind: events.chooseRecording, onWindowMode: events.windowMode,
            onScreen: { [weak selectionView] in
                selectionView?.take(.area(NSRect(origin: .zero, size: screen.frame.size)))
            },
            onScroll: events.toggleScrolling, onMark: events.toggleMarking, onVanish: events.toggleVanishing, onCollect: events.collect, onSave: events.finishBatch,
            onCancel: { events.done(nil, []) }))
        selectionView.barBottom = screen.visibleFrame.minY - screen.frame.minY + 16
        selectionView.add(bar: bar, atTop: false)
        makeFirstResponder(selectionView)
    }

    override var canBecomeKey: Bool { true }

    /// Goes once the picture is taken: at once, or fading under the card that lifts off it. Core
    /// Animation fades it, as the app is busy saving the picture.
    func leave(fading: Bool) {
        guard fading, let layer = selectionView.layer else { return orderOut(nil) }
        level = NSWindow.Level(NSWindow.Level.screenSaver.rawValue - 2)
        let fade = CABasicAnimation(keyPath: "opacity")
        fade.fromValue = 1
        fade.duration = 0.3
        selectionView.alphaValue = 0
        layer.add(fade, forKey: "leave")
        Task {
            try? await Task.sleep(for: .seconds(fade.duration))
            orderOut(nil)
        }
    }
}

/// The frozen screen, which takes no clicks of its own.
private final class StillView: NSView {
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

/// Hosts the overlay without taking clicks, so the input view beneath gets them all.
final class PassthroughHostingView<Content: View>: NSHostingView<Content> {
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}
