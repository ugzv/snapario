import AppKit
import Carbon.HIToolbox
import os
import SnaparioCore
import SwiftUI
@preconcurrency import ScreenCaptureKit

/// Makes a screenshot longer when the page under it is scrolled right after it was taken. There
/// is nothing to switch on: the screenshot is on the shelf as always, and scrolling on is what
/// asks for more. Nothing shows until the page has really moved, and nothing is kept until Done.
@Observable final class LongCapture {
    enum Phase { case waiting, growing, lost, full, saving }

    /// The finished picture, already as a file's worth of data, for a long one takes a while to
    /// pack, and where on the screens its small one was shown.
    struct Result {
        var image: CGImage
        var png: Data
        var small: CGImage
        var place: CGRect
    }

    private(set) var phase = Phase.waiting
    private(set) var preview: CGImage?
    /// It is growing at its top, as when scrolling up through a chat.
    private(set) var growsUp = false
    /// Return and Escape belong to it, until something else is typed.
    var takesKeys: Bool { !keys.isEmpty }

    /// In global top-left-origin points.
    private let area: CGRect
    private let scale: CGFloat
    private let window: (id: CGWindowID, bounds: CGRect, pid: pid_t)?
    @ObservationIgnored private let source: Task<RecordingSession.Source?, Never>
    @ObservationIgnored private let onDone: (Result) -> Void
    @ObservationIgnored private var reader: ScrollReader?
    @ObservationIgnored private var strip: LongCaptureStrip?
    @ObservationIgnored private var outline: PlaceOutline?
    @ObservationIgnored private var hint: LongCaptureHint?
    @ObservationIgnored private var monitors: [Any] = []
    @ObservationIgnored private var observers: [NSObjectProtocol] = []
    private var keys: [HotKey] = []
    @ObservationIgnored private var typed: UInt32 = 0
    @ObservationIgnored private var watch: Task<Void, Never>?
    private let began = Date()
    @ObservationIgnored private var scrolledAt: Date?
    @ObservationIgnored private var lostAt: Date?
    private var over = false

    /// How long after a screenshot scrolling still belongs to it.
    private static let grace: TimeInterval = 2.5
    /// Without a scroll for this long, the page is being read, not captured.
    private static let idle: TimeInterval = 20
    /// The page has to move this many points before anything shows.
    private static let least: CGFloat = 40
    /// The first few screenshots say that it can be done.
    private static let hints = 5
    private static let log = Logger.snapario("capture")

    /// True while it shows, or puts the picture together.
    var isBusy: Bool { !over && phase != .waiting }

    /// Whether a screenshot of this place could go on. One of a whole screen has no page to follow.
    static func fits(_ capture: Capture) -> Bool {
        #if DEBUG
        // Your own scrolling is no business of a check's.
        if SelfCheck.isOn { return false }
        #endif
        return UserDefaults.standard.on(Setting.keepScrolling) && capture.batch == nil && capture.marks.isEmpty
            && capture.area.width >= 160 && capture.area.height >= 160
            && !NSScreen.screens.contains { $0.frame.size == capture.area.size }
            && capture.source?.isOrdinary != false
    }

