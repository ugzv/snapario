import Foundation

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
                let rows = page.pairedRows(in: root)
                if !rows.isEmpty { found += rows }
                else if let icon = page.leadingIcon(in: root) { icons.append(icon) }
                continue
            }
            let inside = root.insetBy(dx: 3, dy: 3)
            page.read(Region(
                x: max(Int(inside.minX), 0)..<max(min(Int(inside.maxX), width), max(Int(inside.minX), 0)),
                y: max(Int(inside.minY), 0)..<max(min(Int(inside.maxY), height), max(Int(inside.minY), 0))),
                into: &found, isRoot: true)
        }
        page.localLines(width: width, height: height, into: &found)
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
        /// The least blank that parts two things on a line. In a terminal a single space after a
        /// comma is wider than in a page, and two spaces are a column.
        private var leastGap = 0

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
            if let letter = Self.letterWidth(self, width: width, height: height) { leastGap = Int(letter * 1.95) }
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

        /// The lines of a paragraph nearly all reach its far side. Those of a list end where
        /// their words do, and each is a thing of its own.
        private func isList(_ widths: [CGFloat]) -> Bool {
            guard widths.count >= 3, let widest = widths.max() else { return false }
            return widths.dropLast().count { $0 < widest * 0.7 } * 3 >= widths.count - 1
        }

        private func widths(_ region: Region) -> [CGFloat] {
            lines(region).compactMap { trimmed(Region(x: region.x, y: $0)).map { CGFloat($0.x.count) } }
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

            /// A short panel may hold two centred rows with independent actions.
        /// Keep the panel as a scroll level and split at the whitespace between rows.
        func pairedRows(in panel: CGRect) -> [ScreenBox] {
            guard (48...78).contains(panel.height), panel.width >= 76, panel.width <= 340 else { return [] }
            let inside = panel.insetBy(dx: 6, dy: 5)
            let x = Int(inside.minX)..<Int(inside.maxX)
            let region = Region(x: x, y: Int(inside.minY)..<Int(inside.maxY))
            let rows = lines(region)
            guard rows.count == 2, rows[1].lowerBound - rows[0].upperBound >= 4,
                  rows.allSatisfy({ row in
                      guard let span = trimmed(Region(x: x, y: row))?.x else { return false }
                      return span.count >= 20 && abs(CGFloat(span.lowerBound + span.upperBound) / 2 - panel.midX) < 8
                  }) else { return [] }
            let y = CGFloat((rows[0].upperBound + rows[1].lowerBound) / 2)
            let (top, bottom) = panel.divided(atDistance: y - panel.minY, from: .minYEdge)
            return [ScreenBox(top, .surface), ScreenBox(bottom, .surface)]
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

        /// A diagonal edge or an icon in another column can bridge all the blank
        /// rows on a page. Find baselines locally, then read across their full width.
        func localLines(width: Int, height: Int, into found: inout [ScreenBox]) {
            guard width >= 48, height >= 12 else { return }
            var bands = Set<Range<Int>>()
            var unique = Set<CGRect>()
            for x in Swift.stride(from: 2, to: width - 32, by: 32) {
                let strip = Region(x: x..<x + 32, y: 1..<height)
                for y in lines(strip) where (9...72).contains(y.count) && bands.insert(y).inserted {
                    let band = Region(x: 1..<width, y: y)
                    let gap = max(10, y.count * 3 / 4, leastGap)
                    for span in joined(columns(band), under: { _, _ in gap }) where span.count >= 40 {
                        // Only accept a line with clear space immediately above and below it.
                        // The strip might cut off ascenders or descenders.
                        guard let top = (1...5).map({ y.lowerBound - $0 }).first(where: { $0 >= 0 && count(span, $0..<$0+1) == 0 }),
                              let end = (0...4).map({ y.upperBound + $0 }).first(where: { $0 < height && count(span, $0..<$0+1) == 0 }),
                              let line = trimmed(Region(x: span, y: top + 1..<end)),
                              line.y.count >= 55 || !isRowOfThings(line) else { continue }
                        let rect = CGRect(x: line.x.lowerBound, y: line.y.lowerBound, width: line.x.count - 1, height: line.y.count - 1)
                        unique.insert(rect)
                    }
                }
            }

            // Evenly spaced lines with a common margin include the short last line.
            let rows = unique.sorted { ($0.minY, $0.minX, $0.width, $0.height) < ($1.minY, $1.minX, $1.width, $1.height) }
            found += rows.map { ScreenBox($0, .content) }
            // Repeated ticks or bullets at the same margin make this a list.
            // Keep each marker with its line and leave the list a scroll away.
            let marked = rows.compactMap { row -> CGRect? in
                let h = Int(row.height), x = Int(row.minX)
                guard (10...24).contains(h), row.width >= 70, x >= h else { return nil }
                let left = Region(x: max(0, x - h * 2 - 4)..<x, y: Int(row.minY)..<Int(row.maxY) + 1)
                guard let dot = trimmed(left), dot.x.lowerBound > left.x.lowerBound,
                      x - dot.x.upperBound >= h / 2, dot.x.count <= h, dot.y.count <= h,
                      min(dot.x.count, dot.y.count) >= h / 3 else { return nil }
                return CGRect(x: CGFloat(dot.x.lowerBound), y: row.minY, width: row.maxX - CGFloat(dot.x.lowerBound), height: row.height)
            }
            for line in marked where marked.contains(where: {
                abs($0.minX - line.minX) <= 2 && abs($0.height - line.height) <= 3
                    && abs($0.midY - line.midY) > line.height && abs($0.midY - line.midY) <= line.height * 2.5
            }) {
                found.removeAll { $0.kind == .label && line.contains($0.rect) }
                found.append(ScreenBox(line, .label))
            }
            var used = Set<Int>()
            for i in rows.indices where !used.contains(i) {
                let first = rows[i]
                guard first.width >= 140, first.height <= 36 else { continue }
                var block = first, last = first
                var spacing: CGFloat?
                var widths = [first.width]
                for j in rows.indices.dropFirst(i + 1) {
                    let row = rows[j]
                    let gap = row.midY - last.midY
                    if gap > first.height * 2.45 + 3 { break }
                    guard row.minY > last.maxY, abs(row.height - first.height) <= max(4, first.height / 3),
                          abs(row.minX - first.minX) <= 8 || abs(row.midX - first.midX) <= 8 else { continue }
                    if let spacing, abs(spacing - gap) > 4 { break }
                    if row.maxY - first.minY > 240 { break }
                    spacing = spacing ?? gap
                    block = block.union(row)
                    last = row
                    widths.append(row.width)
                    used.insert(j)
                }
                if isList(widths) {
                    found.append(ScreenBox(block, .group))
                } else if widths.count >= 3, block.width >= 200 {
                    // A shorter, overlapping run of the same lines is a partial paragraph.
                    found.removeAll { $0.kind == .content && $0.rect.height > first.height * 2.3
                        && block.insetBy(dx: -3, dy: -3).contains($0.rect) && $0.rect.width > block.width * 0.8 }
                    found.append(ScreenBox(block, .content))
                }
            }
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
                    if adding, !isRowOfThings(part) { add(part, kind: isList(widths(part)) ? .group : .content, to: &found) }
                    read(part, into: &found, depth: depth + 1)
                }
            }

            let cols = joined(columns(region)) { _, _ in TextBlocks.columnGap }
            if cols.count > 1, cols.allSatisfy({ $0.count >= TextBlocks.columnWidth }) {
                return take(cols.map { Region(x: $0, y: region.y) })
            }

            let lines = lines(region)
            if lines.count > 1 {
                // Evenly spaced lines of a list would otherwise pair up by chance, where one
                // has no descenders and the next no capitals.
                let steps = zip(lines, lines.dropFirst()).map { $1.lowerBound + $1.upperBound - $0.lowerBound - $0.upperBound }
                if let least = steps.min(), let most = steps.max(), most - least <= 8,
                   isList(widths(region)) {
                    add(region, kind: .group, to: &found)
                    return take(lines.map { Region(x: region.x, y: $0) })
                }
                let blocks = joined(lines) { last, next in
                    // By the height of one line, which a block already joined has many of.
                    let line = lines.last { $0.upperBound == last.upperBound }?.count ?? next.count
                    if min(line, next.count) < 18, max(line, next.count) * 4 > min(line, next.count) * 5 { return 3 }
                    return max(Int(Double(min(line, next.count)) * TextBlocks.lineGap), 3)
                }
                // Restore a short final line where only the descenders change the gap.
                if lines.count >= 3, blocks.count > 1, region.x.count >= 200 {
                    let step = lines[1].lowerBound - lines[0].lowerBound
                    if step <= lines[0].count * 2, zip(lines, lines.dropFirst()).allSatisfy({ abs($1.lowerBound - $0.lowerBound - step) <= 3 }) {
                        add(region, to: &found)
                        return take(lines.map { Region(x: region.x, y: $0) })
                    }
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
                let separate = i > 0 && glyph.lowerBound - glyphs[i - 1].upperBound >= max(6, line.y.count / 2, leastGap)
                if let last = parts.last, last.ink == colour, !separate {
                    parts[parts.count - 1].span = last.span.lowerBound..<glyph.upperBound
                } else {
                    parts.append((colour, glyph))
                }
            }
            let accented = parts.contains { $0.ink == .accent }
            guard accented || parts.contains(where: { $0.ink != parts.first?.ink }) else { return }
            // Compact metadata split by bars often contains several independent
            // values, with a much shorter connector in between. Keep those stops.
            if line.y.count <= 13, parts.contains(where: { $0.ink == .divider }) {
                for part in parts where part.ink == .quiet && part.span.count >= line.y.count * 10 {
                    let words = joined(glyphs.filter { part.span.contains($0.lowerBound) }) { _, _ in 2 }
                    guard words.count >= 4 else { continue }
                    var start = part.span.lowerBound
                    for i in words.indices.dropFirst().dropLast() where words[i].count <= line.y.count * 5 / 4 {
                        guard words[i].lowerBound - start >= line.y.count * 2,
                              words[i-1].count >= line.y.count * 2 else { continue }
                        add(Region(x: start..<words[i-1].upperBound, y: line.y), kind: .label, to: &found)
                        // A narrow separate value belongs with the words that follow.
                        start = start == part.span.lowerBound ? words[i].upperBound : words[i].lowerBound
                    }
                    if start != part.span.lowerBound, let last = trimmed(Region(x: start..<part.span.upperBound, y: line.y)) {
                        add(last, kind: .label, to: &found)
                    }
                }
            }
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
            return joined(glyphs) { _, _ in max(apart, leastGap) }
        }

        /// How wide one letter is in a terminal, where each has the same room, or nil on a page.
        /// Words all over the window then start on one grid, which in other fonts they never do.
        private static func letterWidth(_ page: Page, width: Int, height: Int) -> Double? {
            var starts = Set<Int>()
            for x in Swift.stride(from: 32, to: width - 32, by: max(32, width / 12)) {
                for y in page.lines(Region(x: x..<x + 32, y: 1..<height)) where (7...30).contains(y.count) {
                    let glyphs = page.columns(Region(x: 1..<width, y: y))
                    for (a, b) in zip(glyphs, glyphs.dropFirst()) where b.lowerBound - a.upperBound >= 4 { starts.insert(b.lowerBound) }
                }
            }
            guard starts.count >= 20 else { return nil }
            var best = (letter: 0.0, fit: 0.0)
            for letter in Swift.stride(from: 6.0, through: 12, by: 0.01) {
                let turns = starts.map { 2 * Double.pi * Double($0) / letter }
                let fit = hypot(turns.reduce(0) { $0 + cos($1) }, turns.reduce(0) { $0 + sin($1) }) / Double(turns.count)
                if fit > best.fit { best = (letter, fit) }
            }
            // Terminals measured 0.62 and up, web pages and other apps 0.31 and down. Few words
            // can line up by chance, so they have to fit better.
            return best.fit > 0.45 && best.fit * best.fit * Double(starts.count) > 12 ? best.letter : nil
        }

        private func isRowOfThings(_ region: Region) -> Bool {
            lines(region).count == 1 && things(region).count > 1
        }
    }
}
