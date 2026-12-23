import CoreGraphics
import Foundation

/// One long picture put together from frames of a place on screen while it is scrolled, as if the
/// window had been tall enough all along: a bar that stays put is there once, at the end it
/// belongs to, and a side panel goes on down in its own colour.
///
/// Every row of the page is kept as it was when furthest from the top and the bottom, where bars
/// and buttons lie over it, some of them see-through. In the middle the newest look wins, so a
/// picture that loads late is there. The rows that never got further in are the ones at the two
/// ends, and there the bars belong.
public final class LongPicture {
    public enum Progress: Equatable, Sendable {
        /// Nothing new.
        case still
        /// It followed the page, which may have made the picture longer.
        case followed
        /// It has lost its place, and waits until something it knows is back in sight.
        case lost
        /// It is as long as a picture may get.
        case full
    }

    /// How well a piece was seen. A better look replaces a worse one, and a newer an equal one.
    private enum Look {
        static let none: UInt16 = 0
        /// A scroll bar lies over it.
        static let covered: UInt16 = 1
        /// Near the top or the bottom, this and so many rows in.
        static let edge: UInt16 = 2
        static let clear = UInt16.max
    }

    /// Rows of the page, kept in slices so the picture can grow either way.
    private final class Slice {
        static let rows = 256
        let pixels: UnsafeMutablePointer<UInt32>
        let looks: UnsafeMutablePointer<UInt16>
        init(width: Int, blocks: Int) {
            pixels = .allocate(capacity: width * Self.rows)
            pixels.initialize(repeating: 0, count: width * Self.rows)
            looks = .allocate(capacity: blocks * Self.rows)
            looks.initialize(repeating: Look.none, count: blocks * Self.rows)
        }
        deinit { pixels.deallocate(); looks.deallocate() }
    }

    public let width: Int
    /// The height of what is on screen.
    public let height: Int
    private let blocks: Int
    private let scale: Int
    private let space: CGColorSpace
    /// The most rows the picture may have.
    private let limit: Int
    private var slices: [Int: Slice] = [:]

    /// The last frame whose place is known, and how far down the page it was.
    private var latest: ScrollFrame
    private var offset = 0
    private var speed = 0
    private var highest = 0, lowest = 0
    /// How far down the page came to rest, which a page that bounces at its end does short of its
    /// furthest.
    private var restedHighest = 0, restedLowest = 0
    private var restedTop: ScrollFrame, restedBottom: ScrollFrame
    /// Cells that lit up under the pointer since the page last moved.
    private var glow = Set<Int>()
    /// The frames at either end, for the bars there.
    private var top: ScrollFrame
    private var bottom: ScrollFrame
    private var movedAt: TimeInterval = 0
    private var started = false

    /// How often a piece of each row, and of each column, went along with the page, and how often
    /// one did not though the page there asked for it. A bar or a panel does the second.
    private var rowMoves: [Int], rowStays: [Int]
    private var columnMoves: [Int], columnStays: [Int]
    /// The colour of the right edge before anything moved, by which a scroll bar is told.
    private let ground: [Int]
    /// Pieces are judged together in cells as high as they are wide.
    private static let cell = ScrollFrame.block
    private let cellRows: Int

    public init?(first: ScrollFrame, scale: CGFloat, space: CGColorSpace, limit: Int = 30_000) {
        guard first.width >= 64, first.height > 64 else { return nil }
        (width, height, blocks) = (first.width, first.height, first.blocks)
        self.scale = max(1, Int(scale.rounded()))
        self.space = space
        self.limit = max(height, min(limit, 80_000_000 / first.width))
        (latest, top, bottom, restedTop, restedBottom) = (first, first, first, first, first)
        rowMoves = Array(repeating: 0, count: height)
        rowStays = rowMoves
        columnMoves = Array(repeating: 0, count: blocks)
        columnStays = columnMoves
        cellRows = (height + Self.cell - 1) / Self.cell
        ground = (0..<first.blocks).map { k in
            var counts: [Int: Int] = [:]
            for y in stride(from: 0, to: first.height, by: 4) { counts[Int(first.tones[y * first.blocks + k]) / 64, default: 0] += 1 }
            return (counts.max { $0.value < $1.value }?.key ?? 0) * 64 + 32
        }
    }

