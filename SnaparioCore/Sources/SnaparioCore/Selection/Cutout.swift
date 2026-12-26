import CoreGraphics
import Foundation

/// Finds the subject of a capture, a card or a photo with round corners, and takes the page round
/// it away.
public extension CaptureFrame {
    /// Selections retain the source coordinates for notes. Exports crop to the
    /// same matte before sizing the frame and placing the shadow.
    func selectionCutout(in image: CGImage) -> (image: CGImage, radius: CGFloat)? {
        cutout(in: image, exporting: false).map { ($0.image, $0.radius) }
    }

    func exportCutout(in image: CGImage) -> (image: CGImage, rect: CGRect)? {
        cutout(in: image, exporting: true).map { ($0.image, $0.rect) }
    }

    private func cutout(in image: CGImage, exporting: Bool) -> (image: CGImage, rect: CGRect, radius: CGFloat)? {
        // The page round the corners is never part of the picture, on any background.
        guard rounding == nil, min(image.width, image.height) >= 16 else { return nil }
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let selection = exporting ? nil : Self.copyPixels(image)
        guard let source = exporting ? image : selection?.makeImage() else { return nil }
        if let cut = Self.fittedCutout(in: source, exporting: exporting) { return cut }
        switch SubjectMask.outline(in: source) {
        case .soft(let mask, let fit):
            guard let context = selection ?? Self.copyPixels(source), let data = context.data else { return nil }
            let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
            guard pixels[0].w == 255 else { return nil }
            if fit.radius > 0 {
                let rect = CGRect(x: fit.rect.minX, y: bounds.height - fit.rect.maxY,
                                  width: fit.rect.width, height: fit.rect.height)
                context.addRect(bounds)
                context.addPath(CGPath(roundedRect: rect, cornerWidth: fit.radius, cornerHeight: fit.radius, transform: nil))
                context.clip(using: .evenOdd)
                context.clear(bounds)
            } else {
                mask.apply(to: pixels)
            }
            guard let result = context.makeImage() else { return nil }
            let area = exporting ? fit.rect : bounds
            return result.cropping(to: area).map { ($0, area, fit.radius) }
        case .uncertain: return nil
        case .sharp: break
        }
        guard let cards = Card.find(in: source, exporting: exporting), let fit = cards.first else {
            if let avatar = avatarCutout(in: source) { return (avatar, bounds, 0) }
            if let cut = Self.outlineCutout(in: source, exporting: exporting) { return cut }
            guard exporting, let edges = PhotoEdges.find(in: source) else { return nil }
            return edges.cut(from: source).map { ($0, edges.rect, edges.radius) }
        }
        if let selection {
            return Self.isolate(fit, in: selection).map { ($0.image, bounds, $0.radius) }
        }
        if cards.count > 1 { return Self.gridCutout(in: image, cards: cards) }
        guard let crop = image.cropping(to: fit.rect) else { return nil }
        if fit.radius == 0 { return (crop, fit.rect, 0) }
        guard let context = Self.copyPixels(crop), let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        let rect = CGRect(origin: .zero, size: fit.rect.size)
        let rim = Self.rimColor(pixels, stride: crop.width, rect: rect, allowPair: true)
        guard pixels[0].w == 255 || pixels[0].w == 0 else { return nil }
        if let line = Hairline.find(pixels, stride: crop.width, rect: rect, radius: fit.radius,
                                    cut: Hairline.cut(fit.rect, in: bounds)) {
            let inner = line.inner(rect)
            line.clearCorners(pixels, stride: crop.width, photo: inner)
            let area = inner.offsetBy(dx: fit.rect.minX, dy: fit.rect.minY)
            return context.makeImage()?.cropping(to: inner).map { ($0, area, line.radius) }
        }
        if let rim, let fixed = Self.completeBorder(of: context, pixels: pixels, rim: rim, radius: fit.radius,
                                                     crop: fit.rect, bounds: bounds) {
            return (fixed, fit.rect, fit.radius)
        }
        if pixels[0].w == 255 {
            Self.clearCorners(pixels, stride: crop.width, rect: rect, radius: fit.radius, rim: rim)
        }
        return context.makeImage().map { ($0, fit.rect, fit.radius) }
    }

