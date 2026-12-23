import CoreGraphics
import Foundation

/// Whether the marks on a picture carry numbers. A number links a mark to what is said about it
/// elsewhere ("1 is misaligned, 2 is fine"), so with a single mark it says nothing.
public enum Numbering: String, Codable, CaseIterable, Sendable {
    /// Numbers only once there are several marks.
    case auto, always, never

    /// `mode` is a picture's own choice, nil for none.
    public static func shows(_ mode: Numbering?, markers: Int) -> Bool {
        switch mode ?? .auto {
        case .always: markers > 0
        case .never: false
        case .auto: markers > 1
        }
    }
}

/// A numbered spot or box on a picture, with a note about it.
public struct Marker: Identifiable, Codable, Hashable, Sendable {
    public var id: UUID
    /// Where it is in shares of the picture. For a box, its top left corner.
    public var x: Double
    public var y: Double
    /// A box's size in the same shares. Nil for a spot.
    public var width: Double?
    public var height: Double?
    /// Corner radius as a fraction of the box's shorter side. Older marks
    /// and freehand boxes use the renderer's default.
    private var cornerFraction: Double?
    public enum Style: String, Codable, CaseIterable, Sendable {
        case arrow, outline, highlight

        /// The next one round, or the one before.
        public func next(back: Bool = false) -> Style {
            let all = Self.allCases
            return all[(all.firstIndex(of: self)! + (back ? all.count - 1 : 1)) % all.count]
        }
    }
    /// Absent on old files and plain numbered points.
    public var style: Style?
    /// For a directed arrow, x and y are the tip. Older arrows still point at a box.
    public var arrowTail: CGPoint?
    /// What it points at.
    public var tip: CGPoint { CGPoint(x: x, y: y) }
    /// The number sits at the tail so the tip leaves its target visible.
    public var anchor: CGPoint { arrowTail ?? tip }
    /// The box it draws, in shares of the picture. Nil for a spot or an arrow with a tail.
    public var box: CGRect? {
        guard let width, let height else { return nil }
        return CGRect(x: x, y: y, width: width, height: height)
    }
    public var note: String
    /// The side the note was typed on or dragged to. Nil lets Snapario pick the side that
    /// covers the least.
    public var side: Side?

    public enum Side: String, Codable, CaseIterable, Sendable {
        case right, left, below, above
    }

    /// A mark made while capturing: a box around something, or a spot when `mark` has no
    /// size. Both rects count from the same top left.
    public init(_ mark: CGRect, on picture: CGRect, cornerRadius: CGFloat? = nil) {
        let box = mark.offsetBy(dx: -picture.minX, dy: -picture.minY).shares(of: picture.size)
        self.init(x: box.minX, y: box.minY)
        guard mark.width > 0, mark.height > 0 else { return }
        (width, height) = (box.width, box.height)
        cornerFraction = cornerRadius.map { min(0.5, max(0, $0 / min(mark.width, mark.height))) }
    }

    public func cornerRadius(in box: CGSize) -> CGFloat? {
        cornerFraction.map { min(0.5, max(0, $0)) * min(box.width, box.height) }
    }

    public init(id: UUID = UUID(), x: Double, y: Double, note: String = "") {
        self.id = id
        self.x = x
        self.y = y
        self.note = note
    }
}

public extension Marker {
    /// Project a point or the visible part of a box onto a crop in unit coordinates.
    func cropped(to crop: CGRect) -> Marker? {
        guard !crop.isEmpty else { return nil }
        var result = self
        if let box {
            let clipped = crop.intersection(box)
            guard !clipped.isEmpty else { return nil }
            result.x = (clipped.minX - crop.minX) / crop.width
            result.y = (clipped.minY - crop.minY) / crop.height
            result.width = clipped.width / crop.width
            result.height = clipped.height / crop.height
        } else {
            guard crop.contains(tip) else { return nil }
            if let arrowTail {
                // Shorten the shaft at the crop boundary without turning the arrow.
                let tail = Self.clippedTail(from: tip, to: arrowTail, in: crop)
                result.arrowTail = CGPoint(x: (tail.x - crop.minX) / crop.width,
                                           y: (tail.y - crop.minY) / crop.height)
            }
            result.x = (x - crop.minX) / crop.width
            result.y = (y - crop.minY) / crop.height
        }
        return result
    }
}

