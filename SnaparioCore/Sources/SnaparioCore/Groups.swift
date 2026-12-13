import CoreGraphics

/// Finds things that belong together with no edge of their own, such as a photo with its
/// caption, a row of a list or a section of a page. People see these by the space around them:
/// what is inside a group sits closer together than the group does to its neighbours.
enum Groups {
    /// Blank narrower than this is between the words or the lines of one piece of writing.
    private static let smallestGap = 6
    /// Gaps at least this share of the widest one part the same kind of thing.
    private static let alike = 0.62

    private struct Area: Hashable {
        var x: Range<Int>
        var y: Range<Int>

        var rect: CGRect { CGRect(x: x.lowerBound, y: y.lowerBound, width: x.count, height: y.count) }
    }

    /// `writing` marks the points that belong to letters and icons. Cards, controls
    /// and pictures are each taken whole. The page and every card are read on their own.
    static func find(writing: [Bool], cards: [CGRect], pictures: [CGRect], width: Int, height: Int) -> [CGRect] {
        let page = CGRect(x: 0, y: 0, width: width, height: height)
        let solids = cards + pictures
        let holders = cards.filter { $0.width >= 120 && $0.height >= 60 && $0.width * $0.height < page.width * page.height * 0.92 }
        var found = Set<Area>()
        for holder in [page] + holders {
            // The frame itself is not in the group.
            let room = holder == page ? page : holder.insetBy(dx: 3, dy: 3)
            let inside = solids.filter { room.contains($0) && $0.width * $0.height < holder.width * holder.height * 0.85 }
            let map = Map(writing, width: width, room: room, solids: inside)
            map.read(Area(x: 0..<map.contentEnd, y: 0..<map.height), into: &found)
        }
        return found.map(\.rect)
    }

    /// Whether a card holds one solid thing and nothing set apart from it, like a product shown
    /// on a plain tile. `plain` is true where a point has the colour at the card's corner.
    static func isOnePicture(_ card: CGRect, edges: [Bool], width: Int, plain: (_ x: Int, _ y: Int) -> Bool) -> Bool {
        let room = card.insetBy(dx: 4, dy: 4)
        guard room.width >= 56, room.height >= 56 else { return false }
        guard let thing = Map(edges, width: width, room: room, solids: []).onlyThing,
              thing.width >= 48, thing.height >= 48, thing.width * thing.height * 8 >= card.width * card.height else { return false }
        // Writing and line drawings let most of the card show between their strokes.
        var shown = 0, seen = 0
        for y in stride(from: Int(thing.minY), to: Int(thing.maxY), by: 2) {
            for x in stride(from: Int(thing.minX), to: Int(thing.maxX), by: 2) {
                seen += 1
                if plain(x, y) { shown += 1 }
            }
        }
        return shown * 2 < seen
    }

    /// How much lies above and left of each point of one card, so any part is counted at once.
    private struct Map {
        let width, height: Int
        private let left, top: Int
        private var sums: [Int32]

        init(_ writing: [Bool], width pageWidth: Int, room: CGRect, solids: [CGRect]) {
            (left, top) = (Int(room.minX), Int(room.minY))
            (width, height) = (Int(room.width), Int(room.height))
            var marks = [Bool](repeating: false, count: width * height)
            for y in 0..<height {
                for x in 0..<width { marks[y * width + x] = writing[(y + top) * pageWidth + x + left] }
            }
            for solid in solids {
                for y in Int(solid.minY) - top..<Int(solid.maxY) - top {
                    for x in Int(solid.minX) - left..<Int(solid.maxX) - left { marks[y * width + x] = true }
                }
            }
            sums = [Int32](repeating: 0, count: (width + 1) * (height + 1))
            for y in 0..<height {
                var run: Int32 = 0
                for x in 0..<width {
                    if marks[y * width + x] { run += 1 }
                    sums[(y + 1) * (width + 1) + x + 1] = sums[y * (width + 1) + x + 1] + run
                }
            }
        }