    /// A box that is measured with certainty, which the ways below only come near to.
    private static func fittedCutout(in image: CGImage, exporting: Bool) -> (image: CGImage, rect: CGRect, radius: CGFloat)? {
        guard let context = copyPixels(image), let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        let grid = PixelGrid(width: context.width, height: context.height, pixels: pixels)
        let bounds = CGRect(x: 0, y: 0, width: grid.width, height: grid.height)
        guard [0, grid.width - 1, grid.width * (grid.height - 1), grid.width * grid.height - 1].allSatisfy({ pixels[$0].w == 255 }),
              let box = FittedBox.find(in: grid) else { return nil }
        // A thin line round a photo goes with the page.
        if box.wide > 0, Hairline.find(pixels, stride: grid.width, rect: box.rect.integral.intersection(bounds), radius: box.radii.max() ?? 0,
                                       cut: Hairline.cut(box.rect, in: bounds)) != nil { return nil }
        // A margin someone dragged is theirs until the picture is shared.
        guard exporting || box.rect.insetBy(dx: -2, dy: -2).contains(bounds) else { return nil }
        return box.cut(from: grid, space: context.colorSpace, whole: !exporting).map { ($0.image, $0.rect, box.radii.max() ?? 0) }
    }

    /// On a page of more than one colour, as a wallpaper, only the thing's own outline can be followed.
    private static func outlineCutout(in image: CGImage, exporting: Bool) -> (image: CGImage, rect: CGRect, radius: CGFloat)? {
        guard let context = copyPixels(image), let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        let grid = PixelGrid(width: context.width, height: context.height, pixels: pixels)
        let bounds = CGRect(x: 0, y: 0, width: grid.width, height: grid.height)
        guard [0, grid.width - 1, grid.width * (grid.height - 1), grid.width * grid.height - 1].allSatisfy({ pixels[$0].w == 255 }) else { return nil }
        let rect: CGRect, radius: CGFloat
        let box = RoundedOutline.find(in: grid)
        if let box, box.miss < 0.004 {
            box.clear(pixels, in: grid)
            (rect, radius) = (box.rect, box.radii.max() ?? 0)
        } else if let shape = FillOutline.find(in: grid) {
            // Not a circle's corners, or a tail: the edge is followed as it is.
            shape.apply(to: pixels)
            (rect, radius) = (shape.rect, box?.radii.max() ?? 0)
        } else if let box {
            box.clear(pixels, in: grid)
            (rect, radius) = (box.rect, box.radii.max() ?? 0)
        } else {
            return nil
        }
        // A margin someone dragged is theirs until the picture is shared.
        guard exporting || rect.insetBy(dx: -2, dy: -2).contains(bounds), let result = context.makeImage() else { return nil }
        return exporting ? result.cropping(to: rect).map { ($0, rect, radius) } : (result, bounds, radius)
    }

    private static func isolate(_ fit: Card, in context: CGContext) -> (image: CGImage, radius: CGFloat)? {
        guard let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        guard pixels[0].w == 255 else { return nil }
        let w = context.width, h = context.height
        let bounds = CGRect(x: 0, y: 0, width: w, height: h)
        let line = Hairline.find(pixels, stride: w, rect: fit.rect, radius: fit.radius, cut: Hairline.cut(fit.rect, in: bounds))
        let card = line?.inner(fit.rect) ?? fit.rect
        let left = Int(card.minX), right = Int(card.maxX)
        let top = Int(card.minY), bottom = Int(card.maxY)
        if left > 0 || top > 0 || right < w || bottom < h {
            for y in 0..<h {
                let row = pixels.advanced(by: y * w)
                if y < top || y >= bottom {
                    row.update(repeating: .zero, count: w)
                } else {
                    row.update(repeating: .zero, count: left)
                    row.advanced(by: right).update(repeating: .zero, count: w - right)
                }
            }
        }
        if let line {
            line.clearCorners(pixels, stride: w, photo: card)
            return context.makeImage().map { ($0, line.radius) }
        }
        let rim = Self.rimColor(pixels, stride: w, rect: fit.rect)
        Self.clearCorners(pixels, stride: w, rect: fit.rect, radius: fit.radius, rim: rim)
        return context.makeImage().map { ($0, fit.radius) }
    }

