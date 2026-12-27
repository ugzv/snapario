import AppKit
import Carbon.HIToolbox
import os
import SnaparioCore
import SwiftUI
@preconcurrency import ScreenCaptureKit

/// Makes a screenshot longer while the page under it is scrolled. It starts in one of two ways:
/// - Scrolling on right after a screenshot. That one is on the shelf as always, and nothing
///   shows until the page has really moved.
/// - Asked for, with the Scroll button or its shortcut. Then it says at once what to do, and
///   the screenshot is kept back until it ends.
@Observable final class LongCapture {
    /// Waiting is for the page to move for the first time.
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
    /// Snapario scrolls the page itself.
    private(set) var scrollsItself = false
    /// It would, but the pointer is not on the page.
    private(set) var isHeld = false
    /// macOS is asking whether it may.
    private(set) var isAsking = false
    /// The strip offers to scroll, to someone who has come a long way by hand.
    private(set) var offersItself = false
    /// It tried, and the page did not go along.
    private(set) var cannotScroll = false
    /// The person asked for it, with the Scroll button or by having it scroll itself, so only they
    /// or the page's end finish it.
    private(set) var wasAsked: Bool
    /// Return and Escape belong to it, until something else is typed.
    var takesKeys: Bool { !keys.isEmpty }

    /// In global top-left-origin points.
    private let area: CGRect
    private let scale: CGFloat
    private let window: (id: CGWindowID, bounds: CGRect, pid: pid_t)?
    @ObservationIgnored private let source: Task<RecordingSession.Source?, Never>
    @ObservationIgnored private let onDone: (Result) -> Void
    /// Keeps the screenshot as it was, where it was held back.
    @ObservationIgnored private let onShort: () -> Void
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
    @ObservationIgnored private var grown = 0
    @ObservationIgnored private var place = 0
    @ObservationIgnored private var auto: AutoScroll?
    @ObservationIgnored private var slower: ScrollSlower?
    @ObservationIgnored private var follows = false
    private var over = false

    /// How long after a screenshot scrolling still belongs to it.
    private static let grace: TimeInterval = 2.5
    /// Without a scroll for this long, the page is being read, not captured.
    private static let idle: TimeInterval = 20
    /// The same where it was asked for. Then what there is gets kept.
    private static let askedIdle: TimeInterval = 90
    /// The page has to move this many points before anything shows.
    private static let least: CGFloat = 40
    /// The first few screenshots say that it can be done.
    private static let hints = 5
    private static let log = Logger.snapario("capture")

    /// True while it shows, or puts the picture together.
    var isBusy: Bool { !over && (wasAsked || phase != .waiting) }

    /// Whether a screenshot of this place could go on. One of a whole screen has no page to follow.
    static func fits(_ capture: Capture, asked: Bool) -> Bool {
        #if DEBUG
        // Your own scrolling is no business of a check's.
        if SelfCheck.isOn { return false }
        #endif
        return (asked || UserDefaults.standard.on(Setting.keepScrolling)) && capture.batch == nil && capture.marks.isEmpty && capture.hidden.isEmpty
            && min(capture.area.width, capture.area.height) >= SmartSelect.leastFollowed
            && !NSScreen.screens.contains { $0.frame.size == capture.area.size }
            && capture.source?.isOrdinary != false
    }

