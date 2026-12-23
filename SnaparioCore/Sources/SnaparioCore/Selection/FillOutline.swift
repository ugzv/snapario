import CoreGraphics
import Foundation

/// The outline of a thing with a fill of its own, such as a chat bubble with a tail, on a page of
/// any kind. The page can be a wallpaper, so it is not looked for: the fill is, and what can be
/// reached from outside without crossing it is the page.
struct FillOutline {
    /// The thing, in pixels from the top left.
    let rect: CGRect
    /// How much of each pixel belongs to it, 0 to 1. One where nothing is taken off.
    private let coverage: [Float]
    /// The colour of the fill beside each pixel of the edge.
    private let fill: [Int: SIMD4<UInt8>]

    /// Neighbours in a fill differ by no more, also in one that blends from a colour to another.
    private static let smooth = 3
    /// The pixels an edge is spread over.
    private static let edge = 3

    /// Larger than this is a page or a window, not a thing on one, and would take too long.
    private static let largest = 2_500_000

    static func find(in grid: PixelGrid) -> FillOutline? {
        let w = grid.width, h = grid.height, count = w * h
        guard min(w, h) >= 24, count <= largest, let inside = fill(in: grid) else { return nil }

        // Outside is 1 at the edge of the fill and more further out. 0 is the thing itself.
        var outside = [UInt8](repeating: 0, count: count)
        var pending: [Int] = []
        func reach(_ i: Int) {
            guard !inside[i], outside[i] == 0 else { return }
            outside[i] = 255
            pending.append(i)
        }
        for x in 0..<w { reach(x); reach((h - 1) * w + x) }
        for y in 0..<h { reach(y * w); reach(y * w + w - 1) }
        guard !pending.isEmpty else { return nil }
        while let i = pending.popLast() {
            if i % w > 0 { reach(i - 1) }
            if i % w < w - 1 { reach(i + 1) }
            if i >= w { reach(i - w) }
            if i < count - w { reach(i + w) }
        }
        var left = w, right = -1, top = h, bottom = -1
        for y in 0..<h {
            for x in 0..<w where outside[y * w + x] == 0 {
                left = min(left, x); right = max(right, x); top = min(top, y); bottom = max(bottom, y)
            }
        }
        guard right - left >= 16, bottom - top >= 16 else { return nil }

        // A border is not part of the fill, but it is of the thing. Only a box can be cut round one.
        for wide in 0...2 {
            let box = CGRect(x: left - wide, y: top - wide, width: right - left + 1 + 2 * wide, height: bottom - top + 1 + 2 * wide)
            guard box.minX >= 0, box.minY >= 0, Int(box.maxX) <= w, Int(box.maxY) <= h else { break }
            if wide > 0, RoundedOutline.border(of: box, in: grid) != nil { return nil }
        }

        func around(_ i: Int, _ reach: Int, _ visit: (Int) -> Void) {
            let x = i % w, y = i / w
            for v in max(0, y - reach)...min(h - 1, y + reach) {
                for u in max(0, x - reach)...min(w - 1, x + reach) { visit(v * w + u) }
            }
        }
        var ring: [Int] = [], next: [Int] = []
        for i in 0..<count where outside[i] == 255 {
            var touches = false
            around(i, 1) { if inside[$0] { touches = true } }
            if touches { ring.append(i) }
        }
        let rim = ring.count
        for i in ring { outside[i] = 1 }
        var edge = ring
        for depth in 2...Self.edge {
            next = []
            for i in ring { around(i, 1) { if outside[$0] == 255 { outside[$0] = UInt8(depth); next.append($0) } } }
            edge += next
            ring = next
        }

        // A thing beside it, a word or a badge, has edges of its own. A page does not, or fainter
        // ones than the step from the page to the fill.
        var coverage = [Float](repeating: 1, count: count), colors: [Int: SIMD4<UInt8>] = [:]
        for i in 0..<count where outside[i] != 0 { coverage[i] = 0 }
        var steps: [Int] = [], strange = 0
        for i in edge {
            var own = SIMD3<Float>.zero, page = SIMD3<Float>.zero, owned: Float = 0, paged: Float = 0, far: UInt8 = 0
            // Where only a sliver of the page shows, its colour is found further along.
            for reach in [Self.edge, 4 * Self.edge, 12 * Self.edge] where paged == 0 {
                own = .zero
                owned = 0
                around(i, reach) { j in
                    let p = grid.pixels[j], color = SIMD3<Float>(Float(p.x), Float(p.y), Float(p.z))
                    if inside[j] { own += color; owned += 1; return }
                    guard outside[j] >= 2 else { return }
                    if outside[j] > far { (far, page, paged) = (outside[j], .zero, 0) }
                    if outside[j] == far { page += color; paged += 1 }
                }
            }
            guard owned > 0, paged > 0 else { continue }
            own /= owned
            page /= paged
            let p = grid.pixels[i], delta = own - page, length = (delta * delta).sum()
            guard length > 60 else { strange += 1; continue }
            let shift = SIMD3<Float>(Float(p.x), Float(p.y), Float(p.z)) - page
            let share = min(1, max(0, (shift * delta).sum() / length)), rest = shift - delta * share
            if outside[i] == 1 {
                steps.append(Int(max(delta.max(), -delta.min())))
                if (rest * rest).sum() > max(300, length * 0.06) { strange += 1 }
            }
            guard share > 0.05 else { continue }
            // An edge fades once. Further out, a paler spot is a pattern on the page.
            if outside[i] > 1 {
                var solid = false
                around(i, 1) { if outside[$0] == outside[i] - 1, coverage[$0] > 0.85 { solid = true } }
                guard solid else { continue }
            }
            coverage[i] = share > 0.97 ? 1 : share
            colors[i] = SIMD4<UInt8>(UInt8(min(255, own.x.rounded())), UInt8(min(255, own.y.rounded())), UInt8(min(255, own.z.rounded())), 255)
        }
        // A line round the fill is neither, and belongs to the thing.
        guard !steps.isEmpty, strange * 10 <= rim else { return nil }
        steps.sort()
        let loud = min(32, max(24, steps[steps.count / 2] / 2))
        var noise = 0
        for y in 0..<(h - 2) {
            for x in 0..<(w - 2) {
                let i = y * w + x
                guard outside[i] == 255 else { continue }
                if (outside[i + 2] == 255 && grid.apart(x, y, x + 2, y) > loud)
                    || (outside[i + 2 * w] == 255 && grid.apart(x, y, x, y + 2) > loud) { noise += 1 }
            }
        }
        guard noise <= 2 else { return nil }

        // The edge is part of it where most of a pixel is.
        for i in edge where coverage[i] >= 0.3 {
            left = min(left, i % w); right = max(right, i % w); top = min(top, i / w); bottom = max(bottom, i / w)
        }

        // A tail takes one corner. With fewer than three round ones it can be a part of a page with a
        // bar beside it, or a card whose other half has the page's colour. And a strip that goes ends
        // in a round one: a bar along square corners is part of the card.
        func round(_ x: Int, _ y: Int, _ dx: Int, _ dy: Int) -> Bool {
            let limit = min(right - left, bottom - top) / 2
            func clear(_ i: Int, _ j: Int) -> Bool { coverage[(y + j * dy) * w + x + i * dx] < 0.5 }
            guard let diagonal = (0..<limit).first(where: { !clear($0, $0) }), diagonal >= 2 else { return false }
            // It turns: the page reaches less far in on every line, and bends round the thing. A pill
            // next to it bends the other way.
            let along = (0...diagonal).map { j in (0..<limit).first { !clear($0, j) } ?? limit }
            return zip(along, along.dropFirst()).allSatisfy { $0 >= $1 } && along[0] > diagonal
                && along[diagonal / 2] * 2 <= along[0] + along[diagonal] + 2
        }
        let topLeft = round(left, top, 1, 1), topRight = round(right, top, -1, 1)
        let bottomLeft = round(left, bottom, 1, -1), bottomRight = round(right, bottom, -1, -1)
        guard [topLeft, topRight, bottomLeft, bottomRight].count(where: { $0 }) >= 3,
              left < 2 || topLeft || bottomLeft, top < 2 || topLeft || topRight,
              w - 1 - right < 2 || topRight || bottomRight, h - 1 - bottom < 2 || bottomLeft || bottomRight else { return nil }
        return FillOutline(rect: CGRect(x: left, y: top, width: right - left + 1, height: bottom - top + 1),
                           coverage: coverage, fill: colors)
    }

