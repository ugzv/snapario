import CoreGraphics

public extension CGImage {
    /// This picture of a window alone, with the colours the screen showed for it. Glass takes its
    /// colour from what is behind it, so alone it comes out grey. The outline stays the window's
    /// own, and so does what the screen does not show: past its edge, and under `covers`.
    ///
    /// `origin` is the window's top left on the screen's picture, and `covers` what lies in front
    /// of it there. Both count the screen's pixels from its top left.
    func coloured(from screen: CGImage, at origin: CGPoint, except covers: [CGRect] = []) -> CGImage? {
        guard let canvas = canvas() else { return nil }
        let bounds = CGRect(x: 0, y: 0, width: width, height: height)
        // The canvas counts from the bottom.
        func placed(_ rect: CGRect) -> CGRect {
            CGRect(x: rect.minX - origin.x, y: bounds.height - (rect.maxY - origin.y), width: rect.width, height: rect.height)
        }
        for cover in covers.map({ placed($0).intersection(bounds) }) where !cover.isEmpty {
            canvas.addRects([bounds, cover])
            canvas.clip(using: .evenOdd)
        }
        canvas.interpolationQuality = .none
        // Paints over what is there and keeps how see-through each pixel is.
        canvas.setBlendMode(.sourceAtop)
        canvas.draw(screen, in: placed(CGRect(x: 0, y: 0, width: screen.width, height: screen.height)))
        return canvas.makeImage()
    }

    /// Whether something else lay over a window at `box`, such as a notification. This is what the
    /// screen showed there with a little room round it, and `window` the same part of the window's own
    /// picture. `box` is in shares of both. A button lit under the pointer is still the same button.
    func isCovered(over window: CGImage, at box: CGRect) -> Bool {
        let side = 96
        guard let seen = rgbaBytes(width: side, height: side), let own = window.rgbaBytes(width: side, height: side) else { return false }
        var (inside, outside, changed, moved) = (0, 0, 0, 0), pairs: [(Double, Double)] = []
        for y in 0..<side {
            for x in 0..<side {
                let at = (y * side + x) * 4, apart = (0..<3).map { abs(Int(seen[at + $0]) - Int(own[at + $0])) }.max()!
                if box.contains(CGPoint(x: (Double(x) + 0.5) / Double(side), y: (Double(y) + 0.5) / Double(side))) {
                    inside += 1
                    if apart > 24 { changed += 1 }
                    func light(_ of: [UInt8]) -> Double { Double(of[at]) * 0.3 + Double(of[at + 1]) * 0.59 + Double(of[at + 2]) * 0.11 }
                    pairs.append((light(seen), light(own)))
                } else {
                    outside += 1
                    // Its shadow may lie there.
                    if apart > 60 { moved += 1 }
                }
            }
        }
        guard inside > 0, outside > 0, changed * 12 > inside, moved * 8 < outside else { return false }
        // The same thing in other colours goes up and down in the same places.
        let count = Double(pairs.count), (a, b) = (pairs.map(\.0).reduce(0, +) / count, pairs.map(\.1).reduce(0, +) / count)
        let both = pairs.map { ($0.0 - a) * ($0.1 - b) }.reduce(0, +)
        let (one, other) = (pairs.map { ($0.0 - a) * ($0.0 - a) }.reduce(0, +), pairs.map { ($0.1 - b) * ($0.1 - b) }.reduce(0, +))
        guard one > count || other > count else { return false }
        return min(one, other) < count || both < 0.5 * (one * other).squareRoot()
    }

    /// This picture with others laid over it, each at a place in pixels from the top left.
    func with(_ parts: [(image: CGImage, at: CGRect)]) -> CGImage? {
        guard !parts.isEmpty else { return self }
        guard let canvas = canvas() else { return nil }
        canvas.interpolationQuality = .none
        for part in parts { canvas.draw(part.image, in: CGRect(x: part.at.minX, y: CGFloat(height) - part.at.maxY, width: part.at.width, height: part.at.height)) }
        return canvas.makeImage()
    }
}
