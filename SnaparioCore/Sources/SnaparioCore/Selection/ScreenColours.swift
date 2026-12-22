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
}
