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

    /// Point-based edges can land just inside the photo. Check the original
    /// pixels while the whole outline is still available, including half points.
    public static func card(near area: CGRect, in image: CGImage, screen: CGSize) -> (rect: CGRect, radius: CGFloat)? {
        guard min(screen.width, screen.height) > 0, min(area.width, area.height) >= 48 else { return nil }
        let scale = CGAffineTransform(scaleX: CGFloat(image.width) / screen.width, y: CGFloat(image.height) / screen.height)
        let sample = area.insetBy(dx: -4, dy: -4).applying(scale).integral
        guard CGRect(x: 0, y: 0, width: image.width, height: image.height).contains(sample),
              let crop = image.cropping(to: sample),
              let fit = CaptureFrame(.adaptive).roundedSubject(in: crop),
              fit.rect.minX > 0, fit.rect.minY > 0, fit.rect.maxX < sample.width, fit.rect.maxY < sample.height else { return nil }
        let rect = fit.rect.offsetBy(dx: sample.minX, dy: sample.minY).applying(scale.inverted())
        guard rect.isClose(to: area, within: 3) else { return nil }
        return (rect, fit.radius / scale.a)
    }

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
        let here = boxes
            .filter { $0.contains(point) && room.contains($0.rect) }
            .sorted { area($0.rect) < area($1.rect) }
        // Words in neighbouring pills can run together across a narrow gap. The pill round its
        // own word is what is seen.
        let pills = here.filter { pill in
            pill.kind == .surface && (18...64).contains(pill.rect.height) && here.contains {
                $0.isDetail && pill.rect.insetBy(dx: 2, dy: 2).contains($0.rect) && $0.rect.width * 4 >= pill.rect.width
            }
        }
        let under = here.filter { box in
            !box.isDetail || !pills.contains { pill in
                box.rect.height <= pill.rect.height && (box.rect.minX < pill.rect.minX - 3 || box.rect.maxX > pill.rect.maxX + 3)
            }
        }
        let groups = under.filter { $0.kind == .group }
        // Whitespace sometimes joins a link to part of the preceding word. Keep
        // smaller words only when they fit inside the stronger visual boundary.
        let label = under.first { $0.kind == .label }?.rect
        var levels: [ScreenBox] = under.reduce(into: []) { levels, box in
            if box.kind == .group { return }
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
            // So can two letters of a tightly set heading that touch. A control has a label.
            if box.kind == .surface, box.rect.height <= 48, box.rect.width <= box.rect.height * 3,
               under.contains(where: { $0.isDetail && $0.rect.width >= box.rect.width * 2 && $0.rect.height <= box.rect.height * 1.7
                   && $0.rect.insetBy(dx: -2, dy: -2).contains(box.rect) }),
               !boxes.contains(where: { $0.isDetail && box.rect.contains($0.rect) }) { return }
            if let last = levels.last {
                guard area(box.rect) >= area(last.rect) * 1.25,
                      box.rect.insetBy(dx: -3, dy: -3).contains(last.rect) else { return }
            }
            levels.append(box)
        }
        // Groups fill the steps between what has an edge or words of its own.
        for group in groups {
            let next = levels.firstIndex { area($0.rect) > area(group.rect) } ?? levels.count
            if next > 0, !isStep(from: levels[next - 1].rect, to: group.rect)
                || !group.rect.insetBy(dx: -3, dy: -3).contains(levels[next - 1].rect) { continue }
            if next < levels.count, area(levels[next].rect) < area(group.rect) * 1.25
                || !levels[next].rect.insetBy(dx: -3, dy: -3).contains(group.rect) { continue }
            // Some of the words of one line are not a group.
            if next < levels.count, levels[next].isDetail, levels[next].rect.height <= group.rect.height * 1.5 { continue }
            // All there is in a card is the card, so it is not a step of its own.
            if next < levels.count, levels[next].kind == .surface, area(levels[next].rect) <= area(group.rect) * 2.5 {
                let card = levels[next].rect.insetBy(dx: 2, dy: 2), all = group.rect.insetBy(dx: -3, dy: -3)
                if !boxes.contains(where: { $0.kind != .group && card.contains($0.rect) && !all.contains($0.rect) }) { continue }
            }
            levels.insert(group, at: next)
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
        guard box.isDetail || box.kind == .group else { return box.rect }
        // Preserve the clear space around a large isolated wordmark or icon.
        let rect = box.rect
        let padding: CGFloat
        if box.kind == .group {
            padding = air
        } else if isIcon(rect) {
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
        // One line is taller than a word of it with no tall letters, such as "one".
        if block.width > part.width * 4, block.height > max(part.height * 1.6, 22), block.width > 360 { return false }
        if part.height > 48, block.height > part.height * 1.5 { return false }
        if block.width > 500, block.width > part.width * 5, part.width >= 60, part.height >= 20 { return false }
        return block.height <= 48 || block.height <= tallestBlock && block.width >= narrowestProse
    }

    /// Whether a group is seen to be more than what is in it. One line under a photo adds
    /// little to its size and is still a caption.
    private static func isStep(from inner: CGRect, to outer: CGRect) -> Bool {
        area(outer) >= area(inner) * 1.25
            || outer.height - inner.height >= max(16, inner.height * 0.1)
            || outer.width - inner.width >= max(16, inner.width * 0.1)
    }

    /// The level a person most likely means: the button rather than its label, the paragraph
    /// rather than a word or a line of it.
    public static func likely(_ levels: [ScreenBox]) -> Int {
        var index = 0
        // In the blank between things, a card near that size is meant before its contents.
        if levels.first?.kind == .group, let holder = levels.dropLast().firstIndex(where: { $0.kind == .surface }),
           area(levels[holder].rect) <= area(levels[0].rect) * 4 { return holder }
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
                let row = levels.dropFirst(above + 1).first { $0.kind != .group }?.rect
                let split = row.map { abs($0.width - rect.width) <= 3 && $0.height >= rect.height * 1.5 && $0.height <= 78 } == true
                return levels[above].kind == .surface && rect.height <= 64
                    && (levels[above].cornerRadius != 0 || rect.width < rect.height * 1.4 || rect.height <= 44 && rect.width <= 480)
                    && (split || rect.width <= max(now.width * 3, rect.height * 4) && area(rect) <= max(area(now) * 9, 40 * 40))
                    && rect.insetBy(dx: inset, dy: inset).contains(now)
            }
            guard let above = levels.indices.dropFirst(index + 1).first(where: { levels[$0].kind != .group }) else { break }
            let next = levels[above]
            if let control {
                index = control
            } else if isIcon(now), next.rect.width > now.width * 6 {
                break
            } else if levels[index].kind == .content,
                      next.kind == .label || next.kind == .content && isOneThing(next.rect, around: now) {
                index = above
            } else {
                break
            }
        }
        return index
    }

    private static func area(_ rect: CGRect) -> CGFloat { rect.width * rect.height }

    /// What `area` holds, each thing once: its lines of writing, buttons and pictures, from the
    /// area's top left. Panels and whole paragraphs are only what those lie on.
    public static func things(in area: CGRect, of boxes: [ScreenBox]) -> [CGRect] {
        let limit = area.width * area.height / 2
        func isBlank(_ rect: CGRect) -> Bool { !boxes.contains { $0.isDetail && rect.contains($0.rect) } }
        func inPicture(_ rect: CGRect) -> Bool { boxes.contains { $0.kind == .picture && $0.rect != rect && $0.rect.contains(rect) } }
        let found = pieces(of: boxes).filter {
            area.insetBy(dx: -2, dy: -2).contains($0.rect) && $0.rect.width * $0.rect.height < limit
                && ($0.kind == .picture || $0.rect.height <= 72)
                // Detail in a photo is the photo. Only a button on it is more.
                && ($0.kind == .surface ? !isBlank($0.rect) : !inPicture($0.rect))
        }.map(\.rect).sorted { $0.width * $0.height > $1.width * $1.height }
        var kept: [CGRect] = []
        for rect in found where kept.count < 80 {
            let known = kept.contains {
                let shared = $0.intersection(rect)
                return shared.width * shared.height > rect.width * rect.height / 2
            }
            if !known { kept.append(rect) }
        }
        return kept.map { $0.offsetBy(dx: -area.minX, dy: -area.minY) }
    }

    // MARK: Dragging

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

    /// What the two corners of a drag were meant to span. Where it holds whole things, they get
    /// the same room on every side, by how far from them the button went down. Otherwise each
    /// side catches on the edge of the window or of a thing near it, and never runs through a
    /// word or a line of text when a clean place is close by.
    public static func crop(
        from anchor: CGPoint, to point: CGPoint, in boxes: [ScreenBox], window: CGRect?, bounds: CGRect? = nil
    ) -> Crop {
        let raw = CGRect(from: anchor, to: point)
        let boxes = pieces(of: boxes)
        func side(_ edge: Side) -> CGFloat {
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
                          cuts(found) == 0,
                          // An edge in line with writing would touch its letters.
                          !boxes.contains(where: { $0.isDetail && abs(edge.of($0.rect) - found) < 3 && edge.crossOverlaps($0.rect, raw, within: -3) })
                    else { continue }
                    near = found
                }
            }
            if let near { return near }
            return clear(wanted, edge, across: raw, boxes)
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

    /// Everything with an edge and each line of writing. A block of lines is left out, since a
    /// side may run between its lines.
    private static func pieces(of boxes: [ScreenBox]) -> [ScreenBox] {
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
    private static func clear(_ wanted: CGFloat, _ edge: Side, across area: CGRect, _ boxes: [ScreenBox]) -> CGFloat {
        var best = (at: wanted, cuts: cutCount(wanted, edge, across: area, boxes))
        guard best.cuts > 0 else { return wanted }
        let ends = boxes.lazy
            .filter { isSmall($0, for: edge) && edge.crossOverlaps($0.rect, area, within: -3) }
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
