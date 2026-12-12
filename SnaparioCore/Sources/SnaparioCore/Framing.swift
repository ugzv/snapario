import CoreGraphics
import Foundation

/// What a row needs to know about one picture to give it a cell.
public struct CellShape: Hashable, Sendable {
    /// The picture's width over its height.
    public var aspect: CGFloat
    /// The picture's size in points when one of its pixels takes one screen pixel. Nil when
    /// the size is not known, or the picture has no size of its own, such as a file icon.
    public var trueSize: CGSize?

    public init(aspect: CGFloat, trueSize: CGSize? = nil) {
        self.aspect = aspect
        self.trueSize = trueSize
    }
}

/// Where pictures sit on the shelf: the size of each cell in a row, and the part of a
/// picture its cell shows. A picture is never stretched past its true size, since that is
/// what makes it blurry.
public enum Framing {
    /// Cells keep the picture's own shape within these limits, so a wide screenshot looks
    /// wide without one extreme picture taking a whole row.
    public static let aspectLimits: ClosedRange<CGFloat> = 0.6...2.4
    /// A row of small pictures is still this tall, so the buttons on a picture fit.
    public static let minRowHeight: CGFloat = 44
    /// How much a picture grows under the pointer. Previews are made sharp at this size.
    public static let lift: CGFloat = 1.05
    /// The gap under the heading belongs to the pictures, which grow into it on hover.
    public static let headingGap: CGFloat = 6
    /// No preview is made with more pixels than this on its longer side.
    public static let maxPixelSide = 4096
    /// The share of a cell's shorter side a file icon takes.
    private static let iconShare: CGFloat = 0.76
    /// A row short of the width by no more than this share is stretched to fill it.
    private static let fillShare: CGFloat = 0.15

    /// The cells of one row, side by side from x 0. The row fills `width` at the height
    /// where its pictures add up to it, but is never taller than `maxHeight`, nor than its
    /// tallest picture at true size. Width left over goes to pictures wider than the limit.
    public static func row(_ shapes: [CellShape], width: CGFloat, maxHeight: CGFloat, spacing: CGFloat) -> [CGRect] {
        guard !shapes.isEmpty, width > 0 else { return [] }
        let aspects = shapes.map { min(max($0.aspect, aspectLimits.lowerBound), aspectLimits.upperBound) }
        let room = width - spacing * CGFloat(shapes.count - 1)
        let tallest = shapes.map { $0.trueSize?.height ?? .infinity }.max() ?? .infinity
        let height = max(min(room / aspects.reduce(0, +), maxHeight, max(tallest, min(minRowHeight, maxHeight))), 0)
        var widths = aspects.map { $0 * height }

        // More of a wide picture shows where the row has width to spare.
        let wants = zip(shapes, widths).map { shape, cell in
            max(shape.aspect * min(height, shape.trueSize?.height ?? height) - cell, 0)
        }
        let wanted = wants.reduce(0, +)
        let spare = room - widths.reduce(0, +)
        if wanted > 0, spare > 0 {
            for index in widths.indices { widths[index] += wants[index] * min(spare / wanted, 1) }
        }

        // A narrow margin left on one side reads as a mistake, so such a row is filled at the
        // cost of a sliver off the bottom. No picture grows past its true width.
        let used = widths.reduce(0, +)
        if used > 0, room > used, room - used <= room * fillShare {
            for index in widths.indices {
                let widest = max(widths[index], shapes[index].trueSize?.width ?? .infinity)
                widths[index] = min(widths[index] * room / used, widest)
            }
        }

        var x: CGFloat = 0
        return widths.map { cell in
            defer { x += cell + spacing }
            return CGRect(x: x, y: 0, width: cell, height: height)
        }
    }

