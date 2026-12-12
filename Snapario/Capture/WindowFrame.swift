import AppKit
import CoreImage
import SnaparioCore

/// Decoration goes on the covered, annotated copy. Keep the saved pixels and
/// every annotation in the original coordinate system.
nonisolated enum WindowFrame {
    private static let ci = CIContext(options: [.cacheIntermediates: false])

    static func compose(_ image: CGImage, frame: CaptureFrame, wallpaper: CGImage?,
                        logo: CGImage?, strip: CaptureStrip?) -> CGImage? {
        guard frame.decorated || strip != nil else { return image }
        let footer = strip?.height ?? 0
        guard let plan = frame.layout(for: CGSize(width: image.width, height: image.height), footer: footer) else { return nil }
        let canvas = CGRect(origin: .zero, size: plan.size)
        guard let context = CGContext.rgba(Int(canvas.width), Int(canvas.height), space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
        context.interpolationQuality = .high
        let content = CGRect(x: 0, y: footer, width: canvas.width, height: canvas.height - footer)
        context.saveGState()
        if let strip, !strip.integrated {
            context.clip(to: content)
            context.translateBy(x: 0, y: footer)
            background(frame, in: context, canvas: CGRect(origin: .zero, size: content.size), wallpaper: wallpaper, subject: image)
        } else {
            background(frame, in: context, canvas: canvas, wallpaper: wallpaper, subject: image, footer: footer)
        }
        context.restoreGState()
        let darkInk = strip?.prepareBackground(on: context)
        var rect = plan.picture
        var picture = image
        var detectedRadius: CGFloat?
        if let fit = frame.roundedSubject(in: image), let crop = image.cropping(to: fit.rect) {
            // Keep the original scale and centre the card on whole pixels.
            let scale = rect.width / CGFloat(image.width)
            let w = fit.rect.width * scale, h = fit.rect.height * scale
            rect = CGRect(x: floor(rect.midX - w / 2), y: floor(rect.midY - h / 2), width: w, height: h)
            picture = crop
            detectedRadius = fit.radius * scale
        } else if let cutout = frame.avatarCutout(in: image) {
            picture = cutout
            detectedRadius = 0
        }
        let short = min(rect.width, rect.height)
        let bezel = frame.device == true ? min(plan.gap * 0.6, short * 0.029) : 0
        let radius = frame.background == .clean ? 0 : max(detectedRadius ?? frame.radius(shortSide: short), bezel * 3)
        let path = CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        context.saveGState()
        if strip != nil { context.clip(to: content) }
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
        context.draw(picture, in: rect)
        if frame.background != .clean, let border = frame.border, border > 0 {
            context.addPath(path)
            context.setLineWidth(border * 2)
            context.setStrokeColor(CGColor(gray: frame.tone == .light ? 0 : 1, alpha: 0.5))
            context.strokePath()
        }
        context.endTransparencyLayer()
        context.restoreGState()
        if let logo {
            context.saveGState()
            let ratio = min(content.width * 0.19 / CGFloat(logo.width), content.height * 0.09 / CGFloat(logo.height))
            let w = CGFloat(logo.width) * ratio, h = CGFloat(logo.height) * ratio
            let margin = min(content.width, content.height) * 0.035
            let position = frame.position ?? .bottomRight
            let left = position == .bottomLeft || position == .topLeft
            let top = position == .topLeft || position == .topRight
            context.setAlpha(frame.opacity ?? 0.85)
            context.draw(logo, in: CGRect(x: left ? margin : canvas.width - margin - w,
                                          y: top ? content.maxY - margin - h : content.minY + margin, width: w, height: h))
            context.restoreGState()
        }
        if let strip, let darkInk {
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
            strip.draw(darkInk: darkInk)
            NSGraphicsContext.restoreGraphicsState()
        }
        return context.makeImage()
    }

    /// The gallery and full renderer share the same colors, crops and curves.
    static func background(_ frame: CaptureFrame, in context: CGContext, canvas: CGRect, wallpaper: CGImage?,
                           subject: CGImage?, footer: CGFloat = 0) {
        guard frame.background != .transparent, frame.background != .clean else { context.clear(canvas); return }
        if (frame.background == .desktop || frame.background == .custom), let wallpaper {
            if frame.background == .custom && wallpaper.alphaInfo != .none {
                context.setFillColor(rgb(0xfaf8f6))
                context.fill(canvas)
            }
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
        } else if frame.background == .adaptive {
            let side = 32
            let sample = subject?.rgbaBytes(width: side, height: side, quality: .high) ?? []
            let palette = AdaptivePalette(rgba: sample, side: side)
            adaptive(palette, in: context, canvas: canvas, footer: footer,
                     strength: frame.patternStrength ?? CaptureFrame.defaultPatternStrength)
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

    /// A complementary gradient with a soft highlight above the picture.
    private static func adaptive(_ palette: AdaptivePalette, in context: CGContext, canvas: CGRect,
                                 footer: CGFloat, strength: CGFloat) {
        func tint(_ offset: CGFloat, _ saturation: CGFloat, _ brightness: CGFloat) -> CGColor {
            return NSColor(hue: (palette.hue + offset + 1).truncatingRemainder(dividingBy: 1),
                           saturation: saturation, brightness: brightness, alpha: 1).cgColor
        }
        let stops = palette.dark
            ? [tint(-0.06, 0.64, 0.53), tint(0, 0.62, 0.36), tint(0.065, 0.49, 0.24)]
            : [tint(0.035, 0.19, 1), tint(-0.018, 0.34, 1), tint(-0.085, 0.29, 0.97)]
        gradient(stops, context, canvas)
        let light = palette.dark ? tint(0.09, 0.77, 0.81) : tint(-0.095, 0.51, 1)
        guard let start = light.copy(alpha: 0.78), let end = light.copy(alpha: 0),
              let radial = CGGradient(colorsSpace: context.colorSpace, colors: [start, end] as CFArray, locations: nil) else { return }
        context.saveGState()
        context.scaleBy(x: canvas.width, y: canvas.height)
        let center = CGPoint(x: 0.8, y: 1.12)
        context.drawRadialGradient(radial, startCenter: center, startRadius: 0, endCenter: center, endRadius: 0.83, options: [])
        context.restoreGState()
        if strength > 0 {
            let glow = palette.dark ? tint(-0.09, 0.76, 1) : tint(0.1, 0.48, 1)
            pattern(palette, in: context, canvas: canvas, footer: footer, strength: strength, glow: glow)
        }
    }

    /// Two opposing corners leave open space between them. Scale on the short
    /// side so circles stay round and the spacing survives a change of aspect.
    private static func pattern(_ palette: AdaptivePalette, in context: CGContext, canvas: CGRect,
                                footer: CGFloat, strength: CGFloat, glow: CGColor) {
        let side = min(canvas.width, canvas.height - footer)
        guard side >= 96 else { return }
        let ink: CGFloat = palette.dark ? 1 : 0
        let light = [glow.copy(alpha: strength * 0.85), glow.copy(alpha: 0)]
        let halo = CGGradient(colorsSpace: context.colorSpace, colors: light as CFArray, locations: nil)
        for top in [true, false] {
            context.saveGState()
            defer { context.restoreGState() }
            context.translateBy(x: top ? 0 : canvas.width, y: top ? canvas.height : footer)
            let scale = top ? side : -side
            context.scaleBy(x: scale, y: -scale)
            let spot = CGPoint(x: 0, y: top ? 0.08 : 0.36)
            if let halo {
                context.drawRadialGradient(halo, startCenter: spot, startRadius: 0, endCenter: spot, endRadius: 0.36, options: [])
            }
            switch palette.pattern {
            case .contours:
                context.setLineWidth(max(0.0014, 0.8 / side))
                let count = min(32, Int(side / 10))
                let bend = 0.12 * sin(palette.hue * 2 * .pi)
                for i in 0...count {
                    let t = CGFloat(i) / CGFloat(count)
                    context.move(to: CGPoint(x: -0.05, y: 0.09 + 0.64 * t))
                    context.addCurve(to: CGPoint(x: 0.24 + 0.7 * t, y: -0.05),
                                     control1: CGPoint(x: 0.18 + bend, y: 0.13 + 0.45 * t),
                                     control2: CGPoint(x: 0.06 + 0.22 * t, y: -0.15 + 0.24 * t))
                }
                context.replacePathWithStrokedPath()
            case .dots:
                let step = max(0.018, 6 / side)
                for y in stride(from: step / 2, to: 0.64, by: step) {
                    for x in stride(from: step / 2, to: 0.64 - y, by: step) {
                        let r = step * 0.13 * (1 - (x + y) / 0.64)
                        context.addEllipse(in: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r))
                    }
                }
            }
            context.clip()
            let opacity = strength * (palette.dark ? 0.65 : 0.28)
            let aboveStrip = !top && footer > 0
            let stops: [CGFloat] = [0, aboveStrip ? 0.12 : 0.25, 1]
            let colors = [aboveStrip ? 0 : opacity * 0.6, opacity, 0].map { CGColor(gray: ink, alpha: $0) }
            if let fade = CGGradient(colorsSpace: context.colorSpace, colors: colors as CFArray, locations: stops) {
                let end = aboveStrip ? CGPoint(x: 0, y: 0.64) : CGPoint(x: 0.37, y: 0.37)
                context.drawLinearGradient(fade, start: .zero, end: end, options: [])
            }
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
