import CoreGraphics
import Foundation

/// A button, a field, a tag, a card or any other box on a calm page, measured to a fraction of a
/// pixel. Where its edges, its border and its corners should be is drawn in thought and compared
/// with the picture, so a guess that is off shows. Nil unless it is certain.
///
/// The pick can be too loose, or stop a few pixels short of the thing, or cut it off on one side.
struct FittedBox {
    typealias Color = SIMD3<Float>

    /// In pixels from the top left. Reaches past the picture where the pick stopped short.
    let rect: CGRect
    /// At the top left, top right, bottom left and bottom right. 0 is square.
    let radii: [CGFloat]
    /// How wide the border is, and 0 without one.
    let wide: CGFloat
    /// How far the picture is from what was drawn.
    let miss: Float
    private let line: Color?

    /// How far what is drawn may be from the picture, as a share of the step across the edge.
    private static let limit: Float = 0.035
    /// The same for a corner that others like it speak for.
    private static let unsure: Float = 0.15

    static func find(in grid: PixelGrid) -> FittedBox? {
        guard min(grid.width, grid.height) >= 14, let sides = Sides(grid) else { return nil }
        // One that is as good without a border has one: a thin border can look like a soft edge.
        return sides.boxes().compactMap { fit($0, sides) }.min { $0.miss + ($0.wide > 0 ? 0 : 0.003) < $1.miss + ($1.wide > 0 ? 0 : 0.003) }
    }

    // MARK: Edges

    /// A guess at where the box is: how far in each side starts, the left, top, right and bottom
    /// one. `open` is the side the pick cut off.
    private struct Guess: Hashable {
        var inset: [CGFloat]
        var line: Color?
        var wide: CGFloat
        var open: Int?
        /// The sides the pick may have stopped short of, by how much is not known.
        var short: [Int] = []
    }

    /// What is seen going in from the middle of each side.
    private struct Sides {
        /// How far in the thing starts, and the line along its edge.
        struct Start {
            var edge: CGFloat = 0
            var line: (color: Color, wide: CGFloat)?
        }

        let grid: PixelGrid
        /// Where each side stops being page, the same as if on a whole pixel, and where it stands out most, past a thin shadow.
        private var first = [Start](repeating: Start(), count: 4), whole = [Start](repeating: Start(), count: 4), most = [Start](repeating: Start(), count: 4)
        /// Whether page is seen before the thing.
        private var hasPage = [false, false, false, false]
        /// Where the thing is looked at, along the left and right sides and along the others.
        private var middle: [Int]

        init?(_ grid: PixelGrid) {
            self.grid = grid
            // A loose pick can have the thing far from its middle, so the middle is looked for too.
            middle = [grid.height / 2, grid.width / 2]
            for side in [0, 2, 1, 3, 0, 2] {
                guard look(side, along: middle[side % 2]) else { return nil }
                if side > 1 {
                    let length = CGFloat(side == 2 ? grid.width : grid.height)
                    middle[side == 2 ? 1 : 0] = min(Int(length) - 1, Int((first[side - 2].edge + length - first[side].edge) / 2))
                }
            }
        }

        private mutating func look(_ side: Int, along: Int) -> Bool {
            let length = side % 2 == 0 ? grid.width : grid.height, last = length * 3 / 4
            func at(_ depth: Int) -> Color { grid.color(side, depth, along) }
            // Page runs on to both corners. The edge of the thing itself bends away before one.
            hasPage[side] = (1..<(side % 2 == 0 ? grid.height : grid.width)).allSatisfy {
                FittedBox.apart(grid.color(side, 0, $0), grid.color(side, 0, $0 - 1)) <= 3
            }
            guard hasPage[side] else {
                // What was cut off has its middle elsewhere: between where it starts and ends here.
                let across = side % 2 == 0 ? grid.height : grid.width
                let jumps = (1..<across).filter { FittedBox.apart(grid.color(side, 0, $0), grid.color(side, 0, $0 - 1)) > 3 }
                let along = jumps.last! - jumps.first! > across / 4 ? (jumps.first! + jumps.last!) / 2 : along
                func at(_ depth: Int) -> Color { grid.color(side, depth, along) }
                let start = Start(edge: 0, line: line(from: 0, at))
                (first[side], whole[side], most[side]) = (start, start, start)
                return true
            }
            // The page changes little from one pixel to the next, also when it is a blend.
            guard let depth = (1..<last).first(where: { FittedBox.apart(at($0), at($0 - 1)) > 2.5 }) else { return false }
            func edge(_ depth: Int) -> CGFloat {
                let out = at(depth - 1), next = at(depth + 1), step = next - out, size = (step * step).sum()
                let share = size > 60 ? ((at(depth) - out) * step).sum() / size : 1
                return CGFloat(depth) + (share > 0.06 && share < 0.94 ? CGFloat(1 - share) : 0)
            }
            let strongest = (depth..<min(depth + 12, last)).max { FittedBox.apart(at($0), at($0 - 1)) < FittedBox.apart(at($1), at($1 - 1)) }!
            first[side] = Start(edge: edge(depth), line: line(from: edge(depth), at))
            whole[side] = Start(edge: CGFloat(depth), line: line(from: CGFloat(depth), at))
            most[side] = Start(edge: edge(strongest), line: line(from: edge(strongest), at))
            return true
        }

