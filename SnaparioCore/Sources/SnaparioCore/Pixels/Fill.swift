import CoreGraphics
import Foundation

/// Takes a thing out of a picture and closes the background over it. What is put there is made
/// only from what is round it, so nothing of what was there is left to find.
public struct Fill {
    typealias Color = SIMD3<Float>

    private let width, height: Int
    private var pixels: [Color]
    /// What may not be used: the part to fill, and other parts that are still to be erased.
    private var hole: [Bool]
    private let x0, y0, x1, y1: Int

    /// The part to draw over the picture, and where it goes in pixels from the top left. Nil where
    /// there is nothing round it to go by. Nothing is taken from the parts to be `avoiding`.
    /// In a photo it is painted by `painter`, or put together from pieces without one. With a `shape`
    /// only that part of the box is painted over.
    public static func patch(over box: CGRect, shape: ShapeMask? = nil, avoiding others: [CGRect] = [], in image: CGImage, painter: PhotoFill.Painter? = nil) -> (image: CGImage, rect: CGRect)? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        if let shape, let painter, let painted = PhotoFill.patch(over: box.integral.intersection(bounds), shape: shape, avoiding: others, in: image, painter: painter) { return painted }
        let hole = grown(box.integral.intersection(bounds), in: image)
        guard !hole.isEmpty, hole.width < bounds.width || hole.height < bounds.height else { return nil }
        // As much round it as there is of it, so a photo has enough to copy from.
        let reach = min(max(48, max(hole.width, hole.height)), 400)
        let area = hole.insetBy(dx: -reach, dy: -reach).intersection(bounds)
        guard let crop = image.cropping(to: area), let rgba = crop.rgbaBytes(width: crop.width, height: crop.height, space: image.colorSpace),
              var fill = Fill(rgba, crop.width, crop.height, hole.offsetBy(dx: -area.minX, dy: -area.minY),
                              others.map { $0.offsetBy(dx: -area.minX, dy: -area.minY) }) else { return nil }
        if !fill.straight() {
            // Without its shadow: the network needs all of the photo there is round it.
            if let painter, let painted = PhotoFill.patch(over: box.integral.intersection(bounds), avoiding: others, in: image, painter: painter) { return painted }
            guard fill.fromPatches() else { return nil }
        }
        guard let made = fill.image(space: image.colorSpace) else { return nil }
        return (made, hole)
    }

    private init?(_ rgba: [UInt8], _ width: Int, _ height: Int, _ box: CGRect, _ others: [CGRect]) {
        (self.width, self.height) = (width, height)
        (x0, y0, x1, y1) = (Int(box.minX), Int(box.minY), Int(box.maxX), Int(box.maxY))
        guard x1 > x0, y1 > y0, x0 > 0 || y0 > 0 || x1 < width || y1 < height else { return nil }
        pixels = (0..<width * height).map { Color(Float(rgba[$0 * 4]), Float(rgba[$0 * 4 + 1]), Float(rgba[$0 * 4 + 2])) }
        hole = [Bool](repeating: false, count: width * height)
        // The others with the soft edge of their letters.
        for part in [box] + others.map({ $0.insetBy(dx: -2, dy: -2).integral.intersection(CGRect(x: 0, y: 0, width: width, height: height)) }) where !part.isEmpty {
            for y in Int(part.minY)..<Int(part.maxY) { for x in Int(part.minX)..<Int(part.maxX) { hole[y * width + x] = true; pixels[y * width + x] = .zero } }
        }
    }

    private static func apart(_ a: Color, _ b: Color) -> Float {
        let d = a - b
        return max(d.max(), -d.min())
    }

    /// The box with the soft edge or shadow of what is in it: as long as each line out differs
    /// from the next.
    private static func grown(_ box: CGRect, in image: CGImage) -> CGRect {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height), most: CGFloat = 24
        let area = box.insetBy(dx: -most - 2, dy: -most - 2).intersection(bounds)
        guard let crop = image.cropping(to: area), let rgba = crop.rgbaBytes(width: crop.width, height: crop.height) else { return box }
        let width = crop.width, height = crop.height, box = box.offsetBy(dx: -area.minX, dy: -area.minY)
        var out = [Int(box.minX), Int(box.minY), width - Int(box.maxX), height - Int(box.maxY)]
        /// How much a line so far from one side differs from the one outside it, for most of it.
        func change(_ side: Int, _ at: Int) -> Int {
            let along = side % 2 == 0 ? Int(box.minY)..<Int(box.maxY) : Int(box.minX)..<Int(box.maxX)
            func pixel(_ depth: Int, _ i: Int) -> Int {
                (side == 0 ? i * width + depth : side == 1 ? depth * width + i : side == 2 ? i * width + width - 1 - depth : (height - 1 - depth) * width + i) * 4
            }
            let steps = along.map { i in (0..<3).map { abs(Int(rgba[pixel(at, i) + $0]) - Int(rgba[pixel(at - 1, i) + $0])) }.max()! }.sorted()
            return steps[steps.count * 3 / 10]
        }
        for side in 0..<4 {
            let start = out[side]
            // One more line is always taken, for the blend along an edge.
            var at = max(0, start - 1)
            // Between a card and its outline there can be a few lines that are alike.
            while at > 1, start - at < Int(most), let next = (0..<4).first(where: { at - $0 >= 1 && change(side, at - $0) > 0 }) { at -= next + 1 }
            // A slope that does not end is the page's own.
            out[side] = at <= 1 || start - at >= Int(most) ? max(0, start - 2) : max(0, at - 1)
        }
        return CGRect(x: out[0], y: out[1], width: width - out[0] - out[2], height: height - out[1] - out[3]).offsetBy(dx: area.minX, dy: area.minY)
    }

    // MARK: Calm backgrounds

    /// The colours along two opposite sides of the part to fill.
    private struct Sides {
        var from: [Color], to: [Color]
        /// How much the two differ. Nil where the picture ends at one of them, so there is only one to go by.
        var off: Float?
        /// The grain of a photo.
        var rough: Float
        /// Of only one side, where it has a line that runs on.
        var lines: [Bool] = []
        var isLow = false

        func color(_ i: Int, at t: Float) -> Color { from[i] * (1 - t) + to[i] * t }
        /// Nearer sides say more.
        func weight(at t: Float) -> Float { 1 / (off != nil ? min(t, 1 - t) : isLow ? t : 1 - t) }
    }

    private static func middle(_ colors: [Color]) -> Color {
        func of(_ channel: KeyPath<Color, Float>) -> Float { colors.map { $0[keyPath: channel] }.sorted()[colors.count / 2] }
        return Color(of(\.x), of(\.y), of(\.z))
    }

    /// What is known of one side only: the page there without what stands out from it, such as the
    /// tops of letters, unless it `runsOn` as a line does.
    private static func calm(_ side: [Color], runsOn: (Int) -> Bool) -> (colors: [Color], lines: [Bool], page: [Bool]) {
        let middle = middle(side)
        let start = side.indices.min { apart(side[$0], middle) < apart(side[$1], middle) }!
        var page = [Bool](repeating: false, count: side.count)
        for way in [Array(start..<side.count), Array((0...start).reversed())] {
            var last = side[start]
            // A blend goes on slowly.
            for i in way where apart(side[i], last) <= 12 { (page[i], last) = (true, side[i]) }
        }
        let lines = side.indices.map { !page[$0] && runsOn($0) }
        // The soft edge of a letter can be close to the page.
        let sure = side.indices.filter { i in i == start || page[i] && (max(0, i - 2)...min(side.count - 1, i + 2)).allSatisfy { page[$0] || lines[$0] } }
        var colors = side, next = 0
        for i in side.indices where !lines[i] {
            while next < sure.count, sure[next] < i { next += 1 }
            let before = next > 0 ? sure[next - 1] : sure[0], after = next < sure.count ? sure[next] : before
            let t = after > before ? Float(max(0, i - before)) / Float(after - before) : 0
            colors[i] = side[before] * (1 - t) + side[after] * t
        }
        return (colors, lines, page)
    }

    /// Fills across or down where the two sides go together, as with one colour, a blend, the
    /// rows of a table or a line that runs behind. False where they do not, as in a photo.
    private mutating func straight() -> Bool {
        func color(_ x: Int, _ y: Int) -> Color { pixels[y * width + x] }
        func sides(_ across: Bool) -> Sides? {
            let low = across ? x0 : y0, high = across ? x1 : y1, end = across ? width : height
            guard low > 0 || high < end else { return nil }
            let along = across ? y0..<y1 : x0..<x1
            func at(_ depth: Int, _ i: Int) -> Color { across ? color(depth, i) : color(i, depth) }
            func known(_ depth: Int, _ i: Int) -> Bool { depth >= 0 && depth < end && !(across ? hole[i * width + depth] : hole[depth * width + i]) }
            // Where one side has nothing to go by the other stands in for it, and where neither has, what is beside it.
            let there = along.filter { known(low - 1, $0) || known(high, $0) }
            guard there.count * 2 > along.count else { return nil }
            let used = along.map { i in known(low - 1, i) || known(high, i) ? i : there.min { abs($0 - i) < abs($1 - i) }! }
            let from = used.map { at(known(low - 1, $0) ? low - 1 : high, $0) }, to = used.map { at(known(high, $0) ? high : low - 1, $0) }
            func step(_ a: Int, _ b: Int, _ i: Int) -> Float { known(a, i) && known(b, i) ? Self.apart(at(a, i), at(b, i)) : 0 }
            func rough(_ along: [Int]) -> Float {
                var grain: [Float] = []
                for i in along { for d in 1...3 { grain += [step(low - d, low - 1 - d, i), step(high + d - 1, high + d, i)] } }
                grain.sort()
                return grain[grain.count * 9 / 10]
            }
            if there.contains(where: { known(low - 1, $0) && known(high, $0) }) {
                let each = zip(from, to).map { Self.apart($0, $1) }, off = each.sorted()[each.count * 97 / 100]
                // Where only one of them meets a letter, what is beside it goes on there.
                let agree = each.indices.filter { each[$0] <= max(off, 24) }
                let like = each.indices.map { i in each[i] <= max(off, 24) ? i : agree.min { abs($0 - i) < abs($1 - i) }! }
                return Sides(from: like.map { from[$0] }, to: like.map { to[$0] }, off: off, rough: rough(Array(along)))
            }
            let (colors, lines, page) = Self.calm(from) { index in
                let i = used[index]
                return (known(low - 1, i) ? 0..<low : high..<end).allSatisfy { !known($0, i) || Self.apart(at($0, i), from[index]) <= 16 }
            }
            // The soft tops of letters are no grain, as long as most of it is page.
            let plain = along.filter { page[$0 - along.lowerBound] }
            return Sides(from: colors, to: colors, off: nil, rough: rough(plain.count * 2 > along.count ? plain : Array(along)), lines: lines, isLow: there.contains { known(low - 1, $0) })
        }
        let found = [sides(true), sides(false)]
        // In a corner of the picture there is one side each way. When they differ, neither is known to be the page.
        if let across = found[0], let down = found[1], across.off == nil, down.off == nil, Self.apart(Self.middle(across.from), Self.middle(down.from)) > 24 { return false }
        let both = found.map { $0.flatMap { $0.rough <= 4 && $0.off ?? 0 <= 24 ? $0 : nil } }
        let best = both.compactMap { $0?.off }.min() ?? 0
        let taken = both.map { $0.flatMap { $0.off ?? 0 <= best + 0.5 ? $0 : nil } }
        // What a line that runs through stands out from.
        let round = taken.compactMap(\.self).flatMap { $0.from + $0.to }
        guard !round.isEmpty else { return false }
        let page = Self.middle(round)
        for y in y0..<y1 {
            for x in x0..<x1 {
                let s = (Float(x - x0) + 1) / Float(x1 - x0 + 1), t = (Float(y - y0) + 1) / Float(y1 - y0 + 1)
                guard let across = taken[0], let down = taken[1] else {
                    pixels[y * width + x] = taken[0]?.color(y - y0, at: s) ?? taken[1]!.color(x - x0, at: t)
                    continue
                }
                let a = across.color(y - y0, at: s), b = down.color(x - x0, at: t)
                // A line goes on in its own direction. The other one knows nothing of it.
                let isAcross: Bool?
                switch (across.off, down.off) {
                case (_?, _?): isAcross = Self.apart(a, b) > 8 ? Self.apart(a, page) > Self.apart(b, page) : nil
                // Two sides that go together say more than one alone, which has only its lines to add.
                case (_?, nil): isAcross = !down.lines[x - x0]
                case (nil, _?): isAcross = across.lines[y - y0]
                case (nil, nil): isAcross = across.lines[y - y0] == down.lines[x - x0] ? nil : across.lines[y - y0]
                }
                let u = across.weight(at: s), v = down.weight(at: t)
                pixels[y * width + x] = isAcross.map { $0 ? a : b } ?? a * (u / (u + v)) + b * (v / (u + v))
            }
        }
        return true
    }

    // MARK: Photos

    /// Fills with pieces of what is round it that go together, first coarsely and then finer.
    /// False when there is no whole piece to copy.
    private mutating func fromPatches() -> Bool {
        struct Level { var width, height: Int; var pixels: [Color]; var hole: [Bool] }
        var levels = [Level(width: width, height: height, pixels: pixels, hole: hole)]
        while let last = levels.last, min(last.width, last.height) > 40, max(x1 - x0, y1 - y0) >> (levels.count - 1) > 6 {
            let w = last.width / 2, h = last.height / 2
            var next = Level(width: w, height: h, pixels: [Color](repeating: .zero, count: w * h), hole: [Bool](repeating: false, count: w * h))
            for y in 0..<h {
                for x in 0..<w {
                    let four = [(0, 0), (1, 0), (0, 1), (1, 1)].map { (y * 2 + $0.1) * last.width + x * 2 + $0.0 }, known = four.filter { !last.hole[$0] }
                    // A blend with what is missing is missing too.
                    next.hole[y * w + x] = known.count < 4
                    next.pixels[y * w + x] = known.isEmpty ? .zero : known.reduce(Color.zero) { $0 + last.pixels[$1] } / Float(known.count)
                }
            }
            guard next.hole.contains(false) else { break }
            levels.append(next)
        }
        var random = UInt64(7)
        func pick(_ count: Int) -> Int {
            random = random &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int(random >> 33) % max(1, count)
        }
        let r = 3
        /// Where each missing pixel is copied from, as a step away from it.
        var steps: [SIMD2<Int32>] = []
        var before = (width: 0, height: 0)
        for (depth, level) in levels.enumerated().reversed() {
            let w = level.width, h = level.height
            var now = level.pixels
            let missing = (0..<w * h).filter { level.hole[$0] }
            // What can be copied from: pieces with nothing missing in them.
            var sum = [Int32](repeating: 0, count: (w + 1) * (h + 1))
            for y in 0..<h { for x in 0..<w { sum[(y + 1) * (w + 1) + x + 1] = (level.hole[y * w + x] ? 1 : 0) + sum[y * (w + 1) + x + 1] + sum[(y + 1) * (w + 1) + x] - sum[y * (w + 1) + x] } }
            func whole(_ x: Int, _ y: Int, _ r: Int) -> Bool {
                guard x >= r, y >= r, x < w - r, y < h - r else { return false }
                return sum[(y + r + 1) * (w + 1) + x + r + 1] - sum[(y - r) * (w + 1) + x + r + 1] - sum[(y + r + 1) * (w + 1) + x - r] + sum[(y - r) * (w + 1) + x - r] == 0
            }
            let sources = (0..<w * h).filter { whole($0 % w, $0 / w, r) }
            guard !sources.isEmpty else {
                if depth == 0 { return false }
                continue
            }
            var field = [SIMD2<Int32>](repeating: .zero, count: w * h)
            for at in missing {
                let x = at % w, y = at / w
                var step = SIMD2<Int32>.zero
                if before.width > 0 { step = steps[min(y / 2, before.height - 1) * before.width + min(x / 2, before.width - 1)] &* 2 }
                if step == .zero || !whole(x + Int(step.x), y + Int(step.y), r) {
                    let from = sources[pick(sources.count)]
                    step = SIMD2(Int32(from % w - x), Int32(from / w - y))
                }
                field[at] = step
                now[at] = level.pixels[(y + Int(step.y)) * w + x + Int(step.x)]
            }
            // The coarsest one starts from a smooth blend of what is round it.
            if before.width == 0 {
                for at in missing { now[at] = .zero }
                var left = missing, done = level.hole.map { !$0 }
                while !left.isEmpty {
                    var ready: [(Int, Color)] = []
                    for at in left {
                        let x = at % w, y = at / w
                        let near = [(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)].filter { $0.0 >= 0 && $0.1 >= 0 && $0.0 < w && $0.1 < h }.map { $0.1 * w + $0.0 }.filter { done[$0] }
                        if !near.isEmpty { ready.append((at, near.reduce(Color.zero) { $0 + now[$1] } / Float(near.count))) }
                    }
                    guard !ready.isEmpty else { break }
                    for (at, color) in ready { (now[at], done[at]) = (color, true) }
                    left.removeAll { done[$0] }
                }
            }
            // How sure each pixel is: what is known most, and what was filled less the further in it is.
            var sure = level.hole.map { $0 ? Float(0) : 3 }
            var ring = missing, deep: Float = 1
            while !ring.isEmpty {
                let edge = ring.filter { at in
                    let x = at % w, y = at / w
                    return x > 0 && sure[at - 1] > 0 || x < w - 1 && sure[at + 1] > 0 || y > 0 && sure[at - w] > 0 || y < h - 1 && sure[at + w] > 0
                }
                guard !edge.isEmpty else { break }
                for at in edge { sure[at] = deep }
                ring.removeAll { sure[$0] > 0 }
                deep = max(0.1, deep * 0.75)
            }
            func cost(_ x: Int, _ y: Int, _ step: SIMD2<Int32>, _ best: Float) -> Float {
                let u = x + Int(step.x), v = y + Int(step.y)
                guard whole(u, v, r) else { return .infinity }
                var total: Float = 0, weight: Float = 0
                for dy in -r...r where y + dy >= 0 && y + dy < h {
                    for dx in -r...r where x + dx >= 0 && x + dx < w {
                        let at = (y + dy) * w + x + dx, d = now[at] - now[(v + dy) * w + u + dx]
                        total += (d * d).sum() * sure[at]
                        weight += sure[at]
                    }
                    if total > best * 147 { return .infinity }
                }
                // Near pieces are in the same light.
                return total / weight + 0.02 * Float(abs(step.x) + abs(step.y))
            }
            // In a large part the finest pieces go where the coarser ones went, or it takes seconds.
            for round in 0..<(missing.count > 200_000 ? 0 : depth == 0 ? 2 : depth == 1 ? 4 : 10) {
                let order = round % 2 == 0 ? missing : missing.reversed(), back = round % 2 == 0 ? -1 : 1
                for at in order {
                    let x = at % w, y = at / w
                    var best = field[at], least = cost(x, y, best, .infinity)
                    func attempt(_ step: SIMD2<Int32>) {
                        guard step != best else { return }
                        let this = cost(x, y, step, least)
                        if this < least { (best, least) = (step, this) }
                    }
                    for (u, v) in [(x + back, y), (x, y + back)] where u >= 0 && v >= 0 && u < w && v < h && level.hole[v * w + u] { attempt(field[v * w + u]) }
                    var reach = max(w, h)
                    while reach >= 1 {
                        attempt(best &+ SIMD2(Int32(pick(reach * 2 + 1) - reach), Int32(pick(reach * 2 + 1) - reach)))
                        reach /= 2
                    }
                    field[at] = best
                }
                // Each pixel is agreed on by the pieces that reach over it.
                let old = now
                for at in missing {
                    let x = at % w, y = at / w, near = depth == 0 && round == 1 ? 1 : 2
                    var color = Color.zero, weight: Float = 0
                    for dy in -near...near where y + dy >= 0 && y + dy < h {
                        for dx in -near...near where x + dx >= 0 && x + dx < w && level.hole[(y + dy) * w + x + dx] {
                            let step = field[(y + dy) * w + x + dx], u = x + Int(step.x), v = y + Int(step.y)
                            guard u >= 0, v >= 0, u < w, v < h, !level.hole[v * w + u] else { continue }
                            let share: Float = dx == 0 && dy == 0 ? 4 : 1
                            color += old[v * w + u] * share
                            weight += share
                        }
                    }
                    if weight > 0 { now[at] = color / weight }
                }
            }
            (steps, before) = (field, (w, h))
            if depth == 0 { pixels = now }
        }
        return true
    }

    private func image(space: CGColorSpace?) -> CGImage? {
        guard let context = CGContext.rgba(x1 - x0, y1 - y0, space: space), let data = context.data else { return nil }
        let out = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        for y in y0..<y1 {
            for x in x0..<x1 {
                let c = pixels[y * width + x].rounded(.toNearestOrAwayFromZero).clamped(lowerBound: .zero, upperBound: Color(repeating: 255))
                out[(y - y0) * context.width + x - x0] = SIMD4(UInt8(c.x), UInt8(c.y), UInt8(c.z), 255)
            }
        }
        return context.makeImage()
    }
}