public extension Marker {
    /// The arrow or box a click is meant for, so a note can be written about it instead of
    /// dropping a second mark beside it. `size` is the picture on screen and `reach` how far
    /// off a line still counts. An arrow answers along its length, an outline only on its
    /// edge (the thing inside it can still get a note of its own) and a highlight anywhere in
    /// it. Where several answer, an arrow wins, then the smaller box.
    static func hit(at point: CGPoint, in size: CGSize, among markers: [Marker], reach: CGFloat) -> Marker? {
        var best: (marker: Marker, score: CGFloat)?
        for marker in markers {
            let score: CGFloat
            if let tail = marker.arrowTail {
                let distance = distance(from: point, toSegment: marker.tip.scaled(to: size), tail.scaled(to: size))
                guard distance <= reach else { continue }
                score = distance
            } else if let box = marker.box?.scaled(to: size) {
                guard box.insetBy(dx: -reach, dy: -reach).contains(point) else { continue }
                // A box too small to have an inside is all edge: `insetBy` gives it a null rect.
                if marker.style != .highlight, box.insetBy(dx: reach, dy: reach).contains(point) { continue }
                score = reach + box.width * box.height / max(size.width * size.height, 1)
            } else {
                continue
            }
            if score < (best?.score ?? .infinity) { best = (marker, score) }
        }
        return best?.marker
    }

    private static func distance(from point: CGPoint, toSegment a: CGPoint, _ b: CGPoint) -> CGFloat {
        let dx = b.x - a.x, dy = b.y - a.y
        let length = dx * dx + dy * dy
        guard length > 0 else { return hypot(point.x - a.x, point.y - a.y) }
        let along = min(max(((point.x - a.x) * dx + (point.y - a.y) * dy) / length, 0), 1)
        return hypot(point.x - (a.x + along * dx), point.y - (a.y + along * dy))
    }

    /// What a click at this point means, or nil for a bare spot. A large background is not a
    /// target. With `finest`, the smallest thing there, such as one line rather than its card.
    static func target(at point: CGPoint, in boxes: [ScreenBox], picture: CGRect, finest: Bool = false) -> ScreenBox? {
        let levels = SmartSelect.levels(at: point, in: boxes, window: nil)
        guard !levels.isEmpty else { return nil }
        let index = finest ? 0 : SmartSelect.likely(levels)
        var target = levels[index]
        target.rect = SmartSelect.cut(index, of: levels).intersection(picture)
        guard !target.rect.isEmpty, target.rect.width * target.rect.height < picture.width * picture.height * 0.35 else { return nil }
        return target
    }

    /// The box already drawn round this, so a second click on a thing is about the first mark.
    static func around(_ rect: CGRect, in size: CGSize, among markers: [Marker]) -> Marker? {
        markers.last { marker in
            guard let box = marker.box?.scaled(to: size) else { return false }
            return box.insetBy(dx: -3, dy: -3).contains(rect) && rect.insetBy(dx: -3, dy: -3).contains(box)
        }
    }

    /// Match the toolbar icon unless the tail would fall outside the picture, or the note at its
    /// end, about `note` wide, has more room on the other side.
    static func pointing(to end: CGPoint, from start: CGPoint? = nil, in size: CGSize, note: CGFloat = 0) -> Marker {
        let tip = CGPoint(x: min(max(0, end.x), size.width), y: min(max(0, end.y), size.height))
        let length = min(size.width, size.height) * 0.13
        let tail: CGPoint
        if let start, start != tip {
            // Extend a short drag along its own line so the number clears the tip.
            tail = clippedTail(from: tip, to: start, in: CGRect(origin: .zero, size: size), minimum: length)
        } else {
            let clearance = length * 1.4, right = size.width - tip.x
            let cramped = tip.x < length + note && right > tip.x && right >= clearance
            tail = CGPoint(x: tip.x + (tip.x < clearance || cramped ? length : -length),
                           y: tip.y + (size.height - tip.y < clearance ? -length : length))
        }
        let target = tip.shares(of: size)
        var mark = Marker(x: target.x, y: target.y)
        mark.style = .arrow
        mark.arrowTail = tail.shares(of: size)
        return mark
    }

    /// How far off a thing an arrow at its edge stops.
    private static let clearance: CGFloat = 4

    /// Whether an arrow stops at the edge of this, so as not to lie across it. Something
    /// larger, such as a photo, is pointed into.
    static func stopsAtEdge(of thing: CGRect) -> Bool { min(thing.width, thing.height) <= 64 }

    /// Where an arrow drawn from `start` and let go at `end` points, when it ended on `thing`.
    static func tip(from start: CGPoint, to end: CGPoint, on thing: CGRect) -> CGPoint {
        let near = thing.insetBy(dx: -clearance, dy: -clearance)
        guard stopsAtEdge(of: thing), near.contains(end), !near.contains(start) else { return end }
        return clippedTail(from: end, to: start, in: near)
    }

