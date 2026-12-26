import CoreGraphics
import Foundation

/// The soft shadow a thing in a photo throws on what is round it. Left behind, it shows that
/// something was there. What lies in it is still to be seen, so it only needs its light back.
struct SoftShadow {
    /// How many cells the picture is looked at in, each way.
    private static let side = 64
    /// What to multiply the colours in each cell with to give them their light back.
    private let gain: [SIMD3<Float>]

    /// Nil without a shadow. `thing` tells whether the thing covers a point, in shares of the picture.
    /// `reach` is how far a shadow may go, in shares of it too.
    init?(in picture: CGImage, reach: CGFloat, thing: (_ x: CGFloat, _ y: CGFloat) -> Bool) {
        let side = Self.side, fine = 4, wide = side * fine, reach = Int(reach * CGFloat(side))
        guard reach > 3, let bytes = picture.rgbaBytes(width: wide, height: wide, space: picture.colorSpace) else { return nil }
        // The light in each cell, without the thing and its soft edge.
        var sum = [SIMD4<Float>](repeating: .zero, count: side * side)
        for y in 0..<wide {
            for x in 0..<wide where !thing((CGFloat(x) + 0.5) / CGFloat(wide), (CGFloat(y) + 0.5) / CGFloat(wide)) {
                let at = (y * wide + x) * 4
                sum[y / fine * side + x / fine] += SIMD4(Float(bytes[at]) + 4, Float(bytes[at + 1]) + 4, Float(bytes[at + 2]) + 4, 1)
            }
        }
        let covered = sum.map { $0.w < Float(fine * fine) * 0.4 }
        // A little out of focus, so a knot in wood or a thread is no shadow.
        let light = (0..<side * side).map { at -> SIMD3<Float> in
            var total = SIMD4<Float>.zero
            for dy in -1...1 where (0..<side).contains(at / side + dy) {
                for dx in -1...1 where (0..<side).contains(at % side + dx) {
                    let near = at + dy * side + dx
                    if !covered[near] { total += sum[near] * Float((2 - abs(dx)) * (2 - abs(dy))) }
                }
            }
            guard total.w > 0 else { return .zero }
            // How bright it is, and how much redder and bluer than grey.
            let color = SIMD3(log(total.x / total.w), log(total.y / total.w), log(total.z / total.w)), bright = color.sum() / 3
            return SIMD3(bright, color.x - bright, color.z - bright)
        }
        let ways = Self.outwards(from: covered)
        var ends: [(x: Int, y: Int, cells: [Int], level: [SIMD3<Float>], length: SIMD3<Int>, clear: Float)] = []
        for at in 0..<side * side where !covered[at] && ways.far[at] < 1.5 {
            let cells = Self.path(from: at, ways.way, covered, reach * 3 / 2), (level, clear) = Self.level(of: cells.map { light[$0] })
            ends.append((at % side, at / side, cells, level, Self.length(of: level), clear))
        }
        var sums = [SIMD4<Float>](repeating: .zero, count: side * side)
        for end in ends {
            // One spot can be wrong about it. Those beside it tell.
            let near = ends.filter { max(abs($0.x - end.x), abs($0.y - end.y)) <= 2 }
            var gain = [SIMD3<Float>](repeating: .zero, count: end.cells.count)
            for c in 0..<3 {
                let length = min(near.map { $0.length[c] }.sorted()[near.count / 2], end.cells.count - 1)
                guard length > 0 else { continue }
                // The thing lends the floor its colour too, but only takes light away.
                for i in 0..<length { gain[i][c] = min(max(end.level[length][c] - end.level[i][c], c == 0 ? 0 : -0.3), c == 0 ? 1.4 : 0.3) }
            }
            for (at, gain) in zip(end.cells, gain) { sums[at] += SIMD4(gain, 1) * end.clear }
        }
        guard sums.contains(where: { $0.x > 0 || $0.y != 0 || $0.z != 0 }) else { return nil }
        // The ways part as they go out, and none leads under the thing: what is beside a cell tells there.
        var known = sums.map { $0.w > 0 ? $0 / $0.w : .zero }
        for _ in 0..<3 {
            let before = known
            for at in before.indices where before[at].w == 0 {
                let near = Self.beside(at).filter { before[$0].w > 0 }
                if near.count > 1 { known[at] = near.reduce(.zero) { $0 + before[$1] } / Float(near.count) }
            }
        }
        // Where a way out led over edges it is less sure, and goes by what is beside it.
        let sure = sums.map { $0.w > 0 ? min($0.w, 1) : 0.05 }
        for _ in 0..<4 {
            let before = known
            for at in before.indices where before[at].w > 0 {
                let near = [at, at] + Self.beside(at).filter { before[$0].w > 0 }, all = near.reduce(0) { $0 + sure[$1] }
                known[at] = near.reduce(.zero) { $0 + before[$1] * sure[$1] } / all
            }
        }
        gain = known.map { SIMD3(exp($0.x + $0.y), exp($0.x - $0.y - $0.z), exp($0.x + $0.z)) }
    }

