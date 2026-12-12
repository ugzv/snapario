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
                // Undo the page color baked into the antialiased edge only
                // when it is a blend of the page and the next interior pixel.
                guard pixels[j].w == 255, (0..<w * h).contains(k), pixels[k].w == 255 else { continue }
                let inside = SIMD4<Float>(pixels[k]), delta = inside - SIMD4<Float>(page)
                let edge = SIMD4<Float>(pixels[j]) - SIMD4<Float>(page)
                let length = (delta * delta).sum()
                guard length > 100 else { continue }
                let alpha = (edge * delta).sum() / length
                let residual = edge - delta * alpha
                if alpha > 0, alpha < 1, (residual * residual).sum() < 12 {
                    pixels[j] = SIMD4<UInt8>((inside * alpha).rounded(.toNearestOrAwayFromZero))
                }
            }
        }
        return context.makeImage()
    }
}
