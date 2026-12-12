import AppKit
import CoreImage
import SnaparioCore

/// Decoration goes on the covered, annotated copy. Keep the saved pixels and
/// every annotation in the original coordinate system.
nonisolated enum WindowFrame {
    private static let ci = CIContext(options: [.cacheIntermediates: false])

    static func compose(_ image: CGImage, frame: CaptureFrame, wallpaper: CGImage?,
                        logo: CGImage?, footer: CGFloat) -> CGImage? {
        guard frame.decorated else { return image }
        guard let plan = frame.layout(for: CGSize(width: image.width, height: image.height), footer: footer) else { return nil }
        let canvas = CGRect(x: 0, y: 0, width: plan.size.width, height: plan.size.height - footer)
        guard let context = CGContext.rgba(Int(canvas.width), Int(canvas.height), space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
        context.interpolationQuality = .high
        background(frame, in: context, canvas: canvas, wallpaper: wallpaper, subject: image)
        let rect = plan.picture.offsetBy(dx: 0, dy: -footer)
        let short = min(rect.width, rect.height)
        let bezel = frame.device == true ? min(plan.gap * 0.6, short * 0.029) : 0
        let radius = frame.background == .clean ? 0 : max(frame.radius(shortSide: short), bezel * 3)
        let path = CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        context.saveGState()
        if frame.shadow, plan.gap > 0 {
            context.setShadow(offset: CGSize(width: 0, height: -plan.gap * 0.18), blur: plan.gap * (frame.softness ?? 0.62),
                              color: CGColor(gray: 0, alpha: frame.shadowStrength ?? 0.42))
        }
        // Give the shadow the same silhouette as the rounded crop or transparent window.
        context.beginTransparencyLayer(auxiliaryInfo: nil)
        if bezel > 0 {
            context.setFillColor(CGColor(gray: 0.09, alpha: 1))
            context.addPath(CGPath(roundedRect: rect.insetBy(dx: -bezel, dy: -bezel),
                                   cornerWidth: radius + bezel, cornerHeight: radius + bezel, transform: nil))
            context.fillPath()
        }
        if radius > 0 { context.addPath(path); context.clip() }
        context.draw(image, in: rect)
        if frame.background != .clean, let border = frame.border, border > 0 {
            context.addPath(path)
            context.setLineWidth(border * 2)
            context.setStrokeColor(CGColor(gray: frame.tone == .light ? 0 : 1, alpha: 0.5))
            context.strokePath()
        }
        context.endTransparencyLayer()
        context.restoreGState()
        if let logo {
            let ratio = min(canvas.width * 0.19 / CGFloat(logo.width), canvas.height * 0.09 / CGFloat(logo.height))
            let w = CGFloat(logo.width) * ratio, h = CGFloat(logo.height) * ratio
            let margin = min(canvas.width, canvas.height) * 0.035
            let position = frame.position ?? .bottomRight
            let left = position == .bottomLeft || position == .topLeft
            let top = position == .topLeft || position == .topRight
            context.setAlpha(frame.opacity ?? 0.85)
            context.draw(logo, in: CGRect(x: left ? margin : canvas.width - margin - w,
                                          y: top ? canvas.height - margin - h : margin, width: w, height: h))
        }
        return context.makeImage()
    }

    /// The gallery and full renderer share the same colors, crops and curves.
    static func background(_ frame: CaptureFrame, in context: CGContext, canvas: CGRect, wallpaper: CGImage?, subject: CGImage?) {
        guard frame.background != .transparent, frame.background != .clean else { context.clear(canvas); return }
        if (frame.background == .desktop || frame.background == .custom), let wallpaper {
            let picture: CGImage
            if let blur = frame.blur, blur > 0 {
                let input = CIImage(cgImage: wallpaper)
                let scale = min(1, 1500 / max(input.extent.width, input.extent.height))
                let small = input.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
                let soft = small.clampedToExtent().applyingGaussianBlur(sigma: blur * min(small.extent.width, small.extent.height))
                picture = ci.createCGImage(soft, from: small.extent) ?? wallpaper
            } else { picture = wallpaper }
            let fill = max(canvas.width / CGFloat(picture.width), canvas.height / CGFloat(picture.height))
            let width = CGFloat(picture.width) * fill, height = CGFloat(picture.height) * fill
            context.draw(picture, in: CGRect(x: (canvas.width - width) / 2, y: (canvas.height - height) / 2, width: width, height: height))
        } else if frame.background == .solid {
            context.setFillColor(rgb(frame.color ?? 0xff632d))
            context.fill(canvas)
        } else if let palette = colors(frame.background) {
            gradient(palette.map(rgb), context, canvas)
            if [.ember, .tide, .summit].contains(frame.background) {
                waves(frame.background, context, canvas)
            }
        } else if let subject {
            studio(around: subject, in: context, canvas: canvas)
        } else {
            gradient([rgb(0xffcc92), rgb(0xdf6a49), rgb(0x782d59)], context, canvas)
        }
        if let tone = frame.tone, tone != .natural {
            context.setFillColor(CGColor(gray: tone == .dark ? 0 : 1, alpha: 0.36))
            context.fill(canvas)
        }
    }

    private static func rgb(_ hex: UInt32) -> CGColor {
        CGColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
                blue: CGFloat(hex & 255) / 255, alpha: 1)
    }

    private static func colors(_ style: CaptureFrame.Background) -> [UInt32]? {
        switch style {
        case .ember: [0xffdc9e, 0xff7b3b, 0xc23436, 0x4a1853]
        case .tide: [0x9fe5dc, 0x27aab2, 0x13507a, 0x181844]
        case .summit: [0xffdebe, 0xc3b3f2, 0x7972ca, 0x34375e]
        case .sunset: [0xffcb76, 0xff807b, 0xb34783, 0x643a89]
        case .aurora: [0xa1ffce, 0x48ceba, 0x586bd4, 0x512476]
        case .ocean: [0xb4e3fb, 0x4fb5e7, 0x2457b0]
        case .midnight: [0x414769, 0x212640, 0x0d1020]
        case .peach: [0xffeed9, 0xffbd9c, 0xf3908c]
        default: nil
        }
    }

    private static func gradient(_ colors: [CGColor], _ context: CGContext, _ rect: CGRect) {
        guard let gradient = CGGradient(colorsSpace: context.colorSpace, colors: colors as CFArray, locations: nil) else { return }
        context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: rect.height), end: CGPoint(x: rect.width, y: 0), options: [])
    }

    private static func waves(_ style: CaptureFrame.Background, _ context: CGContext, _ rect: CGRect) {
        context.saveGState()
        defer { context.restoreGState() }
        context.scaleBy(x: rect.width, y: rect.height)
        for layer in 0..<4 {
            let t = CGFloat(layer) * 0.12
            context.move(to: .zero)
            context.addLine(to: CGPoint(x: 0, y: 0.58 - t))
            if style == .summit {
                for point in [CGPoint(x: 0.24, y: 0.77 - t), CGPoint(x: 0.48, y: 0.38 - t),
                              CGPoint(x: 0.82, y: 0.86 - t), CGPoint(x: 1, y: 0.6 - t)] { context.addLine(to: point) }
            } else {
                context.addCurve(to: CGPoint(x: 1, y: 0.95 - t * 1.7),
                                 control1: CGPoint(x: 0.27, y: (style == .tide ? 1.1 : -0.3) - t),
                                 control2: CGPoint(x: 0.7, y: 0.08 + t))
            }
            context.addLine(to: CGPoint(x: 1, y: 0))
            context.closePath()
            context.setFillColor(CGColor(gray: layer == 0 ? 1 : 0, alpha: layer == 0 ? 0.22 : 0.15))
            context.fillPath()
        }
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