    /// `base` is the picture of the place as it was, square corners and all.
    init?(after capture: Capture, base: CGImage, source: @escaping () async -> RecordingSession.Source?, onDone: @escaping (Result) -> Void) {
        area = capture.area
        scale = capture.scale
        let under = capture.windowID.flatMap(WindowProbe.window(id:)) ?? WindowProbe.window(under: capture.area)
        window = under.flatMap { found in WindowProbe.bounds(of: found.id).map { (found.id, $0, found.pid) } }
        self.source = Task { await source() }
        self.onDone = onDone
        guard let reader = ScrollReader(base: base, scale: capture.scale, area: capture.area) else { return nil }
        self.reader = reader
        reader.onUpdate = { [weak self] update in Task { @MainActor in self?.take(update) } }

        watch = Task { [weak self] in
            while (try? await Task.sleep(for: .milliseconds(150))) != nil, let self, !self.over { self.look() }
        }
        #if DEBUG
        // What you do meanwhile is no business of a check's.
        if SelfCheck.isOn { return }
        #endif
        // Seeing scrolls and clicks meant for other apps asks for no permission; keys would.
        monitors = [
            NSEvent.addGlobalMonitorForEvents(matching: .scrollWheel) { [weak self] event in self?.scrolled(event) },
            NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in self?.clicked() },
        ].compactMap { $0 }
        let center = NSWorkspace.shared.notificationCenter
        observers = [
            center.addObserver(forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main) { [weak self] note in
                let pid = (note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication)?.processIdentifier
                MainActor.assumeIsolated { if let self, pid != self.window?.pid { self.cancel() } }
            },
            center.addObserver(forName: NSWorkspace.activeSpaceDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.cancel() }
            },
        ]
    }

    // MARK: Watching

    private func scrolled(_ event: NSEvent) {
        let pointer = NSEvent.mouseLocation.flippedOnMainScreen
        guard !over, area.contains(pointer), event.scrollingDeltaY != 0 else { return }
        // What still runs on from a flick before the screenshot asks for nothing.
        if scrolledAt == nil {
            guard event.momentumPhase.isEmpty, Date().timeIntervalSince(began) < Self.grace else { return }
            start()
        }
        scrolledAt = Date()
    }

    private func start() {
        hint?.leave()
        hint = nil
        Task {
            guard let source = await source.value, !over, let reader else { return cancel() }
            do { try await reader.start(source) } catch {
                Self.log.error("Could not follow the page: \(error.localizedDescription, privacy: .public)")
                cancel()
            }
        }
    }

    /// A click in the same window may open a thread or press “Show more”. Anywhere else it is over.
    private func clicked() {
        guard let window, window.bounds.contains(NSEvent.mouseLocation.flippedOnMainScreen) else { return cancel() }
        if phase == .waiting { cancel() }
    }

    private func look() {
        guard phase != .saving else { return }
        let now = Date()
        guard let scrolledAt else {
            if now.timeIntervalSince(began) > Self.grace { return cancel() }
            if hint == nil, now.timeIntervalSince(began) > 0.4, Self.hintsLeft > 0 {
                Self.hintsLeft -= 1
                hint = LongCaptureHint(in: area.flippedOnMainScreen)
            }
            return
        }
        // A page that never moved has nothing to add.
        if now.timeIntervalSince(scrolledAt) > (phase == .waiting ? 2 : Self.idle) { return cancel() }
        if let lostAt, now.timeIntervalSince(lostAt) > 8 { return cancel() }
        if let window, WindowProbe.bounds(of: window.id) != window.bounds { return cancel() }
        // Typing means Return is wanted elsewhere: in a chat it sends the message.
        if takesKeys, Self.keysPressed != typed { releaseKeys() }
    }

    private static var hintsLeft: Int {
        get { hints - UserDefaults.standard.integer(forKey: Setting.scrollHints) }
        set {
            #if DEBUG
            // A check shares your settings, and must not use up your hints.
            if SelfCheck.isOn { return }
            #endif
            UserDefaults.standard.set(hints - newValue, forKey: Setting.scrollHints)
        }
    }

    private static var keysPressed: UInt32 {
        CGEventSource.counterForEventType(.combinedSessionState, eventType: .keyDown)
    }

    private func take(_ update: ScrollReader.Update) {
        guard !over, phase != .saving else { return }
        if update.stopped { return cancel() }
        if phase == .waiting {
            guard CGFloat(update.grown) >= Self.least * scale else { return }
            show()
        }
        if let small = update.preview { preview = small }
        growsUp = update.growsUp
        switch update.progress {
        case .lost:
            phase = .lost
            if lostAt == nil { lostAt = Date() }
        case .full: (phase, lostAt) = (.full, nil)
        case .followed, .still: (phase, lostAt) = (.growing, nil)
        }
    }

    private func show() {
        phase = .growing
        #if DEBUG
        // A check has nothing to show, and must not take your keys.
        if SelfCheck.isOn { return }
        #endif
        let place = area.flippedOnMainScreen
        outline = PlaceOutline(around: place, line: RoundedRectangle(cornerRadius: 6).strokeBorder(Brand.orange, lineWidth: 2.5))
        typed = Self.keysPressed
        keys = [
            HotKey(Shortcut(keyCode: kVK_Return, key: "\r", modifiers: [])) { [weak self] in self?.done() },
            HotKey(Shortcut(keyCode: kVK_Escape, key: "\u{1B}", modifiers: [])) { [weak self] in self?.cancel() },
        ]
        strip = LongCaptureStrip(beside: place, capture: self)
    }

    private func releaseKeys() {
        keys.forEach { $0.cancel() }
        keys = []
    }

    #if DEBUG
    /// Goes on as a scroll of the hand would have it.
    func scrollForTesting() {
        start()
        scrolledAt = Date()
    }

    /// Stands still at one moment, for a picture of the strip.
    func pose(_ phase: Phase, showing preview: CGImage) {
        watch?.cancel()
        (self.phase, self.preview) = (phase, preview)
    }
    #endif

    // MARK: Ending

    func done() {
        guard !over, phase != .waiting, phase != .saving, let reader else { return }
        phase = .saving
        releaseKeys()
        outline?.orderOut(nil)
        // It has been found, so it need not be pointed out again.
        Self.hintsLeft = 0
        Task {
            let made = await reader.finish()
            let place = strip?.picturePlace ?? area
            close()
            guard let made, let small = preview else { return NSSound.beep() }
            Self.log.notice("Scrolled on to \(made.image.width)x\(made.image.height)")
            onDone(Result(image: made.image, png: made.png, small: small, place: place))
        }
    }

    /// Leaves the screenshot as it was.
    func cancel() {
        guard !over, phase != .saving else { return }
        close()
    }

    private func close() {
        over = true
        watch?.cancel()
        monitors.forEach(NSEvent.removeMonitor)
        observers.forEach(NSWorkspace.shared.notificationCenter.removeObserver)
        (monitors, observers) = ([], [])
        releaseKeys()
        hint?.leave()
        outline?.orderOut(nil)
        strip?.leave()
        reader?.stop()
        (reader, hint, outline, strip) = (nil, nil, nil, nil)
    }
}

