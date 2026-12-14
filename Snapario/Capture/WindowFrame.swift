import AppKit
import CoreImage
import SnaparioCore

/// Decoration goes on the covered, annotated copy. Keep the saved pixels and
/// every annotation in the original coordinate system.
nonisolated struct WindowFrame {
    private static let ci = CIContext(options: [.cacheIntermediates: false])

    let image: CGImage
    /// The part of the original that shows, in its pixels from the top left.
    let part: CGRect
    private let whole: CGSize
    private let frame: CaptureFrame
    private let detectedRadius: CGFloat?

    // Prepare the subject once, before sizing the canvas, shadow and footer.
    init(_ original: CGImage, frame: CaptureFrame) {
        self.frame = frame
        whole = CGSize(width: original.width, height: original.height)
        let cut = frame.exportCutout(in: original)
        part = cut?.rect ?? CGRect(origin: .zero, size: whole)
        if let cut {
            image = cut.image
            detectedRadius = (frame.border ?? 0) > 0 || frame.device == true ? cut.radius : 0
        } else if frame.rounding == nil, (frame.border ?? 0) == 0,
                  original.cropping(to: CGRect(x: 0, y: 0, width: 1, height: 1))?.rgbaBytes(width: 1, height: 1)?.last == 0 {
            // Preserve the original alpha at window and control edges.
            image = original
            detectedRadius = 0
        } else {
            image = original
            detectedRadius = nil
        }
    }

    func layout(footer: CGFloat = 0) -> CaptureFrame.Layout? {
        frame.layout(for: CGSize(width: image.width, height: image.height), footer: footer)
    }

    /// Where the whole original lies on the finished picture, in shares of it from the top left.
    /// Margins that were trimmed off reach past what shows.
    func place(footer: CGFloat) -> CGRect? {
        guard let plan = layout(footer: footer), part.width > 0 else { return nil }
        let scale = plan.picture.width / part.width
        return CGRect(x: (plan.picture.minX - part.minX * scale) / plan.size.width,
                      y: (plan.size.height - plan.picture.maxY - part.minY * scale) / plan.size.height,
                      width: whole.width * scale / plan.size.width, height: whole.height * scale / plan.size.height)
    }

    /// `colors` is the picture to take the background's colors from, when marks were drawn on this
    /// one. `longSide` draws the same thing with fewer pixels, for a screen that shows no more.
    func compose(wallpaper: CGImage?, logo: CGImage?, strip: CaptureStrip?,
                 source: CaptureStrip.SourceIcon? = nil, colors: CGImage? = nil, longSide: Int = .max) -> CGImage? {
        guard frame.decorated || strip != nil else { return image }
        let footer = strip?.height ?? 0
        guard let plan = layout(footer: footer) else { return nil }
        let canvas = CGRect(origin: .zero, size: plan.size)
        let detail = min(1, CGFloat(longSide) / max(canvas.width, canvas.height))
        guard let context = CGContext.rgba(Int((canvas.width * detail).rounded(.up)), Int((canvas.height * detail).rounded(.up)),
                                           space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
        context.scaleBy(x: CGFloat(context.width) / canvas.width, y: CGFloat(context.height) / canvas.height)
        context.interpolationQuality = .high
        let rect = plan.picture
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
            Self.background(frame, in: context, canvas: CGRect(origin: .zero, size: content.size), wallpaper: wallpaper, subject: colors ?? image, source: source)
        } else {
            Self.background(frame, in: context, canvas: canvas, wallpaper: wallpaper, subject: colors ?? image, source: source, footer: reserved)
        }
        context.restoreGState()
        let darkInk = strip?.prepareBackground(on: context, offset: offset)
        let measured = detectedRadius.map { $0 * rect.width / CGFloat(image.width) }
        let radius = frame.background == .clean ? 0 : max(measured ?? frame.radius(shortSide: short, in: image), bezel * 3)
        let path = CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
        context.saveGState()
        if let strip, !strip.integrated { context.clip(to: content) }
        let outer = rect.insetBy(dx: -bezel, dy: -bezel)
        let clearance = min(plan.gap - bezel, outer.minY - reserved)
        let shadow = frame.shadowStyle(shortSide: short, clearance: clearance,
                                       backgroundLight: Self.backgroundLight(in: context, around: outer))
        if let shadow {
            // A soft cast shadow under a tighter contact shadow. Nest the layers
            // so transparent windows and cutouts are only drawn once. Shadows are measured
            // in pixels, whatever the scale.
            let cast = shadow.blur > 0 ? shadow.strength * 0.7 : shadow.strength
            context.setShadow(offset: CGSize(width: 0, height: -shadow.drop * detail), blur: shadow.blur * detail,
                              color: CGColor(gray: 0, alpha: cast))
            if shadow.blur > 0 {
                context.beginTransparencyLayer(auxiliaryInfo: nil)
                // Together the two layers reach the chosen strength where they overlap.
                let contact = (shadow.strength - cast) / (1 - cast)
                context.setShadow(offset: CGSize(width: 0, height: -shadow.drop * detail * 0.2), blur: shadow.blur * detail * 0.2,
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
        context.draw(image, in: rect)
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
        let rect = rect.applying(context.ctm)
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

    /// The swatches and the full renderer share the same colors, crops and curves. A swatch stands
    /// for a large picture, so it shows every fold.
    static func background(_ frame: CaptureFrame, in context: CGContext, canvas: CGRect, wallpaper: CGImage?,
                           subject: CGImage?, source: CaptureStrip.SourceIcon? = nil, footer: CGFloat = 0, swatch: Bool = false) {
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
        } else if let ramp = ramp(frame.background) {
            paint(Backdrop(ramp: ramp), flow: 0.5, in: context, canvas: canvas)
            if [.ember, .tide, .summit].contains(frame.background) {
                waves(frame.background, ramp, context, canvas)
            }
        } else {
            let side = 96
            let sample = subject?.rgbaBytes(width: side, height: side, quality: .high) ?? []
            let icon = source?.site == true ? source?.image.cgImage(forProposedRect: nil, context: nil, hints: nil) : nil
            let palette = AdaptivePalette(rgba: sample, side: side, icon: icon?.rgbaBytes(width: side, height: side, quality: .high) ?? [])
            let room = swatch ? Backdrop.mostSheets : Backdrop.sheetCount(shortSide: min(canvas.width, canvas.height))
            paint(Backdrop(palette, deep: frame.background == .studio, room: room),
                  flow: Double(frame.patternStrength ?? CaptureFrame.defaultPatternStrength), in: context, canvas: canvas)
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

    /// The colours of a named background, from its top left corner to its bottom right.
    private static func ramp(_ style: CaptureFrame.Background) -> [UInt32]? {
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

    /// Work out the colours small, since they only change slowly, and scale them up. The grain
    /// keeps its size and hides the steps between neighbouring shades.
    private static func paint(_ backdrop: Backdrop, flow: Double, in context: CGContext, canvas: CGRect) {
        let side = 192
        context.saveGState()
        defer { context.restoreGState() }
        context.interpolationQuality = .high
        for layer in backdrop.layers(side: side, flow: flow) {
            var pixels = layer.pixels
            let field = pixels.withUnsafeMutableBytes { bytes in
                CGContext.rgba(side, side, space: CGColorSpace(name: CGColorSpace.sRGB), data: bytes.baseAddress)?.makeImage()
            }
            guard let field else { return }
            context.saveGState()
            defer { context.restoreGState() }
            if let outline = layer.outline {
                context.addLines(between: outline.map {
                    CGPoint(x: canvas.minX + $0.x * canvas.width, y: canvas.maxY - $0.y * canvas.height)
                })
                context.clip()
            }
            context.draw(field, in: canvas)
        }
        if let grain {
            context.setBlendMode(.overlay)
            context.setAlpha(0.05)
            context.draw(grain, in: CGRect(x: 0, y: 0, width: grain.width, height: grain.height), byTiling: true)
        }
    }

    /// Ribbons in the background's own colours, each bright along its crest and clear below.
    private static func waves(_ style: CaptureFrame.Background, _ ramp: [UInt32], _ context: CGContext, _ rect: CGRect) {
        context.saveGState()
        defer { context.restoreGState() }
        context.scaleBy(x: rect.width, y: rect.height)
        for layer in 0..<4 {
            let t = CGFloat(layer) * 0.12
            context.saveGState()
            defer { context.restoreGState() }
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
            context.clip()
            let crest = rgb(ramp[min(layer, ramp.count - 1)])
            let colors = [crest.copy(alpha: 0.6), crest.copy(alpha: 0.12)].compactMap { $0 }
            guard let fade = CGGradient(colorsSpace: crest.colorSpace, colors: colors as CFArray, locations: nil) else { continue }
            context.drawLinearGradient(fade, start: CGPoint(x: 0.5, y: 0.95 - t), end: CGPoint(x: 0.5, y: 0.2 - t),
                                       options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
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
}
