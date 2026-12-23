import CoreGraphics

public extension Marker {
    /// What a press on a mark takes hold of.
    enum Grip: Equatable, Sendable {
        case whole, tip, tail
        case corner(right: Bool, bottom: Bool)
    }

    /// What a press at `point`, on this mark's line, takes hold of: an arrow by either end or
    /// by its middle, a box by a corner or an edge. Nil inside a highlight, where a new mark
    /// can start.
    func grip(at point: CGPoint, in size: CGSize, reach: CGFloat) -> Grip? {
        if let tail = arrowTail?.scaled(to: size) {
            let tip = tip.scaled(to: size), hold = max(reach, Pencil.distance(tip, tail) * 0.25)
            if Pencil.distance(point, tip) <= hold { return .tip }
            return Pencil.distance(point, tail) <= hold ? .tail : .whole
        }
        guard isBox, let box = box?.scaled(to: size) else { return .whole }
        for right in [false, true] {
            for bottom in [false, true]
            where abs(point.x - (right ? box.maxX : box.minX)) <= reach && abs(point.y - (bottom ? box.maxY : box.minY)) <= reach {
                return .corner(right: right, bottom: bottom)
            }
        }
        return box.insetBy(dx: reach, dy: reach).contains(point) ? nil : .whole
    }

    /// This mark after what was gripped went from `start` to `end`, kept on the picture.
    func dragged(_ grip: Grip, from start: CGPoint, to end: CGPoint, in size: CGSize) -> Marker {
        var result = self
        let by = CGPoint(x: end.x - start.x, y: end.y - start.y)
        func kept(_ point: CGPoint) -> CGPoint { CGPoint(x: min(max(point.x, 0), size.width), y: min(max(point.y, 0), size.height)) }
        switch grip {
        case .tip:
            let tip = kept(CGPoint(x: x * size.width + by.x, y: y * size.height + by.y)).shares(of: size)
            (result.x, result.y) = (tip.x, tip.y)
        case .tail:
            result.arrowTail = arrowTail.map { kept(CGPoint(x: $0.x * size.width + by.x, y: $0.y * size.height + by.y)).shares(of: size) }
        case .corner(let right, let bottom):
            guard let box = box?.scaled(to: size) else { break }
            let corner = kept(CGPoint(x: (right ? box.maxX : box.minX) + by.x, y: (bottom ? box.maxY : box.minY) + by.y))
            let drawn = CGRect(from: CGPoint(x: right ? box.minX : box.maxX, y: bottom ? box.minY : box.maxY), to: corner)
            guard drawn.width >= 8, drawn.height >= 8 else { break }
            let share = drawn.shares(of: size)
            (result.x, result.y, result.width, result.height) = (share.minX, share.minY, share.width, share.height)
        case .whole:
            let around = box ?? arrowTail.map { CGRect(from: tip, to: $0) } ?? CGRect(origin: tip, size: .zero)
            let dx = min(max(by.x / size.width, -around.minX), 1 - around.maxX), dy = min(max(by.y / size.height, -around.minY), 1 - around.maxY)
            (result.x, result.y) = (x + dx, y + dy)
            result.arrowTail = arrowTail.map { CGPoint(x: $0.x + dx, y: $0.y + dy) }
        }
        return result
    }
}