    /// `base` is the picture of the place as it was, square corners and all.
    init?(after capture: Capture, base: CGImage, asked: Bool = false, source: @escaping () async -> RecordingSession.Source?,
          onDone: @escaping (Result) -> Void, onShort: @escaping () -> Void = {}) {
        area = capture.area
        scale = capture.scale
        let under = capture.windowID.flatMap(WindowProbe.window(id:)) ?? WindowProbe.window(under: capture.area)
        window = under.flatMap { found in WindowProbe.bounds(of: found.id).map { (found.id, $0, found.pid) } }
        self.source = Task { await source() }
        (wasAsked, self.onDone, self.onShort) = (asked, onDone, onShort)
        guard let reader = ScrollReader(base: base, scale: capture.scale, area: capture.area) else { return nil }
        self.reader = reader
        reader.onUpdate = { [weak self] update in Task { @MainActor in self?.take(update) } }

        watch = Task { [weak self] in
            while (try? await Task.sleep(for: .milliseconds(150))) != nil, let self, !self.over { self.look() }
        }
        if asked {
            show()
            start()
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
                MainActor.assumeIsolated { if let self, pid != self.window?.pid { self.leaveOff() } }
            },
            center.addObserver(forName: NSWorkspace.activeSpaceDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.leaveOff() }
            },
        ]
    }

    // MARK: Watching

    private func scrolled(_ event: NSEvent) {
        let pointer = NSEvent.mouseLocation.flippedOnMainScreen
        guard !over, event.cgEvent.map(AutoScroll.isOwn) != true, area.contains(pointer), event.scrollingDeltaY != 0 else { return }
        // The hand takes over.
        if scrollsItself, event.momentumPhase.isEmpty { stopScrolling() }
        // What still runs on from a flick before the screenshot asks for nothing.
        if scrolledAt == nil, !wasAsked {
            guard event.momentumPhase.isEmpty, Date().timeIntervalSince(began) < Self.grace else { return }
            start()
        }
        scrolledAt = Date()
    }

    private func start() {
        hint?.leave()
        hint = nil
        Task {
            guard let source = await source.value, !over, let reader else { return leaveOff() }
            do {
                try await reader.start(source)
                follows = true
                if wasAsked, AutoScroll.isReady { scrollItself() }
            } catch {
                Self.log.error("Could not follow the page: \(error.localizedDescription, privacy: .public)")
                leaveOff()
            }
        }
    }

    /// A click in the same window may open a thread or press “Show more”. Anywhere else it is over.
    private func clicked() {
        guard !wasAsked else { return }
        guard let window, window.bounds.contains(NSEvent.mouseLocation.flippedOnMainScreen) else { return cancel() }
        if phase == .waiting { cancel() }
    }

    private func look() {
        guard phase != .saving else { return }
        if isAsking {
            if AutoScroll.isAllowed { goOn(itself: true) }
            return
        }
        let now = Date()
        if scrollsItself, !isHeld { scrolledAt = now }
        // One frame that is not followed is often made good by the next.
        if strip != nil, !scrollsItself, let lostAt, now.timeIntervalSince(lostAt) > 0.3, hint?.words.isLost != true {
            hint?.leave()
            hint = LongCaptureHint(in: area.flippedOnMainScreen, text: growsUp ? .tooFastUp : .tooFast)
        }
        if strip != nil, phase == .growing, !offersItself, !scrollsItself, CGFloat(grown) > area.height * scale * 3, AutoScroll.mayOffer {
            offersItself = true
            AutoScroll.offered()
        }
        guard let scrolledAt = scrolledAt ?? (wasAsked ? began : nil) else {
            if now.timeIntervalSince(began) > Self.grace { return cancel() }
            if hint == nil, now.timeIntervalSince(began) > 0.4, Self.hintsLeft > 0 {
                Self.hintsLeft -= 1
                hint = LongCaptureHint(in: area.flippedOnMainScreen)
            }
            return
        }
        // A page that never moved has nothing to add.
        if now.timeIntervalSince(scrolledAt) > (wasAsked ? Self.askedIdle : phase == .waiting ? 2 : Self.idle) { return leaveOff() }
        if !wasAsked, !scrollsItself, let lostAt, now.timeIntervalSince(lostAt) > 8 { return cancel() }
        if let window, WindowProbe.bounds(of: window.id) != window.bounds { return leaveOff() }
        // Typing means Return is wanted elsewhere: in a chat it sends the message. Where it was
        // asked for, keys scroll the page.
        if !wasAsked, takesKeys, Self.keysPressed != typed { releaseKeys() }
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
        if update.stopped { return leaveOff() }
        if phase == .waiting, !wasAsked {
            guard CGFloat(update.grown) >= Self.least * scale else { return }
            show()
        }
        if let small = update.preview { preview = small }
        (grown, place, growsUp) = (update.grown, update.place, update.growsUp)
        // Still where it began. A page gone before the first frame came is lost, and says so.
        if grown == 0, update.progress != .lost {
            (phase, lostAt) = (.waiting, nil)
            return
        }
        // Scrolling by itself starts before there was time to read it.
        if update.progress != .lost, !scrollsItself || Date().timeIntervalSince(began) > 3.5 {
            hint?.leave()
            hint = nil
        }
        switch update.progress {
        case .lost:
            phase = .lost
            if lostAt == nil { lostAt = Date() }
        case .full:
            (phase, lostAt) = (.full, nil)
            // The page goes on, so the person gets to see that this is where it was cut.
            stopScrolling()
        case .followed, .still: (phase, lostAt) = (.growing, nil)
        }
    }

    private func show() {
        if !wasAsked { phase = .growing }
        #if DEBUG
        // A check has nothing to show, and must not take your keys.
        if SelfCheck.isOn { return }
        #endif
        let place = area.flippedOnMainScreen
        outline = PlaceOutline(around: place, line: RoundedRectangle(cornerRadius: 6).strokeBorder(Brand.orange, lineWidth: 2.5))
        takeKeys()
        strip = LongCaptureStrip(beside: place, capture: self)
        if AutoScroll.isReady { slower = ScrollSlower(over: area) }
        if wasAsked { hint = LongCaptureHint(in: place, text: AutoScroll.isReady ? .scrollsItself : .scrollNow) }
    }

    // MARK: Scrolling by itself

    /// The button in the strip.
    func toggleScrolling() {
        wasAsked = true
        if scrollsItself { return stopScrolling() }
        if isAsking {
            // By hand after all, which is an answer to the offer as well.
            if !AutoScroll.isAllowed { UserDefaults.standard.set(false, forKey: Setting.autoScroll) }
            return goOn(itself: false)
        }
        offersItself = false
        UserDefaults.standard.set(true, forKey: Setting.autoScroll)
        guard !AutoScroll.isAllowed else { return scrollItself() }
        // The page is covered while macOS asks, which is not for the picture, and the keys are
        // needed there.
        isAsking = true
        reader?.isPaused = true
        releaseKeys()
        AutoScroll.askForAccess()
    }

    /// Back to the page, and on with it.
    private func goOn(itself: Bool) {
        isAsking = false
        scrolledAt = Date()
        takeKeys()
        window.flatMap { NSRunningApplication(processIdentifier: $0.pid) }?.activate()
        Task {
            try? await Task.sleep(for: .seconds(0.7))
            guard !over else { return }
            reader?.isPaused = false
            if itself { scrollItself() }
        }
    }

    private func scrollItself() {
        guard !over, follows, !scrollsItself, phase != .saving, phase != .full,
              let screen = NSScreen.screens.first(where: { $0.frame.intersects(area.flippedOnMainScreen) }) ?? NSScreen.main else { return }
        (scrollsItself, cannotScroll) = (true, false)
        if slower == nil, strip != nil { slower = ScrollSlower(over: area) }
        if !isOnPage(CGEvent(source: nil)?.location ?? .zero), !Setting.isChecking {
            // Only what is under the pointer scrolls, and it was just on the strip's button.
            CGWarpMouseCursorPosition(pageSpot)
        }
        auto = AutoScroll(height: area.height, on: screen, place: { [weak self] in
            guard let self else { return (0, false) }
            return (Int(CGFloat(place) / scale), phase == .lost)
        }, isOnPage: { [weak self] in self?.isOnPage($0) == true }, onHold: { [weak self] in self?.isHeld = $0 }, onEnd: { [weak self] end in
            guard let self else { return }
            if end == .pageEnd { return done() }
            stopScrolling()
            cannotScroll = true
        })
    }

    private func stopScrolling() {
        auto?.stop()
        (auto, scrollsItself, isHeld) = (nil, false, false)
    }

    /// Whether scrolling at `point` reaches the page, and not the strip or the shelf over it.
    private func isOnPage(_ point: CGPoint) -> Bool {
        area.contains(point) && !NSApp.windows.contains { $0.isVisible && !$0.ignoresMouseEvents && $0.frame.flippedOnMainScreen.contains(point) }
    }

    /// The middle of the page, or well to the left where the strip lies over that.
    private var pageSpot: CGPoint {
        let middle = CGPoint(x: area.midX, y: area.midY)
        return isOnPage(middle) ? middle : CGPoint(x: area.minX + area.width / 4, y: area.midY)
    }

    private func takeKeys() {
        typed = Self.keysPressed
        keys = [
            HotKey(Shortcut(keyCode: kVK_Return, key: "\r", modifiers: [])) { [weak self] in self?.done() },
            HotKey(Shortcut(keyCode: kVK_Escape, key: "\u{1B}", modifiers: [])) { [weak self] in self?.cancel() },
        ]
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
    func pose(_ phase: Phase, showing preview: CGImage, itself: Bool = false, held: Bool = false, asking: Bool = false, offering: Bool = false) {
        watch?.cancel()
        (self.phase, self.preview, scrollsItself, isHeld, isAsking, offersItself) = (phase, preview, itself, held, asking, offering)
    }
    #endif

    // MARK: Ending

    func done() {
        guard !over, phase != .saving, let reader else { return }
        stopScrolling()
        guard grown > 0 else {
            close()
            return onShort()
        }
        phase = .saving
        releaseKeys()
        outline?.orderOut(nil)
        // It has been found, so it need not be pointed out again.
        if !wasAsked { Self.hintsLeft = 0 }
        Task {
            let made = await reader.finish()
            let place = strip?.picturePlace ?? area
            close()
            guard let made, let small = preview else { return NSSound.beep() }
            Self.log.notice("Scrolled on to \(made.image.width)x\(made.image.height)")
            onDone(Result(image: made.image, png: made.png, small: small, place: place))
        }
    }

    /// Something else is going on now. What was asked for is kept as far as it got.
    func leaveOff(forAnother: Bool = false) {
        // macOS's own question comes to the front, and so does its list.
        guard !isAsking || forAnother else { return }
        if wasAsked { done() } else { cancel() }
    }

    /// Drops the long picture. A screenshot that is on the shelf stays there.
    func cancel() {
        guard !over, phase != .saving else { return }
        close()
    }

    private func close() {
        over = true
        stopScrolling()
        watch?.cancel()
        monitors.forEach(NSEvent.removeMonitor)
        observers.forEach(NSWorkspace.shared.notificationCenter.removeObserver)
        (monitors, observers) = ([], [])
        releaseKeys()
        hint?.leave()
        outline?.orderOut(nil)
        strip?.leave()
        reader?.stop()
        slower?.stop()
        slower = nil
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
        /// How far down the page is from where it began, in rows.
        var place = 0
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
    /// How many frames it has taken in, and the finished picture as it was after so many of them. It
    /// is made each time the page comes to rest, so it is there by the time Done is pressed.
    private var frames = 0
    private var made: (frames: Int, picture: Task<Finished?, Never>)?
    private var waitsForRest = false
    typealias Finished = (image: CGImage, png: Data)
    /// What comes in is not the page for now.
    var isPaused: Bool {
        get { queue.sync { paused } }
        set { queue.sync { paused = newValue } }
    }
    private var paused = false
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
            (self.stream, self.made) = (nil, nil)
        }
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sample: CMSampleBuffer, of type: SCStreamOutputType) {
        guard let info = (CMSampleBufferGetSampleAttachmentsArray(sample, createIfNecessary: false) as? [[SCStreamFrameInfo: Any]])?.first,
              info[.status] as? Int == SCFrameStatus.complete.rawValue,
              !paused, let buffer = sample.imageBuffer, let frame = ScrollFrame(buffer) else { return }
        let now = ProcessInfo.processInfo.systemUptime
        let progress = picture.add(frame, at: now, pointer: pointer)
        (latest, frames) = (frame, frames + 1)
        if progress != .still { movedAt = now }
        if progress == .followed { prepareAtRest() }
        // Often enough to look like it runs.
        guard now - shownAt >= 0.03 || progress != .followed else { return }
        shownAt = now
        onUpdate?(Update(progress: progress, grown: picture.grown, place: picture.place, growsUp: picture.growsUp,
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

    private var timeToRest: TimeInterval { Self.settled - (ProcessInfo.processInfo.systemUptime - movedAt) }

    private func prepareAtRest() {
        guard !waitsForRest else { return }
        waitsForRest = true
        made = nil
        queue.asyncAfter(deadline: .now() + max(0, timeToRest) + 0.02) { [weak self] in
            guard let self, stream != nil else { return }
            waitsForRest = false
            if timeToRest > 0 { prepareAtRest() } else { _ = finished() }
        }
    }

    /// The picture as it is now, made only once.
    private func finished() -> Task<Finished?, Never> {
        if let made, made.frames == frames { return made.picture }
        if let latest { _ = picture.add(latest, at: ProcessInfo.processInfo.systemUptime, pointer: pointer) }
        let image = picture.picture(), scale = scale
        let task = Task.detached(priority: .userInitiated) { () -> Finished? in
            guard let image, let png = image.png(scale: scale) else { return nil }
            return (image, png)
        }
        made = (frames, task)
        return task
    }

    /// The whole picture, once the page has come to rest.
    @concurrent func finish() async -> Finished? {
        for _ in 0..<20 {
            let rest = queue.sync { timeToRest }
            guard rest > 0 else { break }
            try? await Task.sleep(for: .seconds(min(rest, 0.2)))
        }
        return await queue.sync { finished() }.value
    }
}
