import CoreGraphics
import Foundation

/// A box on a picture that is covered up before the picture is handed out.
public struct HiddenArea: Identifiable, Codable, Hashable, Sendable {
    public var id: UUID
    /// The box as shares of the picture's width and height, measured from its top left.
    public var x: Double
    public var y: Double
    public var width: Double
    public var height: Double
    /// Harmless text to show in place of what was there, such as "name@example.com". Without
    /// one, the box is pixelated.
    public var standIn: String?
    /// True while the part is shown after all. The box is kept, so it can be hidden again.
    public var off: Bool?
    /// True for another person's name. These are a level of their own: the main hide button
    /// leaves them alone, and they are hidden and shown together.
    public var person: Bool?
    /// True for the profile picture beside a hidden name. It is shown melted into a few soft
    /// patches of colour, and belongs to the same level as the name.
    public var face: Bool?
    /// A blur drawn by hand covers the full rectangle, including its corners.
    public var blur: Bool?

    /// Found by Snapario, not drawn by hand.
    public var wasFound: Bool { standIn != nil || face == true }

    public func contains(_ spot: CGPoint) -> Bool {
        CGRect(x: x, y: y, width: width, height: height).contains(spot)
    }

    /// True when two boxes cover mostly the same spot, so the same detail is not hidden twice.
    public func overlaps(_ other: HiddenArea) -> Bool {
        let first = CGRect(x: x, y: y, width: width, height: height)
        let second = CGRect(x: other.x, y: other.y, width: other.width, height: other.height)
        let shared = first.intersection(second)
        guard !shared.isNull else { return false }
        return shared.width * shared.height > 0.5 * min(first.width * first.height, second.width * second.height)
    }

    public init(
        id: UUID = UUID(), x: Double, y: Double, width: Double, height: Double,
        standIn: String? = nil, off: Bool? = nil, person: Bool? = nil, face: Bool? = nil
    ) {
        self.standIn = standIn
        self.off = off
        self.person = person
        self.face = face
        self.id = id
        self.x = x
        self.y = y
        self.width = width
        self.height = height
    }
}

public extension [HiddenArea] {
    /// Of what a search found, the areas not on file here yet.
    func new(in found: [HiddenArea]) -> [HiddenArea] {
        found.filter { area in !contains { $0.overlaps(area) } }
    }

    /// The areas that are covered right now.
    var covered: [HiddenArea] { filter { $0.off != true } }

    /// The areas of one level: other people's names, or everything else.
    func level(people: Bool) -> [HiddenArea] { filter { ($0.person == true) == people } }

