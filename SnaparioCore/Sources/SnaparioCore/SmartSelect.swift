import CoreGraphics

/// Reads what a person means from where the pointer is: which of the things seen on screen
/// they are pointing at, and where the edge they are dragging was meant to go.
public enum SmartSelect {
    /// Sample the snapped corner, even when it is a few points from the pointer.
    /// Offset in points leaves missing pixels blank at the edge of the screen.
    public static func loupe(_ area: CGRect, pointer: CGPoint, screen: CGSize, pixels: CGSize,
                             radius: CGFloat) -> (crop: CGRect, offset: CGPoint)? {
        guard screen.width > 0, screen.height > 0, pixels.width > 0, pixels.height > 0 else { return nil }
        let sx = pixels.width / screen.width, sy = pixels.height / screen.height
        let x = pointer.x < area.midX ? area.minX : area.maxX
        let y = pointer.y < area.midY ? area.minY : area.maxY
        let sample = CGRect(x: (x - radius) * sx, y: (y - radius) * sy,
                            width: 2 * radius * sx, height: 2 * radius * sy).integral
        let crop = sample.intersection(CGRect(origin: .zero, size: pixels))
        guard !crop.isEmpty else { return nil }
        return (crop, CGPoint(x: radius + crop.minX / sx - x, y: radius + crop.minY / sy - y))
    }

    // MARK: Pointing

    /// Limit how far any edge travels, including when a window resolves to a small control.
    public static func canGlide(from a: CGRect, to b: CGRect) -> Bool {
        let reach: CGFloat = 140
        return max(abs(a.minX - b.minX), abs(a.maxX - b.maxX),
                   abs(a.minY - b.minY), abs(a.maxY - b.maxY)) <= reach
    }

    /// The boxes under a point, innermost first, each noticeably larger than the one before.
    /// With a window under the pointer, nothing reaching outside it counts, and the window
    /// itself is the last level.
    public static func levels(at point: CGPoint, in boxes: [ScreenBox], window: CGRect?) -> [ScreenBox] {
        let room = window?.insetBy(dx: -3, dy: -3) ?? .infinite
        let under = boxes
            .filter { $0.contains(point) && room.contains($0.rect) }
            .sorted { area($0.rect) < area($1.rect) }
        // Whitespace sometimes joins a link to part of the preceding word. Keep
        // smaller words only when they fit inside the stronger visual boundary.
        let label = under.first { $0.kind == .label }?.rect
        var levels: [ScreenBox] = under.reduce(into: []) { levels, box in
            if box.kind == .content, let label {
                if area(box.rect) < area(label) * 1.25,
                   area(box.rect) * 1.25 > area(label) || !label.insetBy(dx: -3, dy: -3).contains(box.rect) { return }
            }
            // Keep the frame of a tall banner when texture spans its height.
            if box.kind == .content, box.rect.height > tallestBlock,
               under.contains(where: { $0.kind == .surface && $0.rect.contains(box.rect)
                   && $0.rect.height - box.rect.height <= 8 }) { return }
            // Underlines and the solid parts of a glyph can look like tiny controls.
            if box.kind == .surface, box.rect.height <= 24, (box.cornerRadius ?? 0) <= 5,
               under.contains(where: { $0.isDetail && $0.rect.width >= box.rect.width * 1.6
                   && abs($0.rect.midY - box.rect.midY) <= 3 && $0.rect.height <= box.rect.height + 5 }) { return }
            if let last = levels.last {
                guard area(box.rect) >= area(last.rect) * 1.25,
                      box.rect.insetBy(dx: -3, dy: -3).contains(last.rect) else { return }
            }
            levels.append(box)
        }
        guard let window else { return levels }
        // What is all but the window is the window.
        levels.removeAll { area($0.rect) > area(window) * 0.92 }
        return levels + [ScreenBox(window, .surface)]
    }

