import CoreGraphics
import Foundation

/// One long picture put together from frames of a place on screen while it is scrolled, as if the
/// window had been tall enough all along: a bar that stays put is there once, at the end it
/// belongs to, and a side panel goes on down in its own colour.
///
/// Every piece of the page is seen many times on its way across the screen, and the best of them is
/// kept. Things that float over the page are found by not going along with it, and what lies under
/// them is taken from when they were not there. Of the rest, the one furthest from the top and the
/// bottom is best, where see-through bars lie over it, and in the middle the newest.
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

    /// How far in a piece was seen. In the middle, all are as good.
    private static let middle = UInt16.max

    /// Rows of the page, kept in slices so the picture can grow either way.
    private final class Slice {
        static let rows = 256
        let pixels: UnsafeMutablePointer<UInt32>
        /// How well each piece was seen: how clear it was, then how far in. Zero for not at all.
        let marks: UnsafeMutablePointer<UInt32>
        init(width: Int, blocks: Int) {
            pixels = .allocate(capacity: width * Self.rows)
            pixels.initialize(repeating: 0, count: width * Self.rows)
            marks = .allocate(capacity: blocks * Self.rows)
            marks.initialize(repeating: 0, count: blocks * Self.rows)
        }
        deinit { pixels.deallocate(); marks.deallocate() }
    }

    /// How clear the view of the page was at a place on screen.
    private enum View {
        /// Something that keeps its place on screen lay over it.
        static let covered: UInt32 = 0
        /// Something moved by itself there, on the page or over it.
        static let restless: UInt32 = 1
        static let clear: UInt32 = 2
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
    /// Frames all along the page, half a frame apart, to find the place again by.
    private var traces: [(offset: Int, frame: ScrollFrame)] = []
    private var tried = 0
    /// A page with little on it can be somewhere else entirely and yet look nearly the same, so
    /// once the place is lost, only the very same is taken for standing still, and a few
    /// words that fit are not enough.
    private var isLost = false
    private static let nearlyNothing = 0.02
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
    /// Whether it has been at rest long enough for a scroll bar that comes and goes to have gone.
    private var settled = false

    /// How often a piece of each row went along with the page, and how often one did not though the
    /// page there asked for it. A bar does the second.
    private var rowMoves: [Int], rowStays: [Int]
    /// Which pieces of a row have ever stayed over the page, as part of something wide, and the
    /// widest gap between those. A bar hides the page all the way across. Between two panels it goes by.
    private var stayed: [Bool], rowGap: [Int]
    /// How far the page went with each column going along, and how far with it staying, as a panel does.
    private var columnMoves: [Int], columnStays: [Int]
    /// How many times the page moved.
    private var moves = 0
    /// Up to which move each cell of the screen is taken to be covered, or restless.
    private var coveredUntil: [Int], restlessUntil: [Int]
    /// How far in each cell is taken to be. Something that plays on the page is all as far in as
    /// its nearest end, so it is taken whole from one frame. Under something that covers it, the
    /// page is seen best near the edge, where only a shadow lies.
    private var reach: [UInt16]
    /// What plays or changes on the page, by its rows of the page and its pieces across. It is taken
    /// whole from one frame, or it would be half before and half after.
    private struct Player {
        var rows: Range<Int>, blocks: Range<Int>
        /// It was taken whole, and nothing has come over it since.
        var isWhole = false
        /// The move since which it has been in one place on the page. What comes in over the page, or
        /// has just come to stick, is not for long.
        var since: Int
        /// Where it went on after not all of it was in sight any more, which is left out.
        var beyond: (rows: Range<Int>, blocks: Range<Int>)?
        func holds(_ row: Int) -> Range<Int>? {
            guard isWhole else { return nil }
            if let beyond, beyond.rows.contains(row) { return beyond.blocks }
            return rows.contains(row) ? blocks : nil
        }
    }
    private var players: [Player] = []
    /// The first frame, and the cells of it that were covered.
    private let first: ScrollFrame
    private var firstCovered = Set<Int>()
    /// Down to where the page is still as it was in the first frame.
    private var firstEnds = Int.max
    private var gutter: ScrollGutter
    /// From here on across lies a scroll bar, which runs past everything and must not join it all together.
    private var edge: Int { blocks - (16 * scale + ScrollFrame.block - 1) / ScrollFrame.block }
    /// Pieces are judged together in cells as high as they are wide.
    private static let cell = ScrollFrame.block
    private let cellRows: Int

    public init?(first: ScrollFrame, scale: CGFloat, space: CGColorSpace, limit: Int = 30_000) {
        guard first.width >= 64, first.height > 64 else { return nil }
        (width, height, blocks) = (first.width, first.height, first.blocks)
        self.scale = max(1, Int(scale.rounded()))
        self.space = space
        self.limit = max(height, min(limit, 80_000_000 / first.width))
        (self.first, latest, top, bottom, restedTop, restedBottom) = (first, first, first, first, first, first)
        gutter = ScrollGutter(first, scale: self.scale)
        rowMoves = Array(repeating: 0, count: height)
        rowStays = rowMoves
        stayed = Array(repeating: false, count: height * blocks)
        rowGap = Array(repeating: blocks, count: height)
        columnMoves = Array(repeating: 0, count: blocks)
        columnStays = columnMoves
        cellRows = (height + Self.cell - 1) / Self.cell
        coveredUntil = Array(repeating: -1, count: cellRows * blocks)
        restlessUntil = coveredUntil
        reach = Array(repeating: Self.middle, count: cellRows * blocks)
    }

    /// The rows it has beyond what was on screen at first.
    public var grown: Int { lowest - highest }
    /// How far down it is from where it began.
    public var place: Int { offset }
    public var rows: Int { height + grown }
    /// It is at its top, having gone up from where it began.
    public var growsUp: Bool { highest < 0 && offset == highest }

    // MARK: Following

    /// Takes in the next frame. `pointer` is where the pointer was in it, in pixels from the top
    /// left: what lights up under a resting pointer is left out.
    public func add(_ frame: ScrollFrame, at time: TimeInterval, pointer: CGPoint? = nil) -> Progress {
        guard frame.width == width, frame.height == height else { return .lost }
        let step = isLost ? frame.step(since: latest, expected: speed, restless: Self.nearlyNothing, isLost: true) : frame.step(since: latest, expected: speed)
        let most = if case .moved(let shift) = step { shift } else { 0 }
        if !isLost, let slip = frame.slip(since: latest, step: most, open: openRows), started || slip.above == 0 {
            return makeRoom(slip, for: frame, at: time)
        }
        isLost = false
        switch step {
        case .lost:
            guard let place = place(of: frame) else {
                isLost = true
                return .lost
            }
            (latest, offset, speed, movedAt, glow, settled) = (frame, place, 0, time, [], false)
            return .followed
        case .still:
            // Only what changed by itself: a picture that loaded, a scroll bar that faded.
            guard started else {
                (latest, top, bottom, restedTop, restedBottom) = (frame, frame, frame, frame, frame)
                return .still
            }
            if let pointer { glow.formUnion(lit(in: frame, at: pointer)) }
            if time - movedAt >= 0.7 { settled = true }
            latest = frame
            if offset == highest { top = frame }
            if offset == lowest { bottom = frame }
            if time - movedAt >= 0.15 { rest() }
            return .still
        case .moved(let shift):
            let next = offset + shift
            guard max(lowest, next) - min(highest, next) + height <= limit else { return .full }
            learn(from: latest, to: frame, shift: shift)
            gutter.take(frame, shift: shift)
            if !started {
                started = true
                look(at: latest, from: frame, shift: -shift)
                firstCovered = Set(coveredUntil.indices.filter { coveredUntil[$0] >= moves })
                // It cannot be told yet in which of the two frames something moved, and what comes
                // up as the page starts to move is not in the first.
                keep(latest, isFirst: true)
            }
            (offset, speed, movedAt, glow, settled) = (next, shift, time, [], false)
            moves += 1
            look(at: frame, from: latest, shift: shift)
            keep(frame)
            latest = frame
            if offset < highest { (highest, top) = (offset, frame) }
            if offset >= lowest { (lowest, bottom) = (offset, frame) }
            tried = 0
            if !traces.contains(where: { abs($0.offset - offset) < height / 2 }) { traces.append((offset, frame.trace)) }
            return .followed
        }
    }

    /// The page made room, or took it back. What is known of the part below goes along, so the words
    /// kept from before and those still to come are in the same place.
    private func makeRoom(_ slip: PageSlip, for frame: ScrollFrame, at time: TimeInterval) -> Progress {
        let next = offset + slip.above, room = slip.room, from = offset + slip.below + slip.firstBelow, end = lowest + height
        let isAll = slip.blocks == 0..<blocks, isBack = lowest > offset
        guard max(lowest + (isAll && isBack ? max(0, room) : 0), next) - min(highest, next) + height <= limit else { return .full }
        firstEnds = min(firstEnds, next + slip.lastAbove + 1)
        defer { latest = frame }
        gutter.take(frame, shift: slip.above)
        guard started else {
            (top, bottom, restedTop, restedBottom) = (frame, frame, frame, frame)
            return .still
        }
        let start = slip.blocks.lowerBound * ScrollFrame.block, count = min(width, slip.blocks.upperBound * ScrollFrame.block) - start
        for i in 0..<max(0, end - from) {
            let row = room > 0 ? end - 1 - i : from + i
            let (old, at) = slice(at: row), (new, to) = slice(at: row + room)
            memcpy(new.pixels + to * width + start, old.pixels + at * width + start, count * 4)
            for k in slip.blocks { new.marks[to * blocks + k] = old.marks[at * blocks + k] }
        }
        // What was between the two parts is seen anew, and so is what came up from below.
        let between = next + slip.lastAbove + 1, stale = room < 0 ? max(between, end + room)..<max(between, end) : between..<between
        for rows in [between..<max(between, from + room), stale] {
            for row in rows {
                let (slice, at) = slice(at: row)
                for k in slip.blocks { slice.marks[at * blocks + k] = 0 }
            }
        }
        players = players.compactMap { player in
            guard player.blocks.overlaps(slip.blocks), player.rows.upperBound > between else { return player }
            guard player.rows.lowerBound >= from else { return nil }
            var moved = player
            moved.rows = player.rows.lowerBound + room..<player.rows.upperBound + room
            moved.beyond = nil
            return moved
        }
        traces.removeAll { $0.offset + height > between }
        if isAll {
            if isBack { lowest += room }
            if restedLowest > offset { restedLowest += room }
        }
        if slip.above != 0 { (movedAt, glow, settled) = (time, [], false) }
        (offset, speed) = (next, slip.above)
        keep(frame)
        if offset <= highest { (highest, top) = (offset, frame) }
        if offset >= lowest { (lowest, bottom) = (offset, frame) }
        traces.append((offset, frame.trace))
        return .followed
    }

    /// Where on the page known so far a frame is that does not follow from the last one, as after a
    /// quick flick back. A few places are tried with each frame, those nearest to the last one first.
    private func place(of frame: ScrollFrame) -> Int? {
        let near = traces.sorted { abs($0.offset - offset) < abs($1.offset - offset) }
        for _ in 0..<min(2, near.count) {
            let trace = near[tried % near.count]
            tried += 1
            let found: Int? = switch frame.step(since: trace.frame, expected: nil, restless: Self.nearlyNothing) {
            case .moved(let shift): trace.offset + shift
            case .still: trace.offset
            case .lost: nil
            }
            if let found, (highest...lowest).contains(found) { return found }
        }
        return nil
    }

    /// The page is where it is going to stay.
    private func rest() {
        if offset <= restedHighest { (restedHighest, restedTop) = (offset, latest) }
        if offset >= restedLowest { (restedLowest, restedBottom) = (offset, latest) }
    }

    /// Notes what went along with the page and what did not.
    private func learn(from old: ScrollFrame, to new: ScrollFrame, shift: Int) {
        let differs = ScrollFrame.differs, open = openRows
        var went = [Int](repeating: 0, count: blocks), stood = went
        // A browser lets a panel that sticks waver by a pixel while the page moves.
        func stands(_ tone: Int, _ y: Int, _ k: Int) -> Bool {
            (max(0, y - 1)...min(height - 1, y + 1)).contains { abs(tone - Int(old.tones[$0 * blocks + k])) <= differs }
        }
        for y in max(0, -shift)..<min(height, height - shift) {
            let row = new.tones + y * blocks, before = old.tones + y * blocks, source = old.tones + (y + shift) * blocks
            for k in 0..<blocks {
                let tone = Int(row[k])
                if abs(tone - Int(source[k])) > differs {
                    // Only what is written in a panel tells it from the plain ends of the bars.
                    if y > 0, open.contains(y), abs(tone - Int(row[k - blocks])) > differs, stands(tone, y, k) { stood[k] += 1 }
                } else if abs(tone - Int(before[k])) > differs {
                    rowMoves[y] += 1
                    if !stands(tone, y, k) { went[k] += 1 }
                }
            }
        }
        for k in 0..<blocks {
            if went[k] > stood[k] { columnMoves[k] += abs(shift) } else if stood[k] > 0 { columnStays[k] += abs(shift) }
        }
        for y in 0..<height {
            // The page came from there or went there. It is the place further from the edge, for the
            // other one may be under the bar itself.
            let inner = y < height / 2 ? y + abs(shift) : y - abs(shift)
            guard (0..<height).contains(inner) else { continue }
            let row = new.tones + y * blocks, before = old.tones + y * blocks, there = (inner == y + shift ? old : new).tones + inner * blocks
            var stays = 0, first = blocks, last = 0
            for k in 0..<blocks where abs(Int(row[k]) - Int(before[k])) <= Self.same && abs(Int(row[k]) - Int(there[k])) > differs {
                (stays, first, last) = (stays + 1, min(first, k), k)
            }
            // A bar goes most of the way across, where a button or a small panel lies over the page.
            guard (last - first) * 5 > blocks * 2 else { continue }
            rowStays[y] += stays
            var isNew = false
            for k in first...last where abs(Int(row[k]) - Int(before[k])) <= Self.same && abs(Int(row[k]) - Int(there[k])) > differs && !stayed[y * blocks + k] {
                stayed[y * blocks + k] = true
                isNew = true
            }
            guard isNew else { continue }
            var gap = 0, end: Int?
            for k in 0..<blocks where stayed[y * blocks + k] {
                gap = max(gap, k - (end ?? k))
                end = k
            }
            rowGap[y] = gap
        }
    }

    /// The rows between the bars at the top and the bottom.
    private var openRows: Range<Int> {
        func isBar(_ y: Int) -> Bool { rowStays[y] >= 3 && rowStays[y] * 2 > rowMoves[y] && rowGap[y] * 4 <= blocks }
        let above = (0..<height / 2).last(where: isBar).map { $0 + 1 } ?? 0
        let below = (height / 2..<height).first(where: isBar) ?? height
        return above..<below
    }

    /// The pieces across between the panels at the sides, which stay put from one end to the other.
    /// One may go along for a little before it sticks. A bare margin is not a panel: the page may yet
    /// reach into it.
    private var openBlocks: Range<Int> {
        let least = min(height, columnMoves.max() ?? 0) / 4
        func isPanel(_ k: Int) -> Bool { columnStays[k] > columnMoves[k] * 4 }
        guard let from = (0..<edge).first(where: { columnMoves[$0] > least }), let to = (0..<edge).last(where: { columnMoves[$0] > least }) else { return 0..<blocks }
        let left = (0..<from).contains(where: isPanel), right = (to + 1..<max(to + 1, edge)).contains(where: isPanel)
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

    /// Two pieces nearer than this are the same. A soft shadow is another.
    private static let same = 8
    /// For how many moves a place is remembered to have had something in it. It shows itself only
    /// at its edges, and not in every frame.
    private static let memory = 3

    /// Finds what does not go along with the page in `frame`. In `other` the page was `shift` rows
    /// further down.
    private func look(at frame: ScrollFrame, from other: ScrollFrame, shift: Int) {
        let open = openRows, cells = cellRows * blocks
        // For each cell, how many pieces went by themselves, how many of those stayed where they
        // were, and how many went with the page.
        var alone = [Int](repeating: 0, count: cells), stayed = alone, along = alone, arrived = alone
        let wasCovered = coveredUntil.map { $0 >= moves - 1 + Self.memory }
        for y in open {
            let row = frame.tones + y * blocks, before = other.tones + y * blocks, at = y / Self.cell * blocks
            let source = open.contains(y + shift) ? other.tones + (y + shift) * blocks : nil
            for k in 0..<blocks {
                let tone = Int(row[k]), stays = abs(tone - Int(before[k])) <= Self.same
                if let source {
                    // A picture may be drawn between two rows, and then it is a little of both.
                    let here = Int(source[k]), above = y + shift > 0 ? Int(source[k - blocks]) : here, below = y + shift + 1 < height ? Int(source[k + blocks]) : here
                    if tone < min(here, above, below) - Self.same || tone > max(here, above, below) + Self.same {
                        // Out from under such a thing comes the page.
                        if !stays, wasCovered[(y + shift) / Self.cell * blocks + k], !wasCovered[at + k] { continue }
                        alone[at + k] += 1
                        if stays { stayed[at + k] += 1 }
                    } else if !stays { along[at + k] += 1 }
                } else if y > 0, stays, abs(tone - Int(row[k - blocks])) > ScrollFrame.differs {
                    // It has only just come in, but the page would hardly bring the same edge twice.
                    arrived[at + k] += 1
                }
            }
        }
        for at in 0..<cells where arrived[at] > 0 { alone[at] += arrived[at]; stayed[at] += arrived[at] }
        var isThing = alone.map { $0 > 0 }
        // A plain stretch between two edges is part of the thing, unless the page is seen to pass.
        // The shadow of a bar is no such edge. A scroll bar is one piece whatever passes under it.
        let inside = inside(open), from = inside.lowerBound / Self.cell, to = max(from, (inside.upperBound + Self.cell - 1) / Self.cell)
        func fill(_ count: Int, through: Bool = false, apart: Range<Int>? = nil, _ cell: (Int) -> Int) {
            var last: Int?
            for i in 0..<count {
                if i == apart?.lowerBound || i == apart?.upperBound { last = nil }
                let at = cell(i)
                if alone[at] > 0 {
                    if let last { for inside in last + 1..<max(last + 1, i) { isThing[cell(inside)] = true } }
                    last = i
                } else if along[at] > 0, !through { last = nil }
            }
        }
        for k in 0..<edge { fill(to - from) { (from + $0) * blocks + k } }
        for k in edge..<blocks { fill(cellRows, through: true) { $0 * blocks + k } }
        // The page between two panels is not part of them, though they may have come to stick only now.
        let ways = (0..<edge).map { k in stride(from: k, to: cells, by: blocks).reduce(into: (along: 0, stayed: 0)) { $0.along += along[$1]; $0.stayed += stayed[$1] } }
        let moving = ways.indices.filter { ways[$0].along > ways[$0].stayed }
        let page = (moving.first ?? 0)..<(moving.last ?? blocks - 1) + 1
        for row in 0..<cellRows { fill(blocks, apart: page) { row * blocks + $0 } }

        reach = Array(repeating: Self.middle, count: cells)
        var seen = isThing.map { !$0 }
        for start in 0..<cells where !seen[start] {
            var found: [Int] = [], next = [start], all = 0, still = 0, known = 0, new = 0
            var top = cellRows, bottom = 0, left = blocks, right = 0
            seen[start] = true
            while let at = next.popLast() {
                found.append(at)
                (all, still, new) = (all + alone[at], still + stayed[at], new + arrived[at])
                if coveredUntil[at] >= moves - 1 { known += 1 }
                let (row, k) = (at / blocks, at % blocks)
                (top, bottom, left, right) = (min(top, row), max(bottom, row), min(left, k), max(right, k))
                for near in max(0, row - 1)...min(cellRows - 1, row + 1) {
                    for side in max(0, k - 1)...min(blocks - 1, k + 1) where !seen[near * blocks + side] && (near == row || min(k, side) < edge) {
                        seen[near * blocks + side] = true
                        next.append(near * blocks + side)
                    }
                }
            }
            guard all > new || known > 0 else { continue }
            // One that slides away kept its place a moment ago. A scroll bar creeps along.
            let covers = left >= edge || still * 2 > all || known * 3 > found.count
            // Panels, buttons and pictures are boxes, so the rest of the box is the thing too. What
            // is no box, or too big for a picture that plays, is only itself.
            let area = (bottom - top + 1) * (right - left + 1)
            if found.count * 2 > area || !covers && area * 4 < cells {
                found = (max(0, top - 1)...min(cellRows - 1, bottom + 1)).flatMap { row in (max(0, left - 1)...min(blocks - 1, right + 1)).map { row * blocks + $0 } }
            }
            let far = min(top, cellRows - 1 - bottom) * Self.cell
            // Of what runs past the window, only a part is known.
            if !covers, area * 4 < cells, right - left > 1, top > from, bottom < to - 1 { note(rows: top * Self.cell..<min(height, (bottom + 1) * Self.cell), blocks: left..<right + 1, open) }
            for at in found {
                if covers {
                    coveredUntil[at] = moves + Self.memory
                    let row = at / blocks
                    // A scroll bar has no soft edge, and under the shadow of a bar the page is plain to see.
                    reach[at] = UInt16(2 + cellRows - (at % blocks >= edge ? 6 : row < from || row >= to ? -1 : max(0, min(row - top, bottom - row))))
                } else {
                    restlessUntil[at] = moves + Self.memory
                    reach[at] = far >= height / 4 ? Self.middle : UInt16(1 + max(0, far))
                }
            }
        }
    }

    /// The rows of the screen clear of the bars and their shadows.
    private func inside(_ open: Range<Int>) -> Range<Int> {
        let shade = 24 * scale + Self.cell, from = open.lowerBound > 0 ? open.lowerBound + shade : 0
        return from..<max(from, open.upperBound < height ? open.upperBound - shade : height)
    }

    /// Something on the page plays at these rows of the screen. What touches is one thing.
    private func note(rows: Range<Int>, blocks: Range<Int>, _ open: Range<Int>) {
        func both(_ a: Range<Int>, _ b: Range<Int>) -> Range<Int> { min(a.lowerBound, b.lowerBound)..<max(a.upperBound, b.upperBound) }
        var new = Player(rows: rows.lowerBound + offset - Self.cell..<rows.upperBound + offset + Self.cell, blocks: max(0, blocks.lowerBound - 1)..<min(self.blocks, blocks.upperBound + 1), since: moves)
        let room = inside(open), inSight = room.lowerBound + offset..<room.upperBound + offset
        while let i = players.firstIndex(where: { $0.rows.overlaps(new.rows) && $0.blocks.overlaps(new.blocks) }) {
            let old = players[i], rows = both(old.rows, new.rows), blocks = both(old.blocks, new.blocks)
            if old.isWhole, rows.clamped(to: inSight) != rows {
                players[i].beyond = (both(old.beyond?.rows ?? rows, rows), both(old.beyond?.blocks ?? blocks, blocks))
                return
            }
            players.remove(at: i)
            let isSame = rows.count - old.rows.count <= Self.cell * 2
            new = Player(rows: rows, blocks: blocks, isWhole: old.isWhole && old.rows == rows && old.blocks == blocks, since: isSame ? min(old.since, new.since) : moves)
        }
        players.append(new)
    }

    /// Takes what plays on the page from `frame` where all of it is in sight.
    private func keepPlayers(_ frame: ScrollFrame, _ open: Range<Int>) {
        let inside = inside(open)
        for i in players.indices {
            let player = players[i], rows = player.rows.lowerBound - offset..<player.rows.upperBound - offset
            let seen = rows.clamped(to: inside)
            guard !seen.isEmpty else { continue }
            var view = View.clear, covered = 0
            for row in seen.lowerBound / Self.cell...(seen.upperBound - 1) / Self.cell {
                for cell in row * blocks + player.blocks.lowerBound..<row * blocks + player.blocks.upperBound {
                    if coveredUntil[cell] >= moves { covered += 1 } else if restlessUntil[cell] >= moves { view = View.restless }
                }
            }
            // What is mostly under something was that thing itself, as it slid in.
            if covered * Self.cell * 2 > rows.count * player.blocks.count { players[i].isWhole = false }
            guard seen == rows, covered == 0, moves - player.since > Self.memory else { continue }
            players[i].isWhole = true
            players[i].beyond = nil
            for y in rows {
                let (slice, at) = slice(at: y + offset), start = player.blocks.lowerBound * ScrollFrame.block, end = min(width, player.blocks.upperBound * ScrollFrame.block)
                memcpy(slice.pixels + at * width + start, frame.pixels + y * width + start, (end - start) * 4)
                for k in player.blocks { slice.marks[at * blocks + k] = view << 16 | UInt32(Self.middle) }
            }
        }
    }

    /// Keeps each piece of the page that `frame` shows better than it was seen before.
    private func keep(_ frame: ScrollFrame, isFirst: Bool = false) {
        // Bars may be higher than is known yet, so only the middle is taken to be clear of them.
        let open = openRows, clear = inside(open).clamped(to: height / 4..<height - height / 4)
        keepPlayers(frame, open)
        for y in 0..<height {
            let (slice, at) = slice(at: y + offset), marks = slice.marks + at * blocks, cells = y / Self.cell * blocks
            let isOpen = open.contains(y), far = clear.contains(y) ? Self.middle : UInt16(1 + min(y, height - 1 - y))
            let taken = players.compactMap { $0.holds(y + offset) }
            for k in 0..<blocks where marks[k] == 0 || !taken.contains(where: { $0.contains(k) }) {
                let cell = cells + k
                let view = !isOpen || coveredUntil[cell] >= moves ? View.covered : restlessUntil[cell] >= moves ? View.restless : View.clear
                let look = !isOpen ? 1 : isFirst && view == View.restless ? Self.middle : view == View.covered ? (reach[cell] == Self.middle ? UInt16(2 + cellRows) : reach[cell]) : min(far, reach[cell])
                let mark = view << 16 | UInt32(look)
                guard mark >= marks[k] else { continue }
                marks[k] = mark
                let start = k * ScrollFrame.block
                memcpy(slice.pixels + at * width + start, frame.pixels + y * width + start, min(ScrollFrame.block, width - start) * 4)
            }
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
        // The last screenful is as it was seen, with what floats over it.
        let last = finished && offset == to && settled ? part.rows.lowerBound + 24 * scale + grown : rows
        func copy(_ row: UnsafeMutablePointer<UInt32>, _ range: Range<Int>, to line: UnsafeMutablePointer<UInt32>) {
            guard !range.isEmpty else { return }
            if step == 1 { memcpy(line + range.lowerBound, row + range.lowerBound, range.count * 4); return }
            for x in (range.lowerBound + step - 1) / step..<min(columns, (range.upperBound + step - 1) / step) { line[x] = row[x * step] }
        }
        let whole = finished ? shownWhole(from: from) : []
        let asItWas = finished && from == 0 ? changedTop(above: min(part.rows.upperBound, firstEnds)) : 0
        for line in 0..<lines {
            let y = line * step, into = out + line * columns
            if y < asItWas {
                copy(first.pixels + y * width, 0..<width, to: into)
            } else if y < part.rows.lowerBound {
                copy(top.pixels + y * width, 0..<width, to: into)
            } else if y >= part.rows.upperBound + grown {
                copy(bottom.pixels + (y - grown) * width, 0..<width, to: into)
            } else {
                let (slice, at) = slice(at: y + from)
                // Nothing has scrolled yet, so nothing was kept.
                copy(started ? slice.pixels + at * width : top.pixels + y * width, left..<right, to: into)
                if started { cover(slice, at, in: part.blocks, step: step, to: into) }
                if !whole.isEmpty, (0..<min(height, firstEnds)).contains(y + from) {
                    for k in part.blocks where whole.contains((y + from) / Self.cell * blocks + k) {
                        copy(first.pixels + (y + from) * width, k * ScrollFrame.block..<min((k + 1) * ScrollFrame.block, width), to: into)
                    }
                }
                if y >= last {
                    let seen = y - grown, cells = seen / Self.cell * blocks
                    for k in part.blocks where !glow.contains(cells + k) {
                        copy(latest.pixels + seen * width, k * ScrollFrame.block..<min((k + 1) * ScrollFrame.block, width), to: into)
                    }
                }
                // A panel is drawn out at a row where nothing is, and ends as it did.
                func side(_ gap: Int) -> UnsafeMutablePointer<UInt32> {
                    top.pixels + (y <= gap ? y : y > gap + grown ? y - grown : gap) * width
                }
                copy(side(leftGap), 0..<left, to: into)
                copy(side(rightGap), right..<width, to: into)
            }
            // The rows at both ends may be those of a toolbar, which the strip does not reach into.
            let seen = y < height / 2 ? y : y >= rows - height / 2 ? y - grown : nil
            for x in (gutter.columns.lowerBound + step - 1) / step..<columns {
                if let bare = gutter.color(x * step, at: seen) { into[x] = bare }
            }
        }
        return canvas.makeImage()
    }

    /// Whether the page itself was never seen here, for something that stays put lay over it all the
    /// while. Under the shadow of a bar it can be seen.
    private func isHidden(_ slice: Slice, _ i: Int) -> Bool { slice.marks[i] < 3 + cellRows }

    /// Goes on with the plain ground beside a stretch of the page that was never seen.
    private func cover(_ slice: Slice, _ at: Int, in range: Range<Int>, step: Int, to line: UnsafeMutablePointer<UInt32>) {
        let row = slice.pixels + at * width, i = at * blocks
        func ground(_ k: Int, _ x: Int) -> UInt32? {
            guard range.contains(k) else { return nil }
            let start = k * ScrollFrame.block, color = row[x]
            func far(_ a: UInt32, _ b: UInt32) -> Bool { stride(from: 0, to: 24, by: 8).contains { abs(Int(a >> $0 & 255) - Int(b >> $0 & 255)) > 6 } }
            return (start..<min(start + ScrollFrame.block, width)).contains { far(row[$0], color) } ? nil : color
        }
        var k = range.lowerBound
        while k < range.upperBound {
            guard isHidden(slice, i + k) else { k += 1; continue }
            let from = k
            while k < range.upperBound, isHidden(slice, i + k) { k += 1 }
            let start = from * ScrollFrame.block, end = min(k * ScrollFrame.block, width)
            let left = ground(from - 1, start - 1), right = k < range.upperBound ? ground(k, end) : nil
            guard let first = left ?? right, let last = right ?? left else { continue }
            for x in (start + step - 1) / step..<max((start + step - 1) / step, end / step) {
                let share = Double(x * step - start) / Double(end - start)
                line[x] = [0, 8, 16].reduce(0xFF00_0000) { color, bits in
                    let (a, b) = (Double(first >> bits & 255), Double(last >> bits & 255))
                    return color | UInt32((a + (b - a) * share).rounded()) << bits
                }
            }
        }
    }

    /// How far down the first screenful is shown just as it was: past the last row that came out
    /// another from side to side, as where a menu slid away under a logo that got smaller. What was
    /// kept there is a little of each. A picture that had yet to load is no such row.
    private func changedTop(above end: Int) -> Int {
        let differs = ScrollFrame.differs, block = ScrollFrame.block
        var last = 0
        for row in 1..<max(1, min(end, height / 2) / Self.cell) {
            var same = 0, other = 0, from = blocks, to = 0
            for k in 0..<edge {
                var was = 0, now = 0, apart = 0, above = 0
                for y in row * Self.cell..<(row + 1) * Self.cell {
                    let (slice, at) = slice(at: y), pixels = slice.pixels + at * width + k * block
                    var tone = 0
                    for x in stride(from: 0, to: block, by: 2) {
                        let pixel = pixels[x]
                        tone += Int(pixel & 0xFF) + Int((pixel >> 7) & 0x1FE) + Int((pixel >> 16) & 0xFF)
                    }
                    let seen = Int(first.tones[y * blocks + k])
                    was += abs(seen - Int(first.tones[(y - 1) * blocks + k]))
                    if y > row * Self.cell { now += abs(tone - above) }
                    apart = max(apart, abs(tone - seen))
                    above = tone
                }
                guard was > differs, was * 2 > now else { continue }
                if apart > differs { (other, from, to) = (other + 1, min(from, k), k) } else { same += 1 }
            }
            if other > same, (to - from) * 5 > blocks * 2 { last = (row + 1) * Self.cell }
        }
        return last
    }

    /// Cells of what lay over the first screenful and hid some of the page for good. Such a thing
    /// is shown as it was, for half of it would be neither one nor the other.
    private func shownWhole(from: Int) -> Set<Int> {
        var whole = Set<Int>(), seen = Set<Int>()
        for start in firstCovered where !seen.contains(start) {
            var cells: [Int] = [], open = [start], hidden = 0
            seen.insert(start)
            while let cell = open.popLast() {
                cells.append(cell)
                let (row, k) = (cell / blocks, cell % blocks), (slice, at) = slice(at: min(row * Self.cell + Self.cell / 2, height - 1))
                if isHidden(slice, at * blocks + k) { hidden += 1 }
                for near in max(0, row - 1)...min(cellRows - 1, row + 1) {
                    for side in max(0, k - 1)...min(blocks - 1, k + 1) where firstCovered.contains(near * blocks + side) && seen.insert(near * blocks + side).inserted {
                        open.append(near * blocks + side)
                    }
                }
            }
            if hidden * 10 > cells.count { whole.formUnion(cells) }
        }
        return whole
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
