import AppKit

/// A piece of a picture read as numbers, when what is behind its content is one plain
/// colour, as it is behind text on a page.
nonisolated struct PlainPatch {
    /// A pixel this far from the background colour counts as content.
    static let contentDistance = 28

    let pixels: [UInt8]
    let columns: Int, rows: Int
    /// The colour behind the content, as red, green and blue.
    let background: [Int]

    /// Nil when the piece is too small or has no plain background, such as a photo.
    init?(of image: CGImage, in area: CGRect) {
        guard let crop = image.cropping(to: area) else { return nil }
        let columns = crop.width, rows = crop.height
        guard columns > 4, rows > 4 else { return nil }
        guard let pixels = crop.rgbaBytes(width: columns, height: rows) else { return nil }

        // The background is the most common colour, counted in coarse steps.
        func key(_ pixel: Int) -> Int {
            Int(pixels[pixel * 4] >> 3) << 10 | Int(pixels[pixel * 4 + 1] >> 3) << 5 | Int(pixels[pixel * 4 + 2] >> 3)
        }
        var counts: [Int: Int] = [:]
        for pixel in 0..<(columns * rows) { counts[key(pixel), default: 0] += 1 }
        guard let common = counts.max(by: { $0.value < $1.value }), common.value * 100 >= columns * rows * 45 else { return nil }
        // Its exact value is the average of the pixels counted, so paint in it matches.
        var sums = [0, 0, 0]
        for pixel in 0..<(columns * rows) where key(pixel) == common.key {
            for channel in 0..<3 { sums[channel] += Int(pixels[pixel * 4 + channel]) }
        }
        self.pixels = pixels
        self.columns = columns
        self.rows = rows
        background = sums.map { Int((Double($0) / Double(common.value)).rounded()) }
    }

    /// How far a pixel's colour is from the background.
    func distance(_ pixel: Int) -> Int {
        (0..<3).map { abs(Int(pixels[pixel * 4 + $0]) - background[$0]) }.max() ?? 0
    }

    /// How far one pixel's colour is from another's.
    func difference(_ pixel: Int, from other: Int) -> Int {
        (0..<3).map { abs(Int(pixels[pixel * 4 + $0]) - Int(pixels[other * 4 + $0])) }.max() ?? 0
    }

    func color(of pixel: Int) -> NSColor {
        NSColor(srgbRed: CGFloat(pixels[pixel * 4]) / 255, green: CGFloat(pixels[pixel * 4 + 1]) / 255, blue: CGFloat(pixels[pixel * 4 + 2]) / 255, alpha: 1)
    }

    var backgroundColor: NSColor {
        NSColor(srgbRed: CGFloat(background[0]) / 255, green: CGFloat(background[1]) / 255, blue: CGFloat(background[2]) / 255, alpha: 1)
    }
}
