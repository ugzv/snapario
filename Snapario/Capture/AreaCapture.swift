import AppKit
import SnaparioCore
import os

/// Snapario's own screenshot: click the thing under the pointer, drag out an area, or hold
/// Space and click a window. Because Snapario draws the selection, it knows exactly what was
/// captured.
///
/// The screen is frozen as the selection opens, and a picture is cut from that. With ⌥ held,
/// or the Mark button, the pick stays up to have boxes drawn on it before it is copied.
final class AreaCapture {
    /// What the user picked in the overlay.
    enum Pick {
        /// An area in the screen's own points, origin at its bottom left.
        /// Only an obstructed element needs a window to supply its pixels.
        case area(NSRect, CaptureFrame? = nil, CGWindowID? = nil)
        /// One window, with its bounds in global top-left-origin points.
        case window(CGWindowID, CGRect)
    }

    /// What was on screen as the selection opened, so a tooltip, a hover state or a moment of
    /// motion is still there when the pick is made.
    private final class Still {
        var screens: [CGDirectDisplayID: Shot] = [:]
        /// Windows picked whole: at first the one under the pointer and the front one, which
        /// are the ones that can be showing something passing.
        var windows: [CGWindowID: Shot] = [:]
        var sources: [CGWindowID: WindowProbe.AppWindow] = [:]
        var pending: [CGWindowID: Task<Shot?, Never>] = [:]

        func picture(_ id: CGWindowID, shooter: ScreenShooter) async -> Shot? {
            if let shot = windows[id] { return shot }
            guard let source = sources[id] else { return nil }
            if let task = pending[id] { return await task.value }
            let task = Task<Shot?, Never> {
                // A popup may have closed, or an app moved, since the freeze.
                guard WindowProbe.bounds(of: id) == source.bounds else { return nil }
                return await shooter.shot(ofWindow: id)
            }
            pending[id] = task
            return await task.value
        }

        func resolve(_ pick: Pick, on screen: NSScreen, shooter: ScreenShooter) async -> Capture? {
            let rect: CGRect
            let frame: CaptureFrame?
            let source: CGWindowID?
            switch pick {
            case .window(let id, let bounds):
                if let shot = await picture(id, shooter: shooter) {
                    return Capture(image: shot.image, scale: shot.scale, area: bounds, windowID: id, marks: [])
                }
                // A vanished menu can still be recovered from the frozen display.
                guard sources[id]?.isOrdinary == false else { return nil }
                rect = bounds.flippedOnMainScreen.offsetBy(dx: -screen.frame.minX, dy: -screen.frame.minY)
                    .intersection(CGRect(origin: .zero, size: screen.frame.size))
                frame = CaptureFrame(.adaptive)
                source = nil
            case .area(let area, let style, let id):
                rect = area
                frame = style
                source = id
            }
            let area = AreaCapture.global(rect, on: screen)
            var shot: Shot?
            if let source, let window = sources[source] {
                shot = await picture(source, shooter: shooter)?.portion(area, of: window.bounds)
            }
            if shot == nil { shot = screens[screen.displayID]?.cut(rect, height: screen.frame.height) }
            guard let cut = shot?.isolated(frame) else { return nil }
            return Capture(image: cut.image, scale: cut.scale, area: area, windowID: nil, marks: [], frame: frame)
        }
    }

    private let onCapture: (Capture) -> Void
    private var still = Still()
    /// The selection now waiting for the screens to be frozen, if one is.
    private var freezing: UUID?
    /// How long it waits before opening on the live screen instead, so a stalled capture
    /// service never leaves the shortcut dead.
    private static let freezeLimit: Duration = .seconds(1)
    /// The last thing captured, so it can be captured again.
    private var last: (pick: Pick, screen: NSScreen)?
    private var panels: [SelectionPanel] = []
    private let shooter = ScreenShooter()
    /// Called when a recording moves from one phase to the next, so the menu bar can show it.
    var onRecordingChange: (() -> Void)?
    var onRecorded: ((Recording) -> Void)?
    /// Called when a recording the user meant to keep could not be saved.
    var onRecordingFailed: (() -> Void)?
    /// The recording being set up or made, if any.
    private(set) var session: RecordingSession?
    /// From the moment the screen freezes until the capture or recording is over.
    var isBusy: Bool { session != nil || !panels.isEmpty || freezing != nil }
    /// True while the selection being made is for a recording.
    private var selectingForRecording = false