        private func line(from start: CGFloat, _ at: (Int) -> Color) -> (color: Color, wide: CGFloat)? {
            let from = Int(start.rounded(.up)), color = at(from)
            guard let end = (1...7).first(where: { FittedBox.apart(at(from + $0), color) > 6 }) else { return nil }
            let inner = at(from + end + 1), step = inner - color, size = (step * step).sum()
            guard size > 100 else { return nil }
            let rest = min(1, max(0, 1 - ((at(from + end) - color) * step).sum() / size))
            return (color, CGFloat(end) + CGFloat(from) - start + (rest > 0.1 ? CGFloat(rest) : 0))
        }

        func boxes() -> [Guess] {
            var all: [Guess] = []
            for sides in [whole, first, most] {
                var inset = sides.map(\.edge), lines = sides.map(\.line)
                var bordered = false
                // The border that opposite sides have in common, or none.
                for pair in [[0, 2], [1, 3]] {
                    guard let a = lines[pair[0]], let b = lines[pair[1]], FittedBox.apart(a.color, b.color) <= 12 else { continue }
                    // Under a border there can be a thin shadow, which comes first there.
                    for side in 0..<4 where hasPage[side] && !(lines[side].map { FittedBox.apart($0.color, a.color) <= 12 } ?? false) {
                        if let line = most[side].line, FittedBox.apart(line.color, a.color) <= 12 { (inset[side], lines[side]) = (most[side].edge, line) }
                    }
                    let has = (0..<4).filter { side in lines[side].map { FittedBox.apart($0.color, a.color) <= 12 } ?? false }
                    let missing = (0..<4).filter { !has.contains($0) }
                    // A shadow is faint next to the thing it belongs to.
                    let page = grid.color(pair[0], 0, middle[pair[0] % 2]), inner = grid.color(pair[0], Int(inset[pair[0]] + a.wide) + 2, middle[pair[0] % 2])
                    if has.count > 2, FittedBox.apart(a.color, page) * 4 > FittedBox.apart(inner, page) { bordered = true }
                    // A border is whole pixels wide. What is under it can make it look wider.
                    for wide in Set(has.map { max(1, lines[$0]!.wide.rounded()) }).sorted(by: >) {
                        // The pick can start on what the border goes round, which may look like the page.
                        for unseen in [missing.filter { !hasPage[$0] }, missing] {
                            var inset = inset
                            for side in has where !hasPage[side] { inset[side] = min(0, lines[side]!.wide.rounded() - wide) }
                            all += guesses(inset, unseen, a.color, wide)
                        }
                    }
                }
                // Without a border, a side that stops short shows only in the corners.
                let unseen = (0..<4).filter { !hasPage[$0] }
                all += guesses(inset, unseen.count > 2 ? [] : unseen, nil, 0)
                for pair in [[0, 2], [1, 3]] where unseen.count > 2 && pair.allSatisfy(unseen.contains) { all.append(Guess(inset: inset, line: nil, wide: 0, short: pair)) }
                // What has a line all round starts there. A shadow is not alike on every side.
                if bordered, sides.map(\.edge) != whole.map(\.edge) || whole.map(\.edge) == first.map(\.edge) { break }
            }
            var seen = Set<Guess>()
            return all.filter { seen.insert($0).inserted }
        }

        private func guesses(_ inset: [CGFloat], _ unseen: [Int], _ line: Color?, _ wide: CGFloat) -> [Guess] {
            guard unseen.count <= 2 else { return [] }
            var outside = inset, open = inset
            for side in unseen { (outside[side], open[side]) = (-wide, 0) }
            var all = [Guess(inset: outside, line: line, wide: wide, short: unseen)]
            if unseen.count == 1 { all.insert(Guess(inset: open, line: line, wide: wide, open: unseen[0]), at: 0) }
            return all
        }
    }

