import AVFoundation
import AppKit
import os
@preconcurrency import ScreenCaptureKit

/// A finished recording, with what the shelf wants to know about it.
struct Recording {
    var file: URL
    /// What was recorded, in global top-left-origin points.
    var area: CGRect
    var window: CapturedWindow?
    var size: CGSize
    var seconds: Double
}

/// One recording, from the moment its place is picked until its file is handed over: ready
/// with a Start button, then recording with the time and Stop, then saving.
@Observable final class RecordingSession {
    enum Phase: Equatable {
        case ready
        case recording(since: Date)
        case saving
    }

    /// What to ask the system for to record the picked place.
    nonisolated struct Source: @unchecked Sendable {
        var filter: SCContentFilter
        var config: SCStreamConfiguration
        var points: CGSize
        var scale: CGFloat
    }

    private(set) var phase = Phase.ready
    /// The picked place, in global top-left-origin points.
    let area: CGRect
    private let window: CapturedWindow?
    /// Asked when recording starts, so Snapario's own windows are up by then and left out.
    @ObservationIgnored private let source: () async -> Source?
    /// Called each time the phase changes.
    @ObservationIgnored private let onChange: () -> Void
    /// Called once, when it is over. `kept` is false when the user threw it away or never
    /// started; a kept recording that is nil could not be saved.
    @ObservationIgnored private let onEnd: (_ recording: Recording?, _ kept: Bool) -> Void
    @ObservationIgnored private let recorder = Recorder()
    @ObservationIgnored private var bar: RecordingBar?
    @ObservationIgnored private var outline: PlaceOutline?
    @ObservationIgnored private var limit: Task<Void, Never>?
    private(set) var starting = false
    /// How long it ran, once it has stopped.
    private(set) var recorded: TimeInterval = 0
    private static let log = Logger.snapario("record")

    init(
        area: CGRect, window: CapturedWindow?, source: @escaping () async -> Source?,
        onChange: @escaping () -> Void, onEnd: @escaping (Recording?, Bool) -> Void
    ) {
        self.area = area
        self.window = window
        self.source = source
        self.onChange = onChange
        self.onEnd = onEnd
        recorder.onEnded = { [weak self] in self?.stop() }
    }

    /// Outlines the place and puts the bar beside it, ready to start.
    func present() {
        let onScreen = area.flippedOnMainScreen
        outline = PlaceOutline(around: onScreen, line: RecordingLine(session: self))
        bar = RecordingBar(beside: onScreen, session: self)
        onChange()
    }

    /// The one key and button that carries on: starts when ready, stops when recording.
    func advance() {
        switch phase {
        case .ready: start()
        case .recording: stop()
        case .saving: break
        }
    }

    func start() {
        guard phase == .ready, !starting else { return }
        starting = true
        Task {
            defer { starting = false }
            guard let source = await source() else { return fail("Could not find what to record") }
            do {
                try await recorder.start(
                    source.filter, source.config, points: source.points, scale: source.scale,
                    to: ShelfDisk.newRecording(at: Date()))
            } catch {
                return fail("Could not start recording: \(error.localizedDescription)")
            }
            set(.recording(since: Date()))
            limit = Task {
                guard (try? await Task.sleep(for: .seconds(Recorder.limit))) != nil else { return }
                stop()
            }
        }
    }

    func stop() {
        guard case .recording = phase else { return }
        Task { await finish(keeping: true) }
    }

    /// Leaves without recording, or throws away what is being recorded.
    func cancel() {
        switch phase {
        case .ready where !starting: close(nil, kept: false)
        case .recording: Task { await finish(keeping: false) }
        default: break
        }
    }

    /// Stops and keeps the recording, returning once it is handed over.
    func finish(keeping: Bool) async {
        guard case .recording(let since) = phase else { return }
        limit?.cancel()
        recorded = Date().timeIntervalSince(since)
        // Nothing is saved when it is thrown away, so the bar does not say so.
        if !keeping {
            bar?.orderOut(nil)
            outline?.orderOut(nil)
        }
        set(.saving)
        let file = await recorder.stop()
        guard keeping else {
            // To the Trash, in case the button was pressed by mistake.
            if let file { try? FileManager.default.trashItem(at: file, resultingItemURL: nil) }
            return close(nil, kept: false)
        }
        guard let file, let found = await Self.measure(file) else { return close(nil, kept: true) }
        close(Recording(file: file, area: area, window: window, size: found.size, seconds: found.seconds), kept: true)
    }

    /// How long a movie file runs and how large its picture is. Nil when it cannot be read,
    /// such as one that was never finished.
    static func measure(_ file: URL) async -> (seconds: Double, size: CGSize)? {
        let asset = AVURLAsset(url: file)
        guard let length = try? await asset.load(.duration), length.seconds > 0,
              let track = try? await asset.loadTracks(withMediaType: .video).first,
              let size = try? await track.load(.naturalSize)
        else { return nil }
        return (length.seconds, size)
    }

    #if DEBUG
    func stopAsMacOSDoes() {
        recorder.stopAsMacOSDoes()
    }

    /// Stands still at one moment, for a picture of the bar.
    func pose(_ phase: Phase, starting: Bool) {
        (self.phase, self.starting, recorded) = (phase, starting, 65)
    }
    #endif

    private func set(_ new: Phase) {
        phase = new
        onChange()
    }

    private func fail(_ reason: String) {
        Self.log.error("\(reason, privacy: .public)")
        close(nil, kept: true)
    }

    private func close(_ recording: Recording?, kept: Bool) {
        bar?.orderOut(nil)
        outline?.orderOut(nil)
        bar = nil
        outline = nil
        onEnd(recording, kept)
    }
}