    /// How many of the pictures, in order, go in each of up to `rows` rows, split so the rows
    /// come out about equally wide, and so about equally tall.
    public static func rowCounts(_ shapes: [CellShape], rows: Int) -> [Int] {
        let aspects = shapes.map { min(max($0.aspect, aspectLimits.lowerBound), aspectLimits.upperBound) }
        let rowCount = max(1, min(rows, aspects.count))
        var counts: [Int] = []
        var index = 0
        var remaining = aspects.reduce(0, +)
        for row in 0..<rowCount {
            let rowsLeft = rowCount - row
            if rowsLeft == 1 {
                counts.append(aspects.count - index)
                break
            }
            let goal = remaining / CGFloat(rowsLeft)
            var sum: CGFloat = 0
            let first = index
            // Leave at least one picture for each row still to come.
            while index < aspects.count - (rowsLeft - 1) {
                let next = aspects[index]
                if index > first, abs(sum + next - goal) > abs(sum - goal) { break }
                sum += next
                index += 1
            }
            counts.append(index - first)
            remaining -= sum
        }
        return counts
    }

    /// Gaps and margins belong to the nearest picture. Only the heading (nil) targets
    /// the whole set. `yUp` is true where y grows upward.
    public static func cell(at point: CGPoint, in cells: [CGRect], yUp: Bool) -> Int? {
        guard let first = cells.first else { return nil }
        if let inside = cells.firstIndex(where: { $0.contains(point) }) { return inside }
        let all = cells.dropFirst().reduce(first) { $0.union($1) }
        let above = yUp ? point.y - all.maxY : all.minY - point.y
        guard above <= headingGap else { return nil }
        func distance(_ cell: CGRect) -> CGFloat {
            hypot(max(cell.minX - point.x, 0, point.x - cell.maxX), max(cell.minY - point.y, 0, point.y - cell.maxY))
        }
        // Room beside a row goes to that row's pictures, not to a nearer one in the row above.
        let level = cells.indices.filter { cells[$0].minY <= point.y && point.y <= cells[$0].maxY }
        return (level.isEmpty ? Array(cells.indices) : level).min { distance(cells[$0]) < distance(cells[$1]) }
    }

    /// Where a picture of this shape is drawn in its cell, from the cell's top left. It
    /// covers the cell, and what spills over is cut off at the right or the bottom: the top
    /// left is where a page or a line starts. A picture too small to cover the cell at its
    /// true size sits in the middle at that size.
    public static func frame(of shape: CellShape, in cell: CGSize) -> CGRect {
        guard shape.aspect > 0, cell.width > 0, cell.height > 0 else { return CGRect(origin: .zero, size: cell) }
        var height = max(cell.height, cell.width / shape.aspect)
        if let trueHeight = shape.trueSize?.height, trueHeight > 0 { height = min(height, trueHeight) }
        let width = height * shape.aspect
        return CGRect(
            x: max((cell.width - width) / 2, 0), y: max((cell.height - height) / 2, 0),
            width: width, height: height)
    }

    /// Where a file's icon is drawn in its cell: whole, in the middle.
    public static func iconFrame(in cell: CGSize) -> CGRect {
        let side = min(cell.width, cell.height) * iconShare
        return CGRect(x: (cell.width - side) / 2, y: (cell.height - side) / 2, width: side, height: side)
    }

    /// The pixels a preview needs on its longer side to stay sharp in the largest cell the
    /// shelf can give it, on a screen with `scale` pixels to a point. With no `aspect`, the
    /// shape is not known yet and the preview must fit a square.
    public static func pixelSide(aspect: CGFloat?, largestCell: CGSize, scale: CGFloat) -> Int {
        var side = max(largestCell.width, largestCell.height)
        if let aspect, aspect > 0 {
            let shown = frame(of: CellShape(aspect: aspect), in: row(
                [CellShape(aspect: aspect)], width: largestCell.width, maxHeight: largestCell.height, spacing: 0)[0].size)
            side = max(shown.width, shown.height)
        }
        return min(Int((side * lift * scale).rounded(.up)), maxPixelSide)
    }
}

public extension ShelfItem {
    /// The picture's size in points on a screen with `scale` pixels to a point, when known.
    func trueSize(scale: CGFloat) -> CGSize? {
        guard let pixelWidth, let pixelHeight, pixelWidth > 0, pixelHeight > 0, scale > 0 else { return nil }
        return CGSize(width: CGFloat(pixelWidth) / scale, height: CGFloat(pixelHeight) / scale)
    }
}

