/// A page that made room, as when an ad opens: what lies below some row went further than what lies
/// above it, or not as far.
struct PageSlip: Equatable {
    /// How far each part moved up, as in `ScrollStep.moved`.
    var above: Int, below: Int
    /// The last row of the new frame that went with the upper part, and the first that went with the lower.
    var lastAbove: Int, firstBelow: Int
    /// The pieces across that slipped, for one column of a page can do so by itself.
    var blocks: Range<Int>
    /// How much room was made.
    var room: Int { above - below }
}

extension ScrollFrame {
    /// Looks for such a row between the bars, which leave `open` free, once most of the frame is
    /// known to have moved by `step`.
    func slip(since earlier: ScrollFrame, step: Int, open: Range<Int>) -> PageSlip? {
        let tones = tones, before = earlier.tones, differs = Self.differs, blocks = blocks
        typealias Piece = (y: Int, k: Int)
        var along: [Piece] = [], stood: [Piece] = [], others: [Piece] = [], least = 0
        /// Sorts the pieces by how they went, and says whether enough went by themselves. A quick look
        /// takes a third of them.
        func sort(quick: Bool) -> Bool {
            along = []; stood = []; others = []
            for y in max(1, open.lowerBound)..<max(1, open.upperBound) where y + step > 0 && y + step < height {
                let row = tones + y * blocks, above = row - blocks, there = before + (y + step) * blocks, same = before + y * blocks
                for k in stride(from: quick ? y % 3 : 0, to: blocks, by: quick ? 3 : 1) {
                    let tone = Int(row[k]), over = Int(above[k])
                    guard abs(tone - over) > differs else { continue }
                    func fits(_ at: UnsafeMutablePointer<UInt16>) -> Bool { abs(tone - Int(at[k])) < differs / 2 && abs(over - Int((at - blocks)[k])) < differs / 2 }
                    if fits(there) { along.append((y, k)) } else if step != 0, fits(same) { stood.append((y, k)) } else { others.append((y, k)) }
                }
            }
            let all = along.count + stood.count + others.count
            least = quick ? max(6, all / 10) : max(40, all / 7)
            return max(others.count, stood.count) >= least
        }
        // Nearly every frame ends here.
        guard sort(quick: true), sort(quick: false) else { return nil }
        var shift = 0, slipped = stood
        if others.count >= least {
            // Where most of the rest went.
            let every = max(1, others.count / 500), probes = stride(from: 0, to: others.count, by: every).map { others[$0] }
            var most = 0
            for further in 1...height / 3 {
                for other in [step + further, step - further] where other != 0 {
                    let count = probes.count { fits(earlier, $0.y, $0.k, other) }
                    if count > most { (most, shift) = (count, other) }
                }
            }
            guard most * 5 > probes.count * 3 else { return nil }
            slipped = others.filter { fits(earlier, $0.y, $0.k, shift) }
        }

        let columns = slipped.map(\.k).sorted(), spare = columns.count / 50
        let across = columns[spare]..<columns[columns.count - 1 - spare] + 1
        let kept = along.filter { !fits(earlier, $0.y, $0.k, shift) }
        // The row that parts them best, whichever is the lower.
        var kinds = [(mine: Int, other: Int)](repeating: (0, 0), count: height + 1)
        for piece in slipped where across.contains(piece.k) { kinds[piece.y].mine += 1 }
        for piece in kept where across.contains(piece.k) { kinds[piece.y].other += 1 }
        let mine = kinds.reduce(0) { $0 + $1.mine }, other = kinds.reduce(0) { $0 + $1.other }
        guard mine >= 30, other >= 30 else { return nil }
        var best = 0, row = 0, isLower = true, mineAbove = 0, otherAbove = 0
        for y in 0...height {
            let lower = otherAbove + mine - mineAbove, upper = mineAbove + other - otherAbove
            if lower > best { (best, row, isLower) = (lower, y, true) }
            if upper > best { (best, row, isLower) = (upper, y, false) }
            (mineAbove, otherAbove) = (mineAbove + kinds[y].mine, otherAbove + kinds[y].other)
        }
        guard best * 20 > (mine + other) * 19 else { return nil }
        let isAll = kept.count { !across.contains($0.k) && ($0.y >= row) == isLower } * 20 < mine
        // Only a lower part can slip by itself in one column. One that stands still is a panel.
        guard isAll || isLower && shift != 0 else { return nil }
        let (above, below) = isLower ? (step, shift) : (shift, step)
        // A bar or a menu that sticks stands still as well, mostly as the page goes up under it.
        guard below != 0 || step == 0, above != 0 || row - open.lowerBound > height / (below < 0 ? 5 : 2) else { return nil }
        let upper = (isLower ? kept : slipped).last { $0.y < row && across.contains($0.k) }, lower = (isLower ? slipped : kept).first { $0.y >= row && across.contains($0.k) }
        guard let upper, let lower else { return nil }
        return PageSlip(above: above, below: below, lastAbove: upper.y, firstBelow: lower.y, blocks: isAll ? 0..<blocks : across)
    }
}
