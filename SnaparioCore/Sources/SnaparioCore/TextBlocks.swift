import CoreGraphics

/// Reads the layout of what is written on a picture the way a person does, by its blank
/// gaps: columns, then blocks of lines set close together, then lines, then words.
enum TextBlocks {
    /// Lines closer than this share of their height are one block, such as a paragraph.
    private static let lineGap = 0.65
    /// Blank this wide, between two parts each this wide, divides columns.
    private static let columnGap = 24, columnWidth = 60

    /// `detail` marks the pixels that belong to letters, icons and pictures. Each root, and
    /// the picture itself, is read on its own.
    static func find(
        in detail: [Bool], width: Int, height: Int, rgba: [UInt8], scale: Int, roots: [CGRect]
    ) -> (text: [ScreenBox], icons: [CGRect]) {
        let page = Page(detail, width: width, height: height, rgba: rgba, scale: scale)
        var found: [ScreenBox] = []
        var icons: [CGRect] = []
        let whole = CGRect(x: 0, y: 0, width: width, height: height)
        for root in [whole] + roots {
            if root != whole, root.height < 80 || root.width < 160 {
                if let icon = page.leadingIcon(in: root) { icons.append(icon) }
                continue
            }
            let inside = root.insetBy(dx: 3, dy: 3)
            page.read(Region(
                x: max(Int(inside.minX), 0)..<max(min(Int(inside.maxX), width), max(Int(inside.minX), 0)),
                y: max(Int(inside.minY), 0)..<max(min(Int(inside.maxY), height), max(Int(inside.minY), 0))),
                into: &found, isRoot: true)
        }
        return (found, icons)
    }

    private struct Region {
        var x: Range<Int>
        var y: Range<Int>
    }

    private struct Page {
        /// How much detail lies above and left of each point, so any region is counted at once.
        private var sums: [Int32]
        private let stride: Int

        private let rgba: [UInt8]
        private let scale: Int

