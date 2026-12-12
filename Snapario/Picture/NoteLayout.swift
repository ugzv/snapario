import AppKit
import SnaparioCore

/// Decides how the notes on one picture look, from the picture itself: a colour that stands
/// out from it, a place for each note where it covers the least, and a size that stays easy
/// to read after the picture is shrunk.
nonisolated struct NoteLayout {
    typealias Side = Marker.Side

    struct Note {
        var number: Int
        var text: String
        /// Where the number goes, in the picture's pixels from its top left: on a marked
        /// spot, or just off a box's corner.
        var center: CGPoint
        /// The box drawn around something, in the same pixels. Nil for a spot.
        var box: CGRect?
        var cornerRadius: CGFloat?
        var style: Marker.Style?
        /// Where the note's label goes, in the same pixels. Nil for a marker without words.
        var label: CGRect?
        var side: Side
    }

    /// Colours a note may take, all dark enough for white text. The first that does not
    /// clash with the picture wins, so most pictures get red.
    static let palette: [NSColor] = [
        NSColor(srgbRed: 0.90, green: 0.20, blue: 0.17, alpha: 1),
        NSColor(srgbRed: 0.05, green: 0.42, blue: 0.95, alpha: 1),
        NSColor(srgbRed: 0.48, green: 0.25, blue: 0.92, alpha: 1),
        NSColor(srgbRed: 0.10, green: 0.55, blue: 0.27, alpha: 1),
        NSColor(srgbRed: 0.84, green: 0.14, blue: 0.60, alpha: 1),
    ]

    /// Whether each mark carries its number. Without one an arrow or a box stands for itself
    /// and a bare spot gets a small pin.
    var numbered = true
    var color: NSColor
    var fontSize: CGFloat
    var radius: CGFloat
    /// Space between a label's edge and its words.
    var inset: CGSize
    var notes: [Note] = []
    var font: NSFont { NSFont.systemFont(ofSize: fontSize, weight: .semibold) }

    /// The size notes are drawn at in the finished picture, in its pixels.
    private static let finishedFont: ClosedRange<CGFloat> = 22...30
    static func fontSize(width: CGFloat, scale: CGFloat) -> CGFloat {
        min(max(width * scale / 52, finishedFont.lowerBound), finishedFont.upperBound) / scale
    }

    /// How far off a box's corner its number sits, each way, in number radii: just enough
    /// for the circle to touch the corner and stay out of the box.
    static let numberOffset: CGFloat = 0.7
    /// The pin that marks a bare spot with no number, in number radii.
    static let pinRadius: CGFloat = 0.45

    /// `image` may be a small copy of the picture: it is only looked at, not drawn on.
    /// `width` and `height` are the full picture's pixels; `scale` is how much the finished
    /// picture is shrunk, 1 for not at all.
    init(markers: [Marker], image: CGImage, width: CGFloat, height: CGFloat, scale: CGFloat, numbered: Bool = true) {
        self.numbered = numbered
        let view = PictureView(image)
        // Sized for the finished picture, then scaled back up to the full one.
        fontSize = Self.fontSize(width: width, scale: scale)
        radius = (fontSize * 0.95).rounded()
        inset = CGSize(width: (fontSize * 0.6).rounded(), height: (fontSize * 0.35).rounded())
        let boxes = markers.map { marker -> CGRect? in
            guard let w = marker.width, let h = marker.height else { return nil }
            return CGRect(x: marker.x * width, y: marker.y * height, width: w * width, height: h * height)
        }
        // A box's number sits off its corner, so it never covers what the box is around. At
        // the picture's edge it is pushed back inside.
        let radius = self.radius
        let spots = zip(markers, boxes).map { marker, box -> CGPoint in
            guard let box else { return CGPoint(x: marker.anchor.x * width, y: marker.anchor.y * height) }
            let off = radius * Self.numberOffset
            return CGPoint(x: min(max(box.minX - off, radius), width - radius), y: min(max(box.minY - off, radius), height - radius))
        }
        color = view.map { $0.clearestColor(near: markers.map { CGPoint(x: $0.x, y: $0.y) }) } ?? Self.palette[0]

        let bounds = CGRect(x: 0, y: 0, width: width, height: height)
        let margin = (fontSize * 0.4).rounded()
        // A small picture gives its notes a larger share of its width, or they wrap to slivers.
        let widest = max(width * 0.42, min(width * 0.8, fontSize * 12))
        // What sits on each spot: its number, a pin, or nothing when the shape speaks for itself.
        let badges = markers.map { marker -> CGFloat in
            if numbered { return radius }
            return marker.width != nil || marker.arrowTail != nil ? 0 : radius * Self.pinRadius
        }
        var taken = zip(spots, badges).map { spot, badge in
            CGRect(x: spot.x - max(badge, 1), y: spot.y - max(badge, 1), width: max(badge, 1) * 2, height: max(badge, 1) * 2)
        }
        // A note keeps off the boxes too: what is inside one is what it is about.
        taken += boxes.compactMap { $0 }

        for (index, marker) in markers.enumerated() {
            let center = spots[index]
            let corner = boxes[index].flatMap { marker.cornerRadius(in: $0.size) }
            let words = marker.note.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !words.isEmpty else {
                notes.append(Note(number: index + 1, text: "", center: center, box: boxes[index], cornerRadius: corner, style: marker.style, label: nil, side: .right))
                continue
            }
            let measured = NSAttributedString(string: words, attributes: [.font: font])
                .boundingRect(with: NSSize(width: widest, height: .greatestFiniteMagnitude), options: [.usesLineFragmentOrigin])
            let size = CGSize(
                width: ceil(measured.width) + inset.width * 2,
                height: max(ceil(measured.height) + inset.height * 2, radius * 2))
            let reach = badges[index] + radius * 0.35

            // Try each side of the number and keep the one that covers the least: no other
            // note, and the calmest part of the picture, so text and controls stay visible.
            var best: (rect: CGRect, side: Side, cost: Double)?
            // A side the user dragged the note to is kept as it is.
            for (order, side) in (marker.side.map { [$0] } ?? Side.allCases).enumerated() {
                var rect = CGRect(origin: .zero, size: size)
                switch side {
                case .right: rect.origin = CGPoint(x: center.x + reach, y: center.y - size.height / 2)
                case .left: rect.origin = CGPoint(x: center.x - reach - size.width, y: center.y - size.height / 2)
                case .below: rect.origin = CGPoint(x: center.x - size.width / 2, y: center.y + reach)
                case .above: rect.origin = CGPoint(x: center.x - size.width / 2, y: center.y - reach - size.height)
                }
                // Slide along the edge it runs into, but never onto its own number.
                let slid = CGRect(
                    x: min(max(rect.minX, margin), max(width - size.width - margin, margin)),
                    y: min(max(rect.minY, margin), max(height - size.height - margin, margin)),
                    width: size.width, height: size.height)
                let own = taken[index]
                var cost = (view?.busyness(of: slid, in: bounds) ?? 0) + Double(order) * 0.004
                if slid.intersects(own.insetBy(dx: -radius * 0.2, dy: -radius * 0.2)) { cost += 10 }
                for (other, rect) in taken.enumerated() where other != index && rect.intersects(slid) { cost += 2 }
                if best == nil || cost < best!.cost { best = (slid, side, cost) }
            }
            taken.append(best!.rect)
            notes.append(Note(number: index + 1, text: words, center: center, box: boxes[index], cornerRadius: corner, style: marker.style, label: best!.rect, side: best!.side))
        }
    }
}