    /// A status badge breaks the circular outline. Keep both pieces by
    /// clearing only solid page pixels reachable from the outside.
    func avatarCutout(in image: CGImage) -> CGImage? {
        let w = image.width, h = image.height
        guard rounding == nil, (32...512).contains(w), abs(w - h) <= w / 10,
              let context = Self.copyPixels(image), let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        let page = pixels[0]
        guard page.w == 255, (0..<w).allSatisfy({ pixels[$0] == page && pixels[(h - 1) * w + $0] == page }),
              (0..<h).allSatisfy({ pixels[$0 * w] == page && pixels[$0 * w + w - 1] == page }) else { return nil }

        // Fit a circle to the middle row and column. Only one quadrant can
        // depart from that outline, where the badge overlaps the portrait.
        func span(_ length: Int, _ inside: (Int) -> Bool) -> ClosedRange<Int>? {
            guard let first = (0..<length).first(where: inside), let last = (0..<length).last(where: inside) else { return nil }
            return first...last
        }
        guard let row = span(w, { pixels[h / 2 * w + $0] != page }),
              let column = span(h, { pixels[$0 * w + w / 2] != page }),
              row.count > w * 3 / 4, column.count > h * 3 / 4,
              abs(row.count - column.count) <= 2 else { return nil }
        let cx = (row.lowerBound + row.upperBound) / 2, cy = (column.lowerBound + column.upperBound) / 2
        let diagonal = Int((Double(row.count) / 8.0.squareRoot()).rounded())
        guard min(cx, cy, w - 1 - cx, h - 1 - cy) >= diagonal + 2 else { return nil }
        let quadrants = [1, -1].flatMap { x in [x * w + 1, x * w - 1] }
        let matches = quadrants.filter { step in
            let start = cy * w + cx
            return pixels[start + step * (diagonal - 2)] != page && pixels[start + step * (diagonal + 2)] == page
        }
        guard matches.count >= 3 else { return nil }
        let mask = SubjectMask(width: w, height: h)
        mask.removeExterior { pixels[$0] == page }
        mask.apply(to: pixels)
        return context.makeImage()
    }

    private static func gridCutout(in image: CGImage, cards: [Card]) -> (image: CGImage, rect: CGRect, radius: CGFloat)? {
        let bounds = cards.reduce(CGRect.null) { $0.union($1.rect) }
        guard let crop = image.cropping(to: bounds), let context = copyPixels(crop), let data = context.data else { return nil }
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        let canvas = CGRect(origin: .zero, size: bounds.size)
        context.addRect(canvas)
        for card in cards {
            let rect = card.rect.offsetBy(dx: -bounds.minX, dy: -bounds.minY)
            let rim = rimColor(pixels, stride: crop.width, rect: rect)
            clearCorners(pixels, stride: crop.width, rect: rect, radius: card.radius, rim: rim)
            context.addRect(CGRect(x: rect.minX, y: canvas.height - rect.maxY, width: rect.width, height: rect.height))
        }
        // Clear only the gutters. Matching colors inside a photo stay opaque.
        context.clip(using: .evenOdd)
        context.clear(canvas)
        return context.makeImage().map { ($0, bounds, 0) }
    }