    var isRecording: Bool { if case .recording = session?.phase { true } else { false } }

    private static let log = Logger.snapario("capture")

    init(onCapture: @escaping (Capture) -> Void) {
        self.onCapture = onCapture
    }

    /// True when a capture may start: none is under way and macOS allows it. It also starts
    /// the look-up of what is on screen, so that is done by the time the capture needs it.
    private func ready() -> Bool {
        guard panels.isEmpty, freezing == nil else { return false }
        guard CGPreflightScreenCaptureAccess() else {
            Self.log.error("No Screen Recording access")
            askForAccess()
            return false
        }
        shooter.lookUp()
        return true
    }

    /// Picks an area or window to record, or the whole screen the pointer is on. With one
    /// already picked it starts that, and while recording it stops.
    func toggleRecording(wholeScreen: Bool = false) {
        if let session { return session.advance() }
        guard wholeScreen else { return begin(forRecording: true) }
        guard let screen = NSScreen.underPointer ?? NSScreen.main else { return }
        let whole = NSRect(origin: .zero, size: screen.frame.size)
        if !panels.isEmpty {
            choose(recording: true)
            guard selectingForRecording else { return }
            finish(.area(whole), marks: [], on: screen)
        } else {
            // A whole-screen request can arrive while the picker is still opening.
            freezing = nil
            guard ready() else { return }
            prepare(area: whole, on: screen)
        }
    }

    /// True once there is a place to capture again.
    var canRepeat: Bool { last != nil }

    func begin(forRecording: Bool = false) {
        // Already picking: ⌘3 and ⌘4 switch between a picture and a video.
        guard panels.isEmpty, freezing == nil else { return choose(recording: forRecording) }
        guard ready() else { return }
        selectingForRecording = forRecording
        let turn = UUID()
        freezing = turn
        // Windows cannot move under the overlay, so one reading serves every hover.
        let windows = windowsOnScreen()
        // The frozen screens or the limit, whichever comes first, opens it, once.
        let open = { [weak self] (taken: Still) in
            guard let self, freezing == turn else { return }
            freezing = nil
            still = taken
            for window in windows { still.sources[window.id] = window }
            show(windows)
        }
        Task {
            try? await Task.sleep(for: Self.freezeLimit)
            open(Still())
        }
        Task { open(await freeze(windows)) }
    }

    private func windowsOnScreen() -> [WindowProbe.AppWindow] {
        #if DEBUG
        if let onlyWindow {
            guard let testOverlap, let bounds = WindowProbe.bounds(of: testOverlap) else { return [onlyWindow] }
            var front = onlyWindow
            front.bounds = bounds
            front.id = testOverlap
            return [front, onlyWindow]
        }
        #endif
        return WindowProbe.appWindows(popups: true)
    }

