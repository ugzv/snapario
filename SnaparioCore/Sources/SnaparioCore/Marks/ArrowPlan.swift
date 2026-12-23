import CoreGraphics

/// Decides how an arrow points at something: from which side, at what angle and how long, so
/// that neither it nor its note lies on what has to stay readable.
///
/// Every way to point is given a cost and the cheapest wins. On an empty picture that is the
/// slanted arrow from below left; words, controls and other marks in the way push it round.
public struct ArrowPlan {
    /// The picture's size, and a number's radius in the same units, which sizes everything drawn.
    let size: CGSize
    let unit: CGFloat
    /// What an arrow or a note should not cover.
    let content: [CGRect]
    /// Boxes, notes and numbers already on the picture.
    let taken: [CGRect]
    /// The arrows already there, from tip to tail.
    let arrows: [(tip: CGPoint, tail: CGPoint)]
    /// Whether marks carry a number, which sits at an arrow's tail with the note beside it.
    let numbered: Bool

    /// `markers` are the marks already there and `notes` where their notes lie.
    public init(size: CGSize, unit: CGFloat, content: [CGRect], markers: [Marker] = [], notes: [CGRect] = [], numbered: Bool = false) {
        (self.size, self.unit, self.content, self.numbered) = (size, unit, content, numbered)
        arrows = markers.compactMap { marker in marker.arrowTail.map { (marker.tip.scaled(to: size), $0.scaled(to: size)) } }
        taken = notes + markers.compactMap { $0.box?.scaled(to: size) } + (numbered ? markers : []).map {
            CGRect(origin: NoteSpot($0, in: size, radius: unit, numbered: true).center, size: .zero).insetBy(dx: -unit, dy: -unit)
        }
    }

    /// How far off a thing its arrow stops.
    private var gap: CGFloat { unit * 0.35 }
    /// Lengths to try, in units. The first is the usual one; a longer one reaches past something.
    private static let lengths: [CGFloat] = [6.5, 5, 9, 12]
    /// Something no larger than this, in units, is pointed at from its edge. Something larger,
    /// such as a photo, is pointed into.
    private static let small: CGFloat = 4

    /// What on a picture has to stay readable: writing, icons, controls and photos.
    public static func content(of boxes: [ScreenBox]) -> [CGRect] {
        let detail = boxes.filter(\.isDetail).map(\.rect)
        let rest = boxes.filter { box in
            box.kind == .picture || box.kind == .surface && box.rect.height <= 72 && box.rect.width <= 420
                && detail.contains { box.rect.contains($0) }
        }
        return detail + rest.map(\.rect)
    }

    public func stopsAtEdge(of thing: CGRect) -> Bool { min(thing.width, thing.height) <= nearby }

    // MARK: A click

    /// How far from a click its arrow may point, so it is always where the hand is.
    private var nearby: CGFloat { max(unit * Self.small, 64) }

    /// The best arrow at a thing, from an edge of it near the `spot` that was clicked. Something
    /// large is pointed into, at the spot itself. `note` is the room its note is likely to need. An arrow already `shown` keeps its slant unless another is clearly
    /// better, so a preview does not flip about under a moving pointer.
    public func arrow(at thing: CGRect, spot: CGPoint? = nil, note: CGSize, shown: Marker? = nil) -> Marker {
        let aim = spot.flatMap { stopsAtEdge(of: thing) ? nil : CGRect(origin: $0, size: .zero) } ?? thing
        // What the thing is part of, or made of, is not in the way.
        let reach = aim.insetBy(dx: -(unit * 11 + note.width), dy: -(unit * 11 + note.height))
        let near = around(aim, within: reach, of: content), taken = around(aim, within: reach, of: taken)
        let last = shown?.arrowTail.map { (tip: shown!.tip.scaled(to: size), tail: $0.scaled(to: size)) }
        var best: (marker: Marker, cost: CGFloat)?
        for (order, way) in ways(to: aim, near: spot).enumerated() {
            for (index, length) in Self.lengths.enumerated() {
                let tail = CGPoint(x: way.tip.x + way.away.dx * length * unit, y: way.tip.y + way.away.dy * length * unit)
                guard room.contains(tail), room.contains(way.tip) else { continue }
                var cost = CGFloat(order) * 0.012 + CGFloat(index) * 0.14
                // Arrows that all lean the same way look like one hand drew them.
                if let first = arrows.last, !leans(way.away, like: first) { cost += 0.1 }
                if let last, !leans(way.away, like: last) { cost += 0.3 }
                cost += costOfShaft(from: way.tip, to: tail, near: near, taken: taken)
                guard best.map({ cost < $0.cost }) ?? true else { continue }
                var marker = Marker.pointing(to: way.tip, from: tail, in: size)
                let side = side(for: marker, note: note, near: near, taken: taken)
                cost += side.cost
                marker.side = side.side
                if best.map({ cost < $0.cost }) ?? true { best = (marker, cost) }
            }
        }
        return best?.marker ?? .pointing(to: spot ?? CGPoint(x: thing.midX, y: thing.midY), in: size)
    }

