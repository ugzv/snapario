import CoreGraphics

/// A part of a picture, in whole points.
struct Region: Hashable {
    var x: Range<Int>
    var y: Range<Int>

    var rect: CGRect { CGRect(x: x.lowerBound, y: y.lowerBound, width: x.count, height: y.count) }
}

/// Counts the marked points in any part of a picture at once.
struct MarkCounts {
    /// How many are marked above and left of each point.
    private var sums: [Int32]
    private let stride: Int

    init(_ marks: [Bool], width: Int, height: Int) {
        stride = width + 1
        sums = [Int32](repeating: 0, count: stride * (height + 1))
        for y in 0..<height {
            var run: Int32 = 0
            for x in 0..<width {
                if marks[y * width + x] { run += 1 }
                sums[(y + 1) * stride + x + 1] = sums[y * stride + x + 1] + run
            }
        }
    }

    func count(_ x: Range<Int>, _ y: Range<Int>) -> Int32 {
        sums[y.upperBound * stride + x.upperBound] - sums[y.lowerBound * stride + x.upperBound]
            - sums[y.upperBound * stride + x.lowerBound] + sums[y.lowerBound * stride + x.lowerBound]
    }
}
