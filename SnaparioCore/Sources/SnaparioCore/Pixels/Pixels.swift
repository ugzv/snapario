import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

public extension CGContext {
    /// A canvas of 8-bit pixels with alpha, which is what every colour picture here is drawn
    /// on: four bytes each, row after row from the top. With `data`, the pixels are kept there.
    /// A gray, palette or print `space` has no room for colour or alpha, so sRGB stands in.
    static func rgba(_ width: Int, _ height: Int, space: CGColorSpace? = nil, data: UnsafeMutableRawPointer? = nil) -> CGContext? {
        let space = space?.model == .rgb || space == nil ? space : CGColorSpace(name: CGColorSpace.sRGB)
        return CGContext(
            data: data, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
            space: space ?? CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
    }
}

public extension CGContext {
    /// A canvas with 256 steps between each two shades a screen shows, for blends. With `data`, the
    /// pixels are kept there: four numbers each, row after row from the top.
    static func fine(_ width: Int, _ height: Int, data: UnsafeMutableRawPointer? = nil) -> CGContext? {
        CGContext(data: data, width: width, height: height, bitsPerComponent: 16, bytesPerRow: width * 8,
                  space: CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB(),
                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder16Little.rawValue)
    }

    /// A fine canvas as a picture of ordinary pixels. A shade between two is shown as both by turns, in
    /// a pattern of four by four too faint to see. It hides the steps of a blend as random grain does,
    /// but repeats, so a PNG of it stays small.
    func dithered() -> CGImage? {
        guard bitsPerComponent == 16, let data, let result = CGContext.rgba(width, height, space: colorSpace), let out = result.data else { return nil }
        let from = data.assumingMemoryBound(to: UInt16.self), to = out.assumingMemoryBound(to: UInt8.self)
        let across = width * 4, down = height, fromRow = bytesPerRow / 2, toRow = result.bytesPerRow
        // How far a shade must be on its way to the next one to be shown as that, in 65536ths.
        let turns: [UInt32] = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5].map { ($0 * 2 + 1) * 2048 }
        turns.withUnsafeBufferPointer { turns in
            for y in 0..<down {
                let source = from + y * fromRow, target = to + y * toRow
                for i in 0..<across {
                    // 65535 is 255 whole shades, each of them 257.
                    let shade = UInt32(source[i]) * 255
                    target[i] = UInt8(min(255, (shade + shade >> 16 + turns[y & 3 << 2 | i >> 2 & 3]) >> 16))
                }
            }
        }
        return result.makeImage()
    }
}

public extension CGImage {
    /// A canvas with this picture on it, to change or to draw on.
    func canvas() -> CGContext? {
        guard let canvas = CGContext.rgba(width, height, space: colorSpace) else { return nil }
        canvas.draw(self, in: CGRect(x: 0, y: 0, width: width, height: height))
        return canvas
    }

    /// The picture drawn at this size and read as numbers: red, green, blue and alpha for
    /// each pixel, row after row from the top.
    func rgbaBytes(width: Int, height: Int, quality: CGInterpolationQuality = .default, space: CGColorSpace? = nil) -> [UInt8]? {
        var pixels = [UInt8](repeating: 0, count: width * height * 4)
        let drawn = pixels.withUnsafeMutableBytes { buffer -> Bool in
            guard let context = CGContext.rgba(width, height, space: space, data: buffer.baseAddress) else { return false }
            context.interpolationQuality = quality
            context.draw(self, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        return drawn ? pixels : nil
    }

    /// True when both show the same, pixel for pixel. A copy that went through the clipboard can
    /// be off by a rounding of its colours, which does not count.
    func looksSame(as other: CGImage) -> Bool {
        let space = CGColorSpace(name: CGColorSpace.sRGB)
        guard width == other.width, height == other.height,
              let mine = rgbaBytes(width: width, height: height, space: space),
              let theirs = other.rgbaBytes(width: width, height: height, space: space) else { return false }
        return mine == theirs || zip(mine, theirs).allSatisfy { max($0, $1) - min($0, $1) <= 3 }
    }

    /// A smaller or larger copy, scaled smoothly.
    func scaled(by scale: CGFloat) -> CGImage? {
        let size = CGSize(width: (CGFloat(width) * scale).rounded(), height: (CGFloat(height) * scale).rounded())
        guard let copy = CGContext.rgba(Int(size.width), Int(size.height), space: colorSpace) else { return nil }
        copy.interpolationQuality = .high
        copy.draw(self, in: CGRect(origin: .zero, size: size))
        return copy.makeImage()
    }

    /// For `dpi` see `Upright.dpi`.
    func writePNG(to file: URL, dpi: CGFloat? = nil) -> Bool {
        guard let destination = CGImageDestinationCreateWithURL(file as CFURL, UTType.png.identifier as CFString, 1, nil)
        else { return false }
        CGImageDestinationAddImage(destination, self, Self.density(dpi) as CFDictionary)
        return CGImageDestinationFinalize(destination)
    }

    private static func density(_ dpi: CGFloat?) -> [CFString: Any] {
        dpi.map { [kCGImagePropertyDPIWidth: $0, kCGImagePropertyDPIHeight: $0] } ?? [:]
    }

    /// JPEG has no alpha. Composite transparent window corners on white. For `dpi` see `Upright.dpi`.
    func encoded(as type: UTType, dpi: CGFloat? = nil, quality: CGFloat = 0.9) -> Data? {
        let data = NSMutableData()
        guard type == .png || type == .jpeg,
              let destination = CGImageDestinationCreateWithData(data, type.identifier as CFString, 1, nil) else { return nil }
        if type == .jpeg {
            guard let flat = isOpaque ? self : onWhite() else { return nil }
            var properties = Self.density(dpi)
            properties[kCGImageDestinationLossyCompressionQuality] = quality
            // Colour in full. Left alone, ImageIO halves it, which dulls thin coloured lines and text.
            // It takes these two only by their names.
            properties["ChromaSubsamplingX" as CFString] = 1
            properties["ChromaSubsamplingY" as CFString] = 1
            CGImageDestinationAddImage(destination, flat, properties as CFDictionary)
        } else {
            CGImageDestinationAddImage(destination, self, Self.density(dpi) as CFDictionary)
        }
        return CGImageDestinationFinalize(destination) ? data as Data : nil
    }

    /// As a JPEG that looks the same, when that saves a lot. Photos and pages with grain make a heavy
    /// PNG, of `png` bytes as macOS writes it. Text and flat colours do well as one, and stay exact.
    func lighter(than png: Int, dpi: CGFloat? = nil) -> Data? {
        guard png > 3_000_000, isOpaque, let jpeg = encoded(as: .jpeg, dpi: dpi, quality: 0.95), jpeg.count * 5 < png * 2 else { return nil }
        return jpeg
    }

    private var isOpaque: Bool {
        if [.none, .noneSkipFirst, .noneSkipLast].contains(alphaInfo) { return true }
        guard let pixels = rgbaBytes(width: width, height: height, space: colorSpace) else { return false }
        return stride(from: 3, to: pixels.count, by: 4).allSatisfy { pixels[$0] == 255 }
    }

    private func onWhite() -> CGImage? {
        guard let canvas = CGContext.rgba(width, height, space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
        let rect = CGRect(x: 0, y: 0, width: width, height: height)
        canvas.setFillColor(gray: 1, alpha: 1)
        canvas.fill(rect)
        canvas.draw(self, in: rect)
        return canvas.makeImage()
    }
}
