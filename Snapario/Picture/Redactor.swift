import AppKit
import CoreImage
import SnaparioCore

/// Covers the hidden parts of a picture, so that nothing of them can be read or worked back
/// out, and what is left looks as if it always said that: stand-in text, a row of dots, a
/// melted photo, or pixels.
nonisolated enum Redactor {
    /// Stands in for a hidden part that cannot be covered any other way.
    private static let fill = NSColor(white: 0.55, alpha: 1)

    /// A picture file with its hidden parts covered, and no longer than `limit` on either side.
    static func picture(at url: URL, hiding areas: [HiddenArea], limit: Int? = nil) -> CGImage? {
        guard !areas.isEmpty else { return Upright.image(at: url, limit: limit) }
        guard let full = Upright.image(at: url).flatMap({ hiding(areas, in: $0) }) else { return nil }
        guard let limit, max(full.width, full.height) > limit else { return full }
        return full.scaled(by: CGFloat(limit) / CGFloat(max(full.width, full.height)))
    }

    /// The picture with each of `areas` covered. One with a stand-in is rewritten to look
    /// untouched; any other is dotted out, melted or pixelated. Tells `onPaint` what it puts in the place
    /// of each that is erased, and where, in pixels from the top left.
    static func hiding(_ areas: [HiddenArea], in image: CGImage, onPaint: ((HiddenArea, CGImage, CGRect) -> Void)? = nil) -> CGImage? {
        guard !areas.isEmpty else { return image }
        guard let canvas = image.canvas() else { return nil }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: canvas, flipped: false)
        defer { NSGraphicsContext.restoreGraphicsState() }
        // What was painted on the screen comes first, as if the picture had been taken so: what is
        // hidden beside it later has to cover that too.
        var image = image, areas = areas
        for (area, part, place) in areas.compactMap({ area in painted(over: area, in: image).map { (area, $0.image, $0.place) } }) {
            canvas.draw(part, in: CGRect(x: place.minX, y: CGFloat(image.height) - place.maxY, width: place.width, height: place.height))
            areas.removeAll { $0.id == area.id }
        }
        if areas.isEmpty { return canvas.makeImage() }
        if let now = canvas.makeImage() { image = now }
        // What is erased goes last, and is made from what is round it: never from a part that is
        // still to be hidden, or that would come back there.
        var waiting = areas.filter { $0.erased == true }
        for area in areas.filter({ $0.erased != true }) + waiting {
            // Cropping measures from the picture's top left, as the area does. Drawing does not.
            var source = area.rect.scaled(to: CGSize(width: image.width, height: image.height))
            var box = CGRect(x: source.minX, y: CGFloat(image.height) - source.maxY, width: source.width, height: source.height)
            if area.erased == true {
                waiting.removeFirst()
                let others = waiting.map { $0.rect.scaled(to: CGSize(width: image.width, height: image.height)) }
                guard let covered = canvas.makeImage(), let patch = Fill.patch(over: source, shape: area.shape, avoiding: others, in: covered, painter: ErasePainter.paint) else { fillHidden(box, in: canvas); continue }
                let place = patch.rect
                onPaint?(area, patch.image, place)
                canvas.draw(patch.image, in: CGRect(x: place.minX, y: CGFloat(image.height) - place.maxY, width: place.width, height: place.height))
                continue
            }
            if area.face == true {
                meltPhoto(source, at: box, of: image, in: canvas)
                continue
            }
            if let standIn = area.standIn, rewrite(source, as: standIn, at: box, of: image, in: canvas) { continue }
            canvas.saveGState()
            defer { canvas.restoreGState() }
            // A button or a card that is hidden stays one: its border and corners say nothing.
            let shape = area.standIn == nil ? ThingShape.find(near: source, within: 1.5, in: image) : nil
            if let shape {
                let inset = shape.border + 1
                source = shape.rect.insetBy(dx: inset, dy: inset)
                box = CGRect(x: source.minX, y: CGFloat(image.height) - source.maxY, width: source.width, height: source.height)
                var flip = CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: 0, ty: CGFloat(image.height))
                if let inside = shape.path(inset: inset).copy(using: &flip) { canvas.addPath(inside); canvas.clip() }
            }
            if area.standIn == nil, dotOut(source, inside: shape, at: box, of: image, in: canvas) { continue }
            guard let mosaic = mosaic(of: image, in: source) else {
                fillHidden(box, in: canvas)
                continue
            }
            // Over a photo the same blocks run into each other, which sits better in one.
            if PlainPatch(of: image, in: source.integral) == nil,
               let soft = softened(mosaic, patch: source.width / CGFloat(mosaic.width)) {
                canvas.interpolationQuality = .high
                canvas.draw(soft, in: box)
            } else {
                // Its corners are rounded only where they can be filled with the page, so nothing shows in them.
                if shape == nil, let page = PlainPatch(of: image, in: source.insetBy(dx: -4, dy: -4).integral)?.backgroundColor {
                    canvas.setFillColor(page.cgColor)
                    canvas.fill(box)
                    let corner = min(12, min(box.height, box.width) * 0.15)
                    canvas.addPath(CGPath(roundedRect: box, cornerWidth: corner, cornerHeight: corner, transform: nil))
                    canvas.clip()
                }
                canvas.interpolationQuality = .none
                canvas.draw(mosaic, in: box)
            }
        }
        return canvas.makeImage()
    }

    /// What was painted over an erased part on the screen, when that is there and covers all of it.
    private static func painted(over area: HiddenArea, in image: CGImage) -> (image: CGImage, place: CGRect)? {
        guard area.erased == true, let painted = area.painted else { return nil }
        let size = CGSize(width: image.width, height: image.height), at = painted.rect.scaled(to: size)
        let place = CGRect(x: at.minX.rounded(), y: at.minY.rounded(), width: at.width.rounded(), height: at.height.rounded())
        guard place.insetBy(dx: -1, dy: -1).contains(area.rect.scaled(to: size)), let part = painted.image else { return nil }
        return (part, place)
    }

    /// Paints over a piece of text with the colour behind it and writes `standIn` there in
    /// the text's own colour, so the picture looks as if it always said that.
    ///
    /// Text recognition places a word's sides only roughly, so the sides are moved to the
    /// nearest gaps between words. Returns false when the background is not one plain
    /// colour, such as text over a photo; the caller then pixelates instead.
    private static func rewrite(_ source: CGRect, as standIn: String, at box: CGRect, of image: CGImage, in canvas: CGContext) -> Bool {
        // Look a little past both sides, to find the gaps around the text.
        let reach = (source.height * 0.7).rounded()
        let wide = source.insetBy(dx: -reach, dy: 0)
            .intersection(CGRect(x: 0, y: 0, width: image.width, height: image.height)).integral
        guard let patch = PlainPatch(of: image, in: wide) else { return false }
        let (columns, rows) = (patch.columns, patch.rows)
        let distance = patch.distance

        // Columns with nothing but background are the gaps between words and letters.
        let empty = (0..<columns).map { column in (0..<rows).allSatisfy { distance($0 * columns + column) <= PlainPatch.contentDistance } }
        // A gap between words is wider than one between letters.
        let wordGap = max(Int(source.height * 0.12), 3)
        var gaps: [Range<Int>] = []
        var start: Int?
        for column in 0...columns {
            if column < columns, empty[column] {
                if start == nil { start = column }
            } else if let from = start {
                // A gap that runs to the edge of the view counts whatever its width.
                if column - from >= wordGap || from == 0 || column == columns { gaps.append(from..<column) }
                start = nil
            }
        }
        func nearestGap(to edge: Int) -> Range<Int>? {
            gaps.min { abs(($0.lowerBound + $0.upperBound) / 2 - edge) < abs(($1.lowerBound + $1.upperBound) / 2 - edge) }
        }
        let roughLeft = Int(source.minX - wide.minX), roughRight = Int(source.maxX - wide.minX)
        let pad = max(Int(source.height * 0.04), 1)
        let left = max((nearestGap(to: roughLeft)?.upperBound ?? roughLeft) - pad, 0)
        let gapAfter = nearestGap(to: roughRight)
        var right = min((gapAfter?.lowerBound ?? roughRight) + pad, columns)
        guard right - left > 4 else { return false }

        // The text's colour is the one furthest from the background.
        var ink = 0, inkDistance = 0
        for row in 0..<rows {
            for column in left..<right where distance(row * columns + column) > inkDistance {
                ink = row * columns + column
                inkDistance = distance(ink)
            }
        }
        guard inkDistance > 40 else { return false }

        // The box is one full line of text, from the bottom of a hanging "g" to the top of a
        // capital, plus the growth added when it was found (see `PrivateDetails.area`).
        let textHeight = box.height / (1 + 2 * PrivateDetails.verticalGrowth)
        let line = PrivateDetails.tallShare + PrivateDetails.hangShare
        var font = NSFont.systemFont(ofSize: textHeight / line)
        let inkColor = patch.color(of: ink)
        var label = NSAttributedString(string: standIn, attributes: [.font: font, .foregroundColor: inkColor])
        // A stand-in wider than what it replaces first takes the empty space after it,
        // leaving a clear gap before the next word. Only then is it made smaller.
        let wanted = Int(label.size().width.rounded(.up)) + pad * 2
        if wanted > right - left, let gapAfter {
            right = min(left + wanted, max(gapAfter.upperBound - Int(source.height * 0.3), right))
        }
        let cover = CGRect(x: wide.minX - source.minX + box.minX + CGFloat(left), y: box.minY, width: CGFloat(right - left), height: box.height)
        canvas.setFillColor(patch.backgroundColor.cgColor)
        canvas.fill(cover)

        let room = cover.width - CGFloat(pad * 2)
        if label.size().width > room {
            font = NSFont.systemFont(ofSize: font.pointSize * room / label.size().width)
            label = NSAttributedString(string: standIn, attributes: [.font: font, .foregroundColor: inkColor])
        }
        // On the line the old text stood on, whatever size the stand-in ended up.
        let baseline = box.minY + (PrivateDetails.verticalGrowth + PrivateDetails.hangShare / line) * textHeight
        label.draw(at: CGPoint(x: cover.minX + CGFloat(pad), y: baseline + font.descender))
        return true
    }

    /// A hidden profile picture is cut down to this many patches a side.
    private static let photoPatches = 6

    /// Hides a profile picture by melting it into a soft blur of its own colours. It still
    /// reads as a photo of someone, in the place and shape it had, with any ring or border
    /// around it untouched, but no face can be made out or worked back.
    private static func meltPhoto(_ source: CGRect, at box: CGRect, of image: CGImage, in canvas: CGContext) {
        // Shrinking to a few patches is where the face is lost for good. The blur after
        // only smooths the patches' edges away.
        let tiny = CGContext.rgba(photoPatches, photoPatches)
        tiny?.interpolationQuality = .high
        guard let crop = image.cropping(to: source.integral), let tiny else { return fillHidden(box, in: canvas) }
        tiny.draw(crop, in: CGRect(x: 0, y: 0, width: photoPatches, height: photoPatches))
        guard let patches = tiny.makeImage(),
              let melted = softened(patches, patch: source.integral.width / CGFloat(photoPatches))
        else { return fillHidden(box, in: canvas) }
        canvas.saveGState()
        // A round photo shows the page at its box's corners: the same colour as just above
        // it. Such a photo keeps its round edge; a square one is covered corner to corner.
        let corner = PlainPatch(of: image, in: CGRect(x: source.minX, y: source.minY, width: 6, height: 6))?.background
        let above = PlainPatch(of: image, in: CGRect(x: source.minX, y: source.minY - 6, width: source.width, height: 5))?.background
        if let corner, let above, zip(corner, above).allSatisfy({ abs($0 - $1) < 12 }) {
            canvas.addEllipse(in: box)
            canvas.clip()
        }
        canvas.interpolationQuality = .high
        canvas.draw(melted, in: box)
        canvas.restoreGState()
    }

    /// A few patches, each grown to `patch` pixels a side, with their edges smoothed away.
    private static func softened(_ patches: CGImage, patch: CGFloat) -> CGImage? {
        let grown = CIImage(cgImage: patches).transformed(by: CGAffineTransform(scaleX: patch, y: patch))
        let soft = grown.clampedToExtent().applyingGaussianBlur(sigma: patch * 0.8).cropped(to: grown.extent)
        return CIContext().createCGImage(soft, from: grown.extent)
    }

    /// Never hand out a part that was meant to be hidden.
    private static func fillHidden(_ box: CGRect, in canvas: CGContext) {
        canvas.setFillColor(fill.cgColor)
        canvas.fill(box)
    }

    /// A line of text is at most so many pixels high, or this share of a larger picture. Anything
    /// taller in a box is a picture or an icon, which dots would not stand in for. The share alone made
    /// a word that was dots on the screen a grey block in a small picture taken of it.
    private static let tallestLine: (pixels: CGFloat, share: CGFloat) = (144, 0.08)

    /// Hides a box drawn by hand over text: paints the whole box in the colour behind the
    /// text, then puts a row of dots where each line was, in the line's own colour. Nothing
    /// in the box survives, and it reads as text that was taken out, not as a smudge.
    ///
    /// Returns false when the box holds no text on a plain background; the caller then
    /// pixelates it.
    private static func dotOut(_ source: CGRect, inside shape: ThingShape?, at box: CGRect, of image: CGImage, in canvas: CGContext) -> Bool {
        let area = source.intersection(CGRect(x: 0, y: 0, width: image.width, height: image.height)).integral
        guard let patch = PlainPatch(of: image, in: area) else { return false }
        let (columns, rows) = (patch.columns, patch.rows)
        let left = Int(area.minX), top = Int(area.minY)
        /// How unlike the background a pixel is. In the corners of a round button that is the page.
        func distance(_ pixel: Int) -> Int {
            if let shape, !shape.contains(left + pixel % columns, top + pixel / columns, inset: shape.border + 1.5) { return 0 }
            return patch.distance(pixel)
        }

        // Rows that hold content, joined into bands: each band is one line of text.
        var bands: [Range<Int>] = []
        var start: Int?
        for row in 0...rows {
            let hasInk = row < rows && (0..<columns).contains { distance(row * columns + $0) > PlainPatch.contentDistance }
            if hasInk {
                if start == nil { start = row }
            } else if let from = start {
                bands.append(from..<row)
                start = nil
            }
        }
        guard !bands.isEmpty else { return false }

        canvas.setFillColor(patch.backgroundColor.cgColor)
        canvas.fill(box)
        /// The parts of some rows with content that lie apart, and a pixel in the colour most of it has.
        func runs(in band: Range<Int>, apart gap: Int) -> [(columns: Range<Int>, ink: Int)] {
            var runs: [Range<Int>] = []
            for column in 0..<columns where band.contains(where: { distance($0 * columns + column) > PlainPatch.contentDistance }) {
                if let last = runs.last, column - last.upperBound < gap { runs[runs.count - 1] = last.lowerBound..<column + 1 } else { runs.append(column..<column + 1) }
            }
            return runs.map { run in
                let content = band.flatMap { row in run.map { row * columns + $0 } }.map { (pixel: $0, far: distance($0)) }
                // The edges of letters are blends with the background.
                let most = content.map(\.far).max() ?? 0
                var tally: [Int: (count: Int, best: (pixel: Int, far: Int))] = [:]
                for one in content where one.far * 2 > most {
                    let key = Int(patch.pixels[one.pixel * 4] >> 5) << 6 | Int(patch.pixels[one.pixel * 4 + 1] >> 5) << 3 | Int(patch.pixels[one.pixel * 4 + 2] >> 5)
                    let known = tally[key] ?? (0, one)
                    tally[key] = (known.count + 1, one.far > known.best.far ? one : known.best)
                }
                return (run, tally.max { ($0.value.count, $0.key) < ($1.value.count, $1.key) }?.value.best.pixel ?? content[0].pixel)
            }
        }
        /// A place in the box. Rows count from the top; the canvas counts from the bottom.
        func place(_ columns: Range<Int>, _ rows: Range<Int>) -> CGRect {
            CGRect(x: box.minX + CGFloat(columns.lowerBound), y: box.maxY - CGFloat(rows.upperBound), width: CGFloat(columns.count), height: CGFloat(rows.count))
        }
        /// An icon leaves a soft spot of its colour. Dots would look like a word, or like eyes.
        func spot(_ area: CGRect, _ ink: Int) {
            let size = min(area.width, area.height) * 0.8, soft = min(area.width, area.height) * 0.22
            let area = CGRect(x: area.midX - max(size, area.width * 0.8) / 2, y: area.midY - max(size, area.height * 0.8) / 2,
                              width: max(size, area.width * 0.8), height: max(size, area.height * 0.8))
            canvas.setFillColor(patch.color(of: ink).withAlphaComponent(0.25).cgColor)
            canvas.addPath(CGPath(roundedRect: area, cornerWidth: soft, cornerHeight: soft, transform: nil))
            canvas.fillPath()
        }
        // An icon can be in several pieces, one under the other.
        let tallest = max(CGFloat(image.height) * tallestLine.share, tallestLine.pixels)
        let all = bands[0].lowerBound..<bands[bands.count - 1].upperBound
        let whole = runs(in: all, apart: columns)
        if bands.count > 1, let one = whole.first, CGFloat(all.count) <= tallest, distance(one.ink) > 0, Double(one.columns.count) < Double(all.count) * 1.5 {
            spot(place(one.columns, all), one.ink)
            return true
        }
        // A line cut through by the box's edge is too thin to tell its height from: it
        // takes the height of the fullest line instead.
        let lines = bands.map(\.count).filter { CGFloat($0) <= tallest }.sorted()
        let fullHeight = CGFloat(lines.last ?? 0), usual = CGFloat(lines.isEmpty ? 0 : lines[lines.count / 2])
        for band in bands {
            let height = max(CGFloat(band.count), fullHeight * 0.6)
            // Words of one line are near each other. What is further off is a thing of its own.
            for run in runs(in: band, apart: Int(height * 1.2)) {
                let area = place(run.columns, band)
                // So does a photo, and a graph, which is long and taller than the lines round it.
                if area.width < height * 1.35 || height > tallest || bands.count > 2 && height > usual * 1.8 && area.width > height * 5 {
                    spot(area.insetBy(dx: 0, dy: min(0, (area.height - height) / 2)), run.ink)
                    continue
                }
                let dot = (height * 0.3).rounded(), pitch = (height * 0.62).rounded()
                guard dot >= 1, pitch >= 2 else { continue }
                canvas.setFillColor(patch.color(of: run.ink).cgColor)
                // As many as fit, in the middle of where the words were.
                let count = max(2, Int((area.width - dot) / pitch) + 1)
                var x = area.midX - CGFloat(count - 1) * pitch / 2
                for _ in 0..<count {
                    canvas.fillEllipse(in: CGRect(x: x - dot / 2, y: area.midY - dot / 2, width: dot, height: dot))
                    x += pitch
                }
            }
        }
        return true
    }

    /// A hidden part is cut into about this many blocks along its shorter side. Each block is
    /// then far bigger than a letter's strokes, so the text cannot be worked back out.
    private static let mosaicBlocks: CGFloat = 2.5

    /// A tiny picture of one part of `image`, a few blocks wide and high. Drawn back at full
    /// size without smoothing, it gives the pixelated look. Each block is the average colour
    /// of what it covers, shifted at random so it cannot be matched against known text.
    private static func mosaic(of image: CGImage, in area: CGRect) -> CGImage? {
        guard let crop = image.cropping(to: area.integral) else { return nil }
        let block = max(min(area.width, area.height) / mosaicBlocks, 8)
        let columns = max(Int((area.width / block).rounded(.up)), 1)
        let rows = max(Int((area.height / block).rounded(.up)), 1)
        var bytes = [UInt8](repeating: 0, count: columns * rows * 4)
        return bytes.withUnsafeMutableBytes { buffer -> CGImage? in
            guard let tiny = CGContext.rgba(columns, rows, data: buffer.baseAddress) else { return nil }
            tiny.interpolationQuality = .high
            tiny.draw(crop, in: CGRect(x: 0, y: 0, width: columns, height: rows))
            for cell in 0..<(columns * rows) {
                // Always toward the middle and by a clear amount, so the blocks show even on
                // a blank part: a hidden box must never look as if nothing happened.
                let light = Int(buffer[cell * 4]) + Int(buffer[cell * 4 + 1]) + Int(buffer[cell * 4 + 2]) > 382
                let nudge = Int.random(in: 10...42) * (light ? -1 : 1)
                for channel in 0..<3 {
                    buffer[cell * 4 + channel] = UInt8(clamping: Int(buffer[cell * 4 + channel]) + nudge)
                }
                buffer[cell * 4 + 3] = 255
            }
            return tiny.makeImage()
        }
    }
}