    /// A tight drag can stop partway through a thin outline. Extend only
    /// the missing strips outside the capture, never paint over the photo.
    private static func completeBorder(of image: CGContext, pixels: UnsafePointer<SIMD4<UInt8>>,
                                       rim: SIMD4<UInt8>, radius: CGFloat, crop: CGRect, bounds: CGRect)
        -> CGImage? {
        let w = image.width, h = image.height
        let skip = Int(ceil(radius)) + 2
        guard min(w, h) > 4 * skip else { return nil }
        func thickness(_ length: Int, _ offset: (Int, Int) -> Int) -> Int {
            (0...4).first { d in
                !(skip..<(length - skip)).allSatisfy { pixels[offset($0, d)] == rim }
            } ?? 5
        }
        let top = thickness(w) { $1 * w + $0 }, bottom = thickness(w) { (h - 1 - $1) * w + $0 }
        let left = thickness(h) { $0 * w + $1 }, right = thickness(h) { $0 * w + w - 1 - $1 }
        let full = max(top, bottom, left, right)
        guard (1...4).contains(full), min(top, bottom, left, right) < full,
              top == full || crop.minY == bounds.minY, bottom == full || crop.maxY == bounds.maxY,
              left == full || crop.minX == bounds.minX, right == full || crop.maxX == bounds.maxX else { return nil }
        let missingRows = top == 0 && bottom == 0 && left == full && right == full
        let missingColumns = left == 0 && right == 0 && top == full && bottom == full
        let intactCorner = max(top, bottom) == full && max(left, right) == full
            && [top, bottom, left, right].count(where: { $0 > 0 }) >= 3
        guard intactCorner || missingRows || missingColumns else { return nil }
        let extraX = 2 * full - left - right, extraY = 2 * full - top - bottom
        let width = w + extraX, height = h + extraY
        guard let result = CGContext.rgba(width, height, space: image.colorSpace), let data = result.data else { return nil }
        let output = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        // Mirror the intact border. If two opposite edges are missing, the
        // other half of the same curve is across the diagonal.
        let page = pixels[0]
        func edge(_ x: Int, _ y: Int) -> SIMD4<UInt8> {
            let dx = min(x, width - x - 1), dy = min(y, height - y - 1)
            guard max(dx, dy) < skip + full else { return rim }
            let sample: SIMD4<UInt8>
            if missingRows {
                sample = dx < full ? page : pixels[(dx - full) * w + dy]
            } else if missingColumns {
                sample = dy < full ? page : pixels[dx * w + dy - full]
            } else {
                let sx = left == full ? dx : w - dx - 1, sy = top == full ? dy : h - dy - 1
                sample = pixels[sy * w + sx]
            }
            if page.w == 0 {
                return SIMD4<UInt8>((SIMD4<Float>(rim) * (Float(sample.w) / 255)).rounded(.toNearestOrAwayFromZero))
            }
            return sample == page || unblend(sample, from: page, toward: rim).w < 255 ? sample : rim
        }
        let x0 = full - left, y0 = full - top
        for y in 0..<height {
            if y < y0 || y >= y0 + h {
                for x in 0..<width { output[y * width + x] = edge(x, y) }
            } else {
                output.advanced(by: y * width + x0).update(from: pixels.advanced(by: (y - y0) * w), count: w)
                for x in 0..<x0 { output[y * width + x] = edge(x, y) }
                for x in (x0 + w)..<width { output[y * width + x] = edge(x, y) }
            }
        }
        // Recover alpha after filling the outline, so pale photo pixels
        // touching the drag boundary cannot be mistaken for page tint.
        let restored = radius + CGFloat(extraX + extraY) / 2
        if page.w == 255 {
            clearCorners(output, stride: width, rect: CGRect(x: 0, y: 0, width: width, height: height),
                         radius: restored, rim: rim)
        }
        return result.makeImage()
    }

    /// A crop can still have the backing store and stride of the entire display. A copy does not.
    private static func copyPixels(_ image: CGImage) -> CGContext? {
        image.colorSpace?.model == .rgb ? image.canvas() : nil
    }

    private static func rimColor(_ pixels: UnsafePointer<SIMD4<UInt8>>, stride w: Int, rect: CGRect,
                                 allowPair: Bool = false) -> SIMD4<UInt8>? {
        let left = Int(rect.minX), right = Int(rect.maxX)
        let top = Int(rect.minY), bottom = Int(rect.maxY)
        let page = pixels[top * w + left]
        // A thin solid rim can look like a blend of the page and a dark
        // photo. Use the rim itself as the reference when three sides agree.
        let midX = Int(rect.midX), midY = Int(rect.midY)
        let sides = [pixels[top * w + midX], pixels[(bottom - 1) * w + midX],
                     pixels[midY * w + left], pixels[midY * w + right - 1]]
        if let rim = sides.first(where: { color in color.w == 255 && color != page && sides.count { $0 == color } >= 3 }) {
            return rim
        }
        guard allowPair else { return nil }
        for i in [0, 2] where sides[i] == sides[i + 1] && sides[i].w == 255 && sides[i] != page {
            let inside = i == 0 ? pixels[(top + 4) * w + midX] : pixels[midY * w + left + 4]
            if inside != sides[i] { return sides[i] }
        }
        return nil
    }