    // MARK: Fit

    private static func fit(_ guess: Guess, _ sides: Sides) -> FittedBox? {
        guard !guess.short.isEmpty else { return measure(guess, sides) }
        // How far a side lies outside shows in its corners. They are like those of the other side.
        // A button that was cut off in the middle of its curve can lie far out.
        let least = min(sides.grid.width, sides.grid.height)
        let most = guess.short.count == 1 && least <= 160 ? min(60, least / 2) : 5
        let tried = (0...most).map { more -> [(guess: Guess, box: FittedBox)?] in
            guess.short.map { side in
                var one = guess
                one.short = []
                one.inset[side] -= CGFloat(more)
                return measure(one, sides, only: side).map { (one, $0) }
            }
        }
        var best: (guess: Guess, miss: Float)?
        for first in tried.compactMap({ $0[0] }) {
            for second in guess.short.count == 2 ? tried.map({ $0[1] }) : [nil] {
                if guess.short.count == 2, second == nil { continue }
                var both = first.guess
                if let second { both.inset[guess.short[1]] = second.guess.inset[guess.short[1]] }
                let radii = [first.box, second?.box].compactMap(\.self).flatMap { box in box.radii.filter { $0 > 0 } }
                let spread = Float((radii.max() ?? 0) - (radii.min() ?? 0))
                let miss = max(first.box.miss, second?.box.miss ?? 0) + 0.01 * spread
                if miss < best?.miss ?? 1 { best = (both, miss) }
            }
        }
        return best.flatMap { measure($0.guess, sides) }
    }

    /// `only` looks at the corners along one side.
    private static func measure(_ guess: Guess, _ sides: Sides, only: Int? = nil) -> FittedBox? {
        let grid = sides.grid
        let rect = CGRect(x: guess.inset[0], y: guess.inset[1], width: CGFloat(grid.width) - guess.inset[0] - guess.inset[2],
                          height: CGFloat(grid.height) - guess.inset[1] - guess.inset[3])
        guard min(rect.width, rect.height) >= 12 else { return nil }
        func touches(_ side: Int, _ corner: Int) -> Bool { side == (corner % 2 == 0 ? 0 : 2) || side == (corner < 2 ? 1 : 3) }
        let round = (0..<4).filter { corner in !(guess.open.map { touches($0, corner) } ?? false) && only.map { touches($0, corner) } ?? true }
        if let open = guess.open, !runsOn(open, guess, grid) { return nil }
        var corners: [Int: Corner] = [:], own: [CGFloat] = [], misses: [Float] = []
        for corner in round {
            let found = Corner(corner, rect, guess, grid)
            guard let best = found.best() else { return nil }
            // Corners that are sure speak for those that a shadow or a dark photo blurs.
            guard best.miss < (only == nil ? unsure : limit) else { return nil }
            corners[corner] = found
            own.append(best.radius)
            misses.append(best.miss)
        }
        let sure = zip(own, misses).filter { $0.1 < limit }
        guard let model = sure.min(by: { $0.1 < $1.1 }), sure.count * 2 >= own.count,
              zip(own, misses).allSatisfy({ $0.1 < limit || abs($0.0 - model.0) <= max(1, model.0 * 0.05) }) else { return nil }
        let worst = sure.map(\.1).max()! + (sure.count < own.count ? 0.01 : 0)
        // Corners that are nearly alike are alike.
        var radii = [CGFloat](repeating: 0, count: 4)
        if let least = own.min(), let most = own.max(), least > 0, most - least <= max(1, most * 0.06) {
            let shared = stride(from: least, through: most, by: 0.125).min { a, b in
                round.reduce(0) { $0 + corners[$1]!.miss(a) } < round.reduce(0) { $0 + corners[$1]!.miss(b) }
            }!
            for corner in round { radii[corner] = shared }
        } else {
            for (corner, radius) in zip(round, own) { radii[corner] = radius }
        }
        // An end that lies outside the picture is only known from curves that begin inside it.
        // Two lines that run straight out are not a box.
        for side in 0..<4 where guess.inset[side] < 0 && side != guess.open {
            let out = -guess.inset[side]
            for corner in round where touches(side, corner) {
                let past = radii[corner] - out
                guard past > 0, radii[corner] - (radii[corner] * radii[corner] - past * past).squareRoot() >= 1 else { return nil }
            }
        }
        let box = FittedBox(rect: rect, radii: radii, wide: guess.wide, miss: worst, line: guess.line)
        if only != nil { return box }
        // Page on one side only shows round the corners there too. Else it is a stripe of the thing.
        for side in 0..<4 where guess.inset[side] > 0 {
            let ends = round.filter { touches(side, $0) }
            let alone = [(side + 1) % 4, (side + 3) % 4].allSatisfy { guess.inset[$0] <= 0 }
            if alone, !ends.isEmpty, ends.allSatisfy({ radii[$0] == 0 }) { return nil }
        }
        guard radii.contains(where: { $0 > 0 }) || guess.inset.allSatisfy({ $0 > 0 }) else { return nil }
        return box.standsAlone(in: grid, guess) ? box : nil
    }

