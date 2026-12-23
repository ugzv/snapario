import CoreGraphics
import Foundation

/// The pixels of a picture, four bytes each, for a search that asks how unlike two of them are.
struct PixelGrid {
    let width, height: Int
    let pixels: UnsafePointer<SIMD4<UInt8>>

    func apart(_ x: Int, _ y: Int, _ u: Int, _ v: Int) -> Int {
        Hairline.apart(pixels[y * width + x], pixels[v * width + u])
    }

    func contains(_ x: Int, _ y: Int) -> Bool { x >= 0 && y >= 0 && x < width && y < height }
}

/// A box with round corners on a page of any kind: a wallpaper, a photo, a blend. `Card` needs a
/// page of one colour. This looks for the outline itself, a thin step along a quarter circle, and
/// asks nothing of what is on either side of it.
struct RoundedOutline {
    /// The box, in pixels from the top left.
    let rect: CGRect
    /// Of the corners at the top left, top right, bottom left and bottom right. 0 is square.
    let radii: [CGFloat]
    /// How far its corners are from a circle's, as a share of the step across the edge. A rounder
    /// curve, as on an app's icon, is a little off, and so is an edge between two busy photos.
    let miss: CGFloat

    /// A step in colour smaller than this is not an outline.
    private static let step = 10
    /// How far from a circle's the shading of the edge can be, as a share of the step across it.
    private static let limit: CGFloat = 0.12

    /// The colour of a thin border, the same along three sides or more of `rect`.
    static func border(of rect: CGRect, in grid: PixelGrid) -> SIMD4<UInt8>? {
        let x0 = Int(rect.minX), x1 = Int(rect.maxX) - 1, y0 = Int(rect.minY), y1 = Int(rect.maxY) - 1
        let sides: [(ClosedRange<Int>, (Int, Int) -> SIMD4<UInt8>)] = [
            (x0...x1, { grid.pixels[(y0 + $1) * grid.width + $0] }), (x0...x1, { grid.pixels[(y1 - $1) * grid.width + $0] }),
            (y0...y1, { grid.pixels[$0 * grid.width + x0 + $1] }), (y0...y1, { grid.pixels[$0 * grid.width + x1 - $1] })]
        guard min(x1 - x0, y1 - y0) >= 16 else { return nil }
        let colors = sides.compactMap { range, at -> SIMD4<UInt8>? in
            let middle = (range.lowerBound + range.upperBound) / 2, color = at(middle, 0)
            let along = stride(from: range.lowerBound + range.count / 3, through: range.upperBound - range.count / 3, by: 1)
            guard Hairline.apart(color, at(middle, 5)) > 8, along.allSatisfy({ Hairline.apart(at($0, 0), color) <= 3 }) else { return nil }
            return color
        }
        // Round corners show the page. A line of its colour is more of the page.
        let page = [(x0, y0), (x1, y0), (x0, y1), (x1, y1)].map { grid.pixels[$0.1 * grid.width + $0.0] }
        return colors.first { color in
            colors.count { Hairline.apart($0, color) <= 3 } >= 3 && page.count { Hairline.apart($0, color) <= 8 } <= 1
        }
    }

    static func find(in grid: PixelGrid) -> RoundedOutline? {
        search(in: grid).flatMap { $0.leavesThings(in: grid) ? nil : $0 }
    }

    /// Whether what would be cleared holds something of its own, as a badge in a corner. That has
    /// a sharp edge, which a plain page or a wallpaper does not.
    private func leavesThings(in grid: PixelGrid) -> Bool {
        func far(_ x: Int, _ y: Int) -> Bool {
            let px = CGFloat(x) + 0.5, py = CGFloat(y) + 0.5
            guard rect.contains(CGPoint(x: px, y: py)) else { return !rect.insetBy(dx: -2, dy: -2).contains(CGPoint(x: px, y: py)) }
            let r = radii[(px > rect.midX ? 1 : 0) + (py > rect.midY ? 2 : 0)]
            return hypot(max(0, r - min(px - rect.minX, rect.maxX - px)), max(0, r - min(py - rect.minY, rect.maxY - py))) > r + 1.5
        }
        var sharp = 0, calm = 0, all = 0
        for y in 0..<(grid.height - 2) {
            for x in 0..<(grid.width - 2) where far(x, y) {
                for (u, v) in [(x + 2, y), (x, y + 2)] where far(u, v) {
                    let step = grid.apart(x, y, u, v)
                    all += 1
                    if step > 60 { sharp += 1 }
                    if step <= 3 { calm += 1 }
                }
            }
        }
        // A photo has sharp edges all over.
        return sharp > 2 && calm * 4 > all * 3
    }

