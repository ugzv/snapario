import CoreGraphics

/// Where one mark's number and its note sit on a picture. The editor and the finished picture
/// both ask here, so a note stays where it was typed.
public struct NoteSpot: Sendable {
    /// How far off a box's corner its number sits, each way, in number radii: just enough for
    /// the circle to touch the corner and stay out of the box.
    public static let numberOffset: CGFloat = 0.7
    /// The pin that marks a bare spot with no number, in number radii.
    public static let pinRadius: CGFloat = 0.45

    /// Where the number goes: on a marked spot, at an arrow's tail, or just off a box's corner.
    public let center: CGPoint
    public let box: CGRect?
    /// How far what is drawn at the center reaches: a number, a pin, or nothing when an arrow or
    /// a box stands for itself.
    public let badge: CGFloat
    private let tip: CGPoint?
    private let gap: CGFloat
    private let size: CGSize

    /// `radius` is a number's, in the same units as the picture's `size`.
    public init(_ marker: Marker, in size: CGSize, radius: CGFloat, numbered: Bool) {
        self.size = size
        gap = radius * 0.35
        if let box = marker.box?.scaled(to: size) {
            // Off the corner, so it never covers what the box is around, but inside the picture.
            let off = radius * Self.numberOffset
            center = CGPoint(x: min(max(box.minX - off, radius), size.width - radius),
                             y: min(max(box.minY - off, radius), size.height - radius))
            self.box = box
        } else {
            center = marker.anchor.scaled(to: size)
            box = nil
        }
        tip = marker.arrowTail == nil ? nil : marker.tip.scaled(to: size)
        badge = numbered ? radius : box == nil && tip == nil ? radius * Self.pinRadius : 0
    }

    /// The sides a note can go, best first. An arrow comes out of its note, so the note lies
    /// past the tail, away from the tip. On a box it sits like a tab.
    public var sides: [Marker.Side] {
        guard let tip else { return box == nil ? [.right, .left, .below, .above] : [.above, .right, .below, .left] }
        let dx = center.x - tip.x, dy = center.y - tip.y
        let across: [Marker.Side] = dx < 0 ? [.left, .right] : [.right, .left]
        let along: [Marker.Side] = dy < 0 ? [.above, .below] : [.below, .above]
        // Words run sideways, so a note goes beside the tail unless the arrow is close to upright.
        return abs(dx) * 2 >= abs(dy) ? [across[0], along[0], along[1], across[1]] : [along[0], across[0], across[1], along[1]]
    }

    /// Where a note goes on this side, moved along the picture's edge where it would run off it.
    public func place(_ bubble: CGSize, on side: Marker.Side, margin: CGFloat) -> CGRect {
        let wanted = free(bubble, on: side)
        return CGRect(x: min(max(wanted.minX, margin), max(size.width - bubble.width - margin, margin)),
                      y: min(max(wanted.minY, margin), max(size.height - bubble.height - margin, margin)),
                      width: bubble.width, height: bubble.height)
    }

    /// Whether a note on this side stays off its own mark once it is moved in from the edge.
    public func fits(_ bubble: CGSize, on side: Marker.Side, margin: CGFloat) -> Bool {
        let place = place(bubble, on: side, margin: margin)
        let around = max(badge, gap / 2)
        return !place.intersects(CGRect(x: center.x - around, y: center.y - around, width: around * 2, height: around * 2))
            && box.map(place.intersects) != true
    }

    /// The best side with room for the note, or the best one when none has.
    public func side(for bubble: CGSize, margin: CGFloat) -> Marker.Side {
        sides.first { fits(bubble, on: $0, margin: margin) } ?? sides[0]
    }

    /// The side a point is on, for a note that is dragged there.
    public func side(toward point: CGPoint) -> Marker.Side {
        let around = box ?? CGRect(origin: center, size: .zero)
        let reach: [(Marker.Side, CGFloat)] = [
            (.left, around.minX - point.x), (.right, point.x - around.maxX),
            (.above, around.minY - point.y), (.below, point.y - around.maxY),
        ]
        return reach.max { $0.1 < $1.1 }!.0
    }

    private func free(_ bubble: CGSize, on side: Marker.Side) -> CGRect {
        let origin: CGPoint
        if let box {
            // Clear of the box's line. Level with a low box, or with the top of a tall one.
            let clear = gap * 1.4
            let level = box.height < bubble.height * 2 ? box.midY - bubble.height / 2 : box.minY
            origin = switch side {
            case .above: CGPoint(x: badge > 0 ? center.x + badge + gap : box.minX, y: box.minY - clear - bubble.height)
            case .below: CGPoint(x: box.minX, y: box.maxY + clear)
            case .left: CGPoint(x: (badge > 0 ? center.x - badge - gap : box.minX - clear) - bubble.width,
                                y: badge > 0 ? center.y - bubble.height / 2 : level)
            case .right: CGPoint(x: box.maxX + clear, y: level)
            }
        } else {
            let reach = badge + gap
            origin = switch side {
            case .right: CGPoint(x: center.x + reach, y: center.y - bubble.height / 2)
            case .left: CGPoint(x: center.x - reach - bubble.width, y: center.y - bubble.height / 2)
            case .below: CGPoint(x: center.x - bubble.width / 2, y: center.y + reach)
            case .above: CGPoint(x: center.x - bubble.width / 2, y: center.y - reach - bubble.height)
            }
        }
        return CGRect(origin: origin, size: bubble)
    }
}
