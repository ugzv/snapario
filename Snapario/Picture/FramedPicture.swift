import AppKit
import SnaparioCore

/// A picture on its background, with its shadow, logo and info strip. This goes on the covered,
/// annotated copy: the saved pixels and every annotation keep the original's coordinates.
nonisolated struct FramedPicture {
    let image: CGImage
    /// The part of the original that shows, in its pixels from the top left.
    let part: CGRect
    private let whole: CGSize
    private let frame: CaptureFrame
    /// Whether its own outline is in its pixels already, so no corner needs cutting.
    private let shaped: Bool

    // Prepare the subject once, before sizing the canvas, shadow and footer.
    init(_ original: CGImage, frame: CaptureFrame) {
        self.frame = frame
        whole = CGSize(width: original.width, height: original.height)
        if let cut = frame.exportCutout(in: original) {
            (image, part, shaped) = (cut.image, cut.rect, true)
        } else {
            (image, part) = (original, CGRect(origin: .zero, size: whole))
            let corner = original.cropping(to: CGRect(x: 0, y: 0, width: 1, height: 1))
            shaped = frame.rounding == nil && corner?.rgbaBytes(width: 1, height: 1)?.last == 0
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
        guard frame.decorated || strip != nil else {
            let length = max(image.width, image.height)
            return length > longSide ? image.scaled(by: CGFloat(longSide) / CGFloat(length)) : image
        }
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
        // A blended footer sits in the margin under the picture, centered between the picture and the
        // canvas edge. That margin is as wide as the one above, or taller only to hold the text.
        let held = strip?.block ?? 0
        let offset = strip?.integrated == true ? max(0, ((rect.minY - held) / 2).rounded()) : 0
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
        let radius = frame.background == .clean || shaped ? 0 : frame.radius(shortSide: short, in: image)
        context.saveGState()
        if let strip, !strip.integrated { context.clip(to: content) }
        let clearance = min(plan.gap, rect.minY - reserved)
        let shadow = frame.shadowStyle(shortSide: short, clearance: clearance,
                                       backgroundLight: Self.backgroundLight(in: context, around: rect))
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
        // Clip the picture before it casts its shadow.
        let grouped = shadow != nil && radius > 0
        if grouped { context.beginTransparencyLayer(auxiliaryInfo: nil) }
        if radius > 0 {
            context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.clip()
        }
        context.draw(image, in: rect)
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
            context.setAlpha(0.85)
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
}