    /// Takes every screen, and the windows most likely to be picked, before the overlay
    /// covers them and the app below sees the pointer leave. What cannot be taken now is
    /// taken after the pick instead.
    private func freeze(_ windows: [WindowProbe.AppWindow]) async -> Still {
        let started = Date()
        let quartz = NSEvent.mouseLocation.flippedOnMainScreen
        let likely = Set([windows.first { $0.bounds.contains(quartz) }?.id, windows.first?.id].compactMap { $0 })
        let screens = NSScreen.screens.map { screen in
            (id: screen.displayID, shot: Task { await shooter.shot(of: NSRect(origin: .zero, size: screen.frame.size), on: screen) })
        }
        let picked = likely.map { id in (id: id, shot: Task { await shooter.shot(ofWindow: id) }) }
        let still = Still()
        for screen in screens { still.screens[screen.id] = await screen.shot.value }
        for window in picked { still.windows[window.id] = await window.shot.value }
        Self.log.notice("Froze \(still.screens.count) screens and \(still.windows.count) windows in \(Int(Date().timeIntervalSince(started) * 1000)) ms")
        return still
    }

    private func show(_ windows: [WindowProbe.AppWindow]) {
        let batch = SelectionState.Batch()
        panels = NSScreen.screens.map { screen in
            SelectionPanel(screen: screen, windows: windows, still: still.screens[screen.displayID]?.image,
                           batch: batch, events: events(on: screen))
        }
        NSCursor.crosshair.push()
        choose(recording: selectingForRecording)
        for panel in panels {
            panel.selectionView.state.optionHeld = NSEvent.modifierFlags.contains(.option)
            panel.orderFrontRegardless()
        }
        // Key without activating Snapario, so the keyboard works and the app below keeps its state.
        let underPointer = panels.first { $0.frame.contains(NSEvent.mouseLocation) }
        (underPointer ?? panels.first)?.makeKey()
        panels.forEach { $0.selectionView.placeBar() }
        // No mouse move has arrived yet, so tell that screen where the pointer already is.
        if let underPointer {
            let pointer = NSEvent.mouseLocation
            underPointer.selectionView.pointerMoved(
                to: CGPoint(x: pointer.x - underPointer.frame.minX, y: underPointer.frame.maxY - pointer.y))
        }
        for (panel, screen) in zip(panels, NSScreen.screens) { lookAt(screen, for: panel.selectionView) }
    }

    /// Finds the things on a screen's frozen picture, to point at and to snap to, a window at
    /// a time. What arrives first is used first; until then the overlay knows only the windows.
    private func lookAt(_ screen: NSScreen, for view: SelectionView) {
        guard let image = still.screens[screen.displayID]?.image else { return }
        let size = screen.frame.size
        let windows = view.windows.map { view.local($0.bounds) }
        let parts = ScreenBoxes.parts(of: CGRect(origin: .zero, size: size), windows: windows)
        Task { [weak view] in
            await withTaskGroup(of: [ScreenBox].self) { group in
                for part in parts {
                    group.addTask(priority: .userInitiated) { ScreenBoxes.find(in: image, size: size, part: part) }
                }
                for await found in group { view?.boxes += found }
            }
            guard let boxes = view?.boxes else { return }
            let complete = await Task.detached(priority: .userInitiated) {
                ScreenBoxes.addingForeground(to: boxes, in: image, size: size)
            }.value
            view?.boxes = complete
        }
    }

    private func events(on screen: NSScreen) -> SelectionEvents {
        SelectionEvents(
            chooseRecording: { [weak self] recording in self?.choose(recording: recording) },
            windowMode: { [weak self] on in self?.panels.forEach { $0.selectionView.setWindowMode(on) } },
            toggleMarking: { [weak self] in self?.panels.forEach { $0.selectionView.state.markChosen.toggle() } },
            marking: { [weak self] view in self?.keepOnly(view) },
            picture: { [weak self, weak still] id in
                guard let self, let still, self.still === still else { return nil }
                // Hold only the current preview and windows in the batch.
                let picks = panels.first?.selectionView.state.batch.picks.items ?? []
                still.pending = still.pending.filter { key, _ in key == id || picks.contains { $0.source?.id == key } }
                return await still.picture(id, shooter: shooter)
            },
            done: { [weak self] pick, marks in self?.finish(pick, marks: marks, on: screen) },
            collect: { [weak self] on in self?.collect(on, screen: screen) },
            finishBatch: { [weak self] in self?.saveBatch(on: screen) })
    }