    private static func search(in grid: PixelGrid) -> RoundedOutline? {
        let short = min(grid.width, grid.height)
        guard short >= 24 else { return nil }
        // Most picks end on the thing itself. A drag leaves a margin.
        let whole = CGRect(x: 0, y: 0, width: grid.width, height: grid.height)
        if let found = corners(of: whole, in: grid) { return RoundedOutline(rect: whole, radii: found.radii, miss: found.miss) }
        // A border seen on the very edge is not the page.
        if border(of: whole, in: grid) != nil { return nil }
        let margins = margins(in: grid)
        guard let least = margins.min(), let most = margins.max(), most > 0 else { return nil }
        let rect = CGRect(x: margins[0], y: margins[1], width: grid.width - margins[0] - margins[2],
                          height: grid.height - margins[1] - margins[3])
        // A badge, a name or a tail that sticks out makes one margin wider than the others.
        guard most - least <= 3, let found = corners(of: rect, in: grid) else { return nil }
        return RoundedOutline(rect: rect, radii: found.radii, miss: found.miss)
    }

    /// Clears the page round the box.
    func clear(_ pixels: UnsafeMutablePointer<SIMD4<UInt8>>, in grid: PixelGrid) {
        for y in 0..<grid.height {
            for x in 0..<grid.width where !rect.contains(CGPoint(x: x, y: y)) { pixels[y * grid.width + x] = .zero }
        }
        Hairline.round(pixels, stride: grid.width, photo: rect, radii: radii, border: Self.border(of: rect, in: grid))
    }

    /// How far in the first straight edge runs along the left, top, right and bottom.
    private static func margins(in grid: PixelGrid) -> [Int] {
        let w = grid.width, h = grid.height
        func margin(_ length: Int, _ at: (Int, Int) -> (Int, Int)) -> Int? {
            let along = Array(stride(from: length / 4, to: length * 3 / 4, by: max(1, length / 160)))
            func total(_ depth: Int) -> Int {
                along.reduce(0) { sum, i in
                    let a = at(i, depth - 1), b = at(i, depth)
                    return sum + grid.apart(a.0, a.1, b.0, b.1)
                }
            }
            for depth in 1...max(2, min(w, h) / 5) {
                // Half a pixel of the edge can be in the next line.
                let wide = along.count { i in
                    let a = at(i, depth - 1), b = at(i, depth + 1)
                    return grid.apart(a.0, a.1, b.0, b.1) >= step
                }
                guard wide * 100 >= along.count * 85 else { continue }
                // A line that is mostly page goes with it. One that is not may be a border, and stays.
                let first = total(depth), second = total(depth + 1)
                return second * 2 > first ? depth + 1 : depth
            }
            return nil
        }
        let sides = [margin(h) { ($1, $0) }, margin(w) { ($0, $1) }, margin(h) { (w - 1 - $1, $0) }, margin(w) { ($0, h - 1 - $1) }]
        // A side with no edge near it ends on the thing.
        return sides.map { $0 ?? 0 }
    }

