import CoreGraphics
import Foundation
import Testing
import UniformTypeIdentifiers
@testable import SnaparioCore

/// Prevents notes and covers being left out of a palette or print picture, or a red note coming
/// out gray on a gray one. Many PNGs from the web are stored this way.
@Test("Any picture can be drawn on in colour", arguments: [CGColorSpaceModel.monochrome, .indexed, .cmyk, .rgb])
func drawsInColourOnAnyPicture(model: CGColorSpaceModel) throws {
    let spaces: [CGColorSpaceModel: CGColorSpace?] = [
        .monochrome: CGColorSpace(name: CGColorSpace.genericGrayGamma2_2),
        .indexed: CGColorSpace(indexedBaseSpace: CGColorSpaceCreateDeviceRGB(), last: 1, colorTable: [255, 255, 255, 0, 0, 0]),
        .cmyk: CGColorSpace(name: CGColorSpace.genericCMYK),
        .rgb: CGColorSpace(name: CGColorSpace.sRGB),
    ]
    let space = try #require(spaces[model] ?? nil)
    let channels = space.numberOfComponents
    let data = try #require(CGDataProvider(data: Data(count: 8 * 8 * channels) as CFData))
    let picture = try #require(CGImage(
        width: 8, height: 8, bitsPerComponent: 8, bitsPerPixel: 8 * channels, bytesPerRow: 8 * channels, space: space,
        bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.none.rawValue), provider: data, decode: nil,
        shouldInterpolate: false, intent: .defaultIntent))
    let canvas = try #require(picture.canvas())
    canvas.setFillColor(CGColor(srgbRed: 1, green: 0, blue: 0, alpha: 1))
    canvas.fill(CGRect(x: 0, y: 0, width: 8, height: 8))
    let drawn = try #require(canvas.makeImage()?.rgbaBytes(width: 1, height: 1))
    #expect(drawn[0] > 200 && drawn[1] < 80 && drawn[2] < 80)
    #expect(picture.scaled(by: 0.5)?.width == 4)
}

/// Prevents a screenshot being deleted as a copy of another one, and one that was both copied and
/// saved showing twice because its colours were rounded on the way.
@Test("Two pictures are the same only when every pixel is", arguments: [
    (CGRect.zero, 0.5, true),
    (CGRect(x: 3, y: 4, width: 1, height: 1), 0.505, true),
    (CGRect(x: 3, y: 4, width: 1, height: 1), 0.6, false),
])
func looksSame(changed: CGRect, gray: CGFloat, same: Bool) throws {
    func picture(_ size: Int, changed: CGRect) throws -> CGImage {
        let canvas = try #require(CGContext.rgba(size, size, space: CGColorSpace(name: CGColorSpace.sRGB)))
        canvas.setFillColor(CGColor(srgbRed: 0.5, green: 0.5, blue: 0.5, alpha: 1))
        canvas.fill(CGRect(x: 0, y: 0, width: size, height: size))
        canvas.setFillColor(CGColor(srgbRed: gray, green: gray, blue: gray, alpha: 1))
        canvas.fill(changed)
        return try #require(canvas.makeImage())
    }
    let first = try picture(8, changed: .zero)
    #expect(first.looksSame(as: try picture(8, changed: changed)) == same)
    #expect(!first.looksSame(as: try picture(9, changed: .zero)))
}

/// Failure: a Retina capture that was cropped, combined or saved elsewhere opens at twice its size, blurred.
@Test(arguments: [UTType.png, .jpeg])
func aPictureKeepsHowDenseItIs(type: UTType) throws {
    let picture = try #require(CGContext.rgba(8, 8)?.makeImage())
    let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).\(type.preferredFilenameExtension ?? "")")
    defer { try? FileManager.default.removeItem(at: file) }
    try #require(picture.encoded(as: type, dpi: 144)).write(to: file)
    #expect(try abs(#require(Upright.dpi(at: file)) - 144) < 0.1)
}

/// Failure: a blend behind a picture shows steps, or whole colours come out a shade off.
@Test func aFineShadeIsShownAsItsNeighboursByTurns() throws {
    for (shade, quarter) in [(100, 0), (100, 1), (100, 2), (100, 3), (255, 0), (0, 0)] {
        let value = UInt16(shade * 257 + quarter * 257 / 4)
        var pixels = [UInt16](repeating: value, count: 8 * 8 * 4)
        for i in stride(from: 3, to: pixels.count, by: 4) { pixels[i] = .max }
        let image = try #require(pixels.withUnsafeMutableBytes { CGContext.fine(8, 8, data: $0.baseAddress)?.dithered() })
        let bytes = try #require(image.rgbaBytes(width: 8, height: 8, space: image.colorSpace))
        let shown = stride(from: 0, to: bytes.count, by: 4).map { Int(bytes[$0]) }
        #expect(Set(shown).isSubset(of: quarter == 0 ? [shade] : [shade, shade + 1]))
        #expect(abs(Double(shown.reduce(0, +)) / 64 - Double(shade) - Double(quarter) / 4) < 0.05)
        #expect(stride(from: 3, to: bytes.count, by: 4).allSatisfy { bytes[$0] == 255 })
    }
}
