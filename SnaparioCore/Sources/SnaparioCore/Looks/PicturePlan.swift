import CoreGraphics

/// Pixel coordinates from the top left. Keep the same zoom across all
/// screenshots so type and controls stay comparable. The gap is only between them:
/// the room around them belongs to the background they are put on.
public struct PicturePlan: Sendable {
    public enum Style: CaseIterable, Sendable { case row, column, grid }
    public let size: CGSize
    public let frames: [CGRect]

    public init?(_ sizes: [CGSize], style: Style, gap: CGFloat, limit: CGFloat = 6144) {
        guard sizes.count >= 2, limit.isFinite, limit > 0, gap.isFinite, gap >= 0,
              sizes.allSatisfy({ $0.width.isFinite && $0.height.isFinite && min($0.width, $0.height) > 0 })
        else { return nil }
        let columns = switch style {
        case .row: sizes.count
        case .column: 1
        case .grid: Int(ceil(sqrt(Double(sizes.count))))
        }
        var rows: [[CGSize]] = []
        for i in stride(from: 0, to: sizes.count, by: columns) {
            rows.append(Array(sizes[i..<min(i + columns, sizes.count)]))
        }
        let widths = rows.map { $0.reduce(-gap) { $0 + gap + $1.width } }
        let heights = rows.map { $0.map(\.height).max() ?? 0 }
        let width = widths.max() ?? 0, height = heights.reduce(-gap) { $0 + gap + $1 }
        guard width.isFinite, height.isFinite else { return nil }
        let scale = min(1, limit / max(width, height))
        size = CGSize(width: ceil(width * scale), height: ceil(height * scale))
        var positions: [CGRect] = []
        var y: CGFloat = 0
        for (index, row) in rows.enumerated() {
            var x = floor((width - widths[index]) / 2)
            for item in row {
                // Centred on a whole pixel: half a pixel off blurs the words.
                let top = y + floor((heights[index] - item.height) / 2)
                positions.append(CGRect(x: x * scale, y: top * scale,
                                        width: item.width * scale, height: item.height * scale))
                x += gap + item.width
            }
            y += gap + heights[index]
        }
        frames = positions
    }

    /// What is different in `after`, as premultiplied RGBA pixels from the top left: the parts that
    /// changed, close ones as one, and `after` with all the rest faded to gray, so they stand out
    /// and can still be read. Something removed is a part too, showing what is there now.
    public static func changes(_ before: [UInt8], _ after: [UInt8], width: Int) -> (pixels: [UInt8], parts: [CGRect])? {
        guard width > 0, !after.isEmpty, before.count == after.count, after.count.isMultiple(of: width * 4) else { return nil }
        let height = after.count / 4 / width
        let cell = max(4, max(width, height) / 100)
        let columns = (width + cell - 1) / cell, rows = (height + cell - 1) / cell
        /// The pixels that changed in each cell: left, top, right and bottom.
        var found = [(Int, Int, Int, Int)?](repeating: nil, count: columns * rows)
        var light = 0
        for y in 0..<height {
            for x in 0..<width {
                let i = (y * width + x) * 4
                light += Int(after[i + 1])
                // Compression noise is no change.
                guard (i..<i + 4).contains(where: { abs(Int(before[$0]) - Int(after[$0])) > 18 }) else { continue }
                let at = y / cell * columns + x / cell
                let old = found[at] ?? (x, y, x, y)
                found[at] = (min(old.0, x), min(old.1, y), max(old.2, x), max(old.3, y))
            }
        }
        var parts: [CGRect] = []
        let reach = 2
        for start in found.indices where found[start] != nil {
            var open = [start], box = found[start]!
            found[start] = nil
            while let at = open.popLast() {
                for row in max(0, at / columns - reach)...min(rows - 1, at / columns + reach) {
                    for column in max(0, at % columns - reach)...min(columns - 1, at % columns + reach) {
                        let next = row * columns + column
                        guard let more = found[next] else { continue }
                        box = (min(box.0, more.0), min(box.1, more.1), max(box.2, more.2), max(box.3, more.3))
                        found[next] = nil
                        open.append(next)
                    }
                }
            }
            var part = CGRect(x: box.0, y: box.1, width: box.2 - box.0 + 1, height: box.3 - box.1 + 1)
                .insetBy(dx: CGFloat(-cell), dy: CGFloat(-cell))
            // One round thing may reach into another's box.
            while let other = parts.firstIndex(where: { $0.intersects(part) }) { part = part.union(parts.remove(at: other)) }
            parts.append(part)
        }
        parts = parts.map { $0.intersection(CGRect(x: 0, y: 0, width: width, height: height)) }
        // Toward white on a light picture and toward black on a dark one.
        let paper = light / (width * height) > 127 ? 255 : 0
        var result = after
        for i in stride(from: 0, to: after.count, by: 4) {
            let gray = (Int(after[i]) + 2 * Int(after[i + 1]) + Int(after[i + 2])) / 4
            let faded = UInt8((gray * 45 + paper * Int(after[i + 3]) / 255 * 55) / 100)
            (result[i], result[i + 1], result[i + 2]) = (faded, faded, faded)
        }
        for part in parts {
            for y in Int(part.minY)..<Int(part.maxY) {
                let row = (y * width + Int(part.minX)) * 4..<(y * width + Int(part.maxX)) * 4
                result.replaceSubrange(row, with: after[row])
            }
        }
        return (result, parts)
    }
}