    /// The rows it has beyond what was on screen at first.
    public var grown: Int { lowest - highest }
    public var rows: Int { height + grown }
    /// It is at its top, having gone up from where it began.
    public var growsUp: Bool { highest < 0 && offset == highest }

    // MARK: Following

    /// Takes in the next frame. `pointer` is where the pointer was in it, in pixels from the top
    /// left: what lights up under a resting pointer is left out.
    public func add(_ frame: ScrollFrame, at time: TimeInterval, pointer: CGPoint? = nil) -> Progress {
        guard frame.width == width, frame.height == height else { return .lost }
        switch frame.step(since: latest, expected: speed) {
        case .lost: return .lost
        case .still:
            // Only what changed by itself: a picture that loaded, a scroll bar that faded.
            guard started else {
                (latest, top, bottom, restedTop, restedBottom) = (frame, frame, frame, frame, frame)
                return .still
            }
            if let pointer { glow.formUnion(lit(in: frame, at: pointer)) }
            keep(frame, skipping: glow, settled: time - movedAt >= 0.7)
            latest = frame
            if offset == highest { top = frame }
            if offset == lowest { bottom = frame }
            if time - movedAt >= 0.15 { rest() }
            return .still
        case .moved(let shift):
            let next = offset + shift
            guard max(lowest, next) - min(highest, next) + height <= limit else { return .full }
            learn(from: latest, to: frame, shift: shift)
            if !started {
                started = true
                keep(latest, skipping: [], settled: true)
            }
            (offset, speed, movedAt, glow) = (next, shift, time, [])
            keep(frame, skipping: [], settled: false, shift: shift)
            latest = frame
            if offset < highest { (highest, top) = (offset, frame) }
            if offset >= lowest { (lowest, bottom) = (offset, frame) }
            return .followed
        }
    }

    /// The page is where it is going to stay.
    private func rest() {
        if offset <= restedHighest { (restedHighest, restedTop) = (offset, latest) }
        if offset >= restedLowest { (restedLowest, restedBottom) = (offset, latest) }
    }

    /// Notes what went along with the page and what did not.
    private func learn(from old: ScrollFrame, to new: ScrollFrame, shift: Int) {
        let differs = ScrollFrame.differs
        for y in max(0, -shift)..<min(height, height - shift) {
            let row = new.tones + y * blocks, before = old.tones + y * blocks, source = old.tones + (y + shift) * blocks
            for k in 0..<blocks {
                let tone = Int(row[k])
                if abs(tone - Int(source[k])) > differs {
                    rowStays[y] += 1
                    // Only what is written in a panel tells it from the plain ends of the bars.
                    if y > 0, abs(tone - Int(before[k])) <= differs, abs(tone - Int(row[k - blocks])) > differs { columnStays[k] += 1 }
                } else if abs(tone - Int(before[k])) > differs {
                    rowMoves[y] += 1
                    columnMoves[k] += 1
                }
            }
        }
    }

    /// The rows between the bars at the top and the bottom.
    private var openRows: Range<Int> {
        func isBar(_ y: Int) -> Bool { rowStays[y] >= 3 && rowStays[y] * 2 > rowMoves[y] }
        let above = (0..<height / 2).last(where: isBar).map { $0 + 1 } ?? 0
        let below = (height / 2..<height).first(where: isBar) ?? height
        return above..<below
    }

    /// The pieces across between the panels at the sides, which stay put from one end to the other.
    /// A bare margin is not a panel: the page may yet reach into it.
    private var openBlocks: Range<Int> {
        func scrolls(_ k: Int) -> Bool { columnMoves[k] > 0 && columnMoves[k] * 16 > columnStays[k] }
        guard let from = columnMoves.indices.first(where: scrolls), let to = columnMoves.indices.last(where: scrolls) else { return 0..<blocks }
        let left = columnStays[..<from].contains { $0 > 0 }, right = columnStays[(to + 1)...].contains { $0 > 0 }
        return (left ? from : 0)..<(right ? to + 1 : blocks)
    }