/// Only the shared copy gets a frame. Its dimensions follow the picture in pixels,
/// so a Retina capture and a repeat on a different display have the same proportions.
public struct CaptureFrame: Codable, Hashable, Sendable {
    public enum Background: String, Codable, CaseIterable, Sendable {
        case clean, adaptive, desktop, studio, transparent, solid, custom
        case ember, tide, summit, sunset, aurora, ocean, midnight, peach
    }
    public enum Padding: String, Codable, CaseIterable, Sendable {
        case compact, regular, spacious
    }

    public var background: Background
    public var padding = Padding.regular
    public var shadow = true
    /// Nil follows the sharing settings and lets small crops omit the footer.
    public var footer: Bool?
    public var branding: Bool?
    // Optional additions keep previously saved frames readable.
    public var canvas: Canvas?
    public var customSize: CGSize?
    public var insetShare: CGFloat?
    public var rounding: CGFloat?
    public var shadowStrength: CGFloat?
    public var softness: CGFloat?
    public var border: CGFloat?
    public var blur: CGFloat?
    public var patternStrength: CGFloat?
    public static let defaultPatternStrength: CGFloat = 0.5
    public var color: UInt32?
    public var tone: Tone?
    public var wallpaper: UUID?
    public var watermark: UUID?
    public var position: Position?
    public var opacity: CGFloat?
    public var device: Bool?
    public var agent: Bool?
    public var variation: Int?
    private var cornerShare: CGFloat = 0

    public init(_ background: Background = .clean) { self.background = background }

    public static func selection(_ box: ScreenBox) -> Self {
        let short = min(box.rect.width, box.rect.height)
        guard box.kind == .surface, short > 0 else { return Self() }
        var result = Self(.adaptive)
        result.cornerShare = min(0.5, max(0, (box.cornerRadius ?? 0) / short))
        return result
    }

    public func radius(shortSide: CGFloat, in image: CGImage? = nil) -> CGFloat {
        if rounding != nil || cornerShare > 0 {
            return min(0.5, max(0, rounding ?? cornerShare)) * shortSide
        }
        guard background == .adaptive, device != true, let image else { return 0 }
        let sourceSide = CGFloat(min(image.width, image.height))
        let share: CGFloat = 0.012
        let radius = share * sourceSide
        guard radius >= 2, inset(shortSide: sourceSide) > 0, Self.hasPlainCorners(image, radius: radius) else { return 0 }
        return share * shortSide
    }

