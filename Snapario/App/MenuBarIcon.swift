import AppKit
import SnaparioCore

/// The icon in the menu bar. A click shows or hides the shelf, the thing wanted most; a
/// right-click or Control-click opens the menu with everything else. A dot says a capture
/// waits unused, and while recording the icon shows the time and a click on it stops.
final class MenuBarIcon: NSObject {
    private let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    private let store: ShelfStore
    private let capture: AreaCapture
    private let menu: () -> NSMenu
    private let onClick: () -> Void
    private var clock: Timer?
    /// Takes the dot off the icon when the last waiting set grows old.
    private var dotExpiry: DispatchWorkItem?

    init(store: ShelfStore, capture: AreaCapture, menu: @escaping () -> NSMenu, onClick: @escaping () -> Void) {
        self.store = store
        self.capture = capture
        self.menu = menu
        self.onClick = onClick
        super.init()
        item.button?.image = NSImage(named: "Glyph")
        item.button?.setAccessibilityLabel("Snapario")
        item.button?.toolTip = "Click to show or hide the shelf. Right-click for more."
        item.button?.target = self
        item.button?.action = #selector(clicked)
        item.button?.sendAction(on: [.leftMouseUp, .rightMouseUp])
        watchForUnused()
    }

    /// What the icon says beside its picture: the time, while recording.
    var title: String { item.button?.title ?? "" }

    @objc private func clicked() {
        let event = NSApp.currentEvent
        let wantsMenu = event?.type == .rightMouseUp || event?.modifierFlags.contains(.control) == true
        if capture.isRecording, !wantsMenu { return capture.toggleRecording() }
        if wantsMenu {
            // An icon with a menu set opens it on every click, so it is set for this click only.
            item.menu = menu()
            item.button?.performClick(nil)
            item.menu = nil
        } else {
            onClick()
        }
    }

    // MARK: The dot

    /// Redraws the dot whenever the shelf's items change.
    private func watchForUnused() {
        withObservationTracking { refreshDot() } onChange: { [weak self] in
            DispatchQueue.main.async { self?.watchForUnused() }
        }
    }

    /// Shows a dot while a set waits unused, so a shelf that hid itself does not mean a
    /// forgotten capture.
    private func refreshDot() {
        dotExpiry?.cancel()
        let now = Date()
        // Read even while recording: reading the items is what keeps the icon watching them.
        let waiting = store.sets.filter { !$0.isUsed && Grouper.isCurrent($0, now: now) }
        // While recording the icon is the clock's.
        guard !capture.isRecording else { return }
        item.button?.image = waiting.isEmpty ? NSImage(named: "Glyph") : Self.dottedGlyph
        // Nothing changes on the shelf when a set grows old, so look again at that moment.
        guard let soonest = waiting.map({ $0.newest.addingTimeInterval(Grouper.currentWindow) }).min() else { return }
        let work = DispatchWorkItem { [weak self] in self?.refreshDot() }
        dotExpiry = work
        DispatchQueue.main.asyncAfter(deadline: .now() + soonest.timeIntervalSince(now) + 1, execute: work)
    }

    /// The glyph with a dot at its top right, and a clear ring that keeps the two apart.
    private static let dottedGlyph: NSImage? = {
        guard let glyph = NSImage(named: "Glyph") else { return nil }
        let dotted = NSImage(size: glyph.size, flipped: false) { bounds in
            glyph.draw(in: bounds)
            let dot = NSRect(x: bounds.maxX - 6, y: bounds.maxY - 6, width: 6, height: 6)
            NSGraphicsContext.current?.compositingOperation = .destinationOut
            NSBezierPath(ovalIn: dot.insetBy(dx: -1.5, dy: -1.5)).fill()
            NSGraphicsContext.current?.compositingOperation = .sourceOver
            NSColor.black.setFill()
            NSBezierPath(ovalIn: dot).fill()
            return true
        }
        dotted.isTemplate = true
        return dotted
    }()

    // MARK: Recording

    private static let recordingGlyph = NSImage(systemSymbolName: "record.circle.fill", accessibilityDescription: "Recording")?
        .withSymbolConfiguration(.init(paletteColors: [.white, .systemRed]))

    /// Shows the time while recording, and the usual icon otherwise. A time, not a stop
    /// button: macOS puts its own button up there too.
    func recordingChanged() {
        clock?.invalidate()
        clock = nil
        guard let button = item.button else { return }
        guard case .recording(let since) = capture.session?.phase else {
            item.length = NSStatusItem.squareLength
            button.title = ""
            button.imagePosition = .imageOnly
            refreshDot()
            return
        }
        item.length = NSStatusItem.variableLength
        button.image = Self.recordingGlyph
        button.imagePosition = .imageLeading
        button.font = .monospacedDigitSystemFont(ofSize: NSFont.systemFontSize, weight: .medium)
        showElapsed(since: since)
        clock = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.showElapsed(since: since) }
        }
    }

    private func showElapsed(since: Date) {
        item.button?.title = " " + Date().timeIntervalSince(since).asClock
    }
}
