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
    func encoded(as type: UTType, dpi: CGFloat? = nil) -> Data? {
        let data = NSMutableData()
        guard type == .png || type == .jpeg,
              let destination = CGImageDestinationCreateWithData(data, type.identifier as CFString, 1, nil) else { return nil }
        if type == .jpeg {
            guard let canvas = CGContext.rgba(width, height, space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
            let rect = CGRect(x: 0, y: 0, width: width, height: height)
            canvas.setFillColor(gray: 1, alpha: 1)
            canvas.fill(rect)
            canvas.draw(self, in: rect)
            guard let flat = canvas.makeImage() else { return nil }
            var properties = Self.density(dpi)
            properties[kCGImageDestinationLossyCompressionQuality] = 0.9
            CGImageDestinationAddImage(destination, flat, properties as CFDictionary)
        } else {
            CGImageDestinationAddImage(destination, self, Self.density(dpi) as CFDictionary)
        }
        return CGImageDestinationFinalize(destination) ? data as Data : nil
    }
}
