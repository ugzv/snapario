import CoreGraphics

/// Where a drag was meant to go.
extension SmartSelect {
    /// What a drag was meant to take.
    public struct Crop: Equatable, Sendable {
        public var rect: CGRect
        /// What it holds, when that has the same room on facing sides, and all round where it can.
        public var held: CGRect?
        /// Where a drag that has only begun could end to fit what it started beside.
        public var suggestion: CGPoint?
    }

    /// An edge this far from a clean place still meant it.
    private static let tolerance: CGFloat = 6
    /// How far an edge may go to leave the same room on every side.
    private static let fitReach: CGFloat = 20

    /// One set of detected boxes at one size. Separating lines from paragraphs
    /// takes a pass over their neighbours. Do it once, on the first drag.
    public final class Targets {
        public let boxes: [ScreenBox]
        fileprivate lazy var lines = pieces(of: boxes)

        public init(_ boxes: [ScreenBox]) { self.boxes = boxes }
    }

    public static func crop(
        from anchor: CGPoint, to point: CGPoint, in boxes: [ScreenBox], window: CGRect?, bounds: CGRect? = nil
    ) -> Crop {
        crop(from: anchor, to: point, in: Targets(boxes), window: window, bounds: bounds)
    }

    /// What the two corners of a drag were meant to span. Where it holds whole things, they get
    /// the same room on every side, by how far from them the button went down. Otherwise each
    /// side catches on the edge of the window or of a thing near it, and never runs through a
    /// word or a line of text when a clean place is close by.
    public static func crop(
        from anchor: CGPoint, to point: CGPoint, in targets: Targets, window: CGRect?, bounds: CGRect? = nil
    ) -> Crop {
        let raw = CGRect(from: anchor, to: point)
        let boxes = targets.lines
        func side(_ edge: Side) -> CGFloat {
            let wanted = edge.of(raw)
            let cuts = { (at: CGFloat) in cutCount(at, edge, across: raw, boxes) }
            // The window first: a few points past it, or short of it, was meant for its edge.
            if let window, case let past = (wanted - edge.of(window)) * edge.outward, past >= -10, past <= 24 {
                return edge.of(window)
            }
            // A side that has run into writing takes it in, unless it barely grazed it.
            let crossed = cuts(wanted)
            var near: CGFloat?
            for box in boxes where edge.crossOverlaps(box.rect, raw, within: 24) {
                // A surface is caught on its edge; writing with room to breathe.
                let room = box.isDetail ? air : 0
                for found in [edge.near(box.rect) - room, edge.far(box.rect) + room] {
                    let moved = found - wanted
                    guard found != near, abs(moved) <= near.map({ abs($0 - wanted) }) ?? tolerance,
                          crossed == 0 || moved * edge.outward > 0 || abs(moved) <= 3,
                          cuts(found) == 0,
                          // An edge in line with writing would touch its letters.
                          !boxes.contains(where: { $0.isDetail && abs(edge.of($0.rect) - found) < 3 && edge.crossOverlaps($0.rect, raw, within: -3) })
                    else { continue }
                    near = found
                }
            }
            if let near { return near }
            guard crossed > 0 else { return wanted }
            return clear(wanted, crossing: crossed, edge, across: raw, boxes)
        }
        var ends = Side.allCases.map(side)
        let limit = bounds.map { window?.intersection($0) ?? $0 } ?? window
        let begun = limit.flatMap { suggestion(from: anchor, to: point, in: boxes, limit: $0) }
        let moving: [Side] = [point.x >= anchor.x ? .right : .left, point.y >= anchor.y ? .bottom : .top]
        var crop = Crop(rect: raw)
        // What is held already, and then what the drag started beside and is on its way round.
        for held in [whole(in: raw, boxes), begun ?? .null] where !held.isNull && crop.held == nil {
            func gap(_ side: Side) -> CGFloat { (side.of(raw) - side.of(held)) * side.outward }
            // A press inside its edge asked for no room.
            let press = moving.map { max(0, gap($0.opposite)) }
            let solid = boxes.contains { !$0.isDetail && $0.rect.isClose(to: held, within: 2) }
            let rooms = Side.allCases.map { room($0, beside: held, for: raw, moving: moving.contains($0), boxes, limit) }
            /// Well inside it all round, and through nothing in it: the drag was after a part.
            func isPart(_ sides: [Side]) -> Bool {
                sides.reduce(0) { $0 + gap($1) } < -8 * CGFloat(sides.count)
                    && !sides.contains { cutCount($0.of(raw), $0, across: raw, boxes) > 0 }
            }
            /// Where these sides go to leave the same room, or nil where one of them cannot.
            func fit(_ sides: [Side], _ gap: CGFloat, anywhere: Bool = false) -> [CGFloat]? {
                let rooms = sides.compactMap { rooms[$0.rawValue] }
                guard rooms.count == sides.count, anywhere || !isPart(sides) else { return nil }
                let wanted = gap <= tolerance ? solid ? 0 : air : gap.rounded()
                let margin = max(solid ? 0 : 2, min(wanted, rooms.min() ?? wanted))
                let at = sides.map { $0.of(held) + margin * $0.outward }
                return anywhere || zip(sides, at).allSatisfy({ abs($0.of(raw) - $1) <= fitReach }) ? at : nil
            }
            // A press much further off one way than the other was meant, so it keeps both.
            let round = abs(press[0] - press[1]) <= fitReach ? (press[0] + press[1]) / 2 : nil
            let across = fit([.left, .right], press[0]), down = fit([.top, .bottom], press[1])
            if let round, let all = fit(Side.allCases, round) {
                ends = all
                crop.held = held
            } else if let across, let down {
                ends = across + down
                if round == nil || abs(Side.left.of(held) - across[0] - (Side.top.of(held) - down[0])) <= tolerance { crop.held = held }
            } else if held != begun {
                if let across { ends.replaceSubrange(0...1, with: across) }
                if let down { ends.replaceSubrange(2...3, with: down) }
            } else if let x = fit([moving[0]], round ?? press[0], anywhere: true)?.first,
                      let y = fit([moving[1]], round ?? press[1], anywhere: true)?.first {
                crop.suggestion = CGPoint(x: x, y: y)
            }
        }
        crop.rect = CGRect(x: ends[0], y: ends[2], width: ends[1] - ends[0], height: ends[3] - ends[2]).standardized
        return crop
    }

