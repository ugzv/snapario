import CoreGraphics
import Foundation

/// Coverage of a screenshot subject. A pixel with the page color can belong
/// to the subject. Only the background connected to the outside can be removed.
final class SubjectMask {
    typealias Pixel = SIMD4<UInt8>
    let width: Int
    let height: Int
    private var coverage: [UInt8]

    init(width: Int, height: Int) {
        self.width = width
        self.height = height
        coverage = Array(repeating: 255, count: width * height)
    }

    private func neighbors(_ i: Int, _ visit: (Int) -> Void) {
        if i % width > 0 { visit(i - 1) }
        if i % width < width - 1 { visit(i + 1) }
        if i >= width { visit(i - width) }
        if i < coverage.count - width { visit(i + width) }
    }

    /// Mark each pixel once, including rejected edge pixels.
    func removeExterior(through background: (Int) -> Bool) {
        var pending = [0]
        coverage[0] = 0
        while let i = pending.popLast() {
            neighbors(i) { j in
                guard coverage[j] == 255 else { return }
                if background(j) {
                    coverage[j] = 0
                    pending.append(j)
                } else {
                    coverage[j] = 254
                }
            }
        }
    }

    enum Outline {
        case sharp
        case uncertain
        case soft(SubjectMask, Card)
    }

    /// A cast shadow changes gradually as we move in from the page. A
    /// control's edge changes sharply, even when its center is pure white.
    static func outline(in image: CGImage) -> Outline {
        let w = image.width, h = image.height, stride = image.bytesPerRow
        guard min(w, h) >= 24, image.bitsPerPixel == 32, stride >= w * 4,
              let data = image.dataProvider?.data as Data?, data.count >= (h - 1) * stride + w * 4 else { return .sharp }
        return data.withUnsafeBytes { bytes in
            func pixel(_ i: Int) -> Pixel {
                bytes.loadUnaligned(fromByteOffset: i / w * stride + i % w * 4, as: Pixel.self)
            }
            let page = pixel(0)
            if page == .zero && [.premultipliedFirst, .premultipliedLast, .first, .last].contains(image.alphaInfo) {
                return .sharp
            }
            guard pixel(w - 1) == page, pixel(w * h - w) == page, pixel(w * h - 1) == page else { return .sharp }
            func distance(_ i: Int) -> Int {
                let delta = SIMD4<Int16>(clamping: pixel(i)) &- SIMD4<Int16>(clamping: page)
                return Int(max(delta.max(), -delta.min()))
            }

            // Prefer a lossless edge for crisp screenshots. Look for a ramp
            // of faint tones outside the outline on several independent rays.
            func ramp(_ start: Int, _ step: Int, _ length: Int) -> Bool {
                var faint = 0
                for d in 0..<(length / 4) {
                    let value = distance(start + d * step)
                    if value >= 10 { return faint >= 3 }
                    faint = value > 0 ? faint + 1 : 0
                }
                return false
            }
            var ramps = 0
            for n in 1...3 {
                let x = w * n / 4, y = h * n / 4
                if ramp(x, w, h) { ramps += 1 }
                if ramp((h - 1) * w + x, -w, h) { ramps += 1 }
                if ramp(y * w, 1, w) { ramps += 1 }
                if ramp(y * w + w - 1, -1, w) { ramps += 1 }
            }
            guard ramps >= 3 else { return .sharp }
            let mask = SubjectMask(width: w, height: h)
            mask.removeExterior { i in
                let value = distance(i)
                if value < 9 { return true }
                guard value < 40, i % w >= 2, i % w < w - 2, i >= 2 * w, i < w * (h - 2) else { return false }
                let nearby = min(distance(i - 2), distance(i + 2), distance(i - 2 * w), distance(i + 2 * w))
                return value - nearby < 9
            }
            guard let bounds = mask.singleSubject(distance: distance) else { return .uncertain }
            return .soft(mask, bounds)
        }
    }

