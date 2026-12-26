import CoreGraphics

/// A line drawn by hand, as the points it went through.
public enum Pencil {
    /// How wide it is drawn, in number radii.
    public static let width: CGFloat = 0.3

    /// The clean line or circle a rough one was meant to be, or nil when it is neither and
    /// should stay as drawn.
    public static func tidied(_ points: [CGPoint]) -> [CGPoint]? {
        guard points.count > 2, let first = points.first, let last = points.last else { return nil }
        let bounds = bounds(of: points)
        guard max(bounds.width, bounds.height) >= 24 else { return nil }
        let across = distance(first, last), along = zip(points, points.dropFirst()).reduce(0) { $0 + distance($1.0, $1.1) }

        // A line keeps to its course and never turns back.
        if along <= across * 1.3, points.allSatisfy({ offset(of: $0, from: first, to: last) <= max(3, across * 0.06) }) {
            var end = last
            if abs(last.y - first.y) <= across * 0.09 { end.y = first.y }
            if abs(last.x - first.x) <= across * 0.09 { end.x = first.x }
            return [first, end]
        }

        // A circle ends about where it began, goes round once, and fills as much of its box as one does.
        guard across <= along * 0.25, min(bounds.width, bounds.height) >= 12 else { return nil }
        let round = CGFloat.pi * (bounds.width + bounds.height) / 2
        let share = area(of: points) / (bounds.width * bounds.height)
        guard along <= round * 1.4, (0.62...0.9).contains(share) else { return nil }
        return circle(in: bounds)
    }

    /// The circle a click on a thing leaves round it. An oval has to be larger than what it goes
    /// round, more so sideways. `unit` is half a number's size.
    public static func circle(round thing: CGRect, unit: CGFloat, in picture: CGRect) -> [CGPoint] {
        circle(in: thing.insetBy(dx: -unit * 0.5 - thing.width * 0.08, dy: -unit * 0.5).intersection(picture))
    }

    /// The dot a click on a bare spot leaves, as a pencil does.
    public static func dot(at point: CGPoint, unit: CGFloat) -> [CGPoint] {
        circle(in: CGRect(x: point.x - unit * 0.2, y: point.y - unit * 0.2, width: unit * 0.4, height: unit * 0.4))
    }

    public static func circle(in box: CGRect) -> [CGPoint] {
        (0...48).map { step in
            let angle = CGFloat(step) / 48 * 2 * .pi - .pi / 2
            return CGPoint(x: box.midX + cos(angle) * box.width / 2, y: box.midY + sin(angle) * box.height / 2)
        }
    }

    /// The same line with only the points that shape it.
    public static func simplified(_ points: [CGPoint], within tolerance: CGFloat = 0.25) -> [CGPoint] {
        guard points.count > 2 else { return points }
        var keep = Set([0, points.count - 1]), open = [(0, points.count - 1)]
        while let (from, to) = open.popLast() {
            guard to - from > 1 else { continue }
            let far = (from + 1..<to).max { offset(of: points[$0], from: points[from], to: points[to]) < offset(of: points[$1], from: points[from], to: points[to]) }!
            guard offset(of: points[far], from: points[from], to: points[to]) > tolerance else { continue }
            keep.insert(far)
            open += [(from, far), (far, to)]
        }
        return keep.sorted().map { points[$0] }
    }

    /// A smooth line through the points.
    static func path(through points: [CGPoint]) -> CGPath {
        let path = CGMutablePath()
        guard let first = points.first, let last = points.last else { return path }
        path.move(to: first)
        for (point, next) in zip(points.dropFirst(), points.dropFirst(2)) {
            path.addQuadCurve(to: CGPoint(x: (point.x + next.x) / 2, y: (point.y + next.y) / 2), control: point)
        }
        path.addLine(to: last)
        return path
    }

    public static func bounds(of points: [CGPoint]) -> CGRect {
        guard let first = points.first else { return .null }
        return points.reduce(CGRect(origin: first, size: .zero)) { $0.union(CGRect(origin: $1, size: .zero)) }
    }

    static func distance(_ a: CGPoint, _ b: CGPoint) -> CGFloat { hypot(b.x - a.x, b.y - a.y) }

    /// How far a point is from the stretch between two others.
    static func offset(of point: CGPoint, from a: CGPoint, to b: CGPoint) -> CGFloat {
        let dx = b.x - a.x, dy = b.y - a.y
        let length = dx * dx + dy * dy
        guard length > 0 else { return distance(point, a) }
        let along = min(max(((point.x - a.x) * dx + (point.y - a.y) * dy) / length, 0), 1)
        return hypot(point.x - (a.x + along * dx), point.y - (a.y + along * dy))
    }

    private static func area(of points: [CGPoint]) -> CGFloat {
        abs(zip(points, points.dropFirst() + points.prefix(1)).reduce(0) { $0 + $1.0.x * $1.1.y - $1.1.x * $1.0.y }) / 2
    }
}
