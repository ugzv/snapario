import CoreGraphics
import Foundation
import Testing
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
