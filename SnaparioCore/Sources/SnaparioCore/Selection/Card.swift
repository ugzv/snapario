import CoreGraphics
import Foundation

/// A card or a photo with round corners, in the pixels of the picture it is on.
struct Card {
    let rect: CGRect
    let radius: CGFloat

    /// The card in a picture, found by its sharp outline against the page round it. A copy about to
    /// be shared is measured more strictly, and can hold a whole grid of cards.
    static func find(in image: CGImage, exporting: Bool = false) -> [Card]? {
        let w = image.width, h = image.height, stride = image.bytesPerRow
        guard min(w, h) >= 16, image.bitsPerPixel == 32, let data = image.dataProvider?.data as Data?,
              stride >= w * 4, data.count >= (h - 1) * stride + w * 4 else { return nil }
        return data.withUnsafeBytes { bytes in
            // Compare all channels alike, regardless of their order.
            typealias Pixel = SIMD4<UInt8>
            func pixel(_ x: Int, _ y: Int) -> Pixel {
                bytes.loadUnaligned(fromByteOffset: y * stride + x * 4, as: Pixel.self)
            }
            // A loose drag can catch a thin divider at the edge of the page.
            // Only ignore a long, faint rule separated by a clear gutter.
            func divider(_ length: Int, _ at: (Int, Int) -> Pixel) -> Int {
                guard exporting, min(w, h) >= 64 else { return 0 }
                let paper = at(0, 4), ink = at(length / 2, 0)
                guard ink != paper else { return 0 }
                func nearPaper(_ color: Pixel) -> Bool {
                    let delta = SIMD4<Int16>(clamping: color) &- SIMD4<Int16>(clamping: paper)
                    return delta.min() >= -32 && delta.max() <= 32
                }
                guard nearPaper(ink) else { return 0 }
                for d in 0...4 {
                    var solid = 0
                    for i in 0..<length {
                        let p = at(i, d)
                        if p == ink { solid += 1 }
                        else if p != paper && !nearPaper(p) { return 0 }
                    }
                    if solid == 0 {
                        return (0..<length).allSatisfy { at($0, d) == paper && at($0, d + 1) == paper } ? d : 0
                    }
                    guard solid >= length * 3 / 4 else { return 0 }
                }
                return 0
            }
            let y0 = divider(w, pixel), y1 = h - divider(w) { pixel($0, h - 1 - $1) }
            let x0 = divider(h) { pixel($1, $0) }, x1 = w - divider(h) { pixel(w - 1 - $1, $0) }
            let page = pixel(x0, y0)
            guard pixel(x1 - 1, y0) == page, pixel(x0, y1 - 1) == page, pixel(x1 - 1, y1 - 1) == page else { return nil }

            // Only skip entirely blank margins. Keep any mark outside the card.
            func column(_ x: Int) -> Bool { (y0..<y1).contains { pixel(x, $0) != page } }
            func row(_ y: Int) -> Bool { (x0..<x1).contains { pixel($0, y) != page } }
            // A saved selection already has its matte. Trim only empty pixels,
            // even when a soft shadow originally needed a wider margin.
            let masked = exporting && page == .zero
                && [.premultipliedFirst, .premultipliedLast, .first, .last].contains(image.alphaInfo)
            // What is shared is the card, however loosely it was picked. On the way there the margin
            // is still someone's choice, unless it is only a slip.
            let limit = masked ? 2 : exporting ? 3 : 16
            guard let left = (x0...w / limit).first(where: column),
                  let right = ((w - x1)...w / limit).first(where: { column(w - 1 - $0) }),
                  let top = (y0...h / limit).first(where: row),
                  let bottom = ((h - y1)...h / limit).first(where: { row(h - 1 - $0) }) else { return nil }
            let rect = CGRect(x: left, y: top, width: w - left - right, height: h - top - bottom)
            if masked && min(left, top, right, bottom) > 0 { return [Card(rect: rect, radius: 0)] }
            // Split a mosaic along uninterrupted page gutters. Every piece
            // must have its own outline, so a mark between cards stops cleanup.
            var cards: [Card] = []
            func split(_ xs: Range<Int>, _ ys: Range<Int>) -> Bool {
                func occupied(_ x: Int) -> Bool { ys.contains { pixel(x, $0) != page } }
                func filled(_ y: Int) -> Bool { xs.contains { pixel($0, y) != page } }
                guard let x0 = xs.first(where: occupied), let x1 = xs.last(where: occupied),
                      let y0 = ys.first(where: filled), let y1 = ys.last(where: filled),
                      x1 - x0 >= 39, y1 - y0 >= 39, cards.count < 16 else { return false }
                let x = x0..<(x1 + 1), y = y0..<(y1 + 1)
                if let gap = x.first(where: { !occupied($0) }) {
                    return split(x0..<gap, y) && split((gap + 1)..<x.upperBound, y)
                }
                if let gap = y.first(where: { !filled($0) }) {
                    return split(x, y0..<gap) && split(x, (gap + 1)..<y.upperBound)
                }
                let box = CGRect(x: x0, y: y0, width: x.count, height: y.count)
                guard let card = measure(box), card.radius > 0 else { return false }
                cards.append(card)
                return true
            }
            if exporting, split(left..<(w - right), top..<(h - bottom)), cards.count > 1 {
                return cards
            }
            return measure(rect).map { [$0] }

            func measure(_ rect: CGRect) -> Card? {
                let left = Int(rect.minX), top = Int(rect.minY)
                let right = w - Int(rect.maxX), bottom = h - Int(rect.maxY)
                let corners = [(left, top, 1, 1), (w - right - 1, top, -1, 1),
                               (left, h - bottom - 1, 1, -1), (w - right - 1, h - bottom - 1, -1, -1)]
                // The diagonal meets a circle at (1 - 1/√2) times its radius.
                let half = Int(min(rect.width, rect.height)) / 2
                // A square photo must have an unbroken outline inside the page.
                if exporting, min(left, right, top, bottom) > 0,
                   (left..<(w - right)).allSatisfy({ pixel($0, top) != page && pixel($0, h - bottom - 1) != page }),
                   (top..<(h - bottom)).allSatisfy({ pixel(left, $0) != page && pixel(w - right - 1, $0) != page }) {
                    return Card(rect: rect, radius: 0)
                }
                // A tight capture can shave a pixel or two off one side.
                let samples = corners.prefix(exporting ? 4 : 1)
                let diagonals = samples.compactMap { x, y, dx, dy in
                    (0..<half).first { pixel(x + $0 * dx, y + $0 * dy) != page }
                }
                guard diagonals.count == samples.count, let d = diagonals.min(), d >= 2 else { return nil }
                let mean = CGFloat(diagonals.reduce(0, +)) / CGFloat(diagonals.count)
                let radius = (mean + 0.5) / (1 - 1 / CGFloat(2).squareRoot())
                guard radius <= CGFloat(half) + 2 else { return nil }
                // Between the arcs the sides are unbroken. A word has gaps there, and a round logo can.
                let bend = Int(radius.rounded(.up)) + 1
                if exporting {
                    let midX = Int(rect.midX), midY = Int(rect.midY)
                    let across = min(midX - 1, left + bend)..<max(midX + 1, w - right - bend)
                    let down = min(midY - 1, top + bend)..<max(midY + 1, h - bottom - bend)
                    guard across.allSatisfy({ pixel($0, top) != page && pixel($0, h - bottom - 1) != page }),
                          down.allSatisfy({ pixel(left, $0) != page && pixel(w - right - 1, $0) != page }) else { return nil }
                }
                // Trace both halves of each arc. The first non-page pixel on every scan line must be
                // near the same circle. What is cleared follows the outline itself.
                let slack = max(2, radius * 0.1)
                for (x, y, dx, dy) in corners {
                    for i in 0...d {
                        func follows(_ at: (Int) -> Pixel) -> Bool {
                            guard let j = (0...Int(radius)).first(where: { at($0) != page }) else { return false }
                            return abs(hypot(radius - CGFloat(i) - 0.5, radius - CGFloat(j) - 0.5) - radius) <= slack
                        }
                        guard follows({ pixel(x + $0 * dx, y + i * dy) }),
                              follows({ pixel(x + i * dx, y + $0 * dy) }) else { return nil }
                    }
                }
                return Card(rect: rect, radius: min(CGFloat(half), radius))
            }
        }
    }
}
