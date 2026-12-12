import AVFoundation
import SnaparioCore
import os
@preconcurrency import ScreenCaptureKit

/// Writes what a screen filter shows into a movie file, until told to stop or ended from
/// outside.
final class Recorder: NSObject {
    /// A recording left running is stopped after this long.
    enum Limit: Int, CaseIterable {
        case halfMinute = 30, minute = 60, twoMinutes = 120, fiveMinutes = 300
    }

    static var limit: TimeInterval {
        let saved = UserDefaults.standard.integer(forKey: Setting.recordingLimit)
        return TimeInterval((Limit(rawValue: saved) ?? .twoMinutes).rawValue)
    }

    /// Called when the recording ends without `stop`: macOS's own stop button, a window that
    /// closed, a display that went away. What was recorded is still there to be kept.
    var onEnded: (() -> Void)?
    private var stream: SCStream?
    private var output: SCRecordingOutput?
    private var file: URL?
    private nonisolated static let log = Logger.snapario("record")

    /// `points` is the size of the recorded part and `scale` the screen's pixels to a point.
    func start(_ filter: SCContentFilter, _ config: SCStreamConfiguration, points: CGSize, scale: CGFloat, to file: URL) async throws {
        let pixels = RecordingSize.pixels(for: points, scale: scale)
        config.width = Int(pixels.width)
        config.height = Int(pixels.height)
        config.minimumFrameInterval = CMTime(value: 1, timescale: 30)
        config.showsCursor = UserDefaults.standard.on(Setting.showCursor)

        let settings = SCRecordingOutputConfiguration()
        settings.outputURL = file
        settings.outputFileType = .mp4
        settings.videoCodecType = .h264
        let stream = SCStream(filter: filter, configuration: config, delegate: self)
        let output = SCRecordingOutput(configuration: settings, delegate: self)
        try stream.addRecordingOutput(output)
        try await stream.startCapture()
        self.stream = stream
        self.output = output
        self.file = file
    }

    /// Stops, if it has not stopped already, and returns the file once it is whole. Nil when
    /// nothing usable was recorded. Whether it is whole is read from the file itself: word
    /// of it may have come and gone, as it does when macOS's button ends the file first.
    func stop() async -> URL? {
        guard let file else { return nil }
        self.file = nil
        let current = stream
        stream = nil
        output = nil
        do {
            try await current?.stopCapture()
        } catch {
            Self.log.notice("The recording had already stopped: \(error.localizedDescription, privacy: .public)")
        }
        for _ in 0..<50 {
            if let length = try? await AVURLAsset(url: file).load(.duration), length.seconds > 0 {
                await Self.moveIndexForward(in: file)
                return file
            }
            try? await Task.sleep(for: .milliseconds(100))
        }
        Self.log.error("The recording's file was never completed")
        return nil
    }

    private func endedOutside() {
        guard stream != nil else { return }
        onEnded?()
    }

    #if DEBUG
    /// Does what macOS's stop button does, which no script can press: ends the file and
    /// leaves the stream running.
    func stopAsMacOSDoes() {
        if let output { try? stream?.removeRecordingOutput(output) }
    }
    #endif

    /// Puts the file's index ahead of its pictures, so a browser or a chat can start
    /// playing it before it has all of it. Nothing is encoded again. The file is left as it
    /// was if this fails.
    private nonisolated static func moveIndexForward(in file: URL) async {
        let copy = file.deletingLastPathComponent().appendingPathComponent(".\(UUID().uuidString).mp4")
        defer { try? FileManager.default.removeItem(at: copy) }
        guard let export = AVAssetExportSession(asset: AVURLAsset(url: file), presetName: AVAssetExportPresetPassthrough)
        else { return }
        export.shouldOptimizeForNetworkUse = true
        do {
            try await export.export(to: copy, as: .mp4)
            _ = try FileManager.default.replaceItemAt(file, withItemAt: copy)
        } catch {
            log.error("Could not move the index forward: \(error.localizedDescription, privacy: .public)")
        }
    }
}

extension Recorder: SCStreamDelegate, SCRecordingOutputDelegate {
    nonisolated func stream(_ stream: SCStream, didStopWithError error: Error) {
        Self.log.notice("The stream stopped: \(error.localizedDescription, privacy: .public)")
        Task { @MainActor in self.endedOutside() }
    }

    nonisolated func recordingOutputDidFinishRecording(_ recordingOutput: SCRecordingOutput) {
        Task { @MainActor in self.endedOutside() }
    }

    nonisolated func recordingOutput(_ recordingOutput: SCRecordingOutput, didFailWithError error: Error) {
        Self.log.error("Recording failed: \(error.localizedDescription, privacy: .public)")
        Task { @MainActor in self.endedOutside() }
    }
}
