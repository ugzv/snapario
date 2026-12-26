import CoreGraphics
import Foundation

/// Fills a hole in a photo with what a small network paints there. The network is given a picture in
/// which the hole is already blank, so nothing of what was there can come back.
public enum PhotoFill {
    /// The side of the square picture the network works on.
    public static let side = 512
    /// Takes four planes of `side` by `side`: what is known (0.5) or not (-0.5), and the red, green and
    /// blue of what is known, from -1 to 1. Gives the three colours of the whole picture back.
    public typealias Painter = @Sendable (_ input: [Float]) -> [Float]?

    static func patch(over hole: CGRect, avoiding others: [CGRect], in image: CGImage, painter: Painter) -> (image: CGImage, rect: CGRect)? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height), long = max(hole.width, hole.height)
        // Twice the hole is best. With more round it the hole is small to the network, and it
        // paints things that were never there.
        let reach = max(long * 2, 256), size = CGSize(width: min(bounds.width, reach.rounded()), height: min(bounds.height, reach.rounded()))
        let area = CGRect(x: min(max(0, hole.midX - size.width / 2), bounds.width - size.width).rounded(.down),
                          y: min(max(0, hole.midY - size.height / 2), bounds.height - size.height).rounded(.down), width: size.width, height: size.height)
        // It also paints a rim round the hole, where it runs into what is there.
        let rim = (long * 0.03).rounded(.up) + 3, inside = CGRect(origin: .zero, size: area.size)
        let missing = ([hole] + others.map { $0.insetBy(dx: -2, dy: -2).integral }).map { $0.offsetBy(dx: -area.minX, dy: -area.minY) }.filter { $0.intersects(inside) }
        guard let crop = image.cropping(to: area), let canvas = CGContext.rgba(crop.width, crop.height, space: image.colorSpace),
              let small = CGContext.rgba(side, side, space: image.colorSpace) else { return nil }
        canvas.draw(crop, in: inside)
        canvas.setFillColor(gray: 0.5, alpha: 1)
        for part in missing { canvas.fill(CGRect(x: part.minX, y: inside.height - part.maxY, width: part.width, height: part.height)) }
        guard let blank = canvas.makeImage() else { return nil }
        small.interpolationQuality = .high
        small.draw(blank, in: CGRect(x: 0, y: 0, width: side, height: side))
        guard let bytes = small.data?.assumingMemoryBound(to: UInt8.self) else { return nil }

        let count = side * side, row = small.bytesPerRow, across = CGFloat(side) / inside.width, down = CGFloat(side) / inside.height
        var input = [Float](repeating: 0.5, count: count) + [Float](repeating: 0, count: count * 3)
        for part in missing.map({ $0.insetBy(dx: -rim, dy: -rim) }) {
            for y in max(0, Int(part.minY * down))..<min(side, Int((part.maxY * down).rounded(.up))) {
                for x in max(0, Int(part.minX * across))..<min(side, Int((part.maxX * across).rounded(.up))) { input[y * side + x] = -0.5 }
            }
        }
        var known = 0
        for y in 0..<side {
            for x in 0..<side where input[y * side + x] > 0 {
                known += 1
                for c in 0..<3 { input[count * (c + 1) + y * side + x] = Float(bytes[y * row + x * 4 + c]) / 127.5 - 1 }
            }
        }
        guard known * 8 > count, let output = painter(input), output.count == count * 3, output.allSatisfy(\.isFinite) else { return nil }

        for y in 0..<side {
            for x in 0..<side {
                for c in 0..<3 { bytes[y * row + x * 4 + c] = UInt8(min(max((output[count * c + y * side + x] + 1) * 127.5, 0), 255).rounded()) }
                bytes[y * row + x * 4 + 3] = 255
            }
        }
        let place = hole.insetBy(dx: -rim, dy: -rim).intersection(area).integral
        guard let made = small.makeImage(), let whole = CGContext.rgba(crop.width, crop.height, space: image.colorSpace) else { return nil }
        whole.interpolationQuality = .high
        whole.draw(made, in: inside)
        guard let painted = whole.data?.assumingMemoryBound(to: UInt8.self), let old = image.cropping(to: place)?.rgbaBytes(width: Int(place.width), height: Int(place.height), space: image.colorSpace),
              let out = CGContext.rgba(Int(place.width), Int(place.height), space: image.colorSpace), let to = out.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        for y in 0..<out.height {
            for x in 0..<out.width {
                let at = CGPoint(x: place.minX + CGFloat(x) + 0.5, y: place.minY + CGFloat(y) + 0.5)
                let off = max(hole.minX - at.x, at.x - hole.maxX, hole.minY - at.y, at.y - hole.maxY)
                // Another part that is still to go is not brought back in the rim either.
                let share = off <= 0 || others.contains { $0.insetBy(dx: -2, dy: -2).contains(at) } ? 1 : Float(max(0, 1 - off / rim)), t = share * share * (3 - 2 * share)
                let from = (y + Int(place.minY - area.minY)) * whole.bytesPerRow + (x + Int(place.minX - area.minX)) * 4
                for c in 0..<3 { to[y * out.bytesPerRow + x * 4 + c] = UInt8((Float(painted[from + c]) * t + Float(old[(y * out.width + x) * 4 + c]) * (1 - t)).rounded()) }
                to[y * out.bytesPerRow + x * 4 + 3] = 255
            }
        }
        return out.makeImage().map { ($0, place) }
    }
}
