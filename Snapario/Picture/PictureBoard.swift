import AppKit
import SnaparioCore

/// Original pixel geometry matters for comparisons. Both images start at the
/// same top-left point. An extra strip in one image counts as a change.
nonisolated enum PictureBoard {
    enum Mode: String, CaseIterable, Sendable {
        case wipe = "Slider", changes = "Changes", row = "Side by Side", column = "Stacked", grid = "Grid"
    }
    struct Request: Equatable, Sendable {
        var items: [ShelfItem]
        var mode: Mode
        /// The radius of each picture's corners in shares of its shorter side, or nil for what suits it.
        var rounding: CGFloat?
    }
    struct Result: Sendable {
        let image: CGImage
        var before: CGImage?
        var changes: Int?
        /// Where the background's colours come from when two are compared, so neither the line nor
        /// what is drawn on a change decides them.
        var colors: CGImage?
        /// That of the densest picture in it, so none shows larger than its pixels allow.
        var dpi: CGFloat?
    }

    static func available(_ items: [ShelfItem]) -> Bool {
        items.count >= 2 && items.allSatisfy(\.isReadyPicture)
    }

    static func render(_ request: Request) -> Result? {
        let items = request.items
        guard available(items) else { return nil }
        let options = Annotator.Options(context: false, shrink: false)
        let dpi = items.compactMap { Upright.dpi(at: $0.url) }.max()
        let style: PicturePlan.Style
        switch request.mode {
        case .wipe, .changes:
            guard items.count == 2, let first = Annotator.render(items[0], options)?.0,
                  let second = Annotator.render(items[1], options)?.0 else { return nil }
            let card = card(items[0], first, request.rounding)
            guard var made = compare(first, second, showChanges: request.mode == .changes, card: card) else { return nil }
            let scale = CGFloat(made.image.width) / CGFloat(max(first.width, second.width))
            made.dpi = dpi.map { $0 * scale }
            return made
        case .column: style = .column
        case .row: style = .row
        case .grid: style = .grid
        }
        // Old shelf entries may have no dimensions. A downloaded file may have changed.
        let sizes = items.compactMap { Upright.pixelSize(at: $0.url) }.map { CGSize(width: $0.width, height: $0.height) }
        // Clear between the pictures, so whatever they are put on shows there.
        // Half as wide as the room the background gives around them.
        guard sizes.count == items.count, let close = PicturePlan(sizes, style: style, gap: 0)?.size else { return nil }
        let gap = (CaptureFrame(.adaptive).inset(shortSide: min(close.width, close.height)) / 2).rounded()
        // One radius for all, so they look like one set.
        let radius = (request.rounding ?? 0.012) * (sizes.map { min($0.width, $0.height) }.min() ?? 0)
        guard let plan = PicturePlan(sizes, style: style, gap: gap),
              let canvas = CGContext.rgba(Int(plan.size.width), Int(plan.size.height)) else { return nil }
        canvas.interpolationQuality = .high
        for (frame, item) in zip(plan.frames, items) {
            guard !Task.isCancelled, autoreleasepool(invoking: {
                guard let image = Annotator.render(item, options)?.0 else { return false }
                let rect = CGRect(x: frame.minX, y: plan.size.height - frame.maxY, width: frame.width, height: frame.height)
                canvas.saveGState()
                canvas.addPath(outline(rect, share: max(radius / min(frame.width, frame.height), request.rounding == nil ? card(item, image, nil) : 0)))
                canvas.clip()
                canvas.draw(image, in: rect)
                canvas.restoreGState()
                return true
            }) else { return nil }
        }
        return canvas.makeImage().map { Result(image: $0, dpi: dpi.map { $0 * plan.frames[0].width / sizes[0].width }) }
    }

    /// The radius of a picture's corners, in shares of its shorter side.
    private static func card(_ item: ShelfItem, _ image: CGImage, _ rounding: CGFloat?) -> CGFloat {
        var frame = CaptureFrame(.adaptive).applying(to: item.frame)
        frame.rounding = rounding
        return frame.radius(shortSide: 1, in: image)
    }

    private static func outline(_ rect: CGRect, share: CGFloat) -> CGPath {
        let radius = share * min(rect.width, rect.height)
        return CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
    }

    /// The slider as a picture: `before` up to `share` of the width, a line there, and the rest of
    /// `after`. Each name is cut off by the line with its own picture. `unit` is a point in pixels.
    static func split(_ result: Result, at share: CGFloat, unit: CGFloat, left: CGImage?, right: CGImage?) -> CGImage? {
        let width = result.image.width, height = result.image.height
        guard let before = result.before, let canvas = CGContext.rgba(width, height) else { return nil }
        let all = CGRect(x: 0, y: 0, width: width, height: height), x = (share * all.width).rounded()
        for (image, name, part) in [(before, left, CGRect(x: 0, y: 0, width: x, height: all.height)),
                                    (result.image, right, CGRect(x: x, y: 0, width: all.width - x, height: all.height))] {
            canvas.saveGState()
            canvas.clip(to: part)
            canvas.draw(image, in: all)
            if let name {
                let at = image === before ? 0 : width - name.width
                canvas.draw(name, in: CGRect(x: at, y: 0, width: name.width, height: name.height))
            }
            canvas.restoreGState()
        }
        canvas.setFillColor(CGColor(srgbRed: 1, green: 0.33, blue: 0.14, alpha: 1))
        canvas.fill(CGRect(x: x - unit, y: 0, width: unit * 2, height: all.height))
        return canvas.makeImage()
    }

    static func compare(_ first: CGImage, _ second: CGImage, showChanges: Bool, card: CGFloat = 0) -> Result? {
        let w = max(first.width, second.width), h = max(first.height, second.height)
        let scale = min(1, 3072 / CGFloat(max(w, h)))
        let width = Int(ceil(CGFloat(w) * scale)), height = Int(ceil(CGFloat(h) * scale))
        func aligned(_ image: CGImage) -> CGImage? {
            guard let canvas = CGContext.rgba(width, height) else { return nil }
            let size = CGSize(width: CGFloat(image.width) * scale, height: CGFloat(image.height) * scale)
            canvas.clear(CGRect(x: 0, y: 0, width: width, height: height))
            let rect = CGRect(origin: CGPoint(x: 0, y: CGFloat(height) - size.height), size: size)
            canvas.addPath(outline(rect, share: card))
            canvas.clip()
            canvas.draw(image, in: rect)
            return canvas.makeImage()
        }
        guard let before = aligned(first), let after = aligned(second) else { return nil }
        if !showChanges { return Result(image: after, before: before, colors: after) }
        guard let a = before.rgbaBytes(width: width, height: height),
              let b = after.rgbaBytes(width: width, height: height),
              let delta = PicturePlan.changes(a, b, width: width),
              let provider = CGDataProvider(data: Data(delta.pixels) as CFData),
              let faded = CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
                                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
                                provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
        else { return nil }
        guard let canvas = CGContext.rgba(width, height) else { return nil }
        canvas.draw(faded, in: CGRect(x: 0, y: 0, width: width, height: height))
        let line = max(2, CGFloat(min(width, height)) / 260)
        canvas.setStrokeColor(CGColor(srgbRed: 1, green: 0.33, blue: 0.14, alpha: 1))
        canvas.setLineWidth(line)
        for part in delta.parts {
            let box = CGRect(x: part.minX, y: CGFloat(height) - part.maxY, width: part.width, height: part.height).insetBy(dx: line / 2, dy: line / 2)
            let radius = min(line * 3, box.width / 2, box.height / 2)
            canvas.addPath(CGPath(roundedRect: box, cornerWidth: radius, cornerHeight: radius, transform: nil))
        }
        canvas.strokePath()
        // The background goes with the picture itself, not with the faded one.
        return canvas.makeImage().map { Result(image: $0, changes: delta.parts.count, colors: after) }
    }
}
