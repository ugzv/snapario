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

    static func patch(over hole: CGRect, shape: ShapeMask? = nil, avoiding others: [CGRect], in image: CGImage, painter: Painter) -> (image: CGImage, rect: CGRect)? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height), long = max(hole.width, hole.height)
        // Twice the hole is best. With more round it the hole is small to the network, and it
        // paints things that were never there.
        let wide = max(long * 2, 256).rounded(), size = CGSize(width: min(bounds.width, wide), height: min(bounds.height, wide))
        let area = CGRect(x: min(max(0, hole.midX - size.width / 2), bounds.width - size.width).rounded(.down),
                          y: min(max(0, hole.midY - size.height / 2), bounds.height - size.height).rounded(.down), width: size.width, height: size.height)
        // It also paints a rim round the hole, where it runs into what is there.
        let rim = (long * 0.03).rounded(.up) + 3, inside = CGRect(origin: .zero, size: area.size)
        // The shape is coarse and its edge is soft, and its shadow lies below it: a little more than it goes.
        let edge = shape.map { max(hole.width / CGFloat($0.width), hole.height / CGFloat($0.height)) + max(3, long * 0.03) } ?? 0
        let missing = ((shape == nil ? [hole] : []) + others.map { $0.insetBy(dx: -2, dy: -2).integral }).map { $0.offsetBy(dx: -area.minX, dy: -area.minY) }.filter { $0.intersects(inside) }
        guard let crop = image.cropping(to: area) else { return nil }
        let away = shape.map { Away(from: $0, in: hole.offsetBy(dx: -area.minX, dy: -area.minY), of: area.size) }
        let shadow = away.flatMap { away in SoftShadow(in: crop, reach: long * 0.45 / max(area.width, area.height)) { away.at($0 * area.width, $1 * area.height) <= edge } }
        guard let canvas = CGContext.rgba(crop.width, crop.height, space: image.colorSpace),
              let small = CGContext.rgba(side, side, space: image.colorSpace) else { return nil }
        canvas.draw(crop, in: inside)
        canvas.setFillColor(gray: 0.5, alpha: 1)
        for part in missing { canvas.fill(CGRect(x: part.minX, y: inside.height - part.maxY, width: part.width, height: part.height)) }
        if let away, let bytes = canvas.data?.assumingMemoryBound(to: UInt8.self) {
            for y in 0..<canvas.height {
                for x in 0..<canvas.width {
                    let at = y * canvas.bytesPerRow + x * 4
                    if away.at(CGFloat(x) + 0.5, CGFloat(y) + 0.5) <= edge {
                        for c in 0..<3 { bytes[at + c] = 128 }
                    } else if let light = shadow?.light((CGFloat(x) + 0.5) / inside.width, (CGFloat(y) + 0.5) / inside.height) {
                        for c in 0..<3 { bytes[at + c] = UInt8(min(Float(bytes[at + c]) * light[c], 255).rounded()) }
                    }
                }
            }
        }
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
        if let away { for at in 0..<count where away.map[at] <= edge + rim { input[at] = -0.5 } }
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
        let reach = rim + edge + (shadow == nil ? 0 : long * 0.7)
        let place = hole.insetBy(dx: -reach, dy: -reach).union(shape == nil ? hole : hole.offsetBy(dx: 0, dy: hole.height * Away.contact + rim + edge)).intersection(area).integral
        guard let made = small.makeImage(), let whole = CGContext.rgba(crop.width, crop.height, space: image.colorSpace) else { return nil }
        whole.interpolationQuality = .high
        whole.draw(made, in: inside)
        guard let painted = whole.data?.assumingMemoryBound(to: UInt8.self), let old = image.cropping(to: place)?.rgbaBytes(width: Int(place.width), height: Int(place.height), space: image.colorSpace),
              let out = CGContext.rgba(Int(place.width), Int(place.height), space: image.colorSpace), let to = out.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        for y in 0..<out.height {
            for x in 0..<out.width {
                let at = CGPoint(x: place.minX + CGFloat(x) + 0.5, y: place.minY + CGFloat(y) + 0.5)
                let off = away.map { $0.at(at.x - area.minX, at.y - area.minY) - edge } ?? max(hole.minX - at.x, at.x - hole.maxX, hole.minY - at.y, at.y - hole.maxY)
                // Another part that is still to go is not brought back in the rim either.
                let share = off <= 0 || others.contains { $0.insetBy(dx: -2, dy: -2).contains(at) } ? 1 : Float(max(0, 1 - off / rim)), t = share * share * (3 - 2 * share)
                let light = shadow?.light((at.x - area.minX) / area.width, (at.y - area.minY) / area.height) ?? SIMD3(repeating: 1)
                let from = (y + Int(place.minY - area.minY)) * whole.bytesPerRow + (x + Int(place.minX - area.minX)) * 4
                for c in 0..<3 { to[y * out.bytesPerRow + x * 4 + c] = UInt8((Float(painted[from + c]) * t + min(Float(old[(y * out.width + x) * 4 + c]) * light[c], 255) * (1 - t)).rounded()) }
                to[y * out.bytesPerRow + x * 4 + 3] = 255
            }
        }
        return out.makeImage().map { ($0, place) }
    }

    /// How far every spot is from a thing, in pixels of the picture, on a grid of `side` by `side`.
    private struct Away {
        /// How far the dark line right below it goes, in shares of its height.
        static let contact: CGFloat = 0.06
        let map: [CGFloat]
        private let across, down: CGFloat

        init(from shape: ShapeMask, in box: CGRect, of size: CGSize) {
            let side = PhotoFill.side, wide = size.width / CGFloat(side), high = size.height / CGFloat(side), slant = hypot(wide, high)
            var map = (0..<side * side).map { at in
                let x = ((CGFloat(at % side) + 0.5) * wide - box.minX) / box.width, y = ((CGFloat(at / side) + 0.5) * high - box.minY) / box.height
                return [0, 0.5, 1].contains { shape.contains(x, y - $0 * Self.contact) } ? 0 : CGFloat.greatestFiniteMagnitude
            }
            Self.close(&map, upTo: Int(box.width / wide * box.height / high / 5))
            // Once down and once up: each spot is a step further than the nearest beside it.
            func step(_ x: Int, _ y: Int, _ by: Int) {
                let at = y * side + x
                for (dx, dy, far) in [(-by, 0, wide), (0, -by, high), (-by, -by, slant), (by, -by, slant)] where (0..<side).contains(x + dx) && (0..<side).contains(y + dy) {
                    map[at] = min(map[at], map[(y + dy) * side + x + dx] + far)
                }
            }
            for y in 0..<side { for x in 0..<side { step(x, y, 1) } }
            for y in (0..<side).reversed() { for x in (0..<side).reversed() { step(x, y, -1) } }
            (self.map, across, down) = (map, 1 / wide, 1 / high)
        }

        /// What shows through a ring lies in its shadow all round, so it is painted along with it,
        /// unless it is more than so many spots.
        private static func close(_ map: inout [CGFloat], upTo most: Int) {
            let side = PhotoFill.side
            var seen = map.map { $0 == 0 }
            for start in map.indices where !seen[start] {
                var part = [start], next = 0, open = false
                seen[start] = true
                while next < part.count {
                    let at = part[next], x = at % side, y = at / side
                    next += 1
                    if x == 0 || y == 0 || x == side - 1 || y == side - 1 { open = true; continue }
                    for near in [at - 1, at + 1, at - side, at + side] where !seen[near] { seen[near] = true; part.append(near) }
                }
                if !open, part.count <= most { for at in part { map[at] = 0 } }
            }
        }

        /// At a point of the picture that was cut out, between the spots of the grid.
        func at(_ x: CGFloat, _ y: CGFloat) -> CGFloat {
            let side = PhotoFill.side, u = min(max(x * across - 0.5, 0), CGFloat(side - 1)), v = min(max(y * down - 0.5, 0), CGFloat(side - 1))
            let i = min(Int(u), side - 2), j = min(Int(v), side - 2), a = u - CGFloat(i), b = v - CGFloat(j), at = j * side + i
            return (map[at] * (1 - a) + map[at + 1] * a) * (1 - b) + (map[at + side] * (1 - a) + map[at + side + 1] * a) * b
        }
    }
}
