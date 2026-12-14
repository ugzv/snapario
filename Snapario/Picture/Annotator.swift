import AppKit
import ImageIO
import SnaparioCore

/// All destinations use the same covers and numbered notes. Only a presentation
/// copy can include a frame, source strip or branding.
nonisolated enum Annotator {
    /// The usual note colour, for places that do not look at the picture, such as the dots
    /// on a shelf thumbnail.
    static let markerColor = NoteLayout.palette[0]

    /// A capture's longer side is brought down to this many pixels. Vision models shrink
    /// larger pictures themselves, so the extra pixels only cost upload time. A Retina
    /// capture of a full window stays easy to read at this size.
    static let maxLongSide = 2000

    /// What to add to a picture on its way out.
    struct Options: Sendable {
        var context: Bool
        var shrink: Bool
        var presentation = false
        var branding = true
        var blendStrip = true
        var wallpaper: CGImage?
        var desktopID: UUID?
        var assets: URL?
        var favicons: URL?
        var projects: URL?

        func asset(_ id: UUID?) -> CGImage? {
            guard let id, let assets else { return nil }
            return Upright.image(at: assets.appendingPathComponent(id.uuidString + ".png"))
        }

        static var agent: Self {
            Self(context: false, shrink: UserDefaults.standard.on(Setting.shrinkCaptures))
        }
    }

    /// True when `export` would change this item's picture.
    static func hasAdditions(_ item: ShelfItem, _ options: Options) -> Bool {
        guard item.kind == .image else { return false }
        // A picture whose words are kept in is written out anew, to go under its plain name.
        return !(item.markers ?? []).isEmpty || item.keepsWordsIn
            || (options.presentation && item.frame?.decorated == true)
            || (options.presentation && (item.frame?.footer ?? options.context) && item.strip != nil)
            || (options.shrink && shrinks(item))
    }

    /// How much smaller the finished picture is than the original, 1 for the same size.
    static func finishedScale(_ item: ShelfItem, _ options: Options) -> CGFloat {
        guard options.shrink, shrinks(item) else { return 1 }
        return CGFloat(maxLongSide) / CGFloat(max(item.pixelWidth ?? maxLongSide, item.pixelHeight ?? maxLongSide))
    }

    /// The colour and side of each note, worked out from a small copy of the picture, for
    /// the editor to show notes the way they will be sent.
    static func noteLayout(for markers: [Marker], numbered: Bool, on item: ShelfItem, _ options: Options) -> NoteLayout? {
        guard let source = CGImageSourceCreateWithURL(item.url as CFURL, nil),
              let small = CGImageSourceCreateThumbnailAtIndex(source, 0, [
                kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: 480,
              ] as CFDictionary),
              let width = item.pixelWidth, let height = item.pixelHeight
        else { return nil }
        return NoteLayout(markers: markers, image: small, width: CGFloat(width), height: CGFloat(height), scale: finishedScale(item, options), numbered: numbered)
    }

    /// Only captures are shrunk. A downloaded picture is a file to pass on as it is.
    private static func shrinks(_ item: ShelfItem) -> Bool {
        item.source.isCapture && max(item.pixelWidth ?? 0, item.pixelHeight ?? 0) > maxLongSide
    }

    /// Agent copies are always PNG, including a clean image with no additions.
    static func export(_ item: ShelfItem, _ options: Options, into folder: URL) -> URL? {
        guard item.kind == .image, !options.presentation || hasAdditions(item, options),
              let source = CGImageSourceCreateWithURL(item.url as CFURL, nil),
              let (result, density) = render(item, options) else { return nil }
        let markers = item.markers ?? []
        let stem = item.outgoingName
        let file = folder.appendingPathComponent(markers.isEmpty ? "\(stem).png" : "\(stem) (notes).png")
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        // Keep the picture's size in points, so a Retina capture still opens at its true size
        // after shrinking.
        let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any]
        var kept: [CFString: Any] = [:]
        for key in [kCGImagePropertyDPIWidth, kCGImagePropertyDPIHeight] {
            if let dpi = properties?[key] as? CGFloat { kept[key] = dpi * density }
        }
        return result.writePNG(to: file, properties: kept) ? file : nil
    }


    /// Also used by Compare and Combine. Apply privacy and notes once, before
    /// any pixels are compared, resized or placed beside another picture.
    static func render(_ item: ShelfItem, _ options: Options, example: CGImage? = nil) -> (CGImage, CGFloat)? {
        finish(item, options, example: example).map { ($0.image, $0.density) }
    }

    /// The picture as it will be shared but for its marks, which the editor draws on top, and
    /// where the original lies in it, in shares from the top left. `longSide` is as many pixels as
    /// the screen has room for.
    static func stage(_ item: ShelfItem, _ options: Options, longSide: Int = .max) -> (image: CGImage, place: CGRect)? {
        var bare = item
        bare.markers = nil
        return finish(bare, options, longSide: longSide).map { ($0.image, $0.place) }
    }

    private static func finish(_ item: ShelfItem, _ options: Options, example: CGImage? = nil, longSide: Int = .max)
        -> (image: CGImage, density: CGFloat, place: CGRect)? {
        guard item.awaitingCheck != true, let image = example ?? Upright.image(at: item.url) else { return nil }
        let options: Options = options.presentation && item.frame?.agent == true ? .agent : options
        let markers = item.markers ?? []
        let width = CGFloat(image.width), height = CGFloat(image.height)
        let layout = NoteLayout(markers: markers, image: image, width: width, height: height,
                                scale: finishedScale(item, options), numbered: item.showsNumbers)
        var result = image
        // Marks must not change the background, or it would shift as they are added.
        var unmarked: CGImage?
        var place = CGRect(x: 0, y: 0, width: 1, height: 1)
        if !markers.isEmpty || !item.covered.isEmpty {
            guard let canvas = CGContext.rgba(image.width, image.height, space: image.colorSpace) else { return nil }
            canvas.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: canvas, flipped: false)
            defer { NSGraphicsContext.restoreGraphicsState() }
            Redactor.hide(item.covered, of: image, in: canvas, raisedBy: 0)
            if options.presentation, !markers.isEmpty { unmarked = canvas.makeImage() }
            draw(layout, markers: markers, on: canvas, pictureTop: height, size: CGSize(width: width, height: height))
            guard let covered = canvas.makeImage() else { return nil }
            result = covered
        }
        if options.presentation {
            let frame = item.frame ?? CaptureFrame()
            let subject = WindowFrame(result, frame: frame)
            guard let plan = subject.layout() else { return nil }
            let showStrip = (frame.footer ?? options.context) && plan.size.width >= 160
            var source: CaptureStrip.SourceIcon?
            if frame.background == .adaptive || (showStrip && plan.size.width >= 240) {
                let favicon = options.favicons.flatMap { folder in
                    item.sourceHost.flatMap { Favicons.image($0, in: folder, projects: options.projects) }
                }
                source = CaptureStrip.SourceIcon(appBundleID: item.sourceBundleID, favicon: favicon)
            }
            var strip: CaptureStrip?
            if showStrip, let words = item.strip {
                let blend = options.blendStrip && frame.background != .clean && frame.background != .transparent
                let size = NoteLayout.fontSize(width: CGFloat(subject.image.width), scale: finishedScale(item, options))
                let candidate = CaptureStrip(words, source: source, frame: frame, width: plan.size.width,
                                             noteSize: size, branding: frame.branding ?? options.branding,
                                             inset: blend ? plan.gap : nil)
                if frame.includesStrip(size: plan.size, height: candidate.height, enabled: options.context),
                   (frame.canvas ?? .original) == .original || candidate.height < plan.size.height * 0.65 {
                    strip = candidate
                }
            }
            let wallpaper = frame.background == .custom ? options.asset(frame.wallpaper) : options.wallpaper
            let logo = options.asset(frame.watermark)
            guard frame.background != .custom || wallpaper != nil, frame.watermark == nil || logo != nil,
                  let framed = subject.compose(wallpaper: wallpaper, logo: logo, strip: strip, source: source,
                                               colors: unmarked?.cropping(to: subject.part), longSide: longSide),
                  let placed = subject.place(footer: strip?.height ?? 0) else { return nil }
            (result, place) = (framed, placed)
        }
        var density: CGFloat = 1
        let longSide = max(result.width, result.height)
        if options.shrink, shrinks(item), longSide > maxLongSide {
            density = CGFloat(maxLongSide) / CGFloat(longSide)
            guard let shrunk = result.scaled(by: density) else { return nil }
            result = shrunk
        }
        return (result, density, place)
    }

    /// Draws the numbered notes. `pictureTop` is the picture's top edge on the canvas.
    private static func draw(_ layout: NoteLayout, markers: [Marker], on canvas: CGContext, pictureTop: CGFloat, size pictureSize: CGSize) {
        let fontSize = layout.fontSize, radius = layout.radius
        // A white edge and a shadow set every note apart from whatever is behind it.
        let edge = max((fontSize * 0.09).rounded(), 2)
        func shape(_ path: CGPath) {
            canvas.saveGState()
            canvas.setShadow(offset: CGSize(width: 0, height: -fontSize * 0.1), blur: fontSize * 0.5, color: CGColor(gray: 0, alpha: 0.45))
            canvas.addPath(path)
            canvas.setFillColor(layout.color.cgColor)
            canvas.fillPath()
            canvas.restoreGState()
            canvas.addPath(path)
            canvas.setStrokeColor(NSColor.white.cgColor)
            canvas.setLineWidth(edge)
            canvas.strokePath()
        }
        // The layout measures from the top left; the canvas draws from the bottom left.
        func onCanvas(_ rect: CGRect) -> CGRect {
            CGRect(x: rect.minX, y: pictureTop - rect.maxY, width: rect.width, height: rect.height)
        }
        func drawArrow(_ path: CGPath) {
            var flip = CGAffineTransform(translationX: 0, y: pictureTop).scaledBy(x: 1, y: -1)
            if let pointed = path.copy(using: &flip) { shape(pointed) }
        }
        for marker in markers {
            if let arrow = marker.arrowPath(in: pictureSize, unit: radius) { drawArrow(arrow) }
        }
        // Boxes first, so numbers and labels sit on top of their lines.
        let line = max((fontSize * 0.16).rounded(), 3)
        for note in layout.notes {
            guard let box = note.box else { continue }
            let rect = onCanvas(box)
            let corner = note.cornerRadius ?? min(radius * 0.4, rect.width / 2, rect.height / 2)
            let path = CGPath(roundedRect: rect, cornerWidth: corner, cornerHeight: corner, transform: nil)
            if note.style == .arrow, let arrow = Marker.arrow(to: box, in: CGRect(origin: .zero, size: pictureSize), unit: radius) {
                drawArrow(arrow)
            }
            if note.style == .highlight {
                // A highlighter: it tints what is under it, so words stay sharp, and only a
                // fine edge keeps its shape.
                canvas.saveGState()
                canvas.setBlendMode(.multiply)
                canvas.addPath(path)
                canvas.setFillColor(layout.color.withAlphaComponent(0.34).cgColor)
                canvas.fillPath()
                canvas.restoreGState()
                canvas.addPath(path)
                canvas.setStrokeColor(layout.color.withAlphaComponent(0.85).cgColor)
                canvas.setLineWidth(max((fontSize * 0.07).rounded(), 1.5))
                canvas.strokePath()
                continue
            }
            for (color, width) in [(NSColor.white, line + edge * 2), (layout.color, line)] {
                canvas.addPath(path)
                canvas.setStrokeColor(color.cgColor)
                canvas.setLineWidth(width)
                canvas.strokePath()
            }
        }
        for note in layout.notes {
            if let label = note.label {
                let rect = onCanvas(label)
                shape(CGPath(roundedRect: rect, cornerWidth: radius * 0.6, cornerHeight: radius * 0.6, transform: nil))
                let words = text(note.text, layout.font, .white)
                let wordsSize = size(words, width: rect.width - layout.inset.width * 2)
                words.draw(with: CGRect(
                    x: rect.minX + layout.inset.width, y: rect.midY - wordsSize.height / 2,
                    width: wordsSize.width, height: wordsSize.height), options: [.usesLineFragmentOrigin])
            }
        }
        // Numbers go on last, so no label ever covers one.
        for note in layout.notes {
            let center = onCanvas(CGRect(x: note.center.x, y: note.center.y, width: 0, height: 0)).origin
            if layout.numbered {
                let circle = onCanvas(CGRect(x: note.center.x - radius, y: note.center.y - radius, width: radius * 2, height: radius * 2))
                shape(CGPath(ellipseIn: circle, transform: nil))
                let number = text("\(note.number)", NSFont.systemFont(ofSize: radius * 1.15, weight: .bold), .white)
                let numberSize = number.size()
                number.draw(at: CGPoint(x: circle.midX - numberSize.width / 2, y: circle.midY - numberSize.height / 2))
            } else if note.box == nil && note.style != .arrow {
                // No number: a bare spot keeps a small pin, so its note still has a place.
                let pin = radius * NoteLayout.pinRadius
                shape(CGPath(ellipseIn: CGRect(x: center.x - pin, y: center.y - pin, width: pin * 2, height: pin * 2), transform: nil))
            }
        }
    }

    static func text(_ string: String, _ font: NSFont, _ color: NSColor) -> NSAttributedString {
        NSAttributedString(string: string, attributes: [.font: font, .foregroundColor: color])
    }

    /// The room a text takes when wrapped to `width`.
    static func size(_ string: NSAttributedString, width: CGFloat) -> CGSize {
        let bounds = string.boundingRect(with: NSSize(width: width, height: .greatestFiniteMagnitude), options: [.usesLineFragmentOrigin])
        return CGSize(width: ceil(bounds.width), height: ceil(bounds.height))
    }
}
