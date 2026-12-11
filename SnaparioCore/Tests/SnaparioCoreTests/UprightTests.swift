import CoreGraphics
import Foundation
import ImageIO
import Testing
import UniformTypeIdentifiers
@testable import SnaparioCore

/// Prevents hidden boxes landing beside the text on a photo stored on its side, which left
/// the private detail readable.
@Test("A picture is read the way it is shown, whichever way it is stored", arguments: [
    // The stored width and height, the tag saying how to turn it, and the size as shown.
    (40, 20, 1, 40, 20), (20, 40, 6, 40, 20), (20, 40, 8, 40, 20), (40, 20, 3, 40, 20),
])
func readsUpright(width: Int, height: Int, orientation: Int, shownWidth: Int, shownHeight: Int) throws {
    let context = try #require(CGContext(
        data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
        space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue))
    let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).jpg")
    defer { try? FileManager.default.removeItem(at: file) }
    let out = try #require(CGImageDestinationCreateWithURL(file as CFURL, UTType.jpeg.identifier as CFString, 1, nil))
    CGImageDestinationAddImage(out, try #require(context.makeImage()), [kCGImagePropertyOrientation: orientation] as CFDictionary)
    #expect(CGImageDestinationFinalize(out))

    let image = try #require(Upright.image(at: file))
    #expect(image.width == shownWidth && image.height == shownHeight)
}