    /// Check only the triangles around the proposed arcs, in the covered copy.
    /// Each corner can have its own tint, but no text, lines or cutouts.
    private static func hasPlainCorners(_ image: CGImage, radius: CGFloat) -> Bool {
        let side = Int(ceil(radius)) + 1
        guard let tile = CGContext(data: nil, width: side, height: side, bitsPerComponent: 8, bytesPerRow: side * 4,
                                   space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = tile.data else { return false }
        tile.setBlendMode(.copy)
        let pixels = data.assumingMemoryBound(to: SIMD4<UInt8>.self)
        for left in [0, image.width - side] {
            for top in [0, image.height - side] {
                guard let corner = image.cropping(to: CGRect(x: left, y: top, width: side, height: side)) else { return false }
                tile.draw(corner, in: CGRect(x: 0, y: 0, width: side, height: side))
                func pixel(_ x: Int, _ y: Int) -> SIMD4<UInt8> {
                    pixels[(top == 0 ? y : side - 1 - y) * side + (left == 0 ? x : side - 1 - x)]
                }
                let base = pixel(0, 0)
                for y in 0..<side {
                    for x in 0..<(side - y) {
                        let p = pixel(x, y)
                        guard p.w == 255, abs(Int(p.x) - Int(base.x)) <= 5,
                              abs(Int(p.y) - Int(base.y)) <= 5, abs(Int(p.z) - Int(base.z)) <= 5 else { return false }
                    }
                }
            }
        }
        return true
    }

    /// A screen crop can include the page behind a rounded photo. Measure the
    /// covered copy at pixel resolution, including any extra row or column.
    public func roundedSubject(in image: CGImage) -> (rect: CGRect, radius: CGFloat)? {
        subjectBounds(in: image, exporting: false)?.first
    }

    typealias Card = (rect: CGRect, radius: CGFloat)

    func subjectBounds(in image: CGImage, exporting: Bool) -> [Card]? {
        let w = image.width, h = image.height, stride = image.bytesPerRow
        guard background == .adaptive || (exporting && background == .transparent),
              rounding == nil, min(w, h) >= 16,
              image.bitsPerPixel == 32, let data = image.dataProvider?.data as Data?,
              stride >= w * 4, data.count >= (h - 1) * stride + w * 4 else { return nil }
        return data.withUnsafeBytes { bytes in
            // Compare all channels alike, regardless of their order.
            typealias Pixel = SIMD4<UInt8>
            func pixel(_ x: Int, _ y: Int) -> Pixel {
                bytes.loadUnaligned(fromByteOffset: y * stride + x * 4, as: Pixel.self)
            }
            // A loose drag can catch a thin divider at the edge of the page.
            // Only ignore a long, faint rule separated by a clear gutter.
            func divider(_ length: Int, _ at: (Int, Int) -> Pixel) -> Int {
                guard exporting, min(w, h) >= 64 else { return 0 }
                let paper = at(0, 4), ink = at(length / 2, 0)
                guard ink != paper else { return 0 }
                func nearPaper(_ color: Pixel) -> Bool {
                    let delta = SIMD4<Int16>(clamping: color) &- SIMD4<Int16>(clamping: paper)
                    return delta.min() >= -32 && delta.max() <= 32
                }
                guard nearPaper(ink) else { return 0 }
                for d in 0...4 {
                    var solid = 0
                    for i in 0..<length {
                        let p = at(i, d)
                        if p == ink { solid += 1 }
                        else if p != paper && !nearPaper(p) { return 0 }
                    }
                    if solid == 0 {
                        return (0..<length).allSatisfy { at($0, d) == paper && at($0, d + 1) == paper } ? d : 0
                    }
                    guard solid >= length * 3 / 4 else { return 0 }
                }
                return 0
            }
            let y0 = divider(w, pixel), y1 = h - divider(w) { pixel($0, h - 1 - $1) }
            let x0 = divider(h) { pixel($1, $0) }, x1 = w - divider(h) { pixel(w - 1 - $1, $0) }
            let page = pixel(x0, y0)
            guard pixel(x1 - 1, y0) == page, pixel(x0, y1 - 1) == page, pixel(x1 - 1, y1 - 1) == page else { return nil }

            // Only skip entirely blank margins. Keep any mark outside the card.
            func column(_ x: Int) -> Bool { (y0..<y1).contains { pixel(x, $0) != page } }
            func row(_ y: Int) -> Bool { (x0..<x1).contains { pixel($0, y) != page } }
            // A saved selection already has its matte. Trim only empty pixels,
            // even when a soft shadow originally needed a wider margin.
            let masked = exporting && page == .zero && (border ?? 0) == 0 && device != true
                && [.premultipliedFirst, .premultipliedLast, .first, .last].contains(image.alphaInfo)
            let limit = masked ? 2 : exporting ? 8 : 16
            guard let left = (x0...w / limit).first(where: column),
                  let right = ((w - x1)...w / limit).first(where: { column(w - 1 - $0) }),
                  let top = (y0...h / limit).first(where: row),
                  let bottom = ((h - y1)...h / limit).first(where: { row(h - 1 - $0) }) else { return nil }
            let rect = CGRect(x: left, y: top, width: w - left - right, height: h - top - bottom)
            if masked && min(left, top, right, bottom) > 0 { return [(rect, 0)] }
            // Split a mosaic along uninterrupted page gutters. Every piece
            // must have its own outline, so a mark between cards stops cleanup.
            var cards: [Card] = []
            func split(_ xs: Range<Int>, _ ys: Range<Int>) -> Bool {
                func occupied(_ x: Int) -> Bool { ys.contains { pixel(x, $0) != page } }
                func filled(_ y: Int) -> Bool { xs.contains { pixel($0, y) != page } }
                guard let x0 = xs.first(where: occupied), let x1 = xs.last(where: occupied),
                      let y0 = ys.first(where: filled), let y1 = ys.last(where: filled),
                      x1 - x0 >= 39, y1 - y0 >= 39, cards.count < 16 else { return false }
                let x = x0..<(x1 + 1), y = y0..<(y1 + 1)
                if let gap = x.first(where: { !occupied($0) }) {
                    return split(x0..<gap, y) && split((gap + 1)..<x.upperBound, y)
                }
                if let gap = y.first(where: { !filled($0) }) {
                    return split(x, y0..<gap) && split(x, (gap + 1)..<y.upperBound)
                }
                let box = CGRect(x: x0, y: y0, width: x.count, height: y.count)
                guard let card = measure(box), card.radius > 0 else { return false }
                cards.append(card)
                return true
            }
            if exporting, (border ?? 0) == 0, device != true,
               split(left..<(w - right), top..<(h - bottom)), cards.count > 1 {
                return cards
            }
            return measure(rect).map { [$0] }

            func measure(_ rect: CGRect) -> Card? {
                let left = Int(rect.minX), top = Int(rect.minY)
                let right = w - Int(rect.maxX), bottom = h - Int(rect.maxY)
                let corners = [(left, top, 1, 1), (w - right - 1, top, -1, 1),
                               (left, h - bottom - 1, 1, -1), (w - right - 1, h - bottom - 1, -1, -1)]
                // The diagonal meets a circle at (1 - 1/√2) times its radius.
                let half = Int(min(rect.width, rect.height)) / 2
                // A square photo must have an unbroken outline inside the page.
                if exporting, min(left, right, top, bottom) > 0,
                   (left..<(w - right)).allSatisfy({ pixel($0, top) != page && pixel($0, h - bottom - 1) != page }),
                   (top..<(h - bottom)).allSatisfy({ pixel(left, $0) != page && pixel(w - right - 1, $0) != page }) {
                    return (rect, 0)
                }
                // A tight capture can shave a pixel or two off one side.
                let samples = corners.prefix(exporting ? 4 : 1)
                let diagonals = samples.compactMap { x, y, dx, dy in
                    (0..<half).first { pixel(x + $0 * dx, y + $0 * dy) != page }
                }
                guard diagonals.count == samples.count, let d = diagonals.min(), d >= 2 else { return nil }
                let mean = CGFloat(diagonals.reduce(0, +)) / CGFloat(diagonals.count)
                let radius = (mean + 0.5) / (1 - 1 / CGFloat(2).squareRoot())
                guard radius <= CGFloat(half) + 2 else { return nil }
                // Trace both halves of each arc. The first non-page pixel on
                // every scan line must be within two pixels of the same circle.
                for (x, y, dx, dy) in corners {
                    for i in 0...d {
                        func follows(_ at: (Int) -> Pixel) -> Bool {
                            guard let j = (0...Int(radius)).first(where: { at($0) != page }) else { return false }
                            return abs(hypot(radius - CGFloat(i) - 0.5, radius - CGFloat(j) - 0.5) - radius) <= 2
                        }
                        guard follows({ pixel(x + $0 * dx, y + i * dy) }),
                              follows({ pixel(x + i * dx, y + $0 * dy) }) else { return nil }
                    }
                }
                return (rect, min(CGFloat(half), radius))
            }
        }
    }

    public func inset(shortSide: CGFloat) -> CGFloat {
        guard background != .clean else { return 0 }
        if let insetShare { return (min(0.5, max(0, insetShare)) * shortSide).rounded() }
        let multiplier: CGFloat = switch padding {
        case .compact: 0.6
        case .regular: 1
        case .spacious: 1.65
        }
        let regular = min(shortSide * 0.24, max(shortSide * 0.065, 2.4 * sqrt(shortSide)))
        return max(1, (regular * multiplier).rounded())
    }

    public static let defaultShadowStrength: CGFloat = 0.28
    public static let defaultSoftness: CGFloat = 0.56

    /// Leave room for the shadow to fade before the footer or canvas edge.
    /// Extra padding shouldn't lift a small control further off the page.
    public func shadowStyle(shortSide: CGFloat, clearance: CGFloat, backgroundLight: @autoclosure () -> CGFloat)
        -> (strength: CGFloat, blur: CGFloat, drop: CGFloat)? {
        guard shadow, background != .clean, clearance > 0 else { return nil }
        let span = min(clearance, shortSide * 0.1)
        let strength = shadowStrength ?? (Self.defaultShadowStrength + (0.5 - backgroundLight()) * 0.16)
        guard strength > 0 else { return nil }
        return (strength, span * (softness ?? Self.defaultSoftness), span * 0.12)
    }

    /// The credit shares the time's line. Drop it together with its separator
    /// if it would shorten the metadata. The title still has the full width.
    public func footerLayout(available: CGFloat, title: CGFloat, details: CGFloat, credit: CGFloat) -> (showCredit: Bool, inset: CGFloat) {
        let show = credit > 0 && details > 0 && details + credit <= available
        let longest = max(title, details + (show ? credit : 0))
        return (show, background == .adaptive ? max(0, floor((available - longest) / 2)) : 0)
    }

    public func includesStrip(size: CGSize, height: CGFloat, enabled: Bool) -> Bool {
        guard size.width >= 160 else { return false }
        return footer ?? (enabled && height <= size.height * 0.4)
    }
}

public extension CaptureFrame {
    enum Canvas: String, Codable, CaseIterable, Sendable {
        case original = "Original", square = "1:1", portrait = "4:5", wide = "16:9", story = "9:16", custom = "Custom"
    }
    enum Tone: String, Codable, CaseIterable, Sendable { case natural, light, dark }
    enum Position: String, Codable, CaseIterable, Sendable {
        case topLeft = "Top left", topRight = "Top right", bottomLeft = "Bottom left", bottomRight = "Bottom right"
    }
    enum Preset: String, Codable, CaseIterable, Sendable {
        case developer, social, product, documentation, agent
        public var frame: CaptureFrame {
            var result = CaptureFrame()
            result.footer = false
            switch self {
            case .developer:
                result.background = .midnight
                result.padding = .compact
                result.border = 1
            case .social:
                result.background = .sunset
                result.padding = .spacious
                result.canvas = .portrait
            case .product:
                result.background = .ember
                result.canvas = .wide
                result.shadowStrength = 0.32
            case .documentation:
                result.background = .solid
                result.color = 0xf2f4f7
                result.shadow = false
                result.border = 1
                result.padding = .compact
            case .agent:
                result.agent = true
            }
            return result
        }
    }