    /// The cells that changed around the pointer, joined to the one it is on.
    private func lit(in frame: ScrollFrame, at pointer: CGPoint) -> Set<Int> {
        let start = (Int(pointer.y) / Self.cell, Int(pointer.x) / ScrollFrame.block)
        guard (0..<cellRows).contains(start.0), (0..<blocks).contains(start.1) else { return [] }
        func differs(_ row: Int, _ k: Int) -> Bool {
            (row * Self.cell..<min(height, (row + 1) * Self.cell)).contains { y in
                abs(Int(frame.tones[y * blocks + k]) - Int(latest.tones[y * blocks + k])) > 24
            }
        }
        var found = Set<Int>(), open: [(Int, Int)] = []
        for row in start.0 - 1...start.0 + 1 { for k in start.1 - 1...start.1 + 1 { open.append((row, k)) } }
        while let (row, k) = open.popLast() {
            guard (0..<cellRows).contains(row), (0..<blocks).contains(k), !found.contains(row * blocks + k), differs(row, k) else { continue }
            found.insert(row * blocks + k)
            open += [(row - 1, k), (row + 1, k), (row, k - 1), (row, k + 1)]
        }
        return found
    }

    // MARK: Keeping

    /// Puts a frame in its place on the page, wherever it is as good a look as the one there.
    /// `settled` says that it came to rest, so a scroll bar that comes and goes has gone,
    /// and `shift` how far the page went since the last one.
    private func keep(_ frame: ScrollFrame, skipping: Set<Int>, settled: Bool, shift: Int = 0) {
        let open = openRows, shade = 24 * scale
        // Bars may be higher than is known yet, so at first only the middle is taken to be clear of them.
        let edge = settled ? 0 : height / 4
        let clear = max(edge, open.lowerBound + shade)..<max(edge, open.lowerBound + shade, min(height - edge, open.upperBound - shade))
        let bar = blocks - (16 * scale + ScrollFrame.block - 1) / ScrollFrame.block
        for y in 0..<height {
            let look = clear.contains(y) ? Look.clear : Look.edge + UInt16(min(y, height - 1 - y))
            let cells = y / Self.cell * blocks
            let (slice, at) = slice(at: y + offset)
            let kept = slice.looks + at * blocks
            let from = frame.pixels + y * width, to = slice.pixels + at * width
            func takes(_ k: Int) -> UInt16? {
                let look = k >= bar && !settled && isScrollBar(frame, y, k, shift: shift) ? Look.covered : look
                return look >= kept[k] && (skipping.isEmpty || !skipping.contains(cells + k)) ? look : nil
            }
            var k = 0
            while k < blocks {
                guard var look = takes(k) else { k += 1; continue }
                let first = k
                while true {
                    kept[k] = look
                    k += 1
                    guard k < blocks, let next = takes(k) else { break }
                    look = next
                }
                let start = first * ScrollFrame.block, end = min(k * ScrollFrame.block, width)
                memcpy(to + start, from + start, (end - start) * 4)
            }
        }
    }

    /// Whether a scroll bar lies here, on the right edge: not the colour of the page, and either
    /// where it was before or not where the page took it. Its rounded ends count too.
    private func isScrollBar(_ frame: ScrollFrame, _ y: Int, _ k: Int, shift: Int) -> Bool {
        let reach = 6 * scale
        return stride(from: max(0, y - reach), through: min(height - 1, y + reach), by: 2).contains { row in
            let tone = Int(frame.tones[row * blocks + k]), source = row + shift
            guard abs(tone - ground[k]) > 40 else { return false }
            return abs(tone - Int(latest.tones[row * blocks + k])) < 40
                || source < 0 || source >= height || abs(tone - Int(latest.tones[source * blocks + k])) > 40
        }
    }

    private func slice(at row: Int) -> (Slice, Int) {
        let index = row >= 0 ? row / Slice.rows : (row - Slice.rows + 1) / Slice.rows
        let slice = slices[index] ?? Slice(width: width, blocks: blocks)
        slices[index] = slice
        return (slice, row - index * Slice.rows)
    }

    // MARK: The picture