    /// Whether the thing goes on past this side, so that its edges run straight out of the picture.
    private static func runsOn(_ open: Int, _ guess: Guess, _ grid: PixelGrid) -> Bool {
        let across = open % 2 == 0 ? (1, 3) : (0, 2), length = open % 2 == 0 ? grid.height : grid.width
        let ends = [Int(guess.inset[across.0].rounded(.up)), length - 1 - Int(guess.inset[across.1].rounded(.up))]
        return ends.allSatisfy { end in
            guard end >= 0, end < length else { return false }
            let far = grid.color(open, 12, end)
            // Where the page is seen there, the corner is round.
            guard apart(far, grid.corner((open + 2) % 4, end * 2 < length ? 0 : 1)) > 14 else { return false }
            return (0..<4).allSatisfy { apart(grid.color(open, $0, end), far) <= 14 }
        }
    }

    /// One corner of a guess, compared with the picture.
    private struct Corner {
        let grid: PixelGrid
        let x, y, dx, dy, half, wide: CGFloat
        let line: Color?
        let page: Color

        init(_ corner: Int, _ rect: CGRect, _ guess: Guess, _ grid: PixelGrid) {
            self.grid = grid
            let right = corner % 2 == 1, low = corner > 1
            (x, y, dx, dy) = (right ? rect.maxX : rect.minX, low ? rect.maxY : rect.minY, right ? -1 : 1, low ? -1 : 1)
            half = min(rect.width, rect.height) / 2
            (wide, line) = (guess.wide, guess.line)
            page = grid.at(right ? grid.width - 1 : 0, low ? grid.height - 1 : 0)
        }

        /// The colour so far in from the corner, or nil outside the picture.
        private func at(_ a: CGFloat, _ b: CGFloat) -> Color? {
            let u = Int((x + dx * a).rounded(.down)), v = Int((y + dy * b).rounded(.down))
            return grid.contains(u, v) ? grid.at(u, v) : nil
        }

        func best() -> (radius: CGFloat, miss: Float)? {
            // Going in along the diagonal, the thing starts where the circle is crossed.
            let edge = line.map { min(14, FittedBox.apart($0, page) * 0.3) } ?? 14
            var guess = half
            for step in 0..<Int(half * 1.5) {
                let d = CGFloat(step) + 0.5
                guard let here = at(d, d) else { continue }
                if FittedBox.apart(here, page) > edge { guess = min(half, d / (1 - 1 / CGFloat(2).squareRoot())); break }
            }
            let reach = 3 + guess * 0.08
            let step = max(0.25, guess / 80)
            var tried = Array(stride(from: max(2, guess - reach), through: min(half, guess + reach), by: step))
            if guess + reach > half { tried.append(half) }
            if guess < 6 { tried.append(0) }
            var best = tried.map { ($0, miss($0)) }.min { $0.1 < $1.1 }
            // What is nowhere near is not worth a closer look.
            if step > 0.25, let near = best?.0, best!.1 < 0.5 {
                best = (stride(from: near - step, through: min(half, near + step), by: 0.25) + [near]).map { ($0, miss($0)) }.min { $0.1 < $1.1 }
            }
            // Where the diagonal says little, as on a thin border, every radius is tried.
            guard let best, best.1 >= limit, half <= 60 else { return best }
            let rough = stride(from: 2, through: half, by: 1).map { ($0, miss($0)) }.min { $0.1 < $1.1 } ?? best
            return ([best, rough] + [-0.75, -0.5, -0.25, 0.25, 0.5, 0.75].map { rough.0 + $0 }.filter { $0 <= half }.map { ($0, miss($0)) }).min { $0.1 < $1.1 }
        }

