import CoreGraphics
import Testing
@testable import SnaparioCore

/// Points recorded, pixels to a point, and the pixels expected.
@Test("A recording keeps the screen's own pixels where the encoder takes them", arguments: [
    // Prevents: shrinking by an odd share, which blurred text and doubled the file.
    (CGSize(width: 1280, height: 800), 2.0, CGSize(width: 2560, height: 1600)),
    (CGSize(width: 800, height: 1400), 2.0, CGSize(width: 1600, height: 2800)),
    // Prevents: a size the encoder refuses, so nothing is recorded.
    (CGSize(width: 3200, height: 1350), 2.0, CGSize(width: 3200, height: 1350)),
    (CGSize(width: 5120, height: 2880), 2.0, CGSize(width: 4096, height: 2304)),
    // Prevents: an odd number of pixels, which the video format cannot hold.
    (CGSize(width: 333, height: 211), 1.0, CGSize(width: 332, height: 210)),
])
func recordingPixels(points: CGSize, scale: Double, expected: CGSize) {
    #expect(RecordingSize.pixels(for: points, scale: scale) == expected)
}
