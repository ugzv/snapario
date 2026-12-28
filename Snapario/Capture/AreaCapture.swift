import AppKit
import SnaparioCore
import os

/// Snapario's own screenshot: click the thing under the pointer, drag out an area, or hold
/// Space and click a window. Because Snapario draws the selection, it knows exactly what was
/// captured.
///
/// The screen is frozen as the selection opens, and a picture is cut from that. With ⌥ held,
/// or the Mark button, the pick stays up to be marked before it is copied.
final class AreaCapture {
    /// What the user picked in the overlay.
    enum Pick {
        /// An area in the screen's own points, origin at its bottom left.
        /// Only an obstructed element needs a window to supply its pixels.
        case area(NSRect, CaptureFrame? = nil, CGWindowID? = nil)
        /// One window, with its bounds in global top-left-origin points.
        case window(CGWindowID, CGRect)

        /// Where it is, in global top-left-origin points.
        func place(on screen: NSScreen) -> CGRect {
            switch self {
            case .area(let rect, _, _): screen.global(rect)
            case .window(_, let bounds): bounds
            }
        }
    }

    private let onCapture: (Capture) -> UUID?
    private var frozen: FrozenScreens?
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
    /// Called when macOS does not let Snapario see the screen, so nothing could be captured.
    var onNoAccess: (() -> Void)?
    /// The recording being set up or made, if any.
    private(set) var session: RecordingSession?
    /// What makes the last screenshot longer when its page is scrolled on.
    private(set) var long: LongCapture?
    /// From the moment the screen freezes until the capture or recording is over.
    var isBusy: Bool { session != nil || !panels.isEmpty || freezing != nil || long?.isBusy == true }
    /// True while the selection being made is for a recording.
    private var selectingForRecording = false
    /// True when the selection being opened starts with the Mark button on.
    private var startsMarking = false
    /// True when it starts with the Scroll button on.
    private var startsScrolling = false

    var isRecording: Bool { if case .recording = session?.phase { true } else { false } }

    private static let log = Logger.snapario("capture")

    init(onCapture: @escaping (Capture) -> UUID?) {
        self.onCapture = onCapture
    }

    /// True when a capture may start: none is under way and macOS allows it. It also starts
    /// the look-up of what is on screen, so that is done by the time the capture needs it.
    private func ready() -> Bool {
        guard panels.isEmpty, freezing == nil else { return false }
        long?.leaveOff(forAnother: true)
        guard CGPreflightScreenCaptureAccess() else {
            Self.log.error("No Screen Recording access")
            onNoAccess?()
            return false
        }
        shooter.lookUp()
        WindowProbe.forget()
        return true
    }

    /// Picks an area or window to record, or the whole screen the pointer is on. With one
    /// already picked it starts that, and while recording it stops.
    func toggleRecording(wholeScreen: Bool = false) {
        if let session { return session.advance() }
        guard wholeScreen else { return begin(forRecording: true) }
        guard let screen = NSScreen.underPointer ?? NSScreen.main else { return }
        if !panels.isEmpty {
            choose(recording: true)
            guard selectingForRecording else { return }
            finish(.area(screen.whole), marks: [], on: screen)
        } else {
            // A whole-screen request can arrive while the picker is still opening.
            freezing = nil
            guard ready() else { return }
            let turn = UUID()
            freezing = turn
            Task {
                await look(under: screen.global(screen.whole))
                guard freezing == turn else { return }
                freezing = nil
                prepare(.area(screen.whole), on: screen)
            }
        }
    }

    /// True once there is a place to capture again.
    var canRepeat: Bool { last != nil }

    /// Picks a page to follow while it is scrolled. While following one it is done.
    func beginLong() {
        if let long, long.wasAsked, long.isBusy { return long.done() }
        begin(scrolling: true)
    }

