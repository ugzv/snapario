/// The strip at the right edge where a scroll bar that is always there has its own room, with the
/// page ending beside it. The thumb goes up and down in it by itself, so no frame shows all of the
/// strip bare. In a long picture it is, from top to bottom.
struct ScrollGutter {
    /// How wide a window's own edge may be, which runs along its title bar too.
    private static let edge = 2
    /// The columns looked at, and the bare color of each, nil once the page was seen there.
    let columns: Range<Int>
    /// Rows at the top and at the bottom where the strip may be round, with its surroundings to see.
    private let ends: Int
    private(set) var bare: [UInt32?]
    /// Rows of the screen seen bare at some time. A toolbar above the page never is.
    private var wasBare: [Bool]
    /// Where the thumb is in each column.
    private var thumbs: [Range<Int>?]
    /// How often what is in each column went just as far as the page. A thumb may once, when it jumps
    /// up because the page got longer.
    private var along: [Int]
    /// What each column had in it at first besides its color, as long as all of that stays put. A
    /// toolbar does.
    private var fixed: [[Range<Int>]] = []
    private let first: ScrollFrame

    init(_ first: ScrollFrame, scale: Int) {
        columns = max(0, first.width - 20 * scale)..<first.width
        self.first = first
        ends = min(12 * scale, first.height / 4)
        wasBare = Array(repeating: false, count: first.height)
        thumbs = Array(repeating: nil, count: columns.count)
        along = Array(repeating: 0, count: columns.count)
        bare = columns.map { x in
            var counts: [UInt32: Int] = [:]
            for y in stride(from: 0, to: first.height, by: 3) { counts[first.pixels[y * first.width + x], default: 0] += 1 }
            return counts.max { $0.value < $1.value }.flatMap { $0.value * 3 * 5 > first.height * 2 ? $0.key : nil }
        }
        for (i, x) in columns.enumerated() {
            var runs: [Range<Int>] = []
            if let color = bare[i] {
                for y in ends..<first.height - ends where !Self.same(first.pixels[y * first.width + x], color) {
                    if let last = runs.last, last.upperBound == y { runs[runs.count - 1] = last.lowerBound..<y + 1 } else { runs.append(y..<y + 1) }
                }
            }
            fixed.append(runs)
        }
        take(first, shift: 0)
    }

    private static func same(_ a: UInt32, _ b: UInt32) -> Bool {
        a == b || stride(from: 0, to: 24, by: 8).allSatisfy { abs(Int(a >> $0 & 255) - Int(b >> $0 & 255)) <= 2 }
    }

    /// Looks at the next frame, in which the page moved up by `shift`.
    mutating func take(_ frame: ScrollFrame, shift: Int) {
        var seen = [Int](repeating: 0, count: frame.height)
        for (i, x) in columns.enumerated() {
            guard let color = bare[i] else { continue }
            fixed[i].removeAll { $0.contains { !Self.same(frame.pixels[$0 * frame.width + x], first.pixels[$0 * frame.width + x]) } }
            var next = 0
            var from = frame.height, to = 0, count = 0, clear = 0
            for y in ends..<frame.height - ends {
                while next < fixed[i].count, fixed[i][next].upperBound <= y { next += 1 }
                let pixel = frame.pixels[y * frame.width + x]
                if Self.same(pixel, color) {
                    clear += 1
                    seen[y] += 1
                    if seen[y] > Self.edge { wasBare[y] = true }
                } else if next == fixed[i].count || !fixed[i][next].contains(y) {
                    (from, to, count) = (min(from, y), y + 1, count + 1)
                }
            }
            let thumb = count == 0 ? nil : from..<to
            defer { thumbs[i] = thumb }
            // Only one thing may be in it, and not one that goes along with the page.
            var isPage = clear * 10 < frame.height
            if let thumb {
                let split = thumb.contains { Self.same(frame.pixels[$0 * frame.width + x], color) }
                isPage = isPage || split
                if abs(shift) > 2, let before = thumbs[i],
                   thumb.lowerBound > ends && abs(thumb.lowerBound + shift - before.lowerBound) <= 2
                    || thumb.upperBound < frame.height - ends && abs(thumb.upperBound + shift - before.upperBound) <= 2 {
                    along[i] += 1
                    isPage = isPage || along[i] > 1
                }
            }
            if isPage { bare[i] = nil }
        }
    }

    /// The bare color of a column at a row of the screen, nil to leave it as it is.
    func color(_ x: Int, at row: Int?) -> UInt32? {
        guard columns.contains(x), let color = bare[x - columns.lowerBound], row.map({ wasBare[min(max($0, ends), wasBare.count - ends - 1)] }) != false else { return nil }
        return color
    }
}
