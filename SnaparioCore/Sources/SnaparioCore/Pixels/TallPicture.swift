import CoreGraphics

/// What a picture much taller than a screen needs, such as a page captured by scrolling. Shown,
/// read or shrunk as a whole it would come down to a thread with nothing legible in it.
public enum TallPicture {
    /// Beyond twice its width a picture is read from the top down, not at a glance.
    public static func isTall(_ size: CGSize) -> Bool { size.height > size.width * 2 }

    /// Rows to look at one stretch at a time. Each shares `overlap` rows with the next, so what
    /// is cut by one is whole in the other.
    public static func stretches(height: Int, each: Int, overlap: Int) -> [Range<Int>] {
        guard height > each, each > overlap else { return [0..<height] }
        return stride(from: 0, to: height - overlap, by: each - overlap).map { $0..<min($0 + each, height) }
    }

    /// The picture in parts of at most `most` rows, cut where the least is going on: between two
    /// lines of text rather than through one.
    public static func parts(of image: CGImage, most: Int) -> [Range<Int>] {
        let across = 160, height = image.height
        guard height > most, most > 16, let gray = CGContext(
            data: nil, width: across, height: height, bitsPerComponent: 8, bytesPerRow: across,
            space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return [0..<height] }
        gray.interpolationQuality = .medium
        gray.draw(image, in: CGRect(x: 0, y: 0, width: across, height: height))
        guard let data = gray.data?.assumingMemoryBound(to: UInt8.self) else { return [0..<height] }
        // How much is going on from the top down to each row.
        var sums = [0]
        for y in 0..<height {
            var low = UInt8.max, high = UInt8.min
            for x in 0..<across { (low, high) = (min(low, data[y * across + x]), max(high, data[y * across + x])) }
            sums.append(sums[y] + Int(high - low))
        }
        var parts: [Range<Int>] = [], start = 0
        while height - start > most {
            let reach = 4
            let cut = (start + most * 2 / 3...start + most).reversed().min { a, b in
                sums[min(a + reach, height)] - sums[a - reach] < sums[min(b + reach, height)] - sums[b - reach]
            } ?? start + most
            parts.append(start..<cut)
            start = cut
        }
        return parts + [start..<height]
    }
}