    /// Keep a deliberate scroll choice through a click or a second layout pass.
    /// Moving to another target or losing the chosen outline resets the choice.
    public struct Cursor {
        private var target: CGRect?
        private var chosen: CGRect?
        public private(set) var adjusted = false

        public init() {}

        public mutating func index(in levels: [ScreenBox], step: Int = 0, preferred: Int? = nil) -> Int? {
            guard !levels.isEmpty else {
                self = Cursor()
                return nil
            }
            let first = preferred.flatMap { levels.indices.contains($0) ? $0 : nil } ?? SmartSelect.likely(levels)
            let sameTarget = levels.first?.rect == target
            let current = adjusted && sameTarget ? levels.firstIndex { $0.rect == chosen } ?? first : first
            let index = min(max(current + step, 0), levels.count - 1)
            target = levels.first?.rect
            chosen = levels[index].rect
            adjusted = index != first
            return index
        }
    }

    /// The part of the picture a level takes: a surface exactly, and detail with a little air
    /// round it, kept inside what holds it.
    public static func cut(_ index: Int, of levels: [ScreenBox]) -> CGRect {
        let box = levels[index]
        guard box.isDetail else { return box.rect }
        // Preserve the clear space around a large isolated wordmark or icon.
        let rect = box.rect
        let padding: CGFloat
        if isIcon(rect) {
            padding = max(2, (20 - min(rect.width, rect.height)) / 2)
        } else if box.kind == .content, (36...54).contains(rect.height), rect.width <= rect.height * 4 {
            padding = 2
        } else if rect.height >= 55, rect.height <= 80, rect.width > rect.height * 4 {
            padding = min(16, rect.height / 4)
        } else if rect.height >= 55, rect.width > rect.height * 3, rect.width < 300 {
            padding = 10
        } else {
            padding = air
        }
        let aired = box.rect.insetBy(dx: -padding, dy: -padding)
        let holder = levels.dropFirst(index + 1).first { $0.kind == .surface && $0.rect.contains(box.rect) }
        return holder.map { aired.intersection($0.rect) } ?? aired
    }

    /// The room left round writing and pictures that have no edge of their own.
    private static let air: CGFloat = 6

    /// A block of writing taller than this is a whole page of it, not the part pointed at.
    private static let tallestBlock: CGFloat = 220
    /// Lines narrower than this, more than two or three together, are a list of things and
    /// not a paragraph.
    private static let narrowestProse: CGFloat = 200

    private static func isIcon(_ rect: CGRect) -> Bool {
        (13...20).contains(rect.width) && (15...20).contains(rect.height)
    }

    private static func isOneThing(_ block: CGRect, around part: CGRect) -> Bool {
        // A short centered line surrounded by other lines belongs to the paragraph.
        if part.width >= 160, part.height <= 20, block.height <= tallestBlock, block.height >= part.height * 3,
           abs(part.midX - block.midX) <= part.width / 2, abs(part.midY - block.midY) <= part.height { return true }
        // Once we have a column or a complete line, widening it to include
        // another column or a whole grid loses what the pointer singled out.
        if block.height > 32, block.width > part.width * 1.6, part.width >= 160 || block.height > part.height * 1.5 { return false }
        if block.width > part.width * 4, block.height > part.height * 1.6, block.width > 360 { return false }
        if part.height > 48, block.height > part.height * 1.5 { return false }
        if block.width > 500, block.width > part.width * 5, part.width >= 60, part.height >= 20 { return false }
        return block.height <= 48 || block.height <= tallestBlock && block.width >= narrowestProse
    }

