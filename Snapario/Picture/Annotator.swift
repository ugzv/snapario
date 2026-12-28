import AppKit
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
    /// A long page is brought down by its width instead, or its words would be too small to read.
    static let maxTallWidth = 1600

    /// How much smaller a picture of this size is made, 1 for the same size.
    private static func fitting(_ width: Int, _ height: Int) -> CGFloat {
        guard width > 0, height > 0 else { return 1 }
        return TallPicture.isTall(CGSize(width: width, height: height)) ? min(1, CGFloat(maxTallWidth) / CGFloat(width))
            : min(1, CGFloat(maxLongSide) / CGFloat(max(width, height)))
    }

    /// What to add to a picture on its way out.
    struct Options: Sendable {
        var context: Bool
        var shrink: Bool
        var presentation = false
        var branding = true
        var blendStrip = true
        /// Whether a heavy picture goes out as a JPEG.
        var light = false
        /// The wallpaper on screen now, for an item that has not kept the one it was taken on.
        var wallpaper: CGImage?
        var desktopID: UUID?
        var assets: URL?
        var favicons: URL?
        var projects: [URL] = []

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
            || (options.shrink && shrinks(item)) || (options.light && isHeavy(item))
    }

    /// True for a capture that may be worth making lighter. A downloaded picture goes out as it is.
    private static func isHeavy(_ item: ShelfItem) -> Bool {
        item.source.isCapture && (try? item.url.resourceValues(forKeys: [.fileSizeKey]).fileSize).map { $0 > 2_000_000 } == true
    }

    /// How much smaller the finished picture is than the original, 1 for the same size.
    static func finishedScale(_ item: ShelfItem, _ options: Options) -> CGFloat {
        guard options.shrink, shrinks(item) else { return 1 }
        return fitting(item.pixelWidth ?? 0, item.pixelHeight ?? 0)
    }

    /// The same for a capture of so many pixels that is not on the shelf yet.
    static func finishedScale(capture pixels: CGSize) -> CGFloat {
        UserDefaults.standard.on(Setting.shrinkCaptures) ? fitting(Int(pixels.width), Int(pixels.height)) : 1
    }

    /// The colour and side of each note, worked out from a `small` copy of the picture, for
    /// the editor to show notes the way they will be sent.
    static func noteLayout(for markers: [Marker], numbered: Bool, on item: ShelfItem, small: CGImage, _ options: Options) -> NoteLayout? {
        guard let width = item.pixelWidth, let height = item.pixelHeight else { return nil }
        return NoteLayout(markers: markers, image: small, width: CGFloat(width), height: CGFloat(height), scale: finishedScale(item, options), numbered: numbered)
    }

    /// Only captures are shrunk. A downloaded picture is a file to pass on as it is.
    private static func shrinks(_ item: ShelfItem) -> Bool {
        item.source.isCapture && fitting(item.pixelWidth ?? 0, item.pixelHeight ?? 0) < 1
    }

    /// Agent copies are always PNG, including a clean image with no additions.
    static func export(_ item: ShelfItem, _ options: Options, into folder: URL) -> URL? {
        guard item.kind == .image, !options.presentation || hasAdditions(item, options),
              let (result, density) = render(item, options) else { return nil }
        let markers = item.markers ?? []
        let stem = item.outgoingName
        let file = folder.appendingPathComponent(markers.isEmpty ? "\(stem).png" : "\(stem) (notes).png")
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        // Keep the picture's size in points, so a Retina capture still opens at its true size
        // after shrinking.
        let dpi = Upright.dpi(at: item.url).map { $0 * density }
        guard result.writePNG(to: file, dpi: dpi) else { return nil }
        guard options.light, let size = try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize,
              let jpeg = result.lighter(than: size, dpi: dpi) else { return file }
        let light = file.deletingPathExtension().appendingPathExtension("jpg")
        return (try? jpeg.write(to: light)) != nil ? light : file
    }

    /// The exact picture, which `export` leaves beside a lighter one.
    static func exact(_ made: URL) -> URL {
        let png = made.deletingPathExtension().appendingPathExtension("png")
        return made.path.hasPrefix(ShelfDisk.exports.path + "/") && FileManager.default.fileExists(atPath: png.path) ? png : made
    }

    /// Also used by Compare and Combine. Apply privacy and notes once, before
    /// any pixels are compared, resized or placed beside another picture.
    static func render(_ item: ShelfItem, _ options: Options, example: CGImage? = nil, longSide: Int = .max) -> (CGImage, CGFloat)? {
        finish(item, options, example: example, longSide: longSide).map { ($0.image, $0.density) }
    }

    /// The picture as it will be shared but for its marks, which the editor draws on top, and
    /// where the original lies in it, in shares from the top left. `longSide` is as many pixels as
    /// the screen has room for. `colors` is a picture to take the background's colours from instead.
    static func stage(_ item: ShelfItem, _ options: Options, example: CGImage? = nil, colors: CGImage? = nil, longSide: Int = .max) -> (image: CGImage, place: CGRect)? {
        var bare = item
        bare.markers = nil
        return finish(bare, options, example: example, colors: colors, longSide: longSide).map { ($0.image, $0.place) }
    }

    private static func finish(_ item: ShelfItem, _ options: Options, example: CGImage? = nil, colors: CGImage? = nil, longSide: Int = .max)
        -> (image: CGImage, density: CGFloat, place: CGRect)? {
        guard item.awaitingCheck != true, let image = example ?? Upright.image(at: item.url) else { return nil }
        let markers = item.markers ?? []
        let width = CGFloat(image.width), height = CGFloat(image.height)
        guard let covered = Redactor.hiding(item.covered, in: image) else { return nil }
        var result = covered
        var place = CGRect(x: 0, y: 0, width: 1, height: 1)
        if !markers.isEmpty {
            let layout = NoteLayout(markers: markers, image: image, width: width, height: height,
                                    scale: finishedScale(item, options), numbered: item.showsNumbers)
            guard let canvas = covered.canvas() else { return nil }
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: canvas, flipped: false)
            defer { NSGraphicsContext.restoreGraphicsState() }
            draw(layout, markers: markers, on: canvas, size: CGSize(width: width, height: height))
            guard let marked = canvas.makeImage() else { return nil }
            result = marked
        }
        if options.presentation {
            let frame = item.frame ?? CaptureFrame()
            let subject = FramedPicture(result, frame: frame)
            guard var plan = subject.layout() else { return nil }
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
                func fitted() -> CaptureStrip {
                    CaptureStrip(words, source: source, frame: frame, width: plan.size.width,
                                 noteSize: size, branding: options.branding, inset: blend ? plan.gap : nil)
                }
                var candidate = fitted()
                // A fixed shape gets wider to make room for the strip, which then has to span it.
                while let grown = subject.layout(footer: candidate.height), grown.size.width > plan.size.width {
                    plan = grown
                    candidate = fitted()
                }
                if frame.includesStrip(size: plan.size, height: candidate.height, enabled: options.context),
                   (frame.canvas ?? .original) == .original || candidate.height < plan.size.height * 0.65 {
                    strip = candidate
                }
            }
            let wallpaper: CGImage? = switch frame.background {
            case .custom: options.asset(frame.wallpaper)
            case .desktop: options.asset(item.desktopImage) ?? options.wallpaper
            default: nil
            }
            let logo = options.asset(frame.watermark)
            guard frame.background != .custom || wallpaper != nil, frame.watermark == nil || logo != nil,
                  let framed = subject.compose(wallpaper: wallpaper, logo: logo, strip: strip, source: source,
                                               // Marks must not change the background, or it would shift as they are added.
                                               colors: colors ?? (markers.isEmpty ? nil : covered.cropping(to: subject.part)), longSide: longSide),
                  let placed = subject.place(footer: strip?.height ?? 0) else { return nil }
            (result, place) = (framed, placed)
        }
        var density: CGFloat = 1
        if options.shrink, shrinks(item), fitting(result.width, result.height) < 1 {
            density = fitting(result.width, result.height)
            guard let shrunk = result.scaled(by: density) else { return nil }
            result = shrunk
        }
        return (result, density, place)
    }

    /// Draws the numbered notes on a canvas the size of the picture.
    private static func draw(_ layout: NoteLayout, markers: [Marker], on canvas: CGContext, size pictureSize: CGSize) {
        let fontSize = layout.fontSize, radius = layout.radius
        // A white edge and a shadow set every note apart from whatever is behind it.
        let edge = max((fontSize * 0.09).rounded(), 2)
        func shape(_ path: CGPath, _ color: NSColor) {
            canvas.saveGState()
            canvas.setShadow(offset: CGSize(width: 0, height: -fontSize * 0.1), blur: fontSize * 0.5, color: CGColor(gray: 0, alpha: 0.45))
            canvas.addPath(path)
            canvas.setFillColor(color.cgColor)
            canvas.fillPath()
            canvas.restoreGState()
            canvas.addPath(path)
            canvas.setStrokeColor(NSColor.white.cgColor)
            canvas.setLineWidth(edge)
            canvas.strokePath()
        }
        // The layout measures from the top left; the canvas draws from the bottom left.
        func onCanvas(_ rect: CGRect) -> CGRect {
            CGRect(x: rect.minX, y: pictureSize.height - rect.maxY, width: rect.width, height: rect.height)
        }
        func onCanvas(_ path: CGPath) -> CGPath {
            var flip = CGAffineTransform(translationX: 0, y: pictureSize.height).scaledBy(x: 1, y: -1)
            return path.copy(using: &flip) ?? path
        }
        // A bold line on a white edge.
        func drawLine(_ path: CGPath, _ color: NSColor, width: CGFloat) {
            canvas.setLineCap(.round)
            canvas.setLineJoin(.round)
            for (color, width) in [(NSColor.white, width + edge * 2), (color, width)] {
                canvas.addPath(path)
                canvas.setStrokeColor(color.cgColor)
                canvas.setLineWidth(width)
                canvas.strokePath()
            }
        }
        for marker in markers {
            if let arrow = marker.arrowPath(in: pictureSize, unit: radius) { shape(onCanvas(arrow), layout.color(of: marker)) }
        }
        // Boxes first, so numbers and labels sit on top of their lines.
        let line = max((fontSize * 0.16).rounded(), 3)
        for (note, marker) in zip(layout.notes, markers) {
            guard let box = note.box else { continue }
            let color = layout.color(of: marker)
            if let drawn = marker.strokePath(in: pictureSize) {
                drawLine(onCanvas(drawn), color, width: radius * Pencil.width)
                continue
            }
            let rect = onCanvas(box)
            let corner = note.cornerRadius ?? min(radius * 0.4, rect.width / 2, rect.height / 2)
            let path = CGPath(roundedRect: rect, cornerWidth: corner, cornerHeight: corner, transform: nil)
            if note.style == .arrow, let arrow = Marker.arrow(to: box, in: CGRect(origin: .zero, size: pictureSize), unit: radius) {
                shape(onCanvas(arrow), color)
            }
            if note.style == .highlight {
                // A highlighter: it tints what is under it, so words stay sharp, and only a
                // fine edge keeps its shape.
                canvas.saveGState()
                canvas.setBlendMode(.multiply)
                canvas.addPath(path)
                canvas.setFillColor(color.withAlphaComponent(0.34).cgColor)
                canvas.fillPath()
                canvas.restoreGState()
                canvas.addPath(path)
                canvas.setStrokeColor(color.withAlphaComponent(0.85).cgColor)
                canvas.setLineWidth(max((fontSize * 0.07).rounded(), 1.5))
                canvas.strokePath()
                continue
            }
            drawLine(path, color, width: line)
        }
        for (note, marker) in zip(layout.notes, markers) {
            if let label = note.label {
                let rect = onCanvas(label)
                shape(CGPath(roundedRect: rect, cornerWidth: radius * 0.6, cornerHeight: radius * 0.6, transform: nil), layout.color(of: marker))
                let words = text(note.text, layout.font, .white)
                let wordsSize = size(words, width: rect.width - layout.inset.width * 2)
                words.draw(with: CGRect(
                    x: rect.minX + layout.inset.width, y: rect.midY - wordsSize.height / 2,
                    width: wordsSize.width, height: wordsSize.height), options: [.usesLineFragmentOrigin])
            }
        }
        // Numbers go on last, so no label ever covers one.
        for (note, marker) in zip(layout.notes, markers) {
            let color = layout.color(of: marker)
            let center = onCanvas(CGRect(x: note.center.x, y: note.center.y, width: 0, height: 0)).origin
            if layout.numbered {
                let circle = onCanvas(CGRect(x: note.center.x - radius, y: note.center.y - radius, width: radius * 2, height: radius * 2))
                shape(CGPath(ellipseIn: circle, transform: nil), color)
                let number = text("\(note.number)", NSFont.systemFont(ofSize: radius * 1.15, weight: .bold), .white)
                let numberSize = number.size()
                number.draw(at: CGPoint(x: circle.midX - numberSize.width / 2, y: circle.midY - numberSize.height / 2))
            } else if note.box == nil && note.style != .arrow {
                // No number: a bare spot keeps a small pin, so its note still has a place.
                let pin = radius * NoteSpot.pinRadius
                shape(CGPath(ellipseIn: CGRect(x: center.x - pin, y: center.y - pin, width: pin * 2, height: pin * 2), transform: nil), color)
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