    /// Whether a moving hand is close enough to a clean fit to catch on it. Once caught it
    /// takes a little more to come loose, so the frame does not flicker between the two.
    public static func catches(_ crop: Crop, at point: CGPoint, caught: Bool) -> Bool {
        let reach: CGFloat = caught ? 14 : 10
        return crop.held != nil && min(abs(crop.rect.minX - point.x), abs(crop.rect.maxX - point.x)) <= reach
            && min(abs(crop.rect.minY - point.y), abs(crop.rect.maxY - point.y)) <= reach
    }

    /// How fast the hand goes. A fast hand is on its way past things.
    public struct Pace: Sendable {
        private var speed = 0.0
        private var last: (point: CGPoint, at: Double)

        public init(at point: CGPoint, time: Double) { last = (point, time) }

        public var isSlow: Bool { speed < 600 }

        public mutating func move(to point: CGPoint, time: Double) {
            let passed = time - last.at
            guard passed > 0 else { return }
            speed = (speed + hypot(point.x - last.point.x, point.y - last.point.y) / passed) / 2
            last = (point, time)
        }
    }

    /// A box being drawn round something on a picture. It is under the hand while that moves, and
    /// goes to the clean fit once the hand slows down on it, rests or lets go.
    public struct BoxDrag: Sendable {
        public let press: CGPoint
        public private(set) var rect: CGRect
        /// What the box has caught on.
        public private(set) var held: CGRect?
        private var pace: Pace
        private var rested: CGPoint?

        public init(from press: CGPoint, time: Double) {
            self.press = press
            rect = CGRect(origin: press, size: .zero)
            pace = Pace(at: press, time: time)
        }

        public mutating func move(to point: CGPoint, time: Double, in targets: Targets, window: CGRect, snapping: Bool) {
            pace.move(to: point, time: time)
            if let rested, hypot(point.x - rested.x, point.y - rested.y) > 3 { self.rested = nil }
            let crop = snapping ? crop(from: press, to: point, in: targets, window: window) : nil
            if let crop, rested != nil || (held != nil || pace.isSlow) && catches(crop, at: point, caught: held != nil) {
                (rect, held) = (crop.rect.intersection(window), crop.held)
            } else {
                (rect, held) = (CGRect(from: press, to: point).intersection(window), nil)
            }
        }

        /// The hand has stopped, or let go: the box shows what is taken.
        public mutating func rest(at point: CGPoint, in targets: Targets, window: CGRect, snapping: Bool) {
            rested = point
            guard snapping else { return }
            let crop = crop(from: press, to: point, in: targets, window: window)
            (rect, held) = (crop.rect.intersection(window), crop.held)
        }
    }

