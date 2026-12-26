import AppKit
import SnaparioCore

/// Original pixel geometry matters for comparisons. Both images start at the
/// same top-left point. An extra strip in one image counts as a change.
nonisolated enum PictureBoard {
    enum Mode: String, CaseIterable, Sendable {
        case wipe = "Slider", changes = "What Changed", row = "Side by Side", column = "Top to Bottom", grid = "Grid"
    }
    enum Paper: String, CaseIterable, Sendable {
        case light = "Light", dark = "Dark", clear = "None"
    }
    struct Request: Equatable, Sendable {
        var items: [ShelfItem]
        var mode: Mode
        var gap: Int
        var paper: Paper
    }
    struct Result: Sendable {
        let image: CGImage
        var before: CGImage?
        var changes: Int?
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
            guard var made = compare(first, second, showChanges: request.mode == .changes) else { return nil }
            let scale = CGFloat(made.image.width) / CGFloat(max(first.width, second.width))
            made.dpi = dpi.map { $0 * scale }
            return made
        case .column: style = .column
        case .row: style = .row
        case .grid: style = .grid
        }
        // Old shelf entries may have no dimensions. A downloaded file may have changed.
        let sizes = items.compactMap { Upright.pixelSize(at: $0.url) }.map { CGSize(width: $0.width, height: $0.height) }
        guard sizes.count == items.count, let plan = PicturePlan(sizes, style: style, gap: CGFloat(request.gap)),
              let canvas = CGContext.rgba(Int(plan.size.width), Int(plan.size.height)) else { return nil }
        let bounds = CGRect(origin: .zero, size: plan.size)
        if request.paper == .clear { canvas.clear(bounds) }
        else {
            canvas.setFillColor(gray: request.paper == .light ? 0.97 : 0.11, alpha: 1)
            canvas.fill(bounds)
        }
        canvas.interpolationQuality = .high
        for (frame, item) in zip(plan.frames, items) {
            guard !Task.isCancelled, autoreleasepool(invoking: {
                guard let image = Annotator.render(item, options)?.0 else { return false }
                let rect = CGRect(x: frame.minX, y: plan.size.height - frame.maxY, width: frame.width, height: frame.height)
                canvas.draw(image, in: rect)
                return true
            }) else { return nil }
        }
        return canvas.makeImage().map { Result(image: $0, dpi: dpi.map { $0 * plan.frames[0].width / sizes[0].width }) }
    }

    static func compare(_ first: CGImage, _ second: CGImage, showChanges: Bool) -> Result? {
        let w = max(first.width, second.width), h = max(first.height, second.height)
        let scale = min(1, 3072 / CGFloat(max(w, h)))
        let width = Int(ceil(CGFloat(w) * scale)), height = Int(ceil(CGFloat(h) * scale))
        func aligned(_ image: CGImage) -> CGImage? {
            guard let canvas = CGContext.rgba(width, height) else { return nil }
            let size = CGSize(width: CGFloat(image.width) * scale, height: CGFloat(image.height) * scale)
            canvas.clear(CGRect(x: 0, y: 0, width: width, height: height))
            canvas.draw(image, in: CGRect(origin: CGPoint(x: 0, y: CGFloat(height) - size.height), size: size))
            return canvas.makeImage()
        }
        guard let before = aligned(first), let after = aligned(second) else { return nil }
        if !showChanges { return Result(image: after, before: before) }
        guard let a = before.rgbaBytes(width: width, height: height),
              let b = after.rgbaBytes(width: width, height: height),
              let delta = PicturePlan.changes(a, b),
              let provider = CGDataProvider(data: Data(delta.pixels) as CFData),
              let map = CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
                                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
                                provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
        else { return nil }
        return Result(image: map, changes: delta.count)
    }
}
