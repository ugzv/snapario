import AppKit
import CoreImage
import SnaparioCore

/// Decoration goes on the covered, annotated copy. Keep the saved pixels and
/// every annotation in the original coordinate system.
nonisolated enum WindowFrame {
    private static let ci = CIContext(options: [.cacheIntermediates: false])

    static func compose(_ image: CGImage, frame: CaptureFrame, wallpaper: CGImage?,
                        logo: CGImage?, strip: CaptureStrip?, source: CaptureStrip.SourceIcon? = nil) -> CGImage? {
        guard frame.decorated || strip != nil else { return image }
        let footer = strip?.height ?? 0
        guard let plan = frame.layout(for: CGSize(width: image.width, height: image.height), footer: footer) else { return nil }
        let canvas = CGRect(origin: .zero, size: plan.size)
        guard let context = CGContext.rgba(Int(canvas.width), Int(canvas.height), space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
        context.interpolationQuality = .high
        var rect = plan.picture
        var picture = image
        var detectedRadius: CGFloat?
        // Preserve the original alpha at window and control edges. A second
        // rounded clip would shave off the antialiased pixels.
        if frame.rounding == nil, (frame.border ?? 0) == 0,
           image.cropping(to: CGRect(x: 0, y: 0, width: 1, height: 1))?.rgbaBytes(width: 1, height: 1)?.last == 0 {
            detectedRadius = 0
        } else if let fit = frame.roundedSubject(in: image), let crop = image.cropping(to: fit.rect) {
            // Keep the original scale and centre the card on whole pixels.
            let scale = rect.width / CGFloat(image.width)
            let w = fit.rect.width * scale, h = fit.rect.height * scale
            rect = CGRect(x: floor(rect.midX - w / 2), y: floor(rect.midY - h / 2), width: w, height: h)
            picture = crop
            // Only a flattened image needs an extra pixel to clip off the page tint.
            detectedRadius = min(fit.radius + 1, min(fit.rect.width, fit.rect.height) / 2) * scale
        } else if let cutout = frame.avatarCutout(in: image) {
            picture = cutout
            detectedRadius = 0
        }
        let short = min(rect.width, rect.height)
        let bezel = frame.device == true ? min(plan.gap * 0.6, short * 0.029) : 0
        // A blended footer sits in the margin under the picture, centered between the picture and the
        // canvas edge. That margin is as wide as the one above, or taller only to hold the text.
        let held = strip?.block ?? 0
        let offset = strip?.integrated == true ? max(0, ((rect.minY - bezel - held) / 2).rounded()) : 0
        let reserved = held + offset
        let content = CGRect(x: 0, y: reserved, width: canvas.width, height: canvas.height - reserved)
        context.saveGState()
        if let strip, !strip.integrated {
            context.clip(to: content)
            context.translateBy(x: 0, y: footer)
            background(frame, in: context, canvas: CGRect(origin: .zero, size: content.size), wallpaper: wallpaper, subject: image, source: source)
        } else {
            background(frame, in: context, canvas: canvas, wallpaper: wallpaper, subject: image, source: source, footer: reserved)
        }
        context.restoreGState()
        let darkInk = strip?.prepareBackground(on: context, offset: offset)
        let radius = frame.background == .clean ? 0 : max(detectedRadius ?? frame.radius(shortSide: short, in: picture), bezel * 3)
        let path = CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        context.saveGState()
        if let strip, !strip.integrated { context.clip(to: content) }
        let outer = rect.insetBy(dx: -bezel, dy: -bezel)
        let clearance = min(plan.gap - bezel, outer.minY - reserved)
        let shadow = frame.shadowStyle(shortSide: short, clearance: clearance,
                                       backgroundLight: backgroundLight(in: context, around: outer))
        if let shadow {
            // A soft cast shadow under a tighter contact shadow. Nest the layers
            // so transparent windows and cutouts are only drawn once.
            let cast = shadow.blur > 0 ? shadow.strength * 0.7 : shadow.strength
            context.setShadow(offset: CGSize(width: 0, height: -shadow.drop), blur: shadow.blur,
                              color: CGColor(gray: 0, alpha: cast))
            if shadow.blur > 0 {
                context.beginTransparencyLayer(auxiliaryInfo: nil)
                // Together the two layers reach the chosen strength where they overlap.
                let contact = (shadow.strength - cast) / (1 - cast)
                context.setShadow(offset: CGSize(width: 0, height: -shadow.drop * 0.2), blur: shadow.blur * 0.2,
                                  color: CGColor(gray: 0, alpha: contact))
            }
        }
        // Clip and combine the bezel, picture and border before casting their shadow.
        let grouped = shadow != nil && (radius > 0 || bezel > 0 || (frame.border ?? 0) > 0)
        if grouped { context.beginTransparencyLayer(auxiliaryInfo: nil) }
        if bezel > 0 {
            context.setFillColor(CGColor(gray: 0.09, alpha: 1))
            context.addPath(CGPath(roundedRect: outer,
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
        if grouped { context.endTransparencyLayer() }
        if let shadow, shadow.blur > 0 { context.endTransparencyLayer() }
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
            context.translateBy(x: 0, y: offset)
            strip.draw(darkInk: darkInk)
            NSGraphicsContext.restoreGraphicsState()
        }
        return context.makeImage()
    }

    /// Sample the finished backdrop where the shadow falls. Give the lower edge
    /// twice the weight of either side. Transparent exports have no known backdrop.
    private static func backgroundLight(in context: CGContext, around rect: CGRect) -> CGFloat {
        guard let data = context.data else { return 0.5 }
        let bytes = data.assumingMemoryBound(to: UInt8.self)
        func light(_ x: CGFloat, _ y: CGFloat) -> CGFloat {
            let row = context.height - 1 - min(context.height - 1, max(0, Int(y)))
            let i = row * context.bytesPerRow + min(context.width - 1, max(0, Int(x))) * 4
            let r = CGFloat(bytes[i]), g = CGFloat(bytes[i + 1]), b = CGFloat(bytes[i + 2])
            return (0.2126 * r + 0.7152 * g + 0.0722 * b + 0.5 * (255 - CGFloat(bytes[i + 3]))) / 255
        }
        let count = 24
        var total: CGFloat = 0
        for i in 0..<count {
            let t = (CGFloat(i) + 0.5) / CGFloat(count)
            let y = rect.minY + t * rect.height
            total += light(rect.minX, y) + light(rect.maxX, y) + 2 * light(rect.minX + t * rect.width, rect.minY)
        }
        return total / CGFloat(4 * count)
    }

    /// The gallery and full renderer share the same colors, crops and curves.
    static func background(_ frame: CaptureFrame, in context: CGContext, canvas: CGRect, wallpaper: CGImage?,
                           subject: CGImage?, source: CaptureStrip.SourceIcon? = nil, footer: CGFloat = 0) {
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
            let side = 96
            let sample = subject?.rgbaBytes(width: side, height: side, quality: .high) ?? []
            let icon = source?.site == true ? source?.image.cgImage(forProposedRect: nil, context: nil, hints: nil) : nil
            let palette = AdaptivePalette(rgba: sample, side: side, icon: icon?.rgbaBytes(width: side, height: side, quality: .high) ?? [])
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

    /// Spread a tonal ramp across the canvas. Only the broad color changes
    /// are downsampled. Grain and dots stay sharp at the final export size.
    private static func adaptive(_ palette: AdaptivePalette, in context: CGContext, canvas: CGRect,
                                 footer: CGFloat, strength: CGFloat) {
        func tint(_ hue: CGFloat, _ saturation: CGFloat, _ brightness: CGFloat) -> CGColor {
            NSColor(hue: hue, saturation: saturation, brightness: brightness, alpha: 1).cgColor
        }
        let h = palette.hue, accent = palette.secondary, color = palette.intensity
        let stops: [CGColor]
        if !palette.dark {
            stops = [tint(accent, 0.06, 1), tint(accent, 0.1 + 0.13 * color, 0.99),
                     tint(h, 0.13 + 0.25 * color, 0.98), tint(h, 0.07 + 0.08 * color, 1),
                     tint(accent, 0.04, 1)]
        } else if palette.sparse {
            // Carry small accents into the highlights and keep the main hue in the shadows.
            stops = [tint(accent, 0.09, 1), tint(accent, 0.18 + color, 0.94),
                     tint(accent, 0.09 + color, 0.76), tint(h, 0.18 + color, 0.48),
                     tint(h, 0.19 + color, 0.25)]
        } else {
            stops = [tint(accent, 0.06 + 0.14 * color, 1), tint(h, 0.19 + 0.38 * color, 0.93),
                     tint(h, 0.26 + 0.53 * color, 0.65), tint(accent, 0.24 + 0.46 * color, 0.36),
                     tint(accent, 0.27 + 0.44 * color, 0.21)]
        }
        let side = 256
        guard let gradient = CGGradient(colorsSpace: context.colorSpace, colors: stops as CFArray, locations: nil) else { return }
        guard strength > 0, let ramp = CGContext.rgba(side, 1, space: context.colorSpace),
              let field = CGContext.rgba(side, side, space: context.colorSpace),
              let colors = ramp.data?.assumingMemoryBound(to: UInt32.self),
              let pixels = field.data?.assumingMemoryBound(to: UInt32.self) else {
            context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: canvas.height), end: .zero, options: [])
            return
        }
        ramp.drawLinearGradient(gradient, start: .zero, end: CGPoint(x: side, y: 0), options: [])
        let power = min(1, Double(strength))
        let cx = Double(palette.center.x), cy = Double(palette.center.y)
        let phase = (cx + cy - 1) * 9 + Double(color) * 4
        for row in 0..<side {
            let y = Double(row) / Double(side - 1)
            let bend = sin(6 * y + phase)
            for column in 0..<side {
                let x = Double(column) / Double(side - 1)
                let u = (cx < 0.5 ? x : 1 - x) - 0.5
                let t: Double
                switch palette.pattern {
                case .halftone:
                    t = y + power * (0.44 * u + 0.11 * bend)
                case .mist:
                    // Let the lighter end follow the side with the most color.
                    let start = cy < 0.5 ? y : 1 - y
                    let cloud = 0.21 * sin(4 * u + 2 * y + phase) + 0.12 * cos(5 * y - 3 * u)
                    let diagonal = 0.5 + 0.56 * (start - 0.5) + 0.63 * u
                    t = y + min(1, 2 * power) * (diagonal - y) + 2 * power * cloud
                case .wash:
                    let flow = 6 * u + 2 * bend + phase
                    let drift = 0.28 * sin(flow) + 0.18 * cos(8 * y + sin(flow)) + 0.09 * sin(2 * flow + 4 * y)
                    t = y + power * drift * (1 - 0.8 * y * y)
                }
                let index = Int(min(1, max(0, t)) * Double(side - 1))
                pixels[row * field.bytesPerRow / 4 + column] = colors[index]
            }
        }
        guard let image = field.makeImage() else { return }
        context.saveGState()
        defer { context.restoreGState() }
        context.draw(image, in: canvas)
        if palette.pattern == .halftone {
            let step = max(6, min(canvas.width, canvas.height) / 78)
            for y in stride(from: footer + step / 2, to: canvas.height, by: step) {
                let fade = sin(.pi * (y - footer) / (canvas.height - footer))
                context.setFillColor(CGColor(gray: palette.dark ? 1 : 0, alpha: strength * 0.46 * fade * fade))
                for x in stride(from: step / 2, to: canvas.width, by: step) {
                    let r = step * 0.095
                    context.fillEllipse(in: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r))
                }
            }
        }
        if let grain {
            context.setBlendMode(.overlay)
            context.setAlpha(0.10 * strength)
            context.draw(grain, in: CGRect(x: 0, y: 0, width: grain.width, height: grain.height), byTiling: true)
        }
    }

    /// One repeatable tile keeps previews and exports identical.
    private static let grain: CGImage? = {
        let n = 256
        guard let tile = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: n,
                                   space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue),
              let bytes = tile.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        var state: UInt32 = 1
        for i in 0..<(n * n) {
            state = state &* 1664525 &+ 1013904223
            bytes[i] = UInt8(state >> 24)
        }
        return tile.makeImage()
    }()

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