        /// Where the content stops short of a scroll bar, which would stretch every group to it.
        var contentEnd: Int {
            // Clear of the window's round corners.
            guard height > 80 else { return width }
            let middle = 20..<height - 20
            let columns = runs(0..<width) { isBlank($0..<$0 + 1, middle) }
            guard let bar = columns.last, columns.count > 1, bar.count <= 12, width - bar.upperBound <= 12,
                  runs(middle, isBlank: { isBlank(bar, $0..<$0 + 1) }).count == 1 else { return width }
            return bar.lowerBound
        }

        /// What is in the card when nothing in it is set apart from the rest.
        var onlyThing: CGRect? {
            // The card's own round corners reach a little way in.
            func inner(_ runs: [Range<Int>], of length: Int) -> [Range<Int>] {
                runs.filter { $0.count > 16 || ($0.lowerBound > 0 && $0.upperBound < length) }
            }
            let columns = inner(runs(0..<width) { isBlank($0..<$0 + 1, 0..<height) }, of: width)
            let rows = inner(runs(0..<height) { isBlank(0..<width, $0..<$0 + 1) }, of: height)
            guard columns.count == 1, rows.count == 1 else { return nil }
            return Area(x: columns[0], y: rows[0]).rect.offsetBy(dx: CGFloat(left), dy: CGFloat(top))
        }

        private func isBlank(_ x: Range<Int>, _ y: Range<Int>) -> Bool {
            let row = width + 1
            return sums[y.upperBound * row + x.upperBound] - sums[y.lowerBound * row + x.upperBound]
                == sums[y.upperBound * row + x.lowerBound] - sums[y.lowerBound * row + x.lowerBound]
        }

        /// The stretches that hold something, parted by at least `smallestGap` of blank.
        private func runs(_ range: Range<Int>, isBlank: (Int) -> Bool) -> [Range<Int>] {
            range.reduce(into: []) { runs, i in
                if isBlank(i) { return }
                if let last = runs.last, i - last.upperBound < Groups.smallestGap {
                    runs[runs.count - 1] = last.lowerBound..<i + 1
                } else {
                    runs.append(i..<i + 1)
                }
            }
        }

        /// The runs joined wherever the gap is small beside the widest one.
        private func parts(_ runs: [Range<Int>]) -> [Range<Int>] {
            guard let widest = zip(runs, runs.dropFirst()).map({ $1.lowerBound - $0.upperBound }).max() else { return runs }
            return runs.reduce(into: []) { parts, run in
                if let last = parts.last, Double(run.lowerBound - last.upperBound) < Double(widest) * Groups.alike {
                    parts[parts.count - 1] = last.lowerBound..<run.upperBound
                } else {
                    parts.append(run)
                }
            }
        }

        /// A line before the first thing or after the last parts them from what is next to them.
        private func withoutEndLines(_ runs: [Range<Int>]) -> [Range<Int>] {
            guard let first = runs.firstIndex(where: { $0.count > 2 }), let last = runs.lastIndex(where: { $0.count > 2 }) else { return [] }
            return Array(runs[first...last])
        }

        /// Adds a part that holds several things, then looks into it. A grid reads both ways,
        /// as rows and as columns, so both are kept.
        func read(_ area: Area, into found: inout Set<Area>) {
            let columns = withoutEndLines(runs(area.x) { isBlank($0..<$0 + 1, area.y) })
            let rows = withoutEndLines(runs(area.y) { isBlank(area.x, $0..<$0 + 1) })
            guard let first = columns.first, let last = columns.last, let top = rows.first, let bottom = rows.last,
                  columns.count > 1 || rows.count > 1 else { return }
            let trimmed = Area(x: first.lowerBound..<last.upperBound, y: top.lowerBound..<bottom.upperBound)
            guard trimmed.x.count >= 40, trimmed.y.count >= 22 else { return }
            // An edge is marked on the later of two points, so it reaches one past the thing.
            let placed = Area(x: trimmed.x.lowerBound + left..<trimmed.x.upperBound + left,
                              y: trimmed.y.lowerBound + self.top..<trimmed.y.upperBound + self.top)
            guard found.insert(placed).inserted else { return }
            for part in parts(rows) where rows.count > 1 { read(Area(x: trimmed.x, y: part), into: &found) }
            for part in parts(columns) where columns.count > 1 { read(Area(x: part, y: trimmed.y), into: &found) }
        }
    }
}