    private func collect(_ on: Bool, screen: NSScreen) {
        guard !selectingForRecording, let batch = panels.first?.selectionView.state.batch,
              still.screens[screen.displayID] != nil, batch.picks.items.isEmpty else { NSSound.beep(); return }
        batch.collecting = on
        for panel in panels {
            panel.selectionView.state.markChosen = false
            panel.selectionView.setWindowMode(false)
        }
    }

    private func saveBatch(on screen: NSScreen) {
        guard let picks = panels.first?.selectionView.state.batch.picks.items, !picks.isEmpty else { NSSound.beep(); return }
        let batch = UUID()
        let frozen = still
        Task {
            var captures: [Capture] = []
            for pick in picks {
                guard let display = NSScreen.screens.first(where: { $0.displayID == pick.screen }) else { NSSound.beep(); return }
                let selection: Pick
                if case .window(let id) = pick.source, let window = frozen.sources[id] {
                    selection = .window(id, window.bounds)
                } else {
                    let rect = NSRect(x: pick.rect.minX, y: display.frame.height - pick.rect.maxY,
                                      width: pick.rect.width, height: pick.rect.height)
                    selection = .area(rect, pick.frame, pick.source?.id)
                }
                guard var capture = await frozen.resolve(selection, on: display, shooter: shooter) else { NSSound.beep(); return }
                capture.batch = batch
                capture.correction = pick.correction
                captures.append(capture)
            }
            // Keep the selection editable on failure. Never save a batch
            // that was canceled or changed while a window was loading.
            guard still === frozen, panels.first?.selectionView.state.batch.picks.items == picks else { return }
            finish(nil, marks: [], on: screen)
            for capture in captures { deliver(capture) }
        }
    }

    /// Sets whether what is being picked will be captured or recorded.
    private func choose(recording: Bool) {
        // Marks are for a picture, and by then the pick is made.
        guard !recording || session == nil,
              !panels.contains(where: { $0.selectionView.state.marking != nil || $0.selectionView.state.batch.collecting }) else { return }
        selectingForRecording = recording
        panels.forEach { $0.selectionView.setRecording(recording) }
    }

    /// Once a pick is being marked the other screens are let go, so a click there cannot
    /// start a second one.
    private func keepOnly(_ view: SelectionView) {
        for panel in panels where panel.selectionView !== view { panel.orderOut(nil) }
        panels.removeAll { $0.selectionView !== view }
    }

    /// Captures the whole screen the pointer is on, with no selection step.
    func captureScreen() {
        guard ready(), let screen = NSScreen.underPointer ?? NSScreen.main else { return }
        let whole = NSRect(origin: .zero, size: screen.frame.size)
        Task { await capture(area: whole, on: screen) }
    }

    /// Captures the same area or window as last time.
    func repeatLast() {
        guard ready() else { return }
        guard let last else {
            NSSound.beep()
            return
        }
        switch last.pick {
        case .area(let rect, let frame, _): Task { await capture(area: rect, on: last.screen, frame: frame) }
        case .window(let id, let bounds): Task { await capture(window: id, bounds: bounds) }
        }
    }

    /// Captures a place captured earlier: `area` in global top-left-origin points, and the
    /// window that was picked then, if one was. A window is followed to where it is now; one
    /// that has closed falls back to the area it filled.
    func repeatCapture(of area: CGRect, window: CGWindowID?, frame: CaptureFrame?) {
        if let window, let bounds = WindowProbe.bounds(of: window), let screen = NSScreen.main {
            last = (.window(window, bounds), screen)
        } else {
            let rect = area.flippedOnMainScreen
            guard let screen = NSScreen.screens.first(where: { $0.frame.contains(NSPoint(x: rect.midX, y: rect.midY)) }) else {
                NSSound.beep()
                return
            }
            last = (.area(rect.offsetBy(dx: -screen.frame.minX, dy: -screen.frame.minY), frame), screen)
        }
        repeatLast()
    }

