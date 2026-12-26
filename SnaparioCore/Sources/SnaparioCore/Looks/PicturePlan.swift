import CoreGraphics

/// Pixel coordinates from the top left. Keep the same zoom across all
/// screenshots so type and controls stay comparable.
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
        let widths = rows.map { $0.reduce(gap) { $0 + gap + $1.width } }
        let heights = rows.map { $0.map(\.height).max() ?? 0 }
        let width = widths.max() ?? 0, height = heights.reduce(gap) { $0 + gap + $1 }
        guard width.isFinite, height.isFinite else { return nil }
        let scale = min(1, limit / max(width, height))
        size = CGSize(width: ceil(width * scale), height: ceil(height * scale))
        var positions: [CGRect] = []
        var y = gap
        for (index, row) in rows.enumerated() {
            var x = gap + floor((width - widths[index]) / 2)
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

    /// Compare premultiplied RGBA pixels on a common canvas. Keep unchanged
    /// regions legible in grayscale. Orange covers additions and removals.
    public static func changes(_ before: [UInt8], _ after: [UInt8]) -> (pixels: [UInt8], count: Int)? {
        guard !before.isEmpty, before.count == after.count, before.count.isMultiple(of: 4) else { return nil }
        var result = after, count = 0
        for i in stride(from: 0, to: after.count, by: 4) {
            var delta = 0
            for c in i..<i+4 { delta = max(delta, abs(Int(before[c]) - Int(after[c]))) }
            if delta > 18 {
                result[i] = 255
                result[i+1] = 84
                result[i+2] = 36
                result[i+3] = 255
                count += 1
            } else {
                let value = UInt8((Int(after[i]) + 2 * Int(after[i+1]) + Int(after[i+2])) / 4)
                result[i] = value
                result[i+1] = value
                result[i+2] = value
            }
        }
        return (result, count)
    }
}
