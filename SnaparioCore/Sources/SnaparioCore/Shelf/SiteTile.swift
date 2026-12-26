import Foundation

/// How to show a site's icon as an app tile. On its own, a clay star on a peach background or a black
/// cat on a dark one is hard to see. On a plate it reads the same on any background. A finished icon
/// fills the tile, and what was cut from its corners gets the colour of its rim.
public struct SiteTile: Equatable, Sendable {
    public typealias Color = SIMD3<Double>

    /// The side of the picture `init` reads.
    public static let side = 64

    /// The plate's colour, 0 to 1.
    public let plate: Color
    /// What to paint the whole mark with. Nil keeps its own colours.
    public let ink: Color?
    /// Where the mark is in the icon, in shares of its side from the top left.
    public let mark: CGRect
    /// The mark's longer side as a share of the tile. A thin mark gets more room than a solid one.
    public let share: Double

    /// True for an icon that goes to the edge of its picture, so it can be drawn pixel for pixel.
    public var isWhole: Bool { share == 1 && mark == CGRect(x: 0, y: 0, width: 1, height: 1) }

    /// `pixels` is the icon at `side`, RGBA with alpha multiplied in. Nil when nothing is on it.
    public init?(_ pixels: [UInt8]) {
        let side = Self.side, luma = Color(0.299, 0.587, 0.114)
        guard pixels.count == side * side * 4 else { return nil }
        let solid = (0..<side * side).map { pixels[$0 * 4 + 3] > 100 }
        let seen = solid.indices.filter { solid[$0] }
        guard let top = seen.first.map({ $0 / side }), let bottom = seen.last.map({ $0 / side }),
              let left = seen.map({ $0 % side }).min(), let right = seen.map({ $0 % side }).max() else { return nil }
        let width = right - left + 1, height = bottom - top + 1
        let unit = 1 / Double(side)
        mark = CGRect(x: Double(left) * unit, y: Double(top) * unit, width: Double(width) * unit, height: Double(height) * unit)
        func color(_ at: Int) -> Color {
            let i = at * 4, alpha = Double(pixels[i + 3])
            return Color(Double(pixels[i]), Double(pixels[i + 1]), Double(pixels[i + 2])) / alpha
        }
        if Self.isFinished(solid, left: left, top: top, width: width, height: height, count: seen.count) {
            // A little inside the edge, which is mixed with what the icon stood on.
            func inside(_ at: Int, by reach: Int) -> Bool {
                let x = at % side, y = at / side
                return x - reach >= left && x + reach <= right && y - reach >= top && y + reach <= bottom
                    && solid[at - reach] && solid[at + reach] && solid[at - reach * side] && solid[at + reach * side]
            }
            let rim = seen.filter { inside($0, by: 1) && !inside($0, by: 4) }.map(color)
            // A mark may run up to the edge of its white plate, so a fifth of white is enough.
            let isWhite = rim.count { $0.min() > 0.94 } * 5 >= rim.count
            func middle(_ values: [Double]) -> Double { values.isEmpty ? 1 : values.sorted()[values.count / 2] }
            plate = isWhite ? Color(repeating: 1) : Color(middle(rim.map(\.x)), middle(rim.map(\.y)), middle(rim.map(\.z)))
            (ink, self.share) = (nil, 1)
            return
        }

        let colors = seen.map(color)
        func part(_ matches: (Color) -> Bool) -> Double { Double(colors.count(where: matches)) / Double(colors.count) }
        func light(_ color: Color) -> Double { (color * luma).sum() }
        func chroma(_ color: Color) -> Double { color.max() - color.min() }
        let vivid = colors.filter { chroma($0) >= 0.15 }
        let average = vivid.reduce(.zero, +) / Double(max(1, vivid.count))
        let close = vivid.count { ($0 - average).map(abs).max() < 0.2 }
        let white = Color(repeating: 1), black = Color(0.13, 0.135, 0.155)
        if Double(vivid.count) >= Double(colors.count) * 0.95, Double(close) >= Double(vivid.count) * 0.9 {
            // One colour: the mark goes white on it, or dark when it is too bright for white.
            (plate, ink) = (average, light(average) > 0.69 ? average * 0.18 : white)
        } else if part({ chroma($0) < 0.15 && light($0) < 0.45 }) >= 0.9 {
            (plate, ink) = (black, white)
        } else {
            // Several colours stay as they are, on what they stand out from.
            let pale = chroma(average) > 0.3 ? white * 0.9 + average * 0.1 : white
            (plate, ink) = (part { light($0) > 0.78 } >= 0.85 ? black : pale, nil)
        }
        let long = Double(max(width, height)), cover = Double(seen.count) / (long * long)
        let ideal = 0.66 * pow(0.5 / max(cover, 0.16), 0.28)
        // Its far corners stay clear of the tile's rounded ones.
        let (midX, midY) = (Double(left + right) / 2, Double(top + bottom) / 2)
        let reach = seen.map { hypot(Double($0 % side) - midX, Double($0 / side) - midY) }.max() ?? 0
        self.share = min(max(min(ideal, 0.9 / max(reach / (long / 2), 0.75)), 0.56), 0.78)
    }

    /// The tile's outline in a square: the smooth corners of an app icon, which start to bend earlier
    /// than a circle's and have no point where they begin.
    public static func outline(in square: CGRect) -> [CGPoint] {
        let radius = square.width * 0.44, steps = 16
        let flat = square.width / 2 - radius
        return (0..<4).flatMap { corner in
            (0...steps).map { step in
                let angle = Double(step) / Double(steps) * .pi / 2
                let x = flat + radius * sqrt(max(0, cos(angle))), y = flat + radius * sqrt(max(0, sin(angle)))
                let turned = [(x, y), (-y, x), (-x, -y), (y, -x)][corner]
                return CGPoint(x: square.midX + turned.0, y: square.midY + turned.1)
            }
        }
    }

    /// One solid piece with four straight sides, or a disc.
    private static func isFinished(_ solid: [Bool], left: Int, top: Int, width: Int, height: Int, count: Int) -> Bool {
        guard min(width, height) * 100 >= max(width, height) * 86 else { return false }
        let radius = Double(max(width, height)) / 2, midX = Double(left) + Double(width - 1) / 2, midY = Double(top) + Double(height - 1) / 2
        var both = 0, either = 0
        for at in solid.indices {
            let disc = hypot(Double(at % side) - midX, Double(at / side) - midY) <= radius
            if disc && solid[at] { both += 1 }
            if disc || solid[at] { either += 1 }
        }
        if both * 100 >= either * 93 { return true }
        let inset = 2, columns = left + width / 4..<left + width - width / 4, rows = top + height / 4..<top + height - height / 4
        return count * 10 >= width * height * 8
            && columns.allSatisfy { solid[(top + inset) * side + $0] && solid[(top + height - 1 - inset) * side + $0] }
            && rows.allSatisfy { solid[$0 * side + left + inset] && solid[$0 * side + left + width - 1 - inset] }
    }
}

private extension SIMD3<Double> {
    func map(_ change: (Double) -> Double) -> Self { Self(change(x), change(y), change(z)) }
}