    /// The largest even area that spans most of the picture and is not the page round it.
    private static func fill(in grid: PixelGrid) -> [Bool]? {
        let w = grid.width, h = grid.height, count = w * h
        var seen = [UInt8](repeating: 0, count: count), pending: [Int] = []
        var best: (mark: UInt8, size: Int)?
        var mark: UInt8 = 0
        for row in 0..<7 {
            for column in 0..<9 {
                let start = (h * (2 * row + 1) / 14) * w + w * (2 * column + 1) / 18
                guard seen[start] == 0 else { continue }
                mark += 1
                seen[start] = mark
                pending = [start]
                var size = 0, left = w, right = 0, top = h, bottom = 0
                while let i = pending.popLast() {
                    let x = i % w, y = i / w, here = grid.pixels[i]
                    size += 1
                    left = min(left, x); right = max(right, x); top = min(top, y); bottom = max(bottom, y)
                    func grow(_ j: Int) {
                        guard seen[j] == 0, Hairline.apart(grid.pixels[j], here) <= smooth else { return }
                        seen[j] = mark
                        pending.append(j)
                    }
                    if x > 0 { grow(i - 1) }
                    if x < w - 1 { grow(i + 1) }
                    if y > 0 { grow(i - w) }
                    if y < h - 1 { grow(i + w) }
                }
                let corners = [0, w - 1, count - w, count - 1].count { seen[$0] == mark }
                guard corners <= 2, (right - left + 1) * 4 >= w * 3, (bottom - top + 1) * 5 >= h * 3,
                      size * 3 >= count, size > best?.size ?? 0 else { continue }
                best = (mark, size)
            }
        }
        guard let best else { return nil }
        return seen.map { $0 == best.mark }
    }

    /// Clears the page. A pixel of the edge keeps its share, in the colour of the fill, so none of
    /// the page's colour stays behind.
    func apply(to pixels: UnsafeMutablePointer<SIMD4<UInt8>>) {
        for i in coverage.indices where coverage[i] < 1 {
            guard coverage[i] > 0, let color = fill[i] else { pixels[i] = .zero; continue }
            pixels[i] = SIMD4<UInt8>((SIMD4<Float>(color) * coverage[i]).rounded(.toNearestOrAwayFromZero))
        }
    }
}
