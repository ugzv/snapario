import CoreGraphics

/// Reads what a person means from where the pointer is: which of the things seen on screen
/// they are pointing at. `SmartSelect+Drag.swift` reads where a drag was meant to go.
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

    /// Point-based edges can land just inside the photo. Check the original
    /// pixels while the whole outline is still available, including half points.
    public static func card(near area: CGRect, in image: CGImage, screen: CGSize) -> (rect: CGRect, radius: CGFloat)? {
        guard min(screen.width, screen.height) > 0, min(area.width, area.height) >= 48 else { return nil }
        let scale = CGAffineTransform(scaleX: CGFloat(image.width) / screen.width, y: CGFloat(image.height) / screen.height)
        let sample = area.insetBy(dx: -4, dy: -4).applying(scale).integral
        guard CGRect(x: 0, y: 0, width: image.width, height: image.height).contains(sample),
              let crop = image.cropping(to: sample),
              let fit = Card.find(in: crop)?.first,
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
        // Photos in a row can look like one long strip of detail. The photo is what is seen.
        let photo = here.first { $0.kind == .picture && min($0.rect.width, $0.rect.height) >= 60 }?.rect.insetBy(dx: -8, dy: -8)
        let under = here.filter { box in
            !box.isDetail || (box.isWriting == true || photo?.contains(box.rect) != false) && !pills.contains { pill in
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
            if box.room != nil {
                // What was read as one thing stands, not a part or a near copy of it.
                while let last = levels.last, last.isDetail, area(box.rect) < area(last.rect) * 1.25
                    || !box.rect.insetBy(dx: -3, dy: -3).contains(last.rect) { levels.removeLast() }
            } else if let last = levels.last {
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
        if let room = box.room {
            padding = room
        } else if box.kind == .group {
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
    static let air: CGFloat = 6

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

    /// The least a page can be followed by, each way.
    public static let leastFollowed: CGFloat = 160

    /// The part of the window a long picture follows when it starts from a level: from its top to
    /// the window's bottom, or the end of the page would never come into it. A heading is as wide
    /// as the text it stands over. What is too small gives way to the next level.
    public static func column(from index: Int, of levels: [ScreenBox], in boxes: [ScreenBox]) -> (level: Int, rect: CGRect) {
        let last = levels.count - 1, window = levels[last].rect
        for level in index..<max(index, last) {
            let start = cut(level, of: levels)
            // Only text of the same column: other columns can be a row further down.
            let text = boxes.filter {
                guard let room = $0.room, $0.rect.minY >= start.maxY - room - 3, window.contains($0.rect) else { return false }
                guard $0.rect.minX < start.minX - 3 || $0.rect.maxX > start.maxX + 3 else { return false }
                return abs($0.rect.minX - start.minX) <= 48 || abs($0.rect.midX - start.midX) <= 8
            }
            let wide = text.reduce(start) { $0.union($1.rect.insetBy(dx: -air, dy: 0)) }
            let rect = CGRect(x: wide.minX, y: start.minY, width: wide.width, height: window.maxY - start.minY).intersection(window)
            if min(rect.width, rect.height) >= leastFollowed { return (level, rect) }
        }
        return (last, window)
    }

    /// The part of the window a long picture follows when `area` was drawn: never less than can be
    /// followed, and `toEnd` down to the window's bottom, or the end of the page would never come into it.
    public static func followed(_ area: CGRect, in window: CGRect, toEnd: Bool) -> CGRect {
        var rect = area
        if toEnd { rect.size.height = max(rect.maxY, window.maxY) - rect.minY }
        let short = CGSize(width: max(0, leastFollowed - rect.width), height: max(0, leastFollowed - rect.height))
        rect = rect.insetBy(dx: -short.width / 2, dy: -short.height / 2)
        // Room the window does not have on one side is taken on the other.
        if short.width > 0 { rect.origin.x = max(window.minX, min(rect.minX, window.maxX - rect.width)) }
        if short.height > 0 { rect.origin.y = max(window.minY, min(rect.minY, window.maxY - rect.height)) }
        return rect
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
        // The blank of a strip of a card, such as its foot, is the card's: they share three sides.
        if levels[0].kind == .surface {
            var strip = 0
            for next in levels.indices.dropFirst().dropLast() where levels[next].kind == .surface {
                let a = levels[strip].rect, b = levels[next].rect
                let shared = [a.minX - b.minX, a.maxX - b.maxX, a.minY - b.minY, a.maxY - b.maxY].count { abs($0) <= 3 }
                guard shared >= 3, min(b.width, b.height) >= 140, area(b) <= area(levels[levels.count - 1].rect) * 0.3 else { break }
                strip = next
            }
            if strip > 0 { return strip }
        }
        if let read = levels.firstIndex(where: { $0.room != nil }), levels[..<read].allSatisfy(\.isDetail) { index = read }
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
                    && rect.insetBy(dx: inset, dy: min(inset, 2)).contains(now)
            }
            guard let above = levels.indices.dropFirst(index + 1).first(where: { levels[$0].kind != .group }) else { break }
            let next = levels[above]
            if let control {
                index = control
            } else if levels[index].room != nil {
                break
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
}
