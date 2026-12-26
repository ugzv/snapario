import AppKit
import SnaparioCore

nonisolated extension NSImage {
    /// How to show this site icon as an app tile, or nil when nothing is on it.
    var siteTile: SiteTile? {
        let side = SiteTile.side
        guard let canvas = CGContext.rgba(side, side, space: CGColorSpace(name: CGColorSpace.sRGB)), let data = canvas.data else { return nil }
        drawSmoothly(in: CGRect(x: 0, y: 0, width: side, height: side), on: canvas)
        return SiteTile((0..<side).flatMap { row in
            UnsafeRawBufferPointer(start: data + row * canvas.bytesPerRow, count: side * 4)
        })
    }

    /// Draws a site icon as an app tile, with light from above and a fine edge that keeps a white one
    /// apart from a white page.
    func drawSiteIcon(_ tile: SiteTile?, in rect: CGRect, on canvas: CGContext) {
        canvas.saveGState()
        defer { canvas.restoreGState() }
        let shape = CGMutablePath()
        shape.addLines(between: SiteTile.outline(in: rect))
        shape.closeSubpath()
        canvas.addPath(shape)
        canvas.clip()
        if let tile {
            func color(_ color: SiteTile.Color) -> CGColor { CGColor(srgbRed: color.x, green: color.y, blue: color.z, alpha: 1) }
            canvas.setFillColor(color(tile.plate))
            canvas.fill(rect)
            // The whole icon's side, so that its mark comes out at the tile's share and in the middle.
            let side = rect.width * tile.share / max(tile.mark.width, tile.mark.height)
            canvas.beginTransparencyLayer(auxiliaryInfo: nil)
            drawSmoothly(in: CGRect(x: rect.midX - tile.mark.midX * side, y: rect.midY - (1 - tile.mark.midY) * side, width: side, height: side), on: canvas)
            if let ink = tile.ink {
                canvas.setBlendMode(.sourceIn)
                canvas.setFillColor(color(ink))
                canvas.fill(rect)
            }
            canvas.endTransparencyLayer()
        } else { drawSmoothly(in: rect, on: canvas) }
        let shades = [CGColor(gray: 1, alpha: 0.13), CGColor(gray: 1, alpha: 0), CGColor(gray: 0, alpha: 0), CGColor(gray: 0, alpha: 0.07)]
        if let light = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.genericGrayGamma2_2), colors: shades as CFArray, locations: [0, 0.5, 0.5, 1]) {
            canvas.drawLinearGradient(light, start: CGPoint(x: 0, y: rect.maxY), end: CGPoint(x: 0, y: rect.minY), options: [])
        }
        // Half of each line is outside the clip.
        let line = max(1, rect.width / 66)
        for (gray, alpha, width) in [(1.0, 0.14, line * 4), (0.0, 0.16, line * 2)] {
            canvas.addPath(shape)
            canvas.setStrokeColor(CGColor(gray: gray, alpha: alpha))
            canvas.setLineWidth(width)
            canvas.strokePath()
        }
    }

    /// The icon as the shelf shows it.
    func siteTileImage() -> NSImage {
        let side = 64
        guard let canvas = CGContext.rgba(side, side, space: CGColorSpace(name: CGColorSpace.sRGB)) else { return self }
        drawSiteIcon(siteTile, in: CGRect(x: 0, y: 0, width: side, height: side), on: canvas)
        return canvas.makeImage().map { NSImage(cgImage: $0, size: CGSize(width: side / 2, height: side / 2)) } ?? self
    }

    private func drawSmoothly(in rect: CGRect, on canvas: CGContext) {
        guard size.width > 0, size.height > 0 else { return }
        let scale = min(rect.width / size.width, rect.height / size.height)
        let fitted = CGSize(width: size.width * scale, height: size.height * scale)
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        NSGraphicsContext.current = NSGraphicsContext(cgContext: canvas, flipped: false)
        NSGraphicsContext.current?.imageInterpolation = .high
        draw(in: CGRect(x: rect.midX - fitted.width / 2, y: rect.midY - fitted.height / 2, width: fitted.width, height: fitted.height))
    }
}
