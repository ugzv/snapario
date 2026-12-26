import CoreGraphics
import Foundation

/// The true edges of a photo that was cut out a little loose: strips of the page or of a border
/// along its sides, and corners of which only some are round, as on top of a card. `Card` finds
/// the things whose four corners are alike.
struct PhotoEdges: Equatable {
    /// The photo itself, in pixels from the top left.
    let rect: CGRect
    /// 0 where nothing is round.
    let radius: CGFloat

    static func find(in image: CGImage) -> PhotoEdges? {
        // Round corners show it is a photo, also where half a side of it is as white as the page.
        // Without them it can be a drawing with its margin, so its sides have to be full.
        if let round = find(in: image, blank: 0.5), round.radius > 0 { return round }
        return find(in: image, blank: 0.25)
    }

    /// `blank` is how much of a side may look like the page where the photo starts.
    private static func find(in image: CGImage, blank: Double) -> PhotoEdges? {
        let w = image.width, h = image.height
        guard min(w, h) >= 64, let rgba = image.rgbaBytes(width: w, height: h) else { return nil }
        typealias Color = SIMD3<Int>
        func color(_ x: Int, _ y: Int) -> Color {
            let at = (y * w + x) * 4
            return Color(Int(rgba[at]), Int(rgba[at + 1]), Int(rgba[at + 2]))
        }
        func apart(_ a: Color, _ b: Color) -> Int { max(abs(a.x - b.x), abs(a.y - b.y), abs(a.z - b.z)) }
        guard [(0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1)].allSatisfy({ rgba[($0.1 * w + $0.0) * 4 + 3] == 255 }) else { return nil }

        /// The lines of one colour along a side, up to where the photo starts. None when what
        /// starts there is mostly more of the same, as with writing on paper.
        func strip(_ length: Int, _ depth: Int, _ at: (Int, Int) -> Color) -> [Color] {
            let along = length / 5..<length * 4 / 5
            func middle(_ d: Int) -> Color {
                var tally: [Color: Int] = [:]
                for i in along { tally[at(i, d), default: 0] += 1 }
                return tally.max { ($0.value, $0.key.x, $0.key.y, $0.key.z) < ($1.value, $1.key.x, $1.key.y, $1.key.z) }!.key
            }
            var lines: [Color] = []
            for d in 0...min(8, depth / 12) {
                let most = middle(d), same = along.count { apart(at($0, d), most) <= 6 }
                if same * 100 < along.count * 97 {
                    guard let last = lines.last else { return [] }
                    // Between letters there is paper again. A photo goes on.
                    let side = length / 20..<length * 19 / 20
                    return (d + 1...d + 16).allSatisfy { d in Double(side.count { apart(at($0, d), last) <= 2 }) <= Double(side.count) * blank } ? lines : []
                }
                lines.append(most)
            }
            return []
        }
        let top = strip(w, h) { color($0, $1) }, bottom = strip(w, h) { color($0, h - 1 - $1) }
        let left = strip(h, w) { color($1, $0) }, right = strip(h, w) { color(w - 1 - $1, $0) }
        let x0 = left.count, x1 = w - right.count, y0 = top.count, y1 = h - bottom.count
        let half = min(x1 - x0, y1 - y0) / 2

        /// The radius of one corner, or nil when it is square. It is traced along the outside of
        /// the border, which is as wide as on the sides next to it.
        func round(_ x: Int, _ y: Int, _ dx: Int, _ dy: Int, _ sides: [[Color]], shade: Int) -> CGFloat? {
            let page = color(x, y)
            func isPage(_ i: Int, _ j: Int) -> Bool { apart(color(x + i * dx, y + j * dy), page) <= shade }
            guard let d = (0..<half).first(where: { !isPage($0, $0) }), d >= 3 else { return nil }
            let widest = sides.map { $0.count { apart($0, page) > shade } }.max() ?? 0
            return (0...widest).reversed().lazy.compactMap { border -> CGFloat? in
                let border = CGFloat(border), root = CGFloat(2).squareRoot()
                let measured = (root * (CGFloat(d) + 0.5) + border) / (root - 1)
                guard measured <= CGFloat(half) + 3 else { return nil }
                let radius = min(measured, CGFloat(half))
                // The first thing on every line in from the side lies on the same circle.
                for i in 0...d {
                    for across in [true, false] {
                        func at(_ k: Int) -> Color { across ? color(x + k * dx, y + i * dy) : color(x + i * dx, y + k * dy) }
                        // Shade changes little from one pixel to the next. A photo's own grain does not.
                        // The last pixel before the edge can hold some of what is there.
                        guard let j = (0...Int(radius)).first(where: { apart(at($0), page) > shade }),
                              (1..<max(1, j - 1)).allSatisfy({ apart(at($0), at($0 - 1)) <= 8 }),
                              abs(hypot(radius - CGFloat(i) - 0.5, radius - CGFloat(j) - 0.5) - radius - border) <= 2 else { return nil }
                    }
                }
                return radius
            }.first
        }
        func radius(shade: Int) -> CGFloat? {
            let radii = [round(x0, y0, 1, 1, [left, top], shade: shade), round(x1 - 1, y0, -1, 1, [right, top], shade: shade),
                         round(x0, y1 - 1, 1, -1, [left, bottom], shade: shade),
                         round(x1 - 1, y1 - 1, -1, -1, [right, bottom], shade: shade)].compactMap(\.self)
            guard let least = radii.min(), let most = radii.max(), radii.count >= 2, most - least <= max(4, most * 0.2) else { return nil }
            return most
        }
        /// Whether what starts at the end of these corners is the photo, not more of a soft shade.
        func isEdge(_ radius: CGFloat) -> Bool {
            let d = Int(radius * (1 - 1 / CGFloat(2).squareRoot())) + 1
            return [(x0, y0, 1, 1), (x1 - 1, y0, -1, 1), (x0, y1 - 1, 1, -1), (x1 - 1, y1 - 1, -1, -1)].contains { x, y, dx, dy in
                apart(color(x + d * dx, y + d * dy), color(x, y)) > 24
            }
        }
        // The page is of one colour, or the photo's own shadow or a window's edge shades it.
        let fine = radius(shade: 4)
        let radius = (fine.map(isEdge) == true ? fine : radius(shade: 24) ?? fine) ?? 0
        let rect = CGRect(x: x0, y: y0, width: x1 - x0, height: y1 - y0)
        return radius > 0 || rect.width < CGFloat(w) || rect.height < CGFloat(h) ? PhotoEdges(rect: rect, radius: radius) : nil
    }

    /// The photo alone. With some of its corners round, the others become so too: a shape cut
    /// off on one side looks like a mistake on a background of its own.
    func cut(from image: CGImage) -> CGImage? {
        // Along the half circle of a pill there is no more to take off, so its blend with the
        // page goes with the outermost pixels.
        let rect = radius >= min(rect.width, rect.height) / 2 - 1 ? rect.insetBy(dx: 1, dy: 1) : rect
        guard let crop = image.cropping(to: rect) else { return nil }
        guard radius > 0, let context = CGContext.rgba(crop.width, crop.height, space: crop.colorSpace) else { return crop }
        let all = CGRect(origin: .zero, size: rect.size)
        // A little more than measured, so no blend with the page is left along the curve.
        let radius = min(radius + 1.5, min(all.width, all.height) / 2)
        context.addPath(CGPath(roundedRect: all, cornerWidth: radius, cornerHeight: radius, transform: nil))
        context.clip()
        context.draw(crop, in: all)
        return context.makeImage()
    }
}