/// Reads the place off the screen while it scrolls, and puts the long picture together, all on a
/// queue of its own.
nonisolated final class ScrollReader: NSObject, SCStreamOutput, SCStreamDelegate, @unchecked Sendable {
    struct Update: @unchecked Sendable {
        var progress = LongPicture.Progress.still
        /// Rows beyond the first screenful.
        var grown = 0
        var growsUp = false
        var preview: CGImage?
        /// macOS or the person ended it from outside.
        var stopped = false
    }

    var onUpdate: (@Sendable (Update) -> Void)?
    private let queue = DispatchQueue(label: "snapario.scroll", qos: .userInteractive)
    private let picture: LongPicture
    private let size: (width: Int, height: Int)
    private let scale: CGFloat
    private let area: CGRect
    private var latest: ScrollFrame?
    private var stream: SCStream?
    private var movedAt: TimeInterval = 0, shownAt: TimeInterval = 0
    /// One for every frame, whatever the screen: as wide as any Mac's screen shows.
    private static let space = CGColorSpace(name: CGColorSpace.displayP3)!
    /// Pixels across in the small picture.
    private static let small = 300
    /// By then a scroll bar that comes and goes has gone.
    private static let settled: TimeInterval = 0.8

    init?(base: CGImage, scale: CGFloat, area: CGRect) {
        guard let first = ScrollFrame(base, space: Self.space), let picture = LongPicture(first: first, scale: scale, space: Self.space) else { return nil }
        self.picture = picture
        (self.scale, self.area, size) = (scale, area, (base.width, base.height))
    }

    func start(_ source: RecordingSession.Source) async throws {
        let config = source.config
        (config.width, config.height) = (size.width, size.height)
        config.pixelFormat = kCVPixelFormatType_32BGRA
        config.colorSpaceName = CGColorSpace.displayP3
        config.minimumFrameInterval = CMTime(value: 1, timescale: 60)
        config.queueDepth = 5
        config.showsCursor = false
        config.captureResolution = .best
        // For one window by itself, as in its screenshot.
        config.ignoreShadowsSingleWindow = true
        config.backgroundColor = .clear
        let stream = SCStream(filter: source.filter, configuration: config, delegate: self)
        try stream.addStreamOutput(self, type: .screen, sampleHandlerQueue: queue)
        queue.sync { self.stream = stream }
        try await stream.startCapture()
    }

    func stop() {
        onUpdate = nil
        queue.async {
            self.stream?.stopCapture { _ in }
            self.stream = nil
        }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        guard let info = (CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]])?.first,
              info[.status] as? Int == SCFrameStatus.complete.rawValue,
              let buffer = sample.imageBuffer, let frame = ScrollFrame(buffer) else { return }
        let now = ProcessInfo.processInfo.systemUptime
        let progress = picture.add(frame, at: now, pointer: pointer)
        latest = frame
        if progress != .still { movedAt = now }
        // Often enough to look alive.
        guard now - shownAt >= 0.08 || progress == .still else { return }
        shownAt = now
        onUpdate?(Update(progress: progress, grown: picture.grown, growsUp: picture.growsUp,
                         preview: picture.picture(every: max(1, size.width / Self.small), finished: false)))
    }

    func stream(_ stream: SCStream, didStopWithError error: Error) {
        onUpdate?(Update(stopped: true))
    }

    /// Where the pointer is in the frame.
    private var pointer: CGPoint? {
        guard let place = CGEvent(source: nil)?.location, area.contains(place) else { return nil }
        return CGPoint(x: (place.x - area.minX) * scale, y: (place.y - area.minY) * scale)
    }

    /// The whole picture, once the page has come to rest.
    @concurrent func finish() async -> (image: CGImage, png: Data)? {
        for _ in 0..<20 {
            let rest = queue.sync { Self.settled - (ProcessInfo.processInfo.systemUptime - movedAt) }
            guard rest > 0 else { break }
            try? await Task.sleep(for: .seconds(min(rest, 0.2)))
        }
        let image: CGImage? = queue.sync {
            if let latest { _ = picture.add(latest, at: ProcessInfo.processInfo.systemUptime, pointer: pointer) }
            return picture.picture()
        }
        guard let image else { return nil }
        return image.png(scale: scale).map { (image, $0) }
    }
}
