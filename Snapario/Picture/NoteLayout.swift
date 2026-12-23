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
    static let palette = Marker.palette.map(color)

    static func color(_ hex: Int) -> NSColor {
        func part(_ shift: Int) -> CGFloat { CGFloat(hex >> shift & 0xFF) / 255 }
        return NSColor(srgbRed: part(16), green: part(8), blue: part(0), alpha: 1)
    }

    /// The colour a mark is drawn in: its own, or the one chosen for the picture.
    func color(of marker: Marker) -> NSColor { marker.color.map(Self.color) ?? color }

    /// Whether each mark carries its number. Without one an arrow or a box stands for itself
    /// and a bare spot gets a small pin.
    var numbered = true
    var color: NSColor
    var fontSize: CGFloat
    var radius: CGFloat
    /// How wide a note's words run before they wrap.
    var widest: CGFloat
    /// Space between a label's edge and its words.
    var inset: CGSize
    var notes: [Note] = []
    var font: NSFont { NSFont.systemFont(ofSize: fontSize, weight: .semibold) }

    /// The size notes are drawn at in the finished picture, in its pixels.
    private static let finishedFont: ClosedRange<CGFloat> = 22...30
    static func fontSize(width: CGFloat, scale: CGFloat) -> CGFloat {
        min(max(width * scale / 52, finishedFont.lowerBound), finishedFont.upperBound) / scale
    }

    static func widest(width: CGFloat, fontSize: CGFloat) -> CGFloat { max(width * 0.42, min(width * 0.8, fontSize * 12)) }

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
        color = view?.clearestColor(for: markers) ?? Self.palette[0]
        let radius = radius
        let spots = markers.map { NoteSpot($0, in: CGSize(width: width, height: height), radius: radius, numbered: numbered) }

        let bounds = CGRect(x: 0, y: 0, width: width, height: height)
        let margin = (fontSize * 0.4).rounded()
        // A note right up against other words looks as bad as one on top of them.
        let air = radius * 0.4
        // A small picture gives its notes a larger share of its width, or they wrap to slivers.
        widest = Self.widest(width: width, fontSize: fontSize)
        var taken = spots.map { spot in
            CGRect(origin: spot.center, size: .zero).insetBy(dx: -max(spot.badge, 1), dy: -max(spot.badge, 1))
        }
        // A note keeps off the boxes too: what is inside one is what it is about.
        taken += spots.compactMap(\.box)

        for (index, marker) in markers.enumerated() {
            let spot = spots[index]
            let corner = spot.box.flatMap { marker.cornerRadius(in: $0.size) }
            let words = marker.note.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !words.isEmpty else {
                notes.append(Note(number: index + 1, text: "", center: spot.center, box: spot.box, cornerRadius: corner, style: marker.style, label: nil, side: .right))
                continue
            }
            let measured = NSAttributedString(string: words, attributes: [.font: font])
                .boundingRect(with: NSSize(width: widest, height: .greatestFiniteMagnitude), options: [.usesLineFragmentOrigin])
            let size = CGSize(
                width: ceil(measured.width) + inset.width * 2,
                height: max(ceil(measured.height) + inset.height * 2, radius * 2))

            // Try each side and keep the one that covers the least: no other note, and the
            // calmest part of the picture, so text and controls stay visible. An arrow's note
            // stays in line with it, and only gives way to the edge or to another mark.
            var best: (rect: CGRect, side: Side, cost: Double)?
            // The side it was typed on or dragged to is kept as it is.
            for (order, side) in (marker.side.map { [$0] } ?? spot.sides).enumerated() {
                let slid = spot.place(size, on: side, margin: margin)
                let own = taken[index]
                let pointed = marker.arrowTail != nil
                var cost = (view?.busyness(of: slid.insetBy(dx: -air, dy: -air), in: bounds) ?? 0) + Double(order) * (pointed ? 0.5 : 0.004)
                if pointed, !spot.fits(size, on: side, margin: margin) { cost += 0.75 }
                if slid.intersects(own.insetBy(dx: -radius * 0.2, dy: -radius * 0.2)) { cost += 10 }
                for (other, rect) in taken.enumerated() where other != index && rect.intersects(slid) { cost += 2 }
                if best == nil || cost < best!.cost { best = (slid, side, cost) }
            }
            taken.append(best!.rect)
            notes.append(Note(number: index + 1, text: words, center: spot.center, box: spot.box, cornerRadius: corner, style: marker.style, label: best!.rect, side: best!.side))
        }
    }
}

/// A small copy of a picture, kept as numbers, for asking what is where in it.
nonisolated struct PictureView: Sendable {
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

    /// The first palette colour the picture has little of, for the marks with none of their own.
    /// The part near the first of them counts most. Later ones do not, or the marks already
    /// there would change colour as another is added.
    func clearestColor(for markers: [Marker]) -> NSColor {
        let spots = markers.first { $0.color == nil }.map { [$0.tip] } ?? []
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