    /// `marking` starts with the Mark button on, and `scrolling` with the Scroll button.
    func begin(forRecording: Bool = false, marking: Bool = false, scrolling: Bool = false) {
        // Already picking: ⌘3 and ⌘4 switch between a picture and a video.
        guard panels.isEmpty, freezing == nil else {
            choose(recording: forRecording)
            if marking { markNext() }
            if scrolling { scrollNext(true) }
            return
        }
        guard ready() else { return }
        selectingForRecording = forRecording
        (startsMarking, startsScrolling) = (marking, scrolling)
        let turn = UUID()
        freezing = turn
        // Windows cannot move under the overlay, so one reading serves every hover.
        let windows = windowsOnScreen()
        // The frozen screens or the limit, whichever comes first, opens it, once.
        let open = { [weak self] (taken: FrozenScreens) in
            guard let self, freezing == turn else { return }
            freezing = nil
            frozen = taken
            show(windows)
        }
        Task {
            try? await Task.sleep(for: Self.freezeLimit)
            open(FrozenScreens(of: windows, shooter: shooter))
        }
        Task { open(await FrozenScreens.take(windows, shooter: shooter)) }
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

    /// So a clear window over `area` does not give it its name.
    private func look(under area: CGRect) async {
        await WindowProbe.look(under: area, among: windowsOnScreen().filter(\.isOrdinary), with: shooter)
    }

    private func show(_ windows: [WindowProbe.AppWindow]) {
        let batch = SelectionState.Batch()
        panels = NSScreen.screens.map { screen in
            SelectionPanel(screen: screen, windows: windows, still: frozen?.image(of: screen),
                           batch: batch, events: events(on: screen))
        }
        NSCursor.crosshair.push()
        choose(recording: selectingForRecording)
        if startsMarking { markNext() }
        if startsScrolling { scrollNext(true) }
        for panel in panels {
            panel.selectionView.state.markFirst = !startsMarking && UserDefaults.standard.bool(forKey: Setting.markFirst)
            panel.selectionView.state.optionHeld = NSEvent.modifierFlags.contains(.option)
            panel.orderFrontRegardless()
        }
        // Key without activating Snapario, so the keyboard works and the app below keeps its state.
        let underPointer = panels.first { $0.frame.contains(NSEvent.mouseLocation) }
        (underPointer ?? panels.first)?.makeKey()
        panels.forEach { $0.selectionView.placeBar() }
        // So a page to scroll can be followed the moment it is picked, with the picker itself left out.
        shooter.lookUp()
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
        guard let image = frozen?.image(of: screen) else { return }
        let size = screen.frame.size
        let windows = view.windows.filter { !$0.isSeeThrough }.map { view.local($0.bounds) }
        let parts = ScreenBoxes.parts(of: CGRect(origin: .zero, size: size), windows: windows)
        Task { [weak view] in
            await withTaskGroup(of: [ScreenBox].self) { group in
                for part in parts {
                    group.addTask(priority: .userInitiated) { ScreenBoxes.find(in: image, size: size, part: part) }
                }
                for await found in group { view?.boxes += found }
            }
            guard let boxes = view?.boxes else { return }
            let read = await ScreenBoxes.read(boxes, in: image, size: size, windows: windows)
            view?.boxes = read
            // Every button has its own edges by the time it is clicked, or the click looks for them.
            let sharp = await Task.detached(priority: .userInitiated) { ThingShape.sharpen(read, in: image, size: size) }.value
            view?.boxes = sharp
            view?.knowsEdges = true
        }
    }

    private func events(on screen: NSScreen) -> SelectionEvents {
        SelectionEvents(
            chooseRecording: { [weak self] recording in self?.choose(recording: recording) },
            windowMode: { [weak self] on in self?.panels.forEach { $0.selectionView.setWindowMode(on) } },
            toggleMarking: { [weak self] in self?.panels.forEach { $0.selectionView.state.toggleMarking() } },
            toggleScrolling: { [weak self] in
                guard let self, let on = panels.first?.selectionView.state.scrollChosen else { return }
                // The bar covers what is under the pointer, so its button is about whole pages.
                let lit = panels.lazy.compactMap { $0.selectionView.state.target }.first
                scrollNext(!on, whole: lit == nil || lit?.window != nil)
            },
            toggleVanishing: { [weak self] in
                guard let self, let on = panels.first?.selectionView.state.vanishNext else { return }
                for panel in panels { panel.selectionView.state.vanishNext = !on }
                if !on { HideAim.warmUp() }
            },
            marking: { [weak self] view in self?.keepOnly(view) },
            picture: { [weak self, weak frozen] id in
                guard let self, let frozen, self.frozen === frozen else { return nil }
                // Hold only the current preview and windows in the batch.
                let picks = panels.first?.selectionView.state.batch.picks.items ?? []
                return await frozen.picture(id, keeping: Set(picks.compactMap { $0.source?.id }))
            },
            look: { [shooter] window in await WindowProbe.look(with: shooter) { window } },
            done: { [weak self] pick, marks in self?.finish(pick, marks: marks, on: screen) },
            collect: { [weak self] on in self?.collect(on, screen: screen) },
            finishBatch: { [weak self] in self?.saveBatch(on: screen) })
    }

    /// Turns the Mark button on, unless something is being marked or gathered already.
    private func markNext() {
        guard !panels.contains(where: { $0.selectionView.state.marking != nil || $0.selectionView.state.batch.collecting }) else { return }
        for panel in panels {
            panel.selectionView.state.setScrolling(false)
            panel.selectionView.state.markChosen = true
            panel.selectionView.setWindowMode(false)
        }
    }

    /// Turns the Scroll button on or off, unless something is being marked or gathered already.
    private func scrollNext(_ on: Bool, whole: Bool = true) {
        guard !selectingForRecording, !panels.contains(where: { $0.selectionView.state.marking != nil || $0.selectionView.state.batch.collecting }) else { return }
        for panel in panels {
            panel.selectionView.state.setScrolling(on, whole: whole)
            if on { panel.selectionView.seesLive() }
            panel.selectionView.setWindowMode(false)
        }
    }

    private func collect(_ on: Bool, screen: NSScreen) {
        guard !selectingForRecording, let batch = panels.first?.selectionView.state.batch,
              frozen?.image(of: screen) != nil, batch.picks.items.isEmpty else { NSSound.beep(); return }
        batch.collecting = on
        for panel in panels {
            panel.selectionView.state.markChosen = false
            panel.selectionView.state.vanishNext = false
            panel.selectionView.state.setScrolling(false)
            panel.selectionView.setWindowMode(false)
        }
    }

    /// What is to be hidden in a pick, as it had vanished before. What was taken off a window is
    /// gone from the frozen screen itself.
    private func vanished(from view: SelectionView?, in pick: Pick, on screen: NSScreen, _ frozen: FrozenScreens?) async -> [HiddenArea] {
        guard let view, let vanish = view.vanish else { return [] }
        await vanish.work?.value
        frozen?.replace(vanish.image, on: screen)
        let (window, whole): (CGWindowID?, Bool) = switch pick { case .window(let id, _): (id, true); case .area(_, _, let id): (id, false) }
        return vanish.hidden(in: view.local(pick.place(on: screen)), window: window, whole: whole)
    }

    private func saveBatch(on screen: NSScreen) {
        guard let picks = panels.first?.selectionView.state.batch.picks.items, !picks.isEmpty, let frozen else { NSSound.beep(); return }
        let batch = UUID()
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
                let view = panels.first { $0.selectionView.state.display == pick.screen }?.selectionView
                let hidden = await vanished(from: view, in: selection, on: display, frozen)
                guard var capture = await frozen.resolve(selection, on: display) else { NSSound.beep(); return }
                capture.hidden = hidden
                capture.batch = batch
                capture.correction = pick.correction
                captures.append(capture)
            }
            // Keep the selection editable on failure. Never save a batch
            // that was canceled or changed while a window was loading.
            guard self.frozen === frozen, panels.first?.selectionView.state.batch.picks.items == picks else { return }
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
        for panel in panels {
            if recording { panel.selectionView.state.setScrolling(false) }
            panel.selectionView.setRecording(recording)
        }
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
        Task { await capture(.area(screen.whole), on: screen) }
    }