    /// Areas switched on or off together: those of one level, or with `people` nil, all.
    func all(off: Bool, people: Bool? = nil) -> [HiddenArea] {
        map { area in
            guard people == nil || (area.person == true) == people else { return area }
            var area = area
            area.off = off ? true : nil
            return area
        }
    }
}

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
    /// Position as a share of the picture's width and height, from its top left. For a box,
    /// its top left corner.
    public var x: Double
    public var y: Double
    /// A box's size in the same shares. Nil for a spot.
    public var width: Double?
    public var height: Double?
    /// Corner radius as a fraction of the box's shorter side. Older marks
    /// and freehand boxes use the renderer's default.
    private var cornerFraction: Double?
    public enum Style: String, Codable, CaseIterable, Sendable {
        case outline, arrow, highlight
    }
    /// Absent on old files and plain numbered points.
    public var style: Style?
    /// For a directed arrow, x and y are the tip. Older arrows still point at a box.
    public var arrowTail: CGPoint?
    /// The number sits at the tail so the tip leaves its target visible.
    public var anchor: CGPoint { arrowTail ?? CGPoint(x: x, y: y) }
    public var note: String
    /// The side of the number the note was dragged to. Nil lets Snapario pick the side
    /// that covers the least.
    public var side: Side?

    public enum Side: String, Codable, CaseIterable, Sendable {
        case right, left, below, above

        /// Where a note `bubble` wide and high goes beside a number at `center`, `reach` off
        /// it, so that it stays inside `room`, the picture on screen. `preferred` wins when it
        /// fits; with none fitting, it stays. The first side that fits is taken in the order
        /// right, left, below, above.
        public static func fitting(_ bubble: CGSize, beside center: CGPoint, reach: CGFloat,
                                   in room: CGSize, preferring preferred: Side) -> Side {
            let bounds = CGRect(origin: .zero, size: room).insetBy(dx: -4, dy: -4)
            func rect(_ side: Side) -> CGRect {
                switch side {
                case .right: CGRect(x: center.x + reach, y: center.y - bubble.height / 2, width: bubble.width, height: bubble.height)
                case .left: CGRect(x: center.x - reach - bubble.width, y: center.y - bubble.height / 2, width: bubble.width, height: bubble.height)
                case .below: CGRect(x: center.x - bubble.width / 2, y: center.y + reach, width: bubble.width, height: bubble.height)
                case .above: CGRect(x: center.x - bubble.width / 2, y: center.y - reach - bubble.height, width: bubble.width, height: bubble.height)
                }
            }
            return ([preferred] + allCases).first { bounds.contains(rect($0)) } ?? preferred
        }
    }

    /// A mark made while capturing: a box around something, or a spot when `mark` has no
    /// size. Both rects count from the same top left.
    public init(_ mark: CGRect, on picture: CGRect, cornerRadius: CGFloat? = nil) {
        self.init(x: (mark.minX - picture.minX) / picture.width, y: (mark.minY - picture.minY) / picture.height)
        guard mark.width > 0, mark.height > 0 else { return }
        width = mark.width / picture.width
        height = mark.height / picture.height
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
        if let width, let height {
            let clipped = crop.intersection(CGRect(x: x, y: y, width: width, height: height))
            guard !clipped.isEmpty else { return nil }
            result.x = (clipped.minX - crop.minX) / crop.width
            result.y = (clipped.minY - crop.minY) / crop.height
            result.width = clipped.width / crop.width
            result.height = clipped.height / crop.height
        } else {
            guard crop.contains(CGPoint(x: x, y: y)) else { return nil }
            if let arrowTail {
                // Shorten the shaft at the crop boundary without turning the arrow.
                let tail = Self.clippedTail(from: CGPoint(x: x, y: y), to: arrowTail, in: crop)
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
                let tip = CGPoint(x: marker.x * size.width, y: marker.y * size.height)
                let distance = distance(from: point, toSegment: tip, CGPoint(x: tail.x * size.width, y: tail.y * size.height))
                guard distance <= reach else { continue }
                score = distance
            } else if let width = marker.width, let height = marker.height {
                let box = CGRect(x: marker.x * size.width, y: marker.y * size.height, width: width * size.width, height: height * size.height)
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
            guard let width = marker.width, let height = marker.height else { return false }
            let box = CGRect(x: marker.x * size.width, y: marker.y * size.height, width: width * size.width, height: height * size.height)
            return box.insetBy(dx: -3, dy: -3).contains(rect) && rect.insetBy(dx: -3, dy: -3).contains(box)
        }
    }

    /// Match the toolbar icon unless the tail would fall outside the picture.
    static func pointing(to end: CGPoint, from start: CGPoint? = nil, in size: CGSize) -> Marker {
        let tip = CGPoint(x: min(max(0, end.x), size.width), y: min(max(0, end.y), size.height))
        let length = min(size.width, size.height) * 0.13
        let tail: CGPoint
        if let start, start != tip {
            // Extend a short drag along its own line so the number clears the tip.
            tail = clippedTail(from: tip, to: start, in: CGRect(origin: .zero, size: size), minimum: length)
        } else {
            let clearance = length * 1.4
            tail = CGPoint(x: tip.x + (tip.x < clearance ? length : -length),
                           y: tip.y + (size.height - tip.y < clearance ? -length : length))
        }
        var mark = Marker(x: tip.x / size.width, y: tip.y / size.height)
        mark.style = .arrow
        mark.arrowTail = CGPoint(x: tail.x / size.width, y: tail.y / size.height)
        return mark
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
        guard let arrowTail else { return nil }
        let tip = CGPoint(x: x * size.width, y: y * size.height)
        let dx = arrowTail.x * size.width - tip.x, dy = arrowTail.y * size.height - tip.y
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
