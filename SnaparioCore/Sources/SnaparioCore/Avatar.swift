import CoreGraphics

public extension CGRect {
    /// True when this profile picture belongs to the name in `name`: the name is level
    /// with it and starts just to its right, as in a feed or a chat, or ends some way to
    /// its left, as in an account menu with the picture at the far end of the row, or the
    /// name sits right under it, as on a profile page. Both rects are in pixels from the
    /// picture's top left.
    func isAvatar(of name: CGRect) -> Bool {
        let level = name.midY >= minY && name.midY <= maxY
        let after = name.minX >= maxX && name.minX - maxX <= width
        let before = name.maxX <= minX && minX - name.maxX <= width * Self.rowReach
        let under = name.minY >= maxY && name.minY - maxY <= height / 2 && name.minX <= maxX && name.maxX >= minX
        return level && (after || before) || under
    }

    /// How far to the right of a name its picture may sit on the same row, in picture widths.
    static let rowReach: CGFloat = 4
}

public extension CaptureFrame {
    /// A status badge breaks the circular outline. Keep both pieces by
    /// clearing only solid page pixels reachable from the outside.
    func avatarCutout(in image: CGImage) -> CGImage? {
        let w = image.width, h = image.height
        guard background == .adaptive, rounding == nil, device != true, (border ?? 0) == 0,
              (32...512).contains(w), abs(w - h) <= w / 10,
              let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                      space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = context.data else { return nil }
        context.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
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
        var pending = [0]
        pixels[0] = .zero
        while let i = pending.popLast() {
            for step in [-1, 1, -w, w] {
                let j = i + step, k = j + step
                guard (0..<w * h).contains(j) else { continue }
                if pixels[j] == page {
                    pixels[j] = .zero
                    pending.append(j)
                    continue
                }
                guard (0..<w * h).contains(k) else { continue }
                pixels[j] = Self.unblend(pixels[j], from: page, toward: pixels[k])
            }
        }
        return context.makeImage()
    }

    /// A frozen screen has the page baked into the curve. Verify all four
    /// arcs before removing anything, and keep the original pixel coordinates.
    func selectionCutout(in image: CGImage) -> (image: CGImage, radius: CGFloat)? {
        let w = image.width, h = image.height
        guard background == .adaptive, rounding == nil, min(w, h) >= 16,
              let space = image.colorSpace, space.model == .rgb,
              let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                      space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = context.data else { return nil }
        // A crop can still have the backing store and stride of the entire display.
        context.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        let page = pixels[0]
        guard page.w == 255 else { return nil }
        guard let fit = context.makeImage().flatMap(roundedSubject(in:)) else {
            return avatarCutout(in: image).map { ($0, 0) }
        }

        let left = Int(fit.rect.minX), right = Int(fit.rect.maxX)
        let top = Int(fit.rect.minY), bottom = Int(fit.rect.maxY)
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
        // Approach from the nearer side of each arc. At the top of a curve
        // many pixels in one row are blended, but only one or two per column.
        let reach = min(Int(ceil(fit.radius)) + 2, min(right - left, bottom - top) / 2)
        for (x, dx) in [(left, 1), (right - 1, -1)] {
            for (y, dy) in [(top, w), (bottom - 1, -w)] {
                let corner = y * w + x
                for d in 0..<reach {
                    for (along, inward) in [(dx, dy), (dy, dx)] {
                        for i in 0...d {
                            let j = corner + d * along + i * inward
                            if pixels[j] == page { pixels[j] = .zero; continue }
                            guard pixels[j].w == 255 else { break }
                            let next = pixels[j + dx + dy]
                            let recovered = Self.unblend(pixels[j], from: page, toward: next)
                            if recovered == pixels[j] { break }
                            pixels[j] = recovered
                        }
                    }
                }
            }
        }
        return context.makeImage().map { ($0, fit.radius) }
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
}
