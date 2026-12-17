import CoreImage
import Vision

/// The subject of a photo, such as a person, a pet or a thing, cut from what is behind it.
nonisolated enum PhotoSubject {
    /// A subject smaller than this share of the picture is a detail, and one larger is the
    /// picture itself: neither steps off it.
    private static let sizes: ClosedRange<Double> = 0.04...0.8

    private static let context = CIContext(options: [.cacheIntermediates: false])

    /// The whole picture with all but its subject clear, at its own size. Nil when it has none.
    static func cutout(of image: CGImage) -> CGImage? {
        let request = VNGenerateForegroundInstanceMaskRequest()
        let handler = VNImageRequestHandler(cgImage: image)
        guard (try? handler.perform([request])) != nil, let found = request.results?.first, !found.allInstances.isEmpty,
              sizes.contains(share(of: found.instanceMask)),
              let masked = try? found.generateMaskedImage(ofInstances: found.allInstances, from: handler, croppedToInstancesExtent: false)
        else { return nil }
        let picture = CIImage(cvPixelBuffer: masked)
        return context.createCGImage(picture, from: picture.extent)
    }

    /// How much of the picture the mask holds: every instance is a number above zero.
    private static func share(of mask: CVPixelBuffer) -> Double {
        CVPixelBufferLockBaseAddress(mask, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(mask, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddress(mask) else { return 0 }
        let width = CVPixelBufferGetWidth(mask), height = CVPixelBufferGetHeight(mask), row = CVPixelBufferGetBytesPerRow(mask)
        let bytes = base.assumingMemoryBound(to: UInt8.self)
        var held = 0
        for y in 0..<height {
            for x in 0..<width where bytes[y * row + x] != 0 { held += 1 }
        }
        return Double(held) / Double(max(1, width * height))
    }
}