    /// The level a person most likely means: the button rather than its label, the paragraph
    /// rather than a word or a line of it.
    public static func likely(_ levels: [ScreenBox]) -> Int {
        var index = 0
        // A picture in a frame of its own, such as one on a soft backdrop, is seen as the frame.
        if levels.count > 1, levels[0].kind == .picture, levels[1].kind == .surface {
            let photo = levels[0].rect, frame = levels[1].rect
            if area(frame) <= area(photo) * 2, abs(frame.midX - photo.midX) <= 4, abs(frame.midY - photo.midY) <= 4 {
                return 1
            }
        }
        while index + 1 < levels.count, levels[index].isDetail {
            let now = levels[index].rect
            // A label or an icon stands for the control around it.
            let control = (index + 1..<levels.count).first { above in
                let rect = levels[above].rect
                let inset: CGFloat = levels[above].cornerRadius == rect.height / 2 ? 1 : 3
                let row = levels.dropFirst(above + 1).first?.rect
                let split = row.map { abs($0.width - rect.width) <= 3 && $0.height >= rect.height * 1.5 && $0.height <= 78 } == true
                return levels[above].kind == .surface && rect.height <= 64
                    && (rect.height <= 44 || levels[above].cornerRadius != 0 || rect.width < rect.height * 1.4)
                    && (split || rect.width <= max(now.width * 3, rect.height * 4) && area(rect) <= max(area(now) * 9, 40 * 40))
                    && rect.insetBy(dx: inset, dy: inset).contains(now)
            }
            let next = levels[index + 1]
            if let control {
                index = control
            } else if isIcon(now), next.rect.width > now.width * 6 {
                break
            } else if levels[index].kind == .content,
                      next.kind == .label || next.kind == .content && isOneThing(next.rect, around: now) {
                index += 1
            } else {
                break
            }
        }
        return index
    }

    private static func area(_ rect: CGRect) -> CGFloat { rect.width * rect.height }

    // MARK: Dragging

    /// A line to show where an edge caught.
    public struct Guide: Equatable, Sendable {
        public var vertical: Bool
        /// Its x when vertical, or else its y.
        public var at: CGFloat
        public var from: CGFloat
        public var to: CGFloat
    }

    /// What the two corners of a drag were meant to span. A side catches on the edge of the
    /// window or of a thing near it, and never runs through a word or a line of text when a
    /// clean place is close by. The side being dragged also stops where it leaves the same
    /// space around what is held as the other side does.
    public static func crop(
        from anchor: CGPoint, to point: CGPoint, in boxes: [ScreenBox], window: CGRect?, tolerance: CGFloat = 6
    ) -> (rect: CGRect, guides: [Guide]) {
        let raw = CGRect(from: anchor, to: point)
        var guides: [Guide] = []
        func side(_ edge: Side, held: CGRect) -> CGFloat {
            let wanted = edge.of(raw)
            let cuts = { (at: CGFloat) in cutCount(at, edge, across: raw, boxes) }
            // The window first: a few points past it, or short of it, was meant for its edge.
            if let window, case let past = (wanted - edge.of(window)) * edge.outward, past >= -10, past <= 24 {
                return edge.of(window)
            }
            // A side that has run into writing takes it in, unless it barely grazed it.
            let inside = cuts(wanted) > 0
            var near: CGFloat?
            for box in boxes where edge.crossOverlaps(box.rect, raw, within: 24) {
                // A surface is caught on its edge; writing with room to breathe.
                let room = box.isDetail ? air : 0
                for found in [edge.near(box.rect) - room, edge.far(box.rect) + room] {
                    let moved = found - wanted
                    guard abs(moved) <= near.map({ abs($0 - wanted) }) ?? tolerance,
                          !inside || moved * edge.outward > 0 || abs(moved) <= 3,
                          cuts(found) == 0
                    else { continue }
                    near = found
                }
            }
            if let near { return near }
            let moving = edge.isVertical ? wanted == point.x : wanted == point.y
            if moving, let even = even(wanted, edge, of: raw, around: held), abs(even - wanted) <= tolerance, cuts(even) == 0 {
                return even
            }
            return clear(wanted, edge, across: raw, boxes)
        }
        let held = boxes.reduce(CGRect.null) {
            raw.insetBy(dx: -tolerance, dy: -tolerance).contains($1.rect) ? $0.union($1.rect) : $0
        }
        let ends = Side.allCases.map { side($0, held: held) }
        let rect = CGRect(x: ends[0], y: ends[2], width: ends[1] - ends[0], height: ends[3] - ends[2]).standardized
        for (edge, at) in zip(Side.allCases, ends) where at != edge.of(raw) {
            guides.append(edge.isVertical
                ? Guide(vertical: true, at: at, from: rect.minY, to: rect.maxY)
                : Guide(vertical: false, at: at, from: rect.minX, to: rect.maxX))
        }
        return (rect, guides)
    }

