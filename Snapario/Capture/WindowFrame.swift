import AppKit
import SnaparioCore

/// Decoration goes on the covered, annotated copy. Keep the saved pixels and
/// every annotation in the original coordinate system.
nonisolated enum WindowFrame {
    static func compose(_ image: CGImage, frame: CaptureFrame, wallpaper: CGImage?) -> CGImage? {
        let short = CGFloat(min(image.width, image.height))
        let inset = frame.inset(shortSide: short)
        guard inset > 0 else { return image }
        let w = image.width + 2 * Int(inset), h = image.height + 2 * Int(inset)
        guard let context = CGContext.rgba(w, h, space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
        let canvas = CGRect(x: 0, y: 0, width: w, height: h)
        if frame.background == .desktop, let wallpaper {
            let fill = max(canvas.width / CGFloat(wallpaper.width), canvas.height / CGFloat(wallpaper.height))
            let width = CGFloat(wallpaper.width) * fill, height = CGFloat(wallpaper.height) * fill
            context.interpolationQuality = .high
            context.draw(wallpaper, in: CGRect(x: (canvas.width - width) / 2, y: (canvas.height - height) / 2,
                                                width: width, height: height))
        } else {
            studio(around: image, in: context, canvas: canvas)
        }
        let rect = canvas.insetBy(dx: inset, dy: inset)
        let radius = frame.radius(shortSide: short)
        if frame.shadow {
            context.setShadow(offset: CGSize(width: 0, height: -inset * 0.18), blur: inset * 0.62,
                              color: CGColor(gray: 0, alpha: 0.42))
        }
        // Give the shadow the same silhouette as the rounded crop or transparent window.
        context.beginTransparencyLayer(auxiliaryInfo: nil)
        if radius > 0 {
            context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.clip()
        }
        context.draw(image, in: rect)
        context.endTransparencyLayer()
        return context.makeImage()
    }

    /// Pick the dominant saturated hue from a tiny sample. Neutral interfaces
    /// get a warm gradient. Use the covered picture even for this sample.
    private static func studio(around image: CGImage, in context: CGContext, canvas: CGRect) {
        let pixels = image.rgbaBytes(width: 20, height: 20, quality: .high) ?? []
        var hues = [CGFloat](repeating: 0, count: 24)
        var light: CGFloat = 0
        for i in stride(from: 0, to: pixels.count, by: 4) {
            let color = NSColor(srgbRed: CGFloat(pixels[i]) / 255, green: CGFloat(pixels[i + 1]) / 255,
                                blue: CGFloat(pixels[i + 2]) / 255, alpha: 1)
            light += color.brightnessComponent
            hues[Int(color.hueComponent * CGFloat(hues.count)) % hues.count] += color.saturationComponent * color.brightnessComponent
        }
        let strongest = hues.indices.max { hues[$0] < hues[$1] } ?? 0
        let hue = hues[strongest] < 4 ? 0.065 : CGFloat(strongest) / CGFloat(hues.count)
        let dark = light > 200
        func tint(_ shift: CGFloat, _ saturation: CGFloat, _ brightness: CGFloat) -> CGColor {
            NSColor(hue: (hue + shift + 1).truncatingRemainder(dividingBy: 1), saturation: saturation,
                    brightness: brightness, alpha: 1).cgColor
        }
        let colors = [tint(0.055, 0.32, dark ? 0.95 : 1), tint(0, 0.52, dark ? 0.76 : 0.94),
                      tint(-0.085, 0.63, dark ? 0.48 : 0.73)] as CFArray
        if let gradient = CGGradient(colorsSpace: context.colorSpace, colors: colors, locations: nil) {
            context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: canvas.height),
                                       end: CGPoint(x: canvas.width, y: 0), options: [])
        }
    }
}