        /// How unlike the picture is to a corner of this radius.
        func miss(_ radius: CGFloat) -> Float {
            var off: Float = 0, all: Float = 0, count = 0, plain = 0
            let size = Int(max(radius, wide) + 3)
            // Whole pixels of the picture, wherever the box starts between them.
            let shiftX = dx > 0 ? x - x.rounded(.down) : x.rounded(.up) - x, shiftY = dy > 0 ? y - y.rounded(.down) : y.rounded(.up) - y
            for j in 0..<size {
                let b = CGFloat(j) + 0.5 - shiftY
                // Only the pixels near the edge say anything.
                let beside = radius - b, past = radius - wide - 4
                var from = 0, to = size
                if beside > 0 {
                    let outer = radius + 7
                    from = max(0, Int(radius - (outer * outer - beside * beside).squareRoot()) - 1)
                    if past > beside { to = min(size, Int(radius - (past * past - beside * beside).squareRoot()) + 3) }
                }
                for i in from..<max(from, to) {
                    let a = CGFloat(i) + 0.5 - shiftX
                    // How far outside the edge this is.
                    let p = radius - a, q = radius - b, curved = p > 0 && q > 0
                    let far = curved ? hypot(p, q) - radius : max(-a, -b)
                    guard far > -wide - 3, far < 6, let here = at(a, b) else { continue }
                    let (nx, ny) = curved ? (p / max(0.01, far + radius), q / max(0.01, far + radius)) : a < b ? (1, 0) : (0, 1)
                    let inside = at(a + nx * (far + wide + 2), b + ny * (far + wide + 2)) ?? here
                    let out = far < 1 ? at(a - nx * (1.6 - far), b - ny * (1.6 - far)) ?? page : page
                    let outside = FittedBox.apart(out, page) <= 40 ? out : page
                    let step = (line ?? inside) - outside, size = max((step * step).sum(), 1)
                    let share = Float(min(1, max(0, 0.5 - far))), inner = Float(min(1, max(0, 0.5 - far - wide)))
                    var rest: Float
                    if far >= 1 {
                        // Nothing but page here. A blend differs a little and a shadow more, but
                        // neither has an edge.
                        let further = at(a - nx * 1.5, b - ny * 1.5) ?? page
                        rest = max(0, min(FittedBox.apart(here, page), 1.5 * FittedBox.apart(here, further)) - 8)
                        rest = min(size, rest * rest)
                    } else if far > -1 - wide {
                        let edge = line.map { $0 + (inside - $0) * inner } ?? inside
                        let delta = here - (outside + (edge - outside) * share)
                        rest = min(size, (delta * delta).sum())
                    } else {
                        continue
                    }
                    off += rest
                    if abs(far) < 1 { all += size; count += 1; if size > 60 { plain += 1 } }
                }
            }
            // Without a step in colour along it there is no edge.
            return count > 3 && plain * 10 >= count * 7 ? off / all : 1
        }
    }

    /// Whether its sides are whole, as those of a word are not, and nothing but page is round it.
    private func standsAlone(in grid: PixelGrid, _ guess: Guess) -> Bool {
        for side in 0..<4 where guess.inset[side] > 0 && side != guess.open {
            let length = side % 2 == 0 ? grid.height : grid.width
            let ends = side == 0 ? [0, 2] : side == 1 ? [0, 1] : side == 2 ? [1, 3] : [2, 3], across = side % 2 == 0 ? [1, 3] : [0, 2]
            let from = Int(max(0, guess.inset[across[0]]) + radii[ends[0]]) + 1, to = length - Int(max(0, guess.inset[across[1]]) + radii[ends[1]]) - 1
            guard from < to else { continue }
            let outer = Int(guess.inset[side].rounded(.down)) - 1, inner = Int(guess.inset[side].rounded(.up))
            let whole = (from..<to).count { Self.apart(grid.color(side, max(0, outer), $0), grid.color(side, inner, $0)) > 5 }
            guard whole * 100 >= (to - from) * 96 else { return false }
        }
        // Outside it no pixel differs much from the next.
        let box = rect.insetBy(dx: -1, dy: -1)
        func columns(_ y: Int) -> [Range<Int>] {
            guard CGFloat(y) + 0.5 > box.minY, CGFloat(y) + 0.5 < box.maxY else { return [0..<grid.width] }
            let left = min(max(0, Int(box.minX.rounded(.up))), grid.width)
            return [0..<left, min(max(left, Int(box.maxX)), grid.width)..<grid.width]
        }
        for y in 0..<grid.height {
            for range in columns(y) {
                for x in range {
                    if x + 1 < range.upperBound, grid.apart(x, y, x + 1, y) > 24 { return false }
                    if y > 0, !box.contains(CGPoint(x: CGFloat(x) + 0.5, y: CGFloat(y) - 0.5)), grid.apart(x, y, x, y - 1) > 24 { return false }
                }
            }
        }
        return true
    }

