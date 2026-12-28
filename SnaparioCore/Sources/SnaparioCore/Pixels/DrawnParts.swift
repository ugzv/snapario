import CoreGraphics

/// Where a window has something to see, from its own picture. An app can keep a clear window over
/// everything, with nothing in it or only a small control.
public struct DrawnParts: Sendable {
    private let width, height: Int
    /// From the top left.
    private let cells: [Bool]
    /// How much of the whole window has something in it, from 0 to 1.
    public let share: CGFloat

    private static let most = 200
    /// Of 255. Below this nobody sees it, though some apps draw as much to be clicked on.
    private static let faint = 10

    public init?(_ picture: CGImage) {
        let scale = min(1, CGFloat(Self.most) / CGFloat(max(picture.width, picture.height)))
        (width, height) = (max(1, Int((CGFloat(picture.width) * scale).rounded())), max(1, Int((CGFloat(picture.height) * scale).rounded())))
        guard let rgba = picture.rgbaBytes(width: width, height: height) else { return nil }
        cells = (0..<width * height).map { rgba[$0 * 4 + 3] > Self.faint }
        share = CGFloat(cells.count { $0 }) / CGFloat(cells.count)
    }

    /// How much of `part`, in shares of the window, has something in it: from 0 to 1. A part
    /// smaller than a cell goes by the cell it is in.
    public func share(of part: CGRect) -> CGFloat {
        func range(_ from: CGFloat, _ to: CGFloat, _ count: Int) -> Range<Int> {
            let first = min(max(Int(from * CGFloat(count)), 0), count - 1)
            return first..<min(max(Int((to * CGFloat(count)).rounded(.up)), first + 1), count)
        }
        let across = range(part.minX, part.maxX, width), down = range(part.minY, part.maxY, height)
        let drawn = down.reduce(0) { sum, y in sum + across.count { cells[y * width + $0] } }
        return CGFloat(drawn) / CGFloat(across.count * down.count)
    }
}