/// A small copy of a picture, kept as numbers, for asking what is where in it.
private nonisolated struct PictureView {
    private let columns: Int, rows: Int
    private let pixels: [UInt8]
    /// Running totals of how much the picture changes from pixel to pixel, so the detail
    /// inside any box is four lookups.
    private var detail: [Double]

    init?(_ image: CGImage) {
        let columns = 240
        let rows = max(Int((CGFloat(columns) * CGFloat(image.height) / CGFloat(max(image.width, 1))).rounded()), 1)
        guard let pixels = image.rgbaBytes(width: columns, height: rows, quality: .medium) else { return nil }
        self.columns = columns
        self.rows = rows
        self.pixels = pixels

        func light(_ column: Int, _ row: Int) -> Double {
            let base = (row * columns + column) * 4
            return (Double(pixels[base]) * 0.3 + Double(pixels[base + 1]) * 0.59 + Double(pixels[base + 2]) * 0.11) / 255
        }
        detail = [Double](repeating: 0, count: (columns + 1) * (rows + 1))
        for row in 0..<rows {
            for column in 0..<columns {
                let here = light(column, row)
                let change = abs(light(min(column + 1, columns - 1), row) - here) + abs(light(column, min(row + 1, rows - 1)) - here)
                detail[(row + 1) * (columns + 1) + column + 1] = change
                    + detail[row * (columns + 1) + column + 1] + detail[(row + 1) * (columns + 1) + column]
                    - detail[row * (columns + 1) + column]
            }
        }
    }

    /// How much is going on inside a box, from 0 for a flat colour upward. Text, icons and
    /// edges count; empty background does not.
    func busyness(of box: CGRect, in bounds: CGRect) -> Double {
        let left = min(max(Int(box.minX / bounds.width * CGFloat(columns)), 0), columns - 1)
        let right = min(max(Int((box.maxX / bounds.width * CGFloat(columns)).rounded(.up)), left + 1), columns)
        let top = min(max(Int(box.minY / bounds.height * CGFloat(rows)), 0), rows - 1)
        let bottom = min(max(Int((box.maxY / bounds.height * CGFloat(rows)).rounded(.up)), top + 1), rows)
        let total = detail[bottom * (columns + 1) + right] - detail[top * (columns + 1) + right]
            - detail[bottom * (columns + 1) + left] + detail[top * (columns + 1) + left]
        return total / Double((right - left) * (bottom - top))
    }

    /// The first palette colour the picture has little of. The parts near the marked spots
    /// count most, since that is where the notes sit.
    func clearestColor(near spots: [CGPoint]) -> NSColor {
        var clash = [Double](repeating: 0, count: NoteLayout.palette.count)
        var weightSum = 0.0
        let targets = NoteLayout.palette.map { [$0.redComponent * 255, $0.greenComponent * 255, $0.blueComponent * 255] }
        for row in 0..<rows {
            for column in 0..<columns {
                let x = (CGFloat(column) + 0.5) / CGFloat(columns), y = (CGFloat(row) + 0.5) / CGFloat(rows)
                let near = spots.contains { abs($0.x - x) < 0.18 && abs($0.y - y) < 0.18 }
                let weight = near ? 4.0 : 1.0
                weightSum += weight
                let base = (row * columns + column) * 4
                for (index, target) in targets.enumerated() {
                    let distance = (0..<3).map { abs(Double(pixels[base + $0]) - Double(target[$0])) }.max() ?? 0
                    if distance < 70 { clash[index] += weight }
                }
            }
        }
        // Under 2% of the picture is too little to hide a note.
        let index = clash.firstIndex { $0 / weightSum < 0.02 } ?? clash.indices.min { clash[$0] < clash[$1] } ?? 0
        return NoteLayout.palette[index]
    }
}
