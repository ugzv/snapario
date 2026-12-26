import CoreGraphics
import Foundation
import ImageIO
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

/// Failure: a packed picture loses a pixel, its colours or its density, or an app that had opened the
/// file shows it scrambled, as it takes the new pixels for the old ones.
@Test func aPackedPictureIsTheSamePicture() throws {
    let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    let scratch = folder.appendingPathComponent("scratch")
    try FileManager.default.createDirectory(at: scratch, withIntermediateDirectories: true)
    defer { try? FileManager.default.removeItem(at: folder) }
    let space = try #require(CGColorSpace(name: CGColorSpace.displayP3))
    for clear in [false, true] {
        // Flat areas, a blend and noise, so every way of storing a row is used.
        let canvas = try #require(CGContext.rgba(300, 200, space: space))
        var seed: UInt32 = 7
        for y in 0..<200 {
            for x in 0..<300 {
                seed = seed &* 1664525 &+ 1013904223
                let gray = y < 60 ? 0.9 : y < 130 ? CGFloat(x) / 300 : CGFloat(seed >> 24) / 255
                canvas.setFillColor(CGColor(colorSpace: space, components: [gray, 0.4, 1 - gray, clear && x < 40 ? 0.5 : 1]) ?? .black)
                canvas.fill(CGRect(x: x, y: y, width: 1, height: 1))
            }
        }
        let picture = try #require(canvas.makeImage()), file = folder.appendingPathComponent("\(clear).png")
        #expect(picture.writePNG(to: file, dpi: 144))
        let made = Date(timeIntervalSince1970: 1_700_000_000)
        try FileManager.default.setAttributes([.creationDate: made, .modificationDate: made], ofItemAtPath: file.path)
        let before = try Data(contentsOf: file), opened = try #require(Upright.image(at: file))
        #expect(PackedPNG.pack(fileAt: file, scratch: scratch))
        let after = try Data(contentsOf: file), packed = try #require(Upright.image(at: file))
        #expect(after.count < before.count && PackedPNG.pack(after) == nil)
        let pixels = picture.rgbaBytes(width: 300, height: 200, space: space)
        #expect(packed.rgbaBytes(width: 300, height: 200, space: space) == pixels)
        #expect(opened.rgbaBytes(width: 300, height: 200, space: space) == pixels)
        #expect(packed.colorSpace?.name == opened.colorSpace?.name)
        #expect(try abs(#require(Upright.dpi(at: file)) - 144) < 0.1)
        let dates = try file.resourceValues(forKeys: [.creationDateKey, .contentModificationDateKey])
        #expect(dates.creationDate == made && dates.contentModificationDate == made)
        // Another capture that took the name while this one was packed keeps it.
        #expect(!PackedPNG.replace(file, holding: before, with: before, scratch: scratch))
        #expect(try Data(contentsOf: file) == after)
        // Cut short, it is left as it is.
        #expect(PackedPNG.pack(before.prefix(before.count / 2)) == nil)
    }
    #expect(try FileManager.default.contentsOfDirectory(atPath: scratch.path).isEmpty)
    // Deleted meanwhile, it does not come back.
    let gone = folder.appendingPathComponent("gone.png")
    #expect(!PackedPNG.pack(fileAt: gone, scratch: scratch) && !FileManager.default.fileExists(atPath: gone.path))
}

/// Failure: a photo or a grainy page goes out many times too heavy, or a lighter copy loses see-through
/// parts or dulls thin coloured lines.
@Test func onlyAHeavyOpaquePictureGoesOutLighterAndKeepsItsColours() throws {
    let side = 1200, space = CGColorSpace(name: CGColorSpace.sRGB)
    func picture(grain: Bool, clear: Bool = false) throws -> CGImage {
        var seed: UInt32 = 7
        var pixels = [UInt8](repeating: 255, count: side * side * 4)
        if grain {
            for i in 0..<side * side where i % side > 100 {
                for channel in 0..<3 {
                    seed = seed &* 1664525 &+ 1013904223
                    pixels[i * 4 + channel] = UInt8(100 + seed >> 28)
                }
            }
        }
        // A thin red line on white.
        for y in 0..<side { (pixels[(y * side + 51) * 4 + 1], pixels[(y * side + 51) * 4 + 2]) = (0, 0) }
        if clear { for channel in 0..<4 { pixels[channel] = 0 } }
        return try #require(pixels.withUnsafeMutableBytes { CGContext.rgba(side, side, space: space, data: $0.baseAddress)?.makeImage() })
    }
    let heavy = try picture(grain: true)
    let light = try #require(heavy.lighter(than: 4_000_000, dpi: 144))
    let source = try #require(CGImageSourceCreateWithData(light as CFData, nil))
    let shown = try #require(CGImageSourceCreateImageAtIndex(source, 0, nil)?.rgbaBytes(width: side, height: side, space: space))
    let line = (600 * side + 51) * 4
    #expect(shown[line] > 230 && shown[line + 1] < 40 && shown[line + 2] < 40)
    let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any]
    #expect(properties?[kCGImagePropertyDPIWidth] as? Double == 144)
    #expect(try picture(grain: true, clear: true).lighter(than: 4_000_000) == nil)
    #expect(heavy.lighter(than: 2_000_000) == nil)
    // Saves too little to give up the exact picture.
    #expect(heavy.lighter(than: light.count * 2) == nil)
}
