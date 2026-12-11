import AVFoundation
import CoreGraphics
import SnaparioCore

/// The moments of a recording worth looking at, saved as pictures. An agent cannot watch a
/// video, and most frames of a screen recording repeat the one before.
nonisolated enum KeyFrames {
    struct Frame: Sendable {
        var seconds: Double
        var file: URL
    }

    private static let most = 8
    /// A recording is sampled this often, and no more than this many times.
    private static let step = 0.25
    private static let samples = 80
    private static let maxSide = 1600
    /// A sample is a new moment when this share of it has changed.
    private static let changedShare = 0.004

    static func write(of video: URL, into folder: URL) async -> [Frame] {
        let asset = AVURLAsset(url: video)
        guard let length = try? await asset.load(.duration).seconds, length > 0 else { return [] }
        let count = min(Int(length / step) + 1, samples)
        let times = (0..<count).map { CMTime(seconds: length * Double($0) / Double(count), preferredTimescale: 600) }
        let generator = AVAssetImageGenerator(asset: asset)
        generator.appliesPreferredTrackTransform = true
        generator.maximumSize = CGSize(width: maxSide, height: maxSide)
        generator.requestedTimeToleranceBefore = .zero
        generator.requestedTimeToleranceAfter = CMTime(seconds: step / 2, preferredTimescale: 600)

        var taken: [(seconds: Double, image: CGImage, look: [UInt8])] = []
        for await result in generator.images(for: times) {
            guard let image = try? result.image else { continue }
            taken.append((result.requestedTime.seconds, image, look(of: image)))
        }
        let chosen = Moments.worthShowing(count: taken.count, most: most) { last, sample in
            let changed = zip(taken[last].look, taken[sample].look).count { abs(Int($0) - Int($1)) > 24 }
            return Double(changed) > Double(taken[sample].look.count) * changedShare
        }
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        return chosen.enumerated().compactMap { number, index in
            let file = folder.appendingPathComponent("Frame \(number + 1).png")
            return taken[index].image.writePNG(to: file) ? Frame(seconds: taken[index].seconds, file: file) : nil
        }
    }

    /// The same for the agent server, which answers one line at a time and has nothing else
    /// to do while the frames are made.
    static func waitFor(_ video: URL, into folder: URL) -> [Frame] {
        final class Box: @unchecked Sendable { var frames: [Frame] = [] }
        let box = Box()
        let done = DispatchSemaphore(value: 0)
        Task.detached {
            box.frames = await write(of: video, into: folder)
            done.signal()
        }
        done.wait()
        return box.frames
    }

    /// A small grey copy of a frame, enough to tell whether the screen changed.
    private static func look(of image: CGImage) -> [UInt8] {
        let width = 128, height = 80
        var pixels = [UInt8](repeating: 0, count: width * height)
        pixels.withUnsafeMutableBytes { buffer in
            let context = CGContext(
                data: buffer.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width,
                space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue)
            context?.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        }
        return pixels
    }
}