    /// The side of a mark where a note of this size covers the least.
    public func side(for marker: Marker, note: CGSize) -> Marker.Side {
        let aim = marker.box?.scaled(to: size) ?? CGRect(origin: marker.tip.scaled(to: size), size: .zero)
        return side(for: marker, note: note, near: around(aim, within: .infinite, of: content), taken: around(aim, within: .infinite, of: taken)).side
    }

    /// What is near something without being part of it or holding it.
    private func around(_ aim: CGRect, within reach: CGRect, of rects: [CGRect]) -> [CGRect] {
        rects.filter { $0.intersects(reach) && !$0.insetBy(dx: -1, dy: -1).contains(aim) && !aim.insetBy(dx: -1, dy: -1).contains($0) }
    }

    /// Everything but a hair along the picture's edge.
    private var room: CGRect { CGRect(origin: .zero, size: size).insetBy(dx: min(unit * 0.3, size.width / 8), dy: min(unit * 0.3, size.height / 8)) }

    /// Where the tip can go and which way the arrow leads from there, best first. The ends of a
    /// long line far from the `spot` clicked are left out.
    private func ways(to aim: CGRect, near spot: CGPoint?) -> [(tip: CGPoint, away: CGVector)] {
        // One spot is touched; a thing is stopped short of.
        let gap = aim.isEmpty ? 0 : gap
        let slant = CGFloat(0.5).squareRoot(), flat = CGVector(dx: 0.9, dy: 0.436)
        /// The middle of a side, or beside the click where that is far from it.
        func along(_ low: CGFloat, _ high: CGFloat, _ spot: CGFloat?) -> CGFloat {
            let middle = (low + high) / 2, inset = min((high - low) / 2, unit * 2)
            guard let spot, abs(spot - middle) > nearby / 2 else { return middle }
            return min(max(spot, low + inset), high - inset)
        }
        func isNear(_ edge: CGFloat, _ spot: CGFloat?) -> Bool { spot.map { abs($0 - edge) <= nearby } ?? true }
        let level = along(aim.minY, aim.maxY, spot?.y)
        let left = CGPoint(x: aim.minX - gap, y: level), right = CGPoint(x: aim.maxX + gap, y: level)
        var ways: [(CGPoint, CGVector)] = []
        for (dx, dy) in [(slant, slant), (flat.dx, flat.dy), (1, 0)] {
            for down in dy == 0 ? [1] : [1.0, -1.0] {
                if isNear(aim.minX, spot?.x) { ways.append((left, CGVector(dx: -dx, dy: dy * down))) }
                if isNear(aim.maxX, spot?.x) { ways.append((right, CGVector(dx: dx, dy: dy * down))) }
            }
        }
        // Along a wide thing the ends serve as well as the middle.
        let inset = min(aim.width / 2, unit * 2)
        for x in spot != nil ? [along(aim.minX, aim.maxX, spot?.x)] : aim.width > unit * 6 ? [aim.midX, aim.minX + inset, aim.maxX - inset] : [aim.midX] {
            for (y, down) in [(aim.maxY, 1.0), (aim.minY, -1.0)] where isNear(y, spot?.y) {
                for dx in [-slant, slant, 0] {
                    ways.append((CGPoint(x: x, y: y + gap * down), CGVector(dx: dx, dy: (dx == 0 ? 1 : slant) * down)))
                }
            }
        }
        return ways
    }

    private func leans(_ away: CGVector, like arrow: (tip: CGPoint, tail: CGPoint)) -> Bool {
        let dx = arrow.tail.x - arrow.tip.x, dy = arrow.tail.y - arrow.tip.y, length = max(hypot(dx, dy), 1)
        return (dx * away.dx + dy * away.dy) / length > 0.94
    }

