import CoreGraphics
import Foundation

/// The thin line a page draws round a photo to set it off from the page. On a background of its
/// own it only looks like a bad cut, so it goes with the page. A line round a pale card, and a
/// coloured or wide one, is part of the design and stays.
struct Hairline: Equatable {
    let color: SIMD4<UInt8>
    /// How many lines of it each side has, in pixels. A side the drag cut through has fewer.
    let top, left, bottom, right: Int
    /// The radius of the photo's own corners.
    let radius: CGFloat

    /// Wider than this is a frame.
    static let widest = 4
    /// How far from the page's colour the line can be. A light grey on white, a dark grey on black.
    static let nearPage = 48

    /// The sides of `rect` at the edge of the picture, where a drag can cut through the line.
    static func cut(_ rect: CGRect, in bounds: CGRect) -> [Bool] {
        [rect.minY <= bounds.minY, rect.minX <= bounds.minX, rect.maxY >= bounds.maxY, rect.maxX >= bounds.maxX]
    }

    func inner(_ rect: CGRect) -> CGRect {
        CGRect(x: rect.minX + CGFloat(left), y: rect.minY + CGFloat(top),
               width: rect.width - CGFloat(left + right), height: rect.height - CGFloat(top + bottom))
    }

    /// Rounds the photo's corners by its shape, which shares its centre with the line's outside:
    /// a corner pixel mixes the page, the line and the photo, too many to take apart by colour.
    /// An edge pixel keeps as much as the curve covers, in the colour of the photo inside it.
    func clearCorners(_ pixels: UnsafeMutablePointer<SIMD4<UInt8>>, stride w: Int, photo rect: CGRect) {
        Self.round(pixels, stride: w, photo: rect, radii: Array(repeating: radius, count: 4))
    }

    /// The same for corners that are not alike: top left, top right, bottom left, bottom right.
    /// A thin `border` has no whole pixel on the curve, so its colour is given.
    static func round(_ pixels: UnsafeMutablePointer<SIMD4<UInt8>>, stride w: Int, photo rect: CGRect, radii: [CGFloat],
                      border: SIMD4<UInt8>? = nil) {
        for (corner, radius) in radii.enumerated() {
            let r = min(radius, min(rect.width, rect.height) / 2)
            guard r > 0 else { continue }
            let reach = Int(ceil(r)), right = corner % 2 == 1, low = corner >= 2
            let x0 = right ? Int(rect.maxX) - reach : Int(rect.minX), y0 = low ? Int(rect.maxY) - reach : Int(rect.minY)
            let cx = right ? rect.maxX - r : rect.minX + r, cy = low ? rect.maxY - r : rect.minY + r
            func cover(_ x: CGFloat, _ y: CGFloat) -> CGFloat {
                let dx = right ? x - cx : cx - x, dy = low ? y - cy : cy - y
                guard dx > 0, dy > 0 else { return 1 }
                return min(1, max(0, 0.5 - (hypot(dx, dy) - r)))
            }
            for y in y0..<(y0 + reach) {
                for x in x0..<(x0 + reach) {
                    let px = CGFloat(x) + 0.5, py = CGFloat(y) + 0.5, share = cover(px, py)
                    guard share < 1 else { continue }
                    let i = y * w + x
                    guard share > 0 else { pixels[i] = .zero; continue }
                    if let border {
                        pixels[i] = SIMD4<UInt8>((SIMD4<Float>(border) * Float(share)).rounded(.toNearestOrAwayFromZero))
                        continue
                    }
                    // The nearest whole pixel toward the centre has the photo's own colour.
                    let length = hypot(cx - px, cy - py)
                    var color = pixels[i]
                    for step in 1...4 {
                        let qx = (px + (cx - px) / length * CGFloat(step)).rounded(.down)
                        let qy = (py + (cy - py) / length * CGFloat(step)).rounded(.down)
                        if cover(qx + 0.5, qy + 0.5) >= 1 { color = pixels[Int(qy) * w + Int(qx)]; break }
                    }
                    pixels[i] = SIMD4<UInt8>((SIMD4<Float>(color) * Float(share)).rounded(.toNearestOrAwayFromZero))
                }
            }
        }
    }

    static func apart(_ a: SIMD4<UInt8>, _ b: SIMD4<UInt8>) -> Int {
        let d = SIMD4<Int16>(clamping: a) &- SIMD4<Int16>(clamping: b)
        return Int(max(d.max(), -d.min()))
    }