    /// The picture so far. `every` takes one pixel in so many each way, for a small one to show
    /// while it grows.
    public func picture(every step: Int = 1, finished: Bool = true) -> CGImage? {
        if finished { rest() }
        let part = (rows: openRows, blocks: openBlocks)
        let (from, to) = finished ? withoutBounce(part.rows) : (highest, lowest)
        let grown = to - from, rows = height + grown
        let top = from == restedHighest ? restedTop : top, bottom = to == restedLowest ? restedBottom : bottom
        let columns = max(1, width / step), lines = max(1, rows / step)
        guard let canvas = CGContext(data: nil, width: columns, height: lines, bitsPerComponent: 8, bytesPerRow: columns * 4,
                                     space: space, bitmapInfo: ScrollFrame.layout.rawValue), let data = canvas.data else { return nil }
        let out = data.bindMemory(to: UInt32.self, capacity: columns * lines)
        let left = part.blocks.lowerBound * ScrollFrame.block, right = min(part.blocks.upperBound * ScrollFrame.block, width)
        let leftGap = calmRow(0..<part.blocks.lowerBound, in: part.rows), rightGap = calmRow(part.blocks.upperBound..<blocks, in: part.rows)
        func copy(_ row: UnsafeMutablePointer<UInt32>, _ range: Range<Int>, to line: UnsafeMutablePointer<UInt32>) {
            guard !range.isEmpty else { return }
            if step == 1 { memcpy(line + range.lowerBound, row + range.lowerBound, range.count * 4); return }
            for x in (range.lowerBound + step - 1) / step..<min(columns, (range.upperBound + step - 1) / step) { line[x] = row[x * step] }
        }
        for line in 0..<lines {
            let y = line * step, into = out + line * columns
            if y < part.rows.lowerBound {
                copy(top.pixels + y * width, 0..<width, to: into)
            } else if y >= part.rows.upperBound + grown {
                copy(bottom.pixels + (y - grown) * width, 0..<width, to: into)
            } else {
                let (slice, at) = slice(at: y + from)
                // Nothing has scrolled yet, so nothing was kept.
                copy(started ? slice.pixels + at * width : top.pixels + y * width, left..<right, to: into)
                // A panel is drawn out at a row where nothing is, and ends as it did.
                func side(_ gap: Int) -> UnsafeMutablePointer<UInt32> {
                    top.pixels + (y <= gap ? y : y > gap + grown ? y - grown : gap) * width
                }
                copy(side(leftGap), 0..<left, to: into)
                copy(side(rightGap), right..<width, to: into)
            }
        }
        return canvas.makeImage()
    }

    /// The row to draw a panel out at: in the middle of its longest stretch with nothing in it, so
    /// what is at its foot stays there. The last row when there is none.
    private func calmRow(_ blocks: Range<Int>, in rows: Range<Int>) -> Int {
        guard !blocks.isEmpty else { return rows.upperBound - 1 }
        var longest = 12 * scale, found = rows.upperBound - 1, calm = 0
        for y in max(rows.lowerBound, 1)..<rows.upperBound {
            let row = top.tones + y * self.blocks, above = row - self.blocks
            calm = blocks.allSatisfy { abs(Int(row[$0]) - Int(above[$0])) < 24 } ? calm + 1 : 0
            if calm > longest { (longest, found) = (calm, y - calm / 2) }
        }
        return found
    }

    /// The ends of the page, without the bare rows seen past them as it bounced.
    private func withoutBounce(_ rows: Range<Int>) -> (Int, Int) {
        let part = openBlocks
        func bare(_ range: Range<Int>) -> Bool {
            var first: [UInt32]?
            for row in range {
                let (slice, at) = slice(at: row)
                let pixels = slice.pixels + at * width
                let sample = stride(from: part.lowerBound * ScrollFrame.block, to: min(part.upperBound * ScrollFrame.block, width), by: 5).map { pixels[$0] & 0xF8F8F8 }
                if let first { if first != sample { return false } } else { first = sample }
            }
            return true
        }
        let below = rows.upperBound + restedLowest..<rows.upperBound + lowest
        let above = rows.lowerBound + highest..<rows.lowerBound + restedHighest
        return (!above.isEmpty && bare(above) ? restedHighest : highest, !below.isEmpty && bare(below) ? restedLowest : lowest)
    }
}