    // MARK: Cut

    /// The thing alone, with what the pick left out of its border, and where it was in the picture.
    /// `whole` keeps the size of the picture instead.
    func cut(from grid: PixelGrid, space: CGColorSpace?, whole: Bool) -> (image: CGImage, rect: CGRect)? {
        let bounds = CGRect(x: 0, y: 0, width: grid.width, height: grid.height)
        // Without a border there is nothing to add to what the pick left out.
        let all = rect.integral, near = bounds.insetBy(dx: -wide - 5, dy: -wide - 5)
        let area = whole ? bounds : wide > 0 && near.contains(all) ? all : all.intersection(bounds)
        guard let context = CGContext.rgba(Int(area.width), Int(area.height), space: space), let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        for j in 0..<context.height {
            for i in 0..<context.width {
                let x = i + Int(area.minX), y = j + Int(area.minY), known = grid.contains(x, y)
                let (depth, toX, toY) = depth(CGFloat(x) + 0.5, CGFloat(y) + 0.5)
                let share = Float(min(1, max(0, 0.5 + depth)))
                if known, share >= 1 { pixels[j * context.width + i] = grid.pixels[y * grid.width + x]; continue }
                guard share > 0 else { pixels[j * context.width + i] = .zero; continue }
                // On the edge, the colour of the border or of what is just inside.
                func near(_ more: CGFloat) -> Color {
                    let u = Int(CGFloat(x) + 0.5 + toX * more), v = Int(CGFloat(y) + 0.5 + toY * more)
                    return grid.at(min(max(u, 0), grid.width - 1), min(max(v, 0), grid.height - 1))
                }
                let inner = Float(min(1, max(0, 0.5 + depth - wide)))
                let color = line.map { $0 + (near(max(0, 1 + wide - depth)) - $0) * inner } ?? near(max(0, 1 - depth))
                let mixed = (color * share).rounded(.toNearestOrAwayFromZero)
                pixels[j * context.width + i] = SIMD4(UInt8(mixed.x), UInt8(mixed.y), UInt8(mixed.z), UInt8((share * 255).rounded()))
            }
        }
        return context.makeImage().map { ($0, area.intersection(bounds)) }
    }

    /// How far inside the box a point is, and which way is in.
    private func depth(_ x: CGFloat, _ y: CGFloat) -> (CGFloat, CGFloat, CGFloat) {
        let right = x > rect.midX, low = y > rect.midY, r = radii[(right ? 1 : 0) + (low ? 2 : 0)]
        let a = right ? rect.maxX - x : x - rect.minX, b = low ? rect.maxY - y : y - rect.minY
        let dx: CGFloat = right ? -1 : 1, dy: CGFloat = low ? -1 : 1
        guard a < r, b < r else { return a < b ? (a, dx, 0) : (b, 0, dy) }
        let far = max(0.01, hypot(r - a, r - b))
        return (r - far, dx * (r - a) / far, dy * (r - b) / far)
    }

    static func apart(_ a: Color, _ b: Color) -> Float {
        let d = a - b
        return max(d.max(), -d.min())
    }
}

private extension PixelGrid {
    func at(_ x: Int, _ y: Int) -> FittedBox.Color {
        let p = pixels[y * width + x]
        return FittedBox.Color(Float(p.x), Float(p.y), Float(p.z))
    }

    /// The pixel so deep in from a side, the left, top, right or bottom one, and so far along it.
    func color(_ side: Int, _ depth: Int, _ along: Int) -> FittedBox.Color {
        let depth = min(max(depth, 0), (side % 2 == 0 ? width : height) - 1)
        switch side {
        case 0: return at(depth, along)
        case 1: return at(along, depth)
        case 2: return at(width - 1 - depth, along)
        default: return at(along, height - 1 - depth)
        }
    }

    /// The pixel at one end of a side.
    func corner(_ side: Int, _ end: Int) -> FittedBox.Color {
        color(side, 0, end == 0 ? 0 : (side % 2 == 0 ? height : width) - 1)
    }
}