    /// Everything with an edge and each line of writing. A block of lines is left out, since a
    /// side may run between its lines.
    static func pieces(of boxes: [ScreenBox]) -> [ScreenBox] {
        let details = boxes.filter(\.isDetail)
        let pills = boxes.filter { $0.kind == .surface && (18...64).contains($0.rect.height) }
        return boxes.filter { box in
            guard box.isDetail else { return box.kind != .group }
            // The words of two pills side by side are no line either.
            let runsOn = pills.contains { pill in
                pill.rect.minY <= box.rect.minY + 2 && pill.rect.maxY >= box.rect.maxY - 2
                    && [pill.rect.minX, pill.rect.maxX].contains { $0 > box.rect.minX + 3 && $0 < box.rect.maxX - 3 }
            }
            return !runsOn && (box.rect.height <= smallText
                || !details.contains { $0.rect.height < box.rect.height * 0.6 && box.rect.contains($0.rect) })
        }
    }

    /// All that a drag holds whole, with what it fell just short of.
    private static func whole(in raw: CGRect, _ boxes: [ScreenBox]) -> CGRect {
        boxes.reduce(.null) { held, box in
            let part = box.rect.intersection(raw)
            guard part.width > 0, part.height > 0 else { return held }
            let over = Side.allCases.map { abs($0.of(box.rect) - $0.of(part)) }.max() ?? 0
            let most = part.width >= box.rect.width * mostOfALine && part.height >= box.rect.height * mostOfALine
            return over <= 1 || most && over <= fitReach ? held.union(box.rect) : held
        }
    }

    /// How much blank there is beside what is held before the next thing, or the edge of what
    /// both lie on. Nil when something is cut by that side, so no margin there would be clean.
    private static func room(_ edge: Side, beside held: CGRect, for raw: CGRect, moving: Bool,
                             _ boxes: [ScreenBox], _ limit: CGRect?) -> CGFloat? {
        let gap = (edge.of(raw) - edge.of(held)) * edge.outward
        var room = limit.map { max(0, (edge.of($0) - edge.of(held)) * edge.outward) } ?? .infinity
        let inner = held.insetBy(dx: -2, dy: -2)
        for box in boxes where !inner.contains(box.rect) {
            let end = (edge.of(box.rect) - edge.of(held)) * edge.outward
            if box.rect.insetBy(dx: -1, dy: -1).contains(held) {
                // Its border lies inside the drag, which took in some of what is round it.
                if gap > end + (moving ? 8 : 4) { return nil }
                room = min(room, max(0, end - 1))
            } else if edge.crossOverlaps(box.rect, held, within: -1) {
                let start = (edge.opposite.of(box.rect) - edge.of(held)) * edge.outward
                // A strip that starts right where the thing ends is the blank beside it, or the
                // next cell of a table. What lies in it is looked at by itself.
                if abs(start) <= 2, box.kind == .surface { continue }
                if start >= -4 { room = min(room, max(0, start - 1)) } else if end > 2 { return nil }
            }
        }
        return room
    }

    /// Mirror the press across an item only when it starts close to a corner
    /// and the drag runs towards it. Never stretch the selection to this hint.
    private static func suggestion(from anchor: CGPoint, to point: CGPoint, in boxes: [ScreenBox],
                                   limit: CGRect) -> CGRect? {
        let dx: CGFloat = point.x > anchor.x ? 1 : -1
        let dy: CGFloat = point.y > anchor.y ? 1 : -1
        guard abs(point.x - anchor.x) >= 4, abs(point.y - anchor.y) >= 4 else { return nil }
        var best: ScreenBox?
        var distance = CGFloat.infinity
        for box in boxes {
            let r = box.rect
            guard r.width >= 48, r.height >= 24 else { continue }
            let x = dx * (r.midX - anchor.x) - r.width / 2
            let y = dy * (r.midY - anchor.y) - r.height / 2
            guard (4...32).contains(x), (4...32).contains(y), x + y < distance,
                  limit.contains(r.insetBy(dx: -x, dy: -y)) else { continue }
            best = box
            distance = x + y
        }
        guard let best else { return nil }
        var target = best.rect
        // Grow past a picture to include the caption as a unit, never the next thumbnail.
        if best.kind == .picture, dy > 0 {
            let caption = boxes.filter {
                let r = $0.rect
                return r.minY >= target.maxY && r.maxY <= target.maxY + min(120, target.height / 2)
                    && r.minX >= target.minX && r.maxX <= target.maxX
                    && ($0.isDetail || ($0.kind == .picture && r.width <= 48))
            }.sorted { $0.rect.minY < $1.rect.minY }
            let mirroredBottom = 2 * target.midY - anchor.y
            if point.y >= target.maxY || caption.first.map({ $0.rect.minY < mirroredBottom }) == true {
                for box in caption {
                    if box.rect.minY - target.maxY > 18 { break }
                    target = target.union(box.rect)
                }
            }
        }
        let corner = CGPoint(x: 2 * target.midX - anchor.x, y: 2 * target.midY - anchor.y)
        guard (point.x - corner.x) * dx <= 18, (point.y - corner.y) * dy <= 18,
              limit.contains(CGRect(from: anchor, to: corner)) else { return nil }
        return target
    }