    /// `rect` is the card with its round corners, `cut` says per side (top, left, bottom, right)
    /// whether it reaches the edge of the picture.
    static func find(_ pixels: UnsafePointer<SIMD4<UInt8>>, stride w: Int, rect: CGRect, radius: CGFloat,
                     cut: [Bool]) -> Hairline? {
        let x0 = Int(rect.minX), x1 = Int(rect.maxX), y0 = Int(rect.minY), y1 = Int(rect.maxY)
        let page = pixels[y0 * w + x0]
        // Away from the corners, where the line bends.
        let skip = Int(ceil(radius)) + 2
        guard page.w == 255, radius > 0, min(x1 - x0, y1 - y0) > 4 * skip else { return nil }
        let sides: [(length: Int, at: (Int, Int) -> SIMD4<UInt8>)] = [
            (x1 - x0, { pixels[(y0 + $1) * w + x0 + $0] }),
            (y1 - y0, { pixels[(y0 + $0) * w + x0 + $1] }),
            (x1 - x0, { pixels[(y1 - 1 - $1) * w + x0 + $0] }),
            (y1 - y0, { pixels[(y0 + $0) * w + x1 - 1 - $1] }),
        ]
        func even(_ side: Int, _ depth: Int, _ color: SIMD4<UInt8>) -> Bool {
            let (length, at) = sides[side]
            return (skip..<(length - skip)).allSatisfy { apart(at($0, depth), color) <= 3 }
        }
        // The line's colour is the one the outermost row has on two sides or more.
        let outer = sides.indices.compactMap { side -> SIMD4<UInt8>? in
            let color = sides[side].at(sides[side].length / 2, 0)
            return even(side, 0, color) ? color : nil
        }
        guard let color = outer.first(where: { c in outer.count { apart($0, c) <= 3 } >= 2 }),
              (4...nearPage).contains(apart(color, page)) else { return nil }

        // A side as deep as the others, or less where the drag cut through it. One that goes on
        // deeper is a pale photo touching the line, as a white sky: only the line comes off.
        let depths = sides.indices.map { side in (0...widest).first { !even(side, $0, color) } ?? widest + 1 }
        let tally = Dictionary(depths.filter { $0 > 0 }.map { ($0, 1) }, uniquingKeysWith: +)
        guard let full = tally.max(by: { ($0.value, -$0.key) < ($1.value, -$1.key) })?.key,
              full <= widest, depths.count(where: { $0 == full }) >= 2,
              sides.indices.allSatisfy({ depths[$0] >= full || cut[$0] }) else { return nil }
        let inset = depths.map { min($0, full) }
        let edge = Self.outerRadius(pixels, stride: w, rect: rect, page: page, line: color, guess: radius,
                                     whole: [(0, 1), (0, 3), (2, 1), (2, 3)].map { depths[$0.0] >= full && depths[$0.1] >= full })

        // Inside, a photo: unlike the page on three sides at least. A pale card with its line is
        // a thing of its own, and the line is its edge.
        let pale = sides.indices.count { side in
            let (length, at) = sides[side]
            let along = skip..<(length - skip)
            return along.count { apart(at($0, inset[side] + 1), page) <= 24 } * 2 >= along.count
        }
        guard pale <= 1 else { return nil }
        return Hairline(color: color, top: inset[0], left: inset[1], bottom: inset[2], right: inset[3],
                        radius: max(0, edge - CGFloat(full)))
    }

    /// The radius of the line's outside, to a fraction of a pixel: page and line are both flat, so
    /// how far an edge pixel has turned from one to the other says where the curve crosses it.
    /// Only corners the drag left `whole` count (top left, top right, bottom left, bottom right).
    /// `guess` is the card's, measured in whole pixels along the diagonal.
    private static func outerRadius(_ pixels: UnsafePointer<SIMD4<UInt8>>, stride w: Int, rect: CGRect,
                                    page: SIMD4<UInt8>, line: SIMD4<UInt8>, guess: CGFloat, whole: [Bool]) -> CGFloat {
        let x0 = Int(rect.minX), x1 = Int(rect.maxX), y0 = Int(rect.minY), y1 = Int(rect.maxY)
        let reach = min(Int(ceil(guess)) + 4, min(x1 - x0, y1 - y0) / 2)
        let from = SIMD3<Float>(Float(page.x), Float(page.y), Float(page.z))
        let toward = SIMD3<Float>(Float(line.x), Float(line.y), Float(line.z)) - from
        func share(_ p: SIMD4<UInt8>) -> CGFloat {
            let edge = SIMD3<Float>(Float(p.x), Float(p.y), Float(p.z)) - from
            return CGFloat(min(1, max(0, (edge * toward).sum() / (toward * toward).sum())))
        }
        // Points on the curve, as distances in from the corner along each side.
        var points: [(CGFloat, CGFloat)] = []
        let corners = [(x0, y0, 1, 1), (x1 - 1, y0, -1, 1), (x0, y1 - 1, 1, -1), (x1 - 1, y1 - 1, -1, -1)]
        for (corner, (x, y, dx, dy)) in corners.enumerated() where whole[corner] {
            for across in [false, true] {
                func at(_ along: Int, _ line: Int) -> SIMD4<UInt8> {
                    across ? pixels[(y + along * dy) * w + x + line * dx] : pixels[(y + line * dy) * w + x + along * dx]
                }
                for row in 0..<reach {
                    guard let first = (0..<reach).first(where: { apart(at($0, row), page) > 2 }) else { continue }
                    let covered = share(at(first, row))
                    if first == 0 && covered > 0.98 { break }
                    let point = (CGFloat(first) + 1 - covered, CGFloat(row) + 0.5)
                    points.append(across ? (point.1, point.0) : point)
                }
            }
        }
        guard points.count >= 6 else { return guess }
        // The radius whose quarter circle, with straight sides after it, runs closest to them all.
        func miss(_ r: CGFloat) -> CGFloat {
            points.reduce(0) { sum, p in
                let d = p.0 < r && p.1 < r ? hypot(r - p.0, r - p.1) - r : min(p.0, p.1)
                return sum + d * d
            }
        }
        let tried = stride(from: max(1, guess - 4), through: guess + 4, by: 0.05)
        guard let best = tried.min(by: { miss($0) < miss($1) }),
              miss(best) / CGFloat(points.count) < 0.25 else { return guess }
        return best
    }
}