    /// What to multiply a colour with to take it out of the shadow, at a point in shares of the picture.
    func light(_ x: CGFloat, _ y: CGFloat) -> SIMD3<Float> {
        let side = Self.side, u = min(max(Float(x) * Float(side) - 0.5, 0), Float(side - 1)), v = min(max(Float(y) * Float(side) - 0.5, 0), Float(side - 1))
        let i = min(Int(u), side - 2), j = min(Int(v), side - 2), a = u - Float(i), b = v - Float(j), at = j * side + i
        return (gain[at] * (1 - a) + gain[at + 1] * a) * (1 - b) + (gain[at + side] * (1 - a) + gain[at + side + 1] * a) * b
    }

    private static func beside(_ at: Int) -> [Int] {
        [(-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)].filter { (0..<side).contains(at % side + $0.0) && (0..<side).contains(at / side + $0.1) }
            .map { at + $0.1 * side + $0.0 }
    }

    /// How the light changes on a way out. Where it changes at once another thing begins, and the
    /// shadow goes on over it. Also how much of the way was clear of that.
    private static func level(of light: [SIMD3<Float>]) -> ([SIMD3<Float>], Float) {
        let steps = zip(light, light.dropFirst()).map { $1 - $0 }
        let jumps = steps.map { max(abs($0.y), abs($0.z)) > 0.06 || abs($0.x) > ($0.x > 0 ? 0.25 : 0.09) }
        var level = [SIMD3<Float>.zero]
        for i in steps.indices {
            // Out of focus an edge is as wide as the cells beside it.
            let edge = jumps[max(0, i - 1)...min(steps.count - 1, i + 1)].contains(true)
            level.append(level.last! + (edge ? .zero : steps[i]))
        }
        let edges = Float(jumps.count { $0 }) * 3 / Float(max(steps.count, 1))
        return (level, max(0.05, 1 - edges))
    }

    /// How many cells of a way out are in shadow, for each colour: as long as it gets brighter, and
    /// then no more. Light that goes on changing evenly is the room's own.
    private static func length(of level: [SIMD3<Float>]) -> SIMD3<Int> {
        guard level.count > 4 else { return .zero }
        var length = SIMD3<Int>.zero
        // Something that shines lends colour with its light, and the light stays.
        let shines = level.map(\.x).min()! < -0.08
        for c in 0..<3 where c == 0 || !shines {
            // Which way it goes from the thing to where it is itself again.
            let end = level.max { abs($0[c]) < abs($1[c]) }![c], way: Float = end < 0 ? -1 : 1, top = abs(end)
            let half = level.prefix(level.count / 2 + 1).map { $0[c] * way }.max()!
            guard c > 0 || way > 0, top > 0.03, half > top * 0.6, let last = level.firstIndex(where: { $0[c] * way >= top - max(0.012, top * 0.08) }) else { continue }
            // A shadow fades evenly and then the light stays as it is. Grass and clouds go up and down.
            let back = zip(level.prefix(last), level.dropFirst()).reduce(0) { $0 + max(0, ($1.0[c] - $1.1[c]) * way) }
            let after = level.dropFirst(last).map { top - $0[c] * way }.max() ?? 0
            if back < max(0.03, top * 0.2), after < max(0.08, top * 0.8) { length[c] = last }
        }
        return length
    }

    /// Straight away from the thing, until something else of it is nearer.
    private static func path(from start: Int, _ way: [SIMD2<Float>], _ covered: [Bool], _ most: Int) -> [Int] {
        var spot = SIMD2(Float(start % side), Float(start / side)), cells: [Int] = []
        for _ in 0..<most {
            let x = Int(spot.x.rounded()), y = Int(spot.y.rounded())
            guard (0..<side).contains(x), (0..<side).contains(y), !covered[y * side + x] else { break }
            cells.append(y * side + x)
            guard way[y * side + x] != .zero else { break }
            spot += way[y * side + x]
        }
        return cells
    }

    /// How far every cell is from the thing, and which way leads away from it.
    private static func outwards(from covered: [Bool]) -> (far: [Float], way: [SIMD2<Float>]) {
        let things = covered.indices.filter { covered[$0] }
        var far = [Float](repeating: 0, count: side * side), way = [SIMD2<Float>](repeating: .zero, count: side * side)
        for at in covered.indices where !covered[at] {
            let here = SIMD2(Float(at % side), Float(at / side))
            var least = Float.infinity, from = here
            for thing in things {
                let there = SIMD2(Float(thing % side), Float(thing / side)), d = here - there, square = (d * d).sum()
                if square < least { (least, from) = (square, there) }
            }
            far[at] = least.squareRoot()
            if far[at] > 0, far[at].isFinite { way[at] = (here - from) / far[at] }
        }
        return (far, way)
    }
}