    /// Lying on words costs most by how much of the arrow does so.
    private func costOfShaft(from tip: CGPoint, to tail: CGPoint, near: [CGRect], taken: [CGRect]) -> CGFloat {
        let steps = 20, length = hypot(tail.x - tip.x, tail.y - tip.y)
        var covered = 0, clashes = 0
        for step in 0...steps {
            let t = CGFloat(step) / CGFloat(steps)
            let point = CGPoint(x: tip.x + (tail.x - tip.x) * t, y: tip.y + (tail.y - tip.y) * t)
            // As it is drawn, with a little air: a head that widens from its point, then a thin shaft.
            let back = t * length / unit
            let half = unit * (back < 1.9 ? 0.15 + back * 0.55 : 0.4)
            let spot = CGRect(x: point.x - half, y: point.y - half, width: half * 2, height: half * 2)
            if near.contains(where: { $0.intersects(spot) }) { covered += 1 }
            if taken.contains(where: { $0.intersects(spot) }) { clashes += 1 }
        }
        // By how much is covered, not by what share of the arrow does it, or a long one could run
        // across a button to the free space behind it.
        let step = length / unit / CGFloat(steps)
        var cost = CGFloat(covered) * step * 0.4 + CGFloat(clashes) * step
        if arrows.contains(where: { Self.cross(tip, tail, $0.tip, $0.tail) }) { cost += 4 }
        return cost
    }

    /// The side of the tail where the note covers the least.
    private func side(for marker: Marker, note: CGSize, near: [CGRect], taken: [CGRect]) -> (side: Marker.Side, cost: CGFloat) {
        let spot = NoteSpot(marker, in: size, radius: unit, numbered: numbered), margin = unit * 0.4
        var best: (side: Marker.Side, cost: CGFloat)?
        for (order, side) in spot.sides.enumerated() {
            let place = spot.place(note, on: side, margin: margin)
            // A word half covered cannot be read either, so any cover costs something.
            let under = share(of: place, under: near)
            var cost = CGFloat(order) * 0.15 + under * 2 + (under > 0 ? 0.35 : 0)
            // Pushed in from the picture's edge, a note can end up on its own arrow.
            if let tail = marker.arrowTail?.scaled(to: size) {
                let tip = marker.tip.scaled(to: size)
                cost += CGFloat((1...9).count { step in
                    let t = CGFloat(step) / 10
                    return place.contains(CGPoint(x: tip.x + (tail.x - tip.x) * t, y: tip.y + (tail.y - tip.y) * t))
                }) * 0.3
            }
            if !spot.fits(note, on: side, margin: margin) { cost += 1.5 }
            if taken.contains(where: { $0.intersects(place) }) { cost += 3 }
            if best.map({ cost < $0.cost }) ?? true { best = (side, cost) }
        }
        return best ?? (.right, 0)
    }

    /// How much of `place` has something under it, from 0 to 1.
    private func share(of place: CGRect, under content: [CGRect]) -> CGFloat {
        let here = content.filter { $0.intersects(place) }
        guard !here.isEmpty else { return 0 }
        let columns = 8, rows = 4
        var hits = 0
        for row in 0..<rows {
            for column in 0..<columns {
                let point = CGPoint(x: place.minX + (CGFloat(column) + 0.5) / CGFloat(columns) * place.width,
                                    y: place.minY + (CGFloat(row) + 0.5) / CGFloat(rows) * place.height)
                if here.contains(where: { $0.contains(point) }) { hits += 1 }
            }
        }
        return CGFloat(hits) / CGFloat(columns * rows)
    }

    private static func cross(_ a: CGPoint, _ b: CGPoint, _ c: CGPoint, _ d: CGPoint) -> Bool {
        func turn(_ p: CGPoint, _ q: CGPoint, _ r: CGPoint) -> CGFloat { (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x) }
        return turn(a, b, c) * turn(a, b, d) < 0 && turn(c, d, a) * turn(c, d, b) < 0
    }

    // MARK: A drag

    /// An arrow drawn by hand from `start` to `end`, tidied: it stops at the edge of a small
    /// thing it was let go on, meets the middle of a side it nearly met, and is made level or
    /// upright when it nearly was. The hand decides everything else.
    public func arrow(from start: CGPoint, to end: CGPoint, on thing: CGRect?) -> Marker {
        var tip = end, tail = start
        let dx = end.x - start.x, dy = end.y - start.y
        let level = abs(dy) <= abs(dx) * 0.09, upright = abs(dx) <= abs(dy) * 0.09
        if let thing, stopsAtEdge(of: thing) {
            let near = thing.insetBy(dx: -gap, dy: -gap)
            if near.contains(end), !near.contains(start) {
                tip = Marker.clippedTail(from: end, to: start, in: near)
                let onSide = tip.x <= near.minX + 0.5 || tip.x >= near.maxX - 0.5
                if onSide, abs(tip.y - thing.midY) <= max(thing.height * 0.3, unit * 0.7) { tip.y = thing.midY }
                if !onSide, abs(tip.x - thing.midX) <= max(min(thing.width * 0.15, unit * 1.5), unit * 0.5) { tip.x = thing.midX }
            }
        }
        if level { tail.y = tip.y }
        if upright { tail.x = tip.x }
        return .pointing(to: tip, from: tail, in: size, shortest: unit * 4)
    }
}
