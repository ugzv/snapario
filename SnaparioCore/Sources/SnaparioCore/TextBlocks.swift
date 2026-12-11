import CoreGraphics

/// Reads the layout of what is written on a picture the way a person does, by its blank
/// gaps: columns, then blocks of lines set close together, then lines, then words.
enum TextBlocks {
    /// Lines closer than this share of their height are one block, such as a paragraph.
    private static let lineGap = 0.65
    /// Blank this wide, between two parts each this wide, divides columns.
    private static let columnGap = 24, columnWidth = 120

    /// `detail` marks the pixels that belong to letters, icons and pictures. Each root, and
    /// the picture itself, is read on its own.
    static func find(in detail: [Bool], width: Int, height: Int, roots: [CGRect]) -> [ScreenBox] {
        let page = Page(detail, width: width, height: height)
        var found: [ScreenBox] = []
        let whole = CGRect(x: 0, y: 0, width: width, height: height)
        for root in [whole] + roots {
            let inside = root.insetBy(dx: 3, dy: 3)
            page.read(Region(
                x: max(Int(inside.minX), 0)..<max(min(Int(inside.maxX), width), max(Int(inside.minX), 0)),
                y: max(Int(inside.minY), 0)..<max(min(Int(inside.maxY), height), max(Int(inside.minY), 0))), into: &found)
        }
        return found
    }

    private struct Region {
        var x: Range<Int>
        var y: Range<Int>
    }

    private struct Page {
        /// How much detail lies above and left of each point, so any region is counted at once.
        private var sums: [Int32]
        private let stride: Int

        init(_ detail: [Bool], width: Int, height: Int) {
            stride = width + 1
            sums = [Int32](repeating: 0, count: stride * (height + 1))
            for y in 0..<height {
                var run: Int32 = 0
                for x in 0..<width {
                    if detail[y * width + x] { run += 1 }
                    sums[(y + 1) * stride + x + 1] = sums[y * stride + x + 1] + run
                }
            }
        }

        private func count(_ x: Range<Int>, _ y: Range<Int>) -> Int32 {
            sums[y.upperBound * stride + x.upperBound] - sums[y.lowerBound * stride + x.upperBound]
                - sums[y.upperBound * stride + x.lowerBound] + sums[y.lowerBound * stride + x.lowerBound]
        }

        /// The stretches of `range` that hold something.
        private func runs(_ range: Range<Int>, holds: (Int) -> Bool) -> [Range<Int>] {
            var runs: [Range<Int>] = []
            var start: Int?
            for i in range {
                if holds(i) {
                    start = start ?? i
                } else if let from = start {
                    runs.append(from..<i)
                    start = nil
                }
            }
            if let start { runs.append(start..<range.upperBound) }
            return runs
        }

        private func rows(_ region: Region) -> [Range<Int>] {
            runs(region.y) { count(region.x, $0..<$0 + 1) > 0 }
        }

        private func columns(_ region: Region) -> [Range<Int>] {
            runs(region.x) { count($0..<$0 + 1, region.y) > 0 }
        }

        /// Stretches joined where the blank between them is under `gap`.
        private func joined(_ runs: [Range<Int>], under gap: (Range<Int>, Range<Int>) -> Int) -> [Range<Int>] {
            runs.reduce(into: []) { groups, run in
                if let last = groups.last, run.lowerBound - last.upperBound < gap(last, run) {
                    groups[groups.count - 1] = last.lowerBound..<run.upperBound
                } else {
                    groups.append(run)
                }
            }
        }

        /// The region shrunk to what it holds.
        private func trimmed(_ region: Region) -> Region? {
            guard !region.x.isEmpty, !region.y.isEmpty else { return nil }
            let rows = rows(region), columns = columns(region)
            guard let top = rows.first, let bottom = rows.last, let first = columns.first, let last = columns.last else { return nil }
            return Region(x: first.lowerBound..<last.upperBound, y: top.lowerBound..<bottom.upperBound)
        }

        private func add(_ region: Region, to found: inout [ScreenBox]) {
            // An edge is marked on the later of two points, so it reaches one past the thing.
            let width = region.x.count - 1, height = region.y.count - 1
            guard min(width, height) >= 5, max(width, height) >= 9 else { return }
            found.append(ScreenBox(CGRect(x: region.x.lowerBound, y: region.y.lowerBound, width: width, height: height), .content))
        }

        /// Splits a region along its widest kind of gap, adding each part and reading into it.
        func read(_ region: Region, into found: inout [ScreenBox], depth: Int = 0) {
            guard depth < 12, let region = trimmed(region) else { return }
            func take(_ parts: [Region], adding: Bool = true) {
                for part in parts {
                    guard let part = trimmed(part) else { continue }
                    // A row of things set well apart is not one thing.
                    if adding, !isRowOfThings(part) { add(part, to: &found) }
                    read(part, into: &found, depth: depth + 1)
                }
            }

            let cols = joined(columns(region)) { _, _ in TextBlocks.columnGap }
            if cols.count > 1, cols.allSatisfy({ $0.count >= TextBlocks.columnWidth }) {
                return take(cols.map { Region(x: $0, y: region.y) })
            }

            let lines = rows(region)
            if lines.count > 1 {
                let blocks = joined(lines) { last, next in
                    // By the height of one line, which a block already joined has many of.
                    let line = lines.last { $0.upperBound == last.upperBound }?.count ?? next.count
                    return max(Int(Double(min(line, next.count)) * TextBlocks.lineGap), 3)
                }
                // One block of close lines goes on to its lines.
                return take((blocks.count > 1 ? blocks : lines).map { Region(x: region.x, y: $0) })
            }

            // One line: things set apart first, then the words of each.
            let height = region.y.count
            let glyphs = columns(region)
            let things = joined(glyphs) { _, _ in max(height * 6 / 5, 12) }
            if things.count > 1 { return take(things.map { Region(x: $0, y: region.y) }) }
            let words = joined(glyphs) { _, _ in max(height * 3 / 10, 4) }
            guard words.count > 1 else { return }
            for word in words {
                if let part = trimmed(Region(x: word, y: region.y)) { add(part, to: &found) }
            }
        }

        private func isRowOfThings(_ region: Region) -> Bool {
            let height = region.y.count
            return rows(region).count == 1 && joined(columns(region)) { _, _ in max(height * 6 / 5, 12) }.count > 1
        }
    }
}