    /// The radius of each corner. Nil unless three corners or more are round, and alike.
    private static func corners(of rect: CGRect, in grid: PixelGrid) -> (radii: [CGFloat], miss: CGFloat)? {
        let half = min(rect.width, rect.height) / 2
        let tried = Array(stride(from: CGFloat(4), through: half, by: 0.5))
        guard tried.count > 8 else { return nil }
        let edge = border(of: rect, in: grid)
        let border = edge.map { SIMD3<Float>(Float($0.x), Float($0.y), Float($0.z)) }
        let places: [(CGFloat, CGFloat, CGFloat, CGFloat)] = [
            (rect.minX, rect.minY, 1, 1), (rect.maxX, rect.minY, -1, 1), (rect.minX, rect.maxY, 1, -1), (rect.maxX, rect.maxY, -1, -1)]

        /// How clearly the picture changes across this curve, and along how much of it.
        func trace(_ corner: Int, _ radius: CGFloat) -> (strength: CGFloat, share: CGFloat)? {
            let (x, y, dx, dy) = places[corner]
            let count = max(8, Int(radius * 1.2))
            var sum = 0, hits = 0, seen = 0
            for i in 0..<count {
                let angle = CGFloat.pi / 2 * (CGFloat(i) + 0.5) / CGFloat(count)
                func at(_ r: CGFloat) -> (Int, Int) {
                    (Int((x + dx * (radius - r * cos(angle))).rounded(.down)), Int((y + dy * (radius - r * sin(angle))).rounded(.down)))
                }
                let out = at(radius + 1.2), inside = at(radius - 1.2)
                guard rect.contains(CGPoint(x: CGFloat(out.0) + 0.5, y: CGFloat(out.1) + 0.5)), grid.contains(inside.0, inside.1) else { continue }
                var change = grid.apart(out.0, out.1, inside.0, inside.1)
                if edge != nil {
                    // A border can have the same colour on both sides.
                    let line = at(radius - 0.5)
                    change = max(change, grid.apart(out.0, out.1, line.0, line.1))
                }
                seen += 1
                sum += min(change, 60)
                if change >= step { hits += 1 }
            }
            return seen >= 3 ? (CGFloat(sum) / CGFloat(seen), CGFloat(hits) / CGFloat(seen)) : nil
        }
        /// The radius to a fraction of a pixel. A pixel on the outline is part page and part box, and
        /// how much of each says where the curve crosses it. Nil when the shape is not a circle's.
        func fit(_ corners: [Int], near guess: CGFloat) -> (radius: CGFloat, miss: CGFloat)? {
            func miss(_ radius: CGFloat) -> CGFloat {
                var off: CGFloat = 0, all: CGFloat = 0
                for corner in corners {
                    let (x, y, dx, dy) = places[corner]
                    for j in 0..<Int(radius) {
                        for i in 0..<Int(radius) {
                            let a = radius - CGFloat(i) - 0.5, b = radius - CGFloat(j) - 0.5, far = hypot(a, b)
                            guard abs(far - radius) < 1.5 else { continue }
                            func at(_ move: CGFloat) -> SIMD3<Float>? {
                                let u = x + dx * (radius - a * (far + move) / far), v = y + dy * (radius - b * (far + move) / far)
                                guard rect.contains(CGPoint(x: u, y: v)) else { return nil }
                                let p = grid.pixels[Int(v) * grid.width + Int(u)]
                                return SIMD3<Float>(Float(p.x), Float(p.y), Float(p.z))
                            }
                            guard let page = at(2.2), let box = at(-2.2), let here = at(0) else { continue }
                            let share = Float(min(1, max(0, 0.5 - (far - radius))))
                            let step = box - page
                            func rest(_ box: SIMD3<Float>) -> Float {
                                let rest = here - (page + (box - page) * share)
                                return (rest * rest).sum()
                            }
                            // The box can have a thin border of another colour.
                            off += CGFloat(min(rest(box), border.map(rest) ?? .infinity))
                            all += CGFloat((step * step).sum())
                        }
                    }
                }
                return all > 0 ? off / all : 1
            }
            let near = stride(from: max(3, guess - 4), through: min(half, guess + 4), by: 0.25).map { ($0, miss($0)) }
            let best = near.min { $0.1 < $1.1 }
            guard let best, best.1 < limit else { return nil }
            return best
        }
        let traces = places.indices.map { corner in tried.map { trace(corner, $0) } }
        /// The outline stands out from the curves beside it. In a photo they are all alike. It is the
        /// clearest one, or with a border the `first` from the corner in: what the border goes round
        /// can have a clearer curve.
        func best(_ corner: Int, first: Bool) -> CGFloat? {
            let strengths = traces[corner].map { $0?.strength ?? 0 }
            for i in strengths.indices {
                guard let trace = traces[corner][i], trace.share >= 0.85, trace.strength >= CGFloat(step) else { continue }
                let beside = strengths[max(0, i - 6)...min(strengths.count - 1, i + 6)]
                guard strengths[i] == (first ? beside.max() : strengths.max()) else { continue }
                let others = strengths.indices.filter { abs($0 - i) > 5 }.map { strengths[$0] }.sorted()
                if first || strengths[i] >= (others.isEmpty ? 0 : others[others.count / 2]) * 1.8 { return tried[i] }
            }
            return nil
        }
        // A border that runs on into the corner makes it a square one.
        let square = places.map { x, y, dx, dy in
            let corner = grid.pixels[Int(y + min(0, dy)) * grid.width + Int(x + min(0, dx))]
            return edge.map { Hairline.apart(corner, $0) <= 4 } ?? false
        }
        func read(first: Bool) -> (radii: [CGFloat], miss: CGFloat)? {
            let found = places.indices.map { square[$0] ? nil : best($0, first: first) }
            let round = found.compactMap(\.self).sorted()
            guard round.count >= 3 else { return nil }
            let common = round[round.count / 2], slack = max(1.5, common * 0.15)
            guard round.count(where: { abs($0 - common) <= slack }) >= 3 else { return nil }
            let near = places.indices.filter { found[$0].map { abs($0 - common) <= slack } ?? false }
            guard let (shared, miss) = fit(near, near: common) else { return nil }
            let radii = places.indices.map { corner -> CGFloat in
                if let own = found[corner] { return abs(own - common) <= slack ? shared : fit([corner], near: own)?.radius ?? 0 }
                // Where the page and the box look alike, the other three say how round it is.
                let i = tried.indices.min { abs(tried[$0] - shared) < abs(tried[$1] - shared) } ?? 0
                return (traces[corner][i]?.share ?? 0) >= 0.4 ? shared : 0
            }
            return (radii, miss)
        }
        return [read(first: false), edge == nil ? nil : read(first: true)].compactMap(\.self).min { $0.miss < $1.miss }
    }
}