    /// An arrow to the side of `thing` where it, and a note about `note` wide at its end, has
    /// room. A thing as wide as the picture is pointed at from below or above.
    static func pointing(at thing: CGRect, in size: CGSize, note: CGFloat = 0) -> Marker {
        let length = min(size.width, size.height) * 0.13, needed = length + clearance
        let left = thing.minX, right = size.width - thing.maxX
        let tip: CGPoint, tail: CGPoint
        if max(left, right) >= needed {
            let toLeft = left >= needed + note || left >= right
            tip = CGPoint(x: toLeft ? thing.minX - clearance : thing.maxX + clearance, y: thing.midY)
            tail = CGPoint(x: tip.x + (toLeft ? -length : length),
                           y: tip.y + (size.height - tip.y < length * 1.4 ? -length : length))
        } else {
            let below = size.height - thing.maxY >= min(needed, thing.minY)
            tip = CGPoint(x: thing.midX, y: below ? thing.maxY + clearance : thing.minY - clearance)
            tail = CGPoint(x: tip.x - length, y: tip.y + (below ? length : -length))
        }
        return pointing(to: tip, from: tail, in: size)
    }

    private static func clippedTail(from tip: CGPoint, to tail: CGPoint, in bounds: CGRect, minimum: CGFloat = 0) -> CGPoint {
        let dx = tail.x - tip.x, dy = tail.y - tip.y
        guard dx != 0 || dy != 0 else { return tip }
        var scale = max(1, minimum / hypot(dx, dy))
        if dx != 0 { scale = min(scale, ((dx > 0 ? bounds.maxX : bounds.minX) - tip.x) / dx) }
        if dy != 0 { scale = min(scale, ((dy > 0 ? bounds.maxY : bounds.minY) - tip.y) / dy) }
        return CGPoint(x: tip.x + scale * dx, y: tip.y + scale * dy)
    }

    func arrowPath(in size: CGSize, unit: CGFloat) -> CGPath? {
        guard let tail = arrowTail?.scaled(to: size) else { return nil }
        let tip = tip.scaled(to: size)
        let dx = tail.x - tip.x, dy = tail.y - tip.y
        let distance = hypot(dx, dy)
        guard distance > 0 else { return nil }
        return Self.arrow(tip: tip, direction: CGVector(dx: dx / distance, dy: dy / distance),
                     scale: min(unit, distance / 4), length: distance)
    }

    /// The point touches the middle of an edge, clear of the rounded corners.
    /// Draw on the side with the most room and shrink before crossing a boundary.
    static func arrow(to box: CGRect, in bounds: CGRect, unit: CGFloat) -> CGPath? {
        guard bounds.contains(box), !box.isEmpty else { return nil }
        let edges: [(CGPoint, CGVector, CGFloat)] = [
            (CGPoint(x: box.minX, y: box.midY), CGVector(dx: -1, dy: 0), box.minX - bounds.minX),
            (CGPoint(x: box.maxX, y: box.midY), CGVector(dx: 1, dy: 0), bounds.maxX - box.maxX),
            (CGPoint(x: box.midX, y: box.minY), CGVector(dx: 0, dy: -1), box.minY - bounds.minY),
            (CGPoint(x: box.midX, y: box.maxY), CGVector(dx: 0, dy: 1), bounds.maxY - box.maxY)
        ]
        guard let (tip, v, room) = edges.max(by: { $0.2 < $1.2 }) else { return nil }
        let clearance = v.dx == 0 ? min(tip.x - bounds.minX, bounds.maxX - tip.x)
                                  : min(tip.y - bounds.minY, bounds.maxY - tip.y)
        let scale = min(unit, (room - 1) / 4, clearance)
        guard scale >= 2 else { return nil }
        return arrow(tip: tip, direction: v, scale: scale, length: scale * 4)
    }

    /// A barbed head on a shaft that tapers to a round tail, so it reads as one stroke rather
    /// than a block. Drawn along the x axis from the tip, in units of `scale`, then turned to
    /// point back along `v`. The tail never goes past `length`.
    private static func arrow(tip: CGPoint, direction v: CGVector, scale: CGFloat, length: CGFloat) -> CGPath {
        let reach = length / scale
        let neck = 0.36, tail = 0.17
        let path = CGMutablePath()
        path.move(to: .zero)
        path.addLine(to: CGPoint(x: 1.9, y: -1.05))
        path.addLine(to: CGPoint(x: 1.6, y: -neck))
        path.addLine(to: CGPoint(x: reach - tail, y: -tail))
        path.addArc(center: CGPoint(x: reach - tail, y: 0), radius: tail, startAngle: -.pi / 2, endAngle: .pi / 2, clockwise: false)
        path.addLine(to: CGPoint(x: 1.6, y: neck))
        path.addLine(to: CGPoint(x: 1.9, y: 1.05))
        path.closeSubpath()
        var turn = CGAffineTransform(translationX: tip.x, y: tip.y)
            .rotated(by: atan2(v.dy, v.dx))
            .scaledBy(x: scale, y: scale)
        return path.copy(using: &turn) ?? path
    }
}
