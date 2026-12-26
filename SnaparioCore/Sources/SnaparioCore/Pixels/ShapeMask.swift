import CoreGraphics
import Foundation

/// Which part of a box a thing fills, coarse enough to be kept with the picture.
public struct ShapeMask: Codable, Hashable, Sendable {
    public let width, height: Int
    /// Eight cells a byte, from the top left.
    private var bits: Data

    private static let most = 192

    /// From the alpha of an outline that fills the box. Nil when there is nothing in it.
    public init?(_ outline: CGImage) {
        let scale = min(1, CGFloat(Self.most) / CGFloat(max(outline.width, outline.height)))
        (width, height) = (max(1, Int((CGFloat(outline.width) * scale).rounded())), max(1, Int((CGFloat(outline.height) * scale).rounded())))
        guard let rgba = outline.rgbaBytes(width: width, height: height) else { return nil }
        bits = Data(count: (width * height + 7) / 8)
        var filled = false
        for at in 0..<width * height where rgba[at * 4 + 3] > 90 {
            bits[at / 8] |= 1 << UInt8(at % 8)
            filled = true
        }
        guard filled else { return nil }
    }

    /// Whether the thing is at a point given in shares of the box. What was read from a file may be cut short.
    func contains(_ x: CGFloat, _ y: CGFloat) -> Bool {
        guard x >= 0, y >= 0, x < 1, y < 1 else { return false }
        let at = Int(y * CGFloat(height)) * width + Int(x * CGFloat(width))
        return at / 8 < bits.count && bits[bits.startIndex + at / 8] & 1 << UInt8(at % 8) != 0
    }
}