    private static func clearCorners(_ pixels: UnsafeMutablePointer<SIMD4<UInt8>>, stride w: Int, rect: CGRect,
                                     radius: CGFloat, rim: SIMD4<UInt8>?) {
        let left = Int(rect.minX), right = Int(rect.maxX)
        let top = Int(rect.minY), bottom = Int(rect.maxY)
        let page = pixels[top * w + left]
        // Approach from the nearer side of each arc. At the top of a curve
        // many pixels in one row are blended, but only one or two per column.
        let reach = min(Int(ceil(radius)) + 2, min(right - left, bottom - top) / 2)
        for (x, dx) in [(left, 1), (right - 1, -1)] {
            for (y, dy) in [(top, w), (bottom - 1, -w)] {
                let corner = y * w + x
                for d in 0..<reach {
                    for (along, inward) in [(dx, dy), (dy, dx)] {
                        // Past the edge, the page's colour is the card's own.
                        var covered: UInt8 = 0
                        for i in 0...d {
                            // Well inside the curve, the page's colour is the card's own too.
                            let a = radius - CGFloat(d) - 0.5, b = radius - CGFloat(i) - 0.5
                            guard a <= 0 || b <= 0 ? i < 2 : hypot(a, b) > radius * 0.9 - 3 else { break }
                            let j = corner + d * along + i * inward
                            if pixels[j] == page, covered == 0 { pixels[j] = .zero; continue }
                            guard pixels[j].w == 255 else { break }
                            let next = rim ?? pixels[j + dx + dy]
                            let recovered = Self.unblend(pixels[j], from: page, toward: next)
                            if recovered == pixels[j] || recovered.w < covered && rim != nil { break }
                            pixels[j] = recovered
                            covered = recovered.w
                        }
                    }
                }
            }
        }
    }

    /// Recover coverage only when the edge is a blend of the page and its neighbour.
    private static func unblend(_ pixel: SIMD4<UInt8>, from page: SIMD4<UInt8>, toward next: SIMD4<UInt8>) -> SIMD4<UInt8> {
        guard pixel.w == 255, next.w == 255 else { return pixel }
        let inside = SIMD4<Float>(next), delta = inside - SIMD4<Float>(page)
        let edge = SIMD4<Float>(pixel) - SIMD4<Float>(page)
        let length = (delta * delta).sum()
        guard length > 100 else { return pixel }
        let alpha = (edge * delta).sum() / length
        let residual = edge - delta * alpha
        guard alpha > 0, alpha < 1, (residual * residual).sum() < 12 else { return pixel }
        return SIMD4<UInt8>((inside * alpha).rounded(.toNearestOrAwayFromZero))
    }

    /// Check only the triangles around the proposed arcs, in the covered copy.
    /// Each corner can have its own tint, but no text, lines or cutouts.
    internal static func hasPlainCorners(_ image: CGImage, radius: CGFloat) -> Bool {
        let side = Int(ceil(radius)) + 1
        guard let tile = CGContext.rgba(side, side), let data = tile.data else { return false }
        tile.setBlendMode(.copy)
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        for left in [0, image.width - side] {
            for top in [0, image.height - side] {
                guard let corner = image.cropping(to: CGRect(x: left, y: top, width: side, height: side)) else { return false }
                tile.draw(corner, in: CGRect(x: 0, y: 0, width: side, height: side))
                func pixel(_ x: Int, _ y: Int) -> SIMD4<UInt8> {
                    pixels[(top == 0 ? y : side - 1 - y) * side + (left == 0 ? x : side - 1 - x)]
                }
                let base = pixel(0, 0)
                for y in 0..<side {
                    for x in 0..<(side - y) {
                        let p = pixel(x, y)
                        guard p.w == 255, abs(Int(p.x) - Int(base.x)) <= 5,
                              abs(Int(p.y) - Int(base.y)) <= 5, abs(Int(p.z) - Int(base.z)) <= 5 else { return false }
                    }
                }
            }
        }
        return true
    }
}
