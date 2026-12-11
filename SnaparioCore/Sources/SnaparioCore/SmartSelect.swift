import CoreGraphics

/// Reads what a person means from where the pointer is: which of the things seen on screen
/// they are pointing at, and where the edge they are dragging was meant to go.
public enum SmartSelect {
    // MARK: Pointing

    /// The boxes under a point, innermost first, each noticeably larger than the one before.
    /// With a window under the pointer, nothing reaching outside it counts, and the window
    /// itself is the last level.
    public static func levels(at point: CGPoint, in boxes: [ScreenBox], window: CGRect?) -> [ScreenBox] {
        let room = window?.insetBy(dx: -3, dy: -3) ?? .infinite
        let under = boxes
            .filter { $0.rect.contains(point) && room.contains($0.rect) }
            .sorted { area($0.rect) < area($1.rect) }
        var levels: [ScreenBox] = under.reduce(into: []) { levels, box in
            if let last = levels.last, area(box.rect) < area(last.rect) * 1.25 { return }
            levels.append(box)
        }
        guard let window else { return levels }
        // What is all but the window is the window.
        levels.removeAll { area($0.rect) > area(window) * 0.92 }
        return levels + [ScreenBox(window, .surface)]
    }

    /// The part of the picture a level takes: a surface exactly, and detail with a little air
    /// round it, kept inside what holds it.
    public static func cut(_ index: Int, of levels: [ScreenBox]) -> CGRect {
        let box = levels[index]
        guard box.kind == .content else { return box.rect }
        let air = box.rect.insetBy(dx: -6, dy: -6)
        let holder = levels.dropFirst(index + 1).first { $0.kind == .surface && $0.rect.contains(box.rect) }
        return holder.map { air.intersection($0.rect) } ?? air
    }

    /// The level a person most likely means: the button rather than its label, the paragraph
    /// rather than one of its lines.
    public static func likely(_ levels: [ScreenBox]) -> Int {
        var index = 0
        while index + 1 < levels.count, levels[index].kind == .content {
            let now = levels[index].rect
            // A label or an icon stands for the control around it.
            let control = (index + 1..<levels.count).last { above in
                let rect = levels[above].rect
                return rect.height <= 64 && area(rect) <= area(now) * 9 && rect.insetBy(dx: 3, dy: 3).contains(now)
            }
            let next = levels[index + 1]
            if let control {
                index = control
            } else if next.kind == .content, area(next.rect) <= area(now) * 2.8 {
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

    /// Where a dragged corner was meant to be. Each side catches on the edge of a thing near
    /// it, and failing that on the spot that leaves the same space around what the drag holds
    /// as the anchored side does. `anchor` is the corner already set, if one is.
    public static func snap(
        _ point: CGPoint, from anchor: CGPoint?, to boxes: [ScreenBox], tolerance: CGFloat = 6
    ) -> (point: CGPoint, guides: [Guide]) {
        let start = anchor ?? point
        let x = catching(point, from: start, to: boxes, tolerance: tolerance, vertical: true)
            ?? anchor.flatMap { even(point, from: $0, around: boxes, tolerance: tolerance, vertical: true) }
        let y = catching(point, from: start, to: boxes, tolerance: tolerance, vertical: false)
            ?? anchor.flatMap { even(point, from: $0, around: boxes, tolerance: tolerance, vertical: false) }
        let snapped = CGPoint(x: x ?? point.x, y: y ?? point.y)
        var guides: [Guide] = []
        if let x { guides.append(Guide(vertical: true, at: x, from: min(start.y, snapped.y), to: max(start.y, snapped.y))) }
        if let y { guides.append(Guide(vertical: false, at: y, from: min(start.x, snapped.x), to: max(start.x, snapped.x))) }
        return (snapped, guides)
    }

    /// The nearest side of a thing beside the drag.
    private static func catching(
        _ point: CGPoint, from start: CGPoint, to boxes: [ScreenBox], tolerance: CGFloat, vertical: Bool
    ) -> CGFloat? {
        let across = vertical ? (min(start.y, point.y), max(start.y, point.y)) : (min(start.x, point.x), max(start.x, point.x))
        let wanted = vertical ? point.x : point.y
        var best: CGFloat?
        for box in boxes {
            let (low, high) = vertical ? (box.rect.minY, box.rect.maxY) : (box.rect.minX, box.rect.maxX)
            guard high >= across.0 - 24, low <= across.1 + 24 else { continue }
            for edge in vertical ? [box.rect.minX, box.rect.maxX] : [box.rect.minY, box.rect.maxY]
            where abs(edge - wanted) <= min(tolerance, best.map { abs($0 - wanted) } ?? tolerance) {
                best = edge
            }
        }
        return best
    }

    private static func even(
        _ point: CGPoint, from anchor: CGPoint, around boxes: [ScreenBox], tolerance: CGFloat, vertical: Bool
    ) -> CGFloat? {
        let drag = CGRect(from: anchor, to: point).insetBy(dx: -tolerance, dy: -tolerance)
        let held = boxes.reduce(CGRect.null) { drag.contains($1.rect) ? $0.union($1.rect) : $0 }
        guard !held.isNull else { return nil }
        let forward = vertical ? point.x > anchor.x : point.y > anchor.y
        let (near, far) = vertical
            ? (forward ? (held.minX, held.maxX) : (held.maxX, held.minX))
            : (forward ? (held.minY, held.maxY) : (held.maxY, held.minY))
        let from = vertical ? anchor.x : anchor.y
        let margin = forward ? near - from : from - near
        // No room on the anchored side is nothing to match.
        guard margin >= 4 else { return nil }
        let target = forward ? far + margin : far - margin
        return abs(target - (vertical ? point.x : point.y)) <= tolerance ? target : nil
    }
}

extension CGRect {
    /// The box with these two points as opposite corners.
    public init(from start: CGPoint, to end: CGPoint) {
        self.init(x: min(start.x, end.x), y: min(start.y, end.y), width: abs(end.x - start.x), height: abs(end.y - start.y))
    }
}