        init(_ detail: [Bool], width: Int, height: Int, rgba: [UInt8], scale: Int) {
            self.rgba = rgba
            self.scale = scale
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

        /// The rows tall enough to be writing: slivers are what is left of an edge or the line
        /// under a tab.
        private func lines(_ region: Region) -> [Range<Int>] {
            rows(region).filter { $0.count >= 6 }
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

        private func add(_ region: Region, kind: ScreenBox.Kind = .content, to found: inout [ScreenBox]) {
            // An edge is marked on the later of two points, so it reaches one past the thing.
            let width = region.x.count - 1, height = region.y.count - 1
            guard min(width, height) >= 5, max(width, height) >= 9 else { return }
            found.append(ScreenBox(CGRect(x: region.x.lowerBound, y: region.y.lowerBound, width: width, height: height), kind))
        }

        /// A large icon beside a label, with space separating the two. Look inside
        /// the rounded ends of the control and include the icon's transparent padding.
        func leadingIcon(in control: CGRect) -> CGRect? {
            guard (36...64).contains(control.height), control.width >= control.height * 2 else { return nil }
            let inside = control.insetBy(dx: control.height / 4, dy: 4)
            let region = Region(x: Int(inside.minX)..<Int(inside.maxX), y: Int(inside.minY)..<Int(inside.maxY))
            let groups = joined(columns(region)) { _, _ in Int(control.height / 6) }
            guard groups.count >= 2, let mark = trimmed(Region(x: groups[0], y: region.y)) else { return nil }
            let side = inside.height
            guard max(mark.x.count, mark.y.count) >= Int(side * 0.75), mark.x.count <= Int(side) + 2,
                  mark.x.count >= Int(side / 2), mark.y.count >= Int(side / 4),
                  CGFloat(mark.x.lowerBound) <= control.minX + control.height / 2 else { return nil }
            let centre = CGFloat(mark.x.lowerBound + mark.x.upperBound - 1) / 2
            let icon = CGRect(x: (centre - side / 2).rounded(), y: inside.minY, width: side, height: side)
            return icon.maxX < CGFloat(groups[1].lowerBound) ? icon : nil
        }

        /// Splits a region along its widest kind of gap, adding each part and reading into it.
        func read(_ region: Region, into found: inout [ScreenBox], depth: Int = 0, isRoot: Bool = false) {
            guard depth < 12, let region = trimmed(region) else { return }
            // A root that is one line is no part of anything that would add it.
            if isRoot, lines(region).count == 1, !isRowOfThings(region) { add(region, to: &found) }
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

            let lines = lines(region)
            if lines.count > 1 {
                let blocks = joined(lines) { last, next in
                    // By the height of one line, which a block already joined has many of.
                    let line = lines.last { $0.upperBound == last.upperBound }?.count ?? next.count
                    return max(Int(Double(min(line, next.count)) * TextBlocks.lineGap), 3)
                }
                // One block of close lines goes on to its lines.
                return take((blocks.count > 1 ? blocks : lines).map { Region(x: region.x, y: $0) })
            }

            // One real line among slivers of edge is that line on its own.
            if lines.count == 1, lines[0] != region.y { return take([Region(x: region.x, y: lines[0])]) }
            if lines.isEmpty { return }

            // One line: things set apart first, then the words of each.
            let glyphs = columns(region)
            let things = things(region)
            if things.count > 1 { return take(things.map { Region(x: $0, y: region.y) }) }
            labels(in: region, glyphs: glyphs, into: &found)
            let words = joined(glyphs) { _, _ in max(region.y.count * 3 / 10, 4) }
            guard words.count > 1 else { return }
            for word in words {
                if let part = trimmed(Region(x: word, y: region.y)) { add(part, to: &found) }
            }
        }

        /// Find a change of ink within one line. Measure the strongest ink of each
        /// letter so that its faded edges do not look like a different colour.
        private func labels(in line: Region, glyphs: [Range<Int>], into found: inout [ScreenBox]) {
            guard glyphs.count > 1, line.y.count <= 30 else { return }
            let row = (stride - 1) * scale
            let sample = ((line.y.lowerBound - 1) * row + line.x.lowerBound) * scale * 4
            let background = Int(rgba[sample]) + Int(rgba[sample + 1]) + Int(rgba[sample + 2])
            let tinted = Int(max(rgba[sample], rgba[sample + 1], rgba[sample + 2]))
                - Int(min(rgba[sample], rgba[sample + 1], rgba[sample + 2])) > 45
            enum Ink { case accent, strong, quiet, divider }
            func ink(_ glyph: Range<Int>) -> Ink {
                var contrast = 0, colour = 0
                for y in line.y.lowerBound * scale..<line.y.upperBound * scale {
                    for x in glyph.lowerBound * scale..<glyph.upperBound * scale {
                        let at = (y * row + x) * 4
                        let r = Int(rgba[at]), g = Int(rgba[at + 1]), b = Int(rgba[at + 2])
                        let delta = abs(r + g + b - background)
                        contrast = max(contrast, delta)
                        if !tinted, delta > 120 { colour = max(colour, max(r, g, b) - min(r, g, b)) }
                    }
                }
                if colour > 65 { return .accent }
                return contrast > 480 ? .strong : .quiet
            }

            var parts: [(ink: Ink, span: Range<Int>)] = []
            for (i, glyph) in glyphs.enumerated() {
                // A vertical bar has clear space on both sides, unlike a letter stem.
                let bar = glyph.count <= 4 && i > 0 && i + 1 < glyphs.count
                    && glyph.lowerBound - glyphs[i - 1].upperBound >= 2
                    && glyphs[i + 1].lowerBound - glyph.upperBound >= 2
                    && count(glyph, line.y) >= line.y.count * 3 / 2
                let colour = bar ? Ink.divider : ink(glyph)
                if let last = parts.last, last.ink == colour {
                    parts[parts.count - 1].span = last.span.lowerBound..<glyph.upperBound
                } else {
                    parts.append((colour, glyph))
                }
            }
            let accented = parts.contains { $0.ink == .accent }
            guard accented || parts.count > 1 else { return }
            for part in parts where part.ink != .divider && (!accented || part.ink == .accent) {
                guard part.span.count >= 16, let label = trimmed(Region(x: part.span, y: line.y)) else { continue }
                add(label, kind: .label, to: &found)
            }
        }

        /// The parts of a line set further apart than its words are. How far that is goes by
        /// the height of the writing, not of the tallest thing on the line.
        private func things(_ region: Region) -> [Range<Int>] {
            let glyphs = columns(region)
            let heights = joined(glyphs) { _, _ in 4 }
                .compactMap { trimmed(Region(x: $0, y: region.y))?.y.count }.sorted()
            guard !heights.isEmpty else { return [] }
            let height = heights[heights.count / 2]
            // Large writing has wide spaces, yet less of them for its size.
            let apart = height > 28 ? max(height / 2, 22) : max(height * 4 / 5, 10)
            return joined(glyphs) { _, _ in apart }
        }

        private func isRowOfThings(_ region: Region) -> Bool {
            lines(region).count == 1 && things(region).count > 1
        }
    }
}