    /// The detected corner is part of the subject, not the design.
    func applying(to source: Self?) -> Self {
        var copy = self
        copy.cornerShare = source?.cornerShare ?? 0
        return copy
    }

    var decorated: Bool {
        background != .clean || (canvas ?? .original) != .original || watermark != nil || agent == true
    }

    struct Layout: Sendable {
        public let size: CGSize
        /// Bottom-left canvas coordinates, above the reserved footer.
        public let picture: CGRect
        public let gap: CGFloat
    }

    static let minimumSide = 128
    static let maximumSide = 6144

    /// A fixed canvas always includes the footer. Fit the source inside it at
    /// one scale, even when a portrait is going into a landscape canvas.
    func layout(for source: CGSize, footer: CGFloat = 0) -> Layout? {
        guard min(source.width, source.height) > 0, source.width.isFinite, source.height.isFinite,
              footer.isFinite, footer >= 0 else { return nil }
        let gap = inset(shortSide: min(source.width, source.height))
        let padded = CGSize(width: source.width + 2 * gap, height: source.height + 2 * gap)
        let size: CGSize
        switch canvas ?? .original {
        case .original:
            size = CGSize(width: padded.width, height: padded.height + footer)
        case .custom:
            guard let customSize, [customSize.width, customSize.height].allSatisfy({
                $0.isFinite && $0.rounded() == $0 && (CGFloat(Self.minimumSide)...CGFloat(Self.maximumSide)).contains($0)
            }) else { return nil }
            size = customSize
        case let format:
            let (w, h): (CGFloat, CGFloat) = switch format {
            case .portrait: (4, 5)
            case .wide: (16, 9)
            case .story: (9, 16)
            default: (1, 1)
            }
            let units = min(floor(CGFloat(Self.maximumSide) / max(w, h)), ceil(max(padded.width / w, padded.height / h)))
            size = CGSize(width: w * units, height: h * units)
        }
        guard size.height > footer else { return nil }
        let scale = min(size.width / padded.width, (size.height - footer) / padded.height)
        let width = source.width * scale, height = source.height * scale
        let rect = CGRect(x: (size.width - width) / 2, y: (size.height + footer - height) / 2,
                          width: width, height: height)
        return Layout(size: size, picture: rect, gap: gap * scale)
    }
}