    private enum Side: CaseIterable {
        case left, right, top, bottom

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

    /// Writing small enough that half of it is no use: a word across, a line down.
    private static func isText(_ box: ScreenBox, for edge: Side) -> Bool {
        box.isDetail && box.rect.height <= 28 && (!edge.isVertical || box.rect.width <= 160)
    }

    /// How many words or lines a side at `at` would run through.
    private static func cutCount(_ at: CGFloat, _ edge: Side, across area: CGRect, _ boxes: [ScreenBox]) -> Int {
        boxes.count {
            isText($0, for: edge) && edge.crossOverlaps($0.rect, area, within: -3)
                && at > edge.near($0.rect) + 1 && at < edge.far($0.rect) - 1
        }
    }

    /// With this much of the longest line already held, the rest of it was meant too.
    private static let mostOfALine = 0.6

    /// The nearest place outward that runs through the least writing. Where lines leave no
    /// such place near, a side most of the way along them goes to their end.
    private static func clear(_ wanted: CGFloat, _ edge: Side, across area: CGRect, _ boxes: [ScreenBox]) -> CGFloat {
        var best = (at: wanted, cuts: cutCount(wanted, edge, across: area, boxes))
        guard best.cuts > 0 else { return wanted }
        let ends = boxes.lazy
            .filter { isText($0, for: edge) && edge.crossOverlaps($0.rect, area, within: -3) }
            .map { (edge.outward > 0 ? edge.far($0.rect) : edge.near($0.rect)) + air * edge.outward }
            .filter { ($0 - wanted) * edge.outward > 0 && abs($0 - wanted) <= 60 }
            .sorted { abs($0 - wanted) < abs($1 - wanted) }
        for end in ends where best.cuts > 0 {
            let cuts = cutCount(end, edge, across: area, boxes)
            if cuts < best.cuts { best = (end, cuts) }
        }
        // Only along a line: down a page there is always a next line to take.
        guard best.cuts > 0, edge.isVertical else { return best.at }
        let crossed = boxes.filter {
            $0.isDetail && $0.rect.height <= 28 && edge.crossOverlaps($0.rect, area, within: -3)
                && wanted > $0.rect.minX && wanted < $0.rect.maxX
        }
        guard let end = crossed.map({ (edge.outward > 0 ? $0.rect.maxX : $0.rect.minX) + air * edge.outward })
            .max(by: { ($0 - wanted) * edge.outward < ($1 - wanted) * edge.outward })
        else { return best.at }
        let start = edge == .left ? area.maxX : area.minX
        return (wanted - start) / (end - start) >= mostOfALine ? end : best.at
    }

    /// Where this side leaves the margin the opposite side has round what is held.
    private static func even(_ wanted: CGFloat, _ edge: Side, of area: CGRect, around held: CGRect) -> CGFloat? {
        guard !held.isNull else { return nil }
        let opposite: Side = switch edge {
        case .left: .right
        case .right: .left
        case .top: .bottom
        case .bottom: .top
        }
        let margin = (opposite.of(area) - opposite.of(held)) * opposite.outward
        // No room on the other side is nothing to match.
        return margin >= 4 ? edge.of(held) + margin * edge.outward : nil
    }
}

extension CGRect {
    /// The box with these two points as opposite corners.
    public init(from start: CGPoint, to end: CGPoint) {
        self.init(x: min(start.x, end.x), y: min(start.y, end.y), width: abs(end.x - start.x), height: abs(end.y - start.y))
    }
}