    /// Explains why nothing was captured and opens the settings page that fixes it. macOS
    /// shows its own prompt only once, so after that the shortcut would otherwise do nothing.
    private func askForAccess() {
        // Also adds Snapario to the list in System Settings.
        CGRequestScreenCaptureAccess()
        let alert = NSAlert()
        alert.messageText = "Allow Snapario to capture your screen"
        alert.informativeText = "In System Settings, turn on Snapario under Screen & System Audio Recording. Then quit and reopen Snapario."
        alert.addButton(withTitle: "Open System Settings")
        alert.addButton(withTitle: "Not Now")
        NSApp.activate()
        if alert.runModal() == .alertFirstButtonReturn,
           let settings = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
            NSWorkspace.shared.open(settings)
        }
    }

    #if DEBUG
    /// Captures a fixed area of the main screen with no selection step, for checking the
    /// capture path from a script. `rect` is in the screen's points, origin at its bottom left.
    func captureForTesting(_ rect: NSRect) {
        guard ready(), let screen = NSScreen.main else { return }
        Task { await capture(area: rect, on: screen) }
    }

    /// Sets up a recording of a fixed area of the main screen, for checking from a script:
    /// `mode` 0 starts it and stops it after `seconds`, 1 ends it the way macOS's own stop
    /// button does, and 2 leaves it waiting at the Start button.
    func recordForTesting(_ rect: NSRect, seconds: Double, mode: Int) {
        guard ready(), let screen = NSScreen.main else { return }
        prepare(area: rect, on: screen)
        guard mode != 2 else { return }
        session?.start()
        Task {
            try? await Task.sleep(for: .seconds(seconds))
            if mode == 1 { session?.stopAsMacOSDoes() } else { session?.stop() }
        }
    }

    /// See `ScreenShooter.onlyWindow`.
    var onlyWindow: WindowProbe.AppWindow? {
        get { shooter.onlyWindow }
        set { shooter.onlyWindow = newValue }
    }

    var testOverlap: CGWindowID? {
        get { shooter.testOverlap }
        set { shooter.testOverlap = newValue }
    }

    var isSelecting: Bool { !panels.isEmpty }
    var isMarking: Bool { panels.contains { $0.selectionView.state.marking != nil } }
    /// The overlay on the main screen, for the check to drag on.
    var overlayForTesting: NSWindow? { panels.first { $0.frame.origin == .zero } }
    /// Picks a window to mark, which a script cannot do by hovering.
    func markForTesting(window: WindowProbe.AppWindow) {
        panels.first { $0.frame.origin == .zero }?.selectionView.markWindow(window)
    }

    /// Captures one window by itself, for the click-through check.
    func captureForTesting(window id: CGWindowID, bounds: CGRect) {
        guard ready() else { return }
        Task { await capture(window: id, bounds: bounds) }
    }

    /// Captures the frontmost window of another app, for checking window capture from a script.
    func captureFrontWindowForTesting() {
        guard ready(), let front = WindowProbe.appWindows().first else { return }
        Task { await capture(window: front.id, bounds: front.bounds) }
    }
    #endif

    private func finish(_ pick: Pick?, marks: [Marker], on screen: NSScreen) {
        guard !panels.isEmpty else { return }
        let chosen = panels.first { $0.selectionView.state.display == screen.displayID }
        let correction = chosen?.selectionView.acceptedCorrection
        let forRecording = selectingForRecording
        // What was picked stays in sight until its picture is there to lift off it.
        let staying = pick == nil || forRecording ? nil : chosen
        NSCursor.pop()
        for panel in panels where panel !== staying { panel.orderOut(nil) }
        panels = []
        selectingForRecording = false
        let still = still
        // The pictures are large, so they are not held past the pick.
        self.still = Still()
        switch pick {
        case .area(let rect, _, _) where forRecording:
            prepare(area: rect, on: screen)
        case .window(let id, let bounds) where forRecording:
            prepare(window: id, bounds: bounds)
        case .some(let pick):
            let area = switch pick {
            case .area(let rect, _, _): Self.global(rect, on: screen)
            case .window(_, let bounds): bounds
            }
            let release = staying?.selectionView.finish(area)
            Task {
                var taken = await still.resolve(pick, on: screen, shooter: shooter)
                if taken == nil, case .area(let rect, let frame, _) = pick {
                    taken = await picture(of: rect, on: screen, frame: frame)
                }
                guard var taken else {
                    staying?.leave(fading: false)
                    return NSSound.beep()
                }
                taken.marks = marks
                taken.correction = correction
                taken.release = release
                taken.selection = staying
                deliver(taken)
            }
        case nil:
            break
        }
    }

    /// A screen's own points, from its bottom left, as global points from the top left.
    private static func global(_ rect: NSRect, on screen: NSScreen) -> CGRect {
        rect.offsetBy(dx: screen.frame.minX, dy: screen.frame.minY).flippedOnMainScreen
    }

    private func capture(area rect: NSRect, on screen: NSScreen, frame: CaptureFrame? = nil) async {
        if let taken = await picture(of: rect, on: screen, frame: frame) { deliver(taken) }
    }

    private func picture(of rect: NSRect, on screen: NSScreen, frame: CaptureFrame?) async -> Capture? {
        guard let shot = await shooter.shot(of: rect, on: screen) else { return nil }
        return Capture(image: shot.isolated(frame).image, scale: shot.scale, area: Self.global(rect, on: screen),
                       windowID: nil, marks: [], frame: frame)
    }

    private func deliver(_ capture: Capture) {
        let area = capture.area
        if let screen = NSScreen.screens.first(where: { $0.frame.intersects(area.flippedOnMainScreen) }) {
            if let id = capture.windowID {
                last = (.window(id, area), screen)
            } else {
                let rect = area.flippedOnMainScreen.offsetBy(dx: -screen.frame.minX, dy: -screen.frame.minY)
                last = (.area(rect, capture.frame), screen)
            }
        }
        Self.log.notice("Captured \(capture.image.width)x\(capture.image.height)\(capture.windowID == nil ? "" : " (window)", privacy: .public) with \(capture.marks.count) marks")
        onCapture(capture)
    }

    // MARK: Recording

    private func prepare(area rect: NSRect, on screen: NSScreen) {
        let global = Self.global(rect, on: screen)
        present(area: global, window: WindowProbe.window(under: global)) { [shooter] in
            await shooter.recordingSource(of: rect, on: screen)
        }
    }

    private func prepare(window id: CGWindowID, bounds: CGRect) {
        present(area: bounds, window: WindowProbe.window(id: id)) { [shooter] in
            await shooter.recordingSource(ofWindow: id)
        }
    }

    private func present(area: CGRect, window: CapturedWindow?, source: @escaping () async -> RecordingSession.Source?) {
        #if DEBUG
        // The check records its own card, even when it selects a display region.
        let window = onlyWindow == nil ? window : nil
        #endif
        let session = RecordingSession(
            area: area, window: window, source: source,
            onChange: { [weak self] in self?.onRecordingChange?() },
            onEnd: { [weak self] recording, kept in
                guard let self else { return }
                self.session = nil
                if let recording { onRecorded?(recording) } else if kept { onRecordingFailed?() }
                onRecordingChange?()
            })
        self.session = session
        session.present()
    }

    private func capture(window id: CGWindowID, bounds: CGRect) async {
        guard let shot = await shooter.shot(ofWindow: id) else { return }
        deliver(Capture(image: shot.image, scale: shot.scale, area: bounds, windowID: id, marks: []))
    }
}