    /// Captures the same area or window as last time.
    func repeatLast() {
        guard ready() else { return }
        guard let last else {
            NSSound.beep()
            return
        }
        Task { await capture(last.pick, on: last.screen) }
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
            last = (.area(screen.local(area), frame), screen)
        }
        repeatLast()
    }

    #if DEBUG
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
    #endif

    private func finish(_ pick: Pick?, marks: [Marker], on screen: NSScreen) {
        guard !panels.isEmpty else { return }
        let chosen = panels.first { $0.selectionView.state.display == screen.displayID }
        let correction = chosen?.selectionView.acceptedCorrection
        let view = chosen?.selectionView, marked = view?.state.marking?.hidden
        let numbering: Numbering? = marks.isEmpty ? nil : chosen?.selectionView.state.marking?.numbers == true ? .always : .never
        let forRecording = selectingForRecording
        // What was picked stays in sight until its picture is there to lift off it.
        // A page to scroll has to be seen live, so there it goes at once.
        let scrolling = chosen?.selectionView.state.scrollChosen == true
        let staying = pick == nil || forRecording || scrolling ? nil : chosen
        NSCursor.pop()
        for panel in panels where panel !== staying { panel.orderOut(nil) }
        panels = []
        selectingForRecording = false
        // The pictures are large, so they are not held past the pick.
        let frozen = frozen
        self.frozen = nil
        guard let pick else { return }
        if forRecording { return prepare(pick, on: screen) }
        let release = staying?.selectionView.finish(pick.place(on: screen))
        Task {
            let before = await vanished(from: view, in: pick, on: screen, frozen), hidden = marked ?? before
            var taken = await frozen?.resolve(pick, on: screen)
            if taken == nil, case .area = pick { taken = await picture(of: pick, on: screen) }
            guard var taken else {
                staying?.leave(fading: false)
                return NSSound.beep()
            }
            taken.marks = marks
            taken.hidden = hidden
            taken.numbering = numbering
            taken.correction = correction
            taken.release = release
            taken.selection = staying
            deliver(taken, scrolling: scrolling)
        }
    }

    private func capture(_ pick: Pick, on screen: NSScreen) async {
        guard let taken = await picture(of: pick, on: screen) else { return }
        if taken.windowID == nil { await look(under: taken.area) }
        deliver(taken)
    }

    /// What is there now, not when the screen was frozen.
    private func picture(of pick: Pick, on screen: NSScreen) async -> Capture? {
        let place = pick.place(on: screen)
        switch pick {
        case .area(let rect, let frame, _):
            return await shooter.shot(of: rect, on: screen).map { {
                var taken = Capture($0.isolated(frame), area: place, frame: frame)
                taken.ground = $0.image
                return taken
            }($0) }
        case .window(let id, _):
            let windows = windowsOnScreen()
            if windows.contains(where: { $0.id == id && !$0.isOrdinary }) {
                // A menu or a panel takes its colours from the screen, see `FrozenScreens`.
                return await FrozenScreens.take(windows, shooter: shooter).resolve(pick, on: screen)
            }
            return await shooter.shot(ofWindow: id).map { Capture($0, area: place, windowID: id) }
        }
    }

    /// `scrolling` holds it back until its page has been scrolled.
    private func deliver(_ capture: Capture, scrolling: Bool = false) {
        let area = capture.area
        if let screen = NSScreen.screens.first(where: { $0.frame.intersects(area.flippedOnMainScreen) }) {
            last = (capture.windowID.map { .window($0, area) } ?? .area(screen.local(area), capture.frame), screen)
        }
        Self.log.notice("Captured \(capture.image.width)x\(capture.image.height)\(capture.windowID == nil ? "" : " (window)", privacy: .public) with \(capture.marks.count) marks")
        var shelved: UUID?
        // Watching from here on, as saving the picture takes a moment and the hand may be quicker.
        let watching = (capture.windowID == nil ? capture.ground : capture.image).map { watch(capture, base: $0, asked: scrolling) { shelved } } ?? false
        if !scrolling || !watching { shelved = onCapture(capture) }
    }

    /// Lets the picture just taken grow if its page is scrolled on. True when it does.
    private func watch(_ capture: Capture, base: CGImage, asked: Bool, shelved: @escaping () -> UUID?) -> Bool {
        guard LongCapture.fits(capture, asked: asked), let last else { return false }
        long = LongCapture(after: capture, base: base, asked: asked, source: { [shooter] in
            switch last.pick {
            case .area(let rect, _, _): await shooter.recordingSource(of: rect, on: last.screen, known: asked)
            case .window(let id, _): await shooter.recordingSource(ofWindow: id, known: asked)
            }
        }, onDone: { [onCapture] made in
            var longer = Capture(image: made.image, scale: capture.scale, area: capture.area, windowID: capture.windowID, source: capture.source)
            longer.longer = .init(png: made.png, replaces: shelved(), small: made.small, place: made.place)
            _ = onCapture(longer)
        }, onShort: { [onCapture] in _ = onCapture(capture) })
        return long != nil
    }

    // MARK: Recording

    /// Puts up the controls for a recording of what was picked.
    private func prepare(_ pick: Pick, on screen: NSScreen) {
        let area = pick.place(on: screen)
        var window: CapturedWindow?
        let source: () async -> RecordingSession.Source?
        switch pick {
        case .area(let rect, _, _):
            window = WindowProbe.window(under: area)
            source = { [shooter] in await shooter.recordingSource(of: rect, on: screen) }
        case .window(let id, _):
            window = WindowProbe.window(id: id)
            source = { [shooter] in await shooter.recordingSource(ofWindow: id) }
        }
        #if DEBUG
        // The check records its own card, even when it selects a display region.
        if onlyWindow != nil { window = nil }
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
}