    /// Reject leaking outlines, isolated text and extra marks in the margin.
    private func singleSubject(distance: (Int) -> Int) -> Card? {
        guard let start = coverage.firstIndex(where: { $0 != 0 }) else { return nil }
        var seen = coverage
        var pending = [start]
        seen[start] = 0
        var count = 0, left = width, right = 0, top = height, bottom = 0
        while let i = pending.popLast() {
            let x = i % width, y = i / width
            left = min(left, x)
            right = max(right, x)
            top = min(top, y)
            bottom = max(bottom, y)
            count += 1
            neighbors(i) { j in
                if seen[j] != 0 { seen[j] = 0; pending.append(j) }
            }
        }
        let w = right - left + 1, h = bottom - top + 1
        guard left > 0, top > 0, right < width - 1, bottom < height - 1,
              w * 5 >= width * 3, h * 5 >= height * 3, count * 2 > w * h,
              !seen.contains(where: { $0 != 0 }) else { return nil }
        let rect = CGRect(x: left, y: top, width: w, height: h)
        // A rounded rectangle loses (4 - π)r² of its area to the corners.
        // Smooth a noisy contour only if the entire edge agrees with that fit.
        let radius = sqrt(CGFloat(w * h - count) / (4 - .pi))
        if radius >= 2, radius <= min(rect.width, rect.height) / 2,
           coverage.indices.allSatisfy({ i in
               guard coverage[i] == 254 else { return true }
               let dx = max(0, abs(CGFloat(i % width) + 0.5 - rect.midX) - rect.width / 2 + radius)
               let dy = max(0, abs(CGFloat(i / width) + 0.5 - rect.midY) - rect.height / 2 + radius)
               // Allow two pixels of shadow noise plus subpixel rounding.
               return abs(hypot(dx, dy) - (radius - 0.5)) <= 2.5
           }) {
            // A cast shadow can merge with one side of a faint rim. Follow
            // it to the first contrast peak shared by the straight edge.
            func inset(_ middle: Int, along: Int, inward: Int, length: Int) -> Int {
                let span = (length - 2 * Int(ceil(radius))) / 4
                guard span >= 2 else { return 0 }
                for d in 0..<2 {
                    for offset in -span...span {
                        let i = middle + offset * along + d * inward
                        let outer = distance(i), inner = distance(i + inward)
                        guard inner < 40, inner > outer + 2 else { return d }
                    }
                }
                return 2
            }
            let midX = left + w / 2, midY = (top + h / 2) * width
            let x0 = left + inset(midY + left, along: width, inward: 1, length: h)
            let x1 = right - inset(midY + right, along: width, inward: -1, length: h)
            let y0 = top + inset(top * width + midX, along: 1, inward: width, length: w)
            let y1 = bottom - inset(bottom * width + midX, along: 1, inward: -width, length: w)
            let fit = CGRect(x: x0, y: y0, width: x1 - x0 + 1, height: y1 - y0 + 1)
            return Card(rect: fit, radius: min(radius, fit.width / 2, fit.height / 2))
        }
        return Card(rect: rect.insetBy(dx: -1, dy: -1), radius: 0)
    }

    /// Feather just the transition band. Preserve every covered interior
    /// pixel, including lettering and highlights that match the background.
    func apply(to pixels: UnsafeMutablePointer<Pixel>) {
        for i in coverage.indices where coverage[i] != 255 {
            let x = i % width, y = i / width
            guard x > 0, x < width - 1, y > 0, y < height - 1 else { pixels[i] = .zero; continue }
            var weight = 0
            for row in -1...1 {
                for col in -1...1 where coverage[i + row * width + col] != 0 {
                    weight += (row == 0 ? 2 : 1) * (col == 0 ? 2 : 1)
                }
            }
            pixels[i] = SIMD4<UInt8>((SIMD4<Float>(pixels[i]) * (Float(weight) / 16)).rounded(.toNearestOrAwayFromZero))
        }
    }
}