    private enum Side: Int, CaseIterable {
        case left, right, top, bottom

        var opposite: Side {
            switch self {
            case .left: .right
            case .right: .left
            case .top: .bottom
            case .bottom: .top
            }
        }

        var isVertical: Bool { self == .left || self == .right }
        /// The way that makes the area larger.
        var outward: CGFloat { self == .left || self == .top ? -1 : 1 }

        func of(_ rect: CGRect) -> CGFloat {
            switch self {
            case .left: rect.minX
            case .right: rect.maxX
            case .top: rect.minY
            case .bottom: rect.maxY
            }
        }

        /// A box's start and end along the way this side moves.
        func near(_ box: CGRect) -> CGFloat { isVertical ? box.minX : box.minY }
        func far(_ box: CGRect) -> CGFloat { isVertical ? box.maxX : box.maxY }

        func crossOverlaps(_ box: CGRect, _ area: CGRect, within reach: CGFloat) -> Bool {
            isVertical
                ? box.maxY >= area.minY - reach && box.minY <= area.maxY + reach
                : box.maxX >= area.minX - reach && box.minX <= area.maxX + reach
        }
    }

    /// The tallest line of ordinary text. Anything taller is a heading or a block of lines.
    private static let smallText: CGFloat = 28

    /// Something so small that half of it is no use: a word or a button across, a line down.
    private static func isSmall(_ box: ScreenBox, for edge: Side) -> Bool {
        box.rect.height <= (box.isDetail ? 72 : 64) && (!edge.isVertical || box.rect.width <= max(160, box.rect.height * 7))
    }

    /// How many words, lines or buttons a side at `at` would run through.
    private static func cutCount(_ at: CGFloat, _ edge: Side, across area: CGRect, _ boxes: [ScreenBox]) -> Int {
        boxes.count {
            isSmall($0, for: edge) && edge.crossOverlaps($0.rect, area, within: -3)
                && at > edge.near($0.rect) + 1 && at < edge.far($0.rect) - 1
        }
    }

    /// With this much of the longest line already held, the rest of it was meant too.
    private static let mostOfALine = 0.6

    /// The nearest place outward that runs through the least writing. Where lines leave no
    /// such place near, a side most of the way along them goes to their end.
    private static func clear(_ wanted: CGFloat, crossing count: Int, _ edge: Side, across area: CGRect, _ boxes: [ScreenBox]) -> CGFloat {
        var best = (at: wanted, cuts: count)
        let ends = boxes.lazy
            .filter { isSmall($0, for: edge) && edge.crossOverlaps($0.rect, area, within: -3) }
            .map { (edge.outward > 0 ? edge.far($0.rect) : edge.near($0.rect)) + air * edge.outward }
            .filter { ($0 - wanted) * edge.outward > 0 && abs($0 - wanted) <= 60 }
            .sorted { abs($0 - wanted) < abs($1 - wanted) }
        // Aligned lines have the same end. Count cuts there only once.
        var previous: CGFloat?
        for end in ends where best.cuts > 0 && end != previous {
            previous = end
            let cuts = cutCount(end, edge, across: area, boxes)
            if cuts < best.cuts { best = (end, cuts) }
        }
        // Only along a line: down a page there is always a next line to take.
        guard best.cuts > 0, edge.isVertical else { return best.at }
        let crossed = boxes.filter {
            $0.isDetail && $0.rect.height <= 28 && edge.crossOverlaps($0.rect, area, within: -3)
                && wanted > $0.rect.minX && wanted < $0.rect.maxX
        }
        guard let line = crossed.max(by: { (edge.of($0.rect) - edge.of($1.rect)) * edge.outward < 0 })?.rect else { return best.at }
        let end = edge.of(line) + air * edge.outward
        let start = edge == .left ? min(area.maxX, line.maxX) : max(area.minX, line.minX)
        return (wanted - start) / (end - start) >= mostOfALine ? end : best.at
    }
}

extension CGRect {
    /// The box with these two points as opposite corners.
    public init(from start: CGPoint, to end: CGPoint) {
        self.init(x: min(start.x, end.x), y: min(start.y, end.y), width: abs(end.x - start.x), height: abs(end.y - start.y))
    }
}
