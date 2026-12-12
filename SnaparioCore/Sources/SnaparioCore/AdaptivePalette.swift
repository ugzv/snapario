import Foundation

/// A small, premultiplied RGBA sample of the covered picture. The edges
/// matter most for lightness, while a colored accent anywhere can set the hue.
public struct AdaptivePalette: Sendable {
    public enum Pattern: Sendable { case folds, contours }

    public let hue: CGFloat
    public let iconHue: CGFloat?
    public let dark: Bool
    public let pattern: Pattern

    public init(rgba: [UInt8], side: Int, icon: [UInt8] = []) {
        let picture = Self.sample(rgba, side: side)
        dark = picture.dark
        pattern = picture.colorful ? .contours : .folds
        // A mostly neutral page borrows its site's own hue. A colorful
        // picture keeps its complementary surround, even with a site icon.
        iconHue = icon.isEmpty ? nil : Self.sample(icon, side: side).hue
        if !picture.colorful, let brand = iconHue {
            hue = brand
        } else if let accent = picture.hue {
            hue = (accent + 0.5).truncatingRemainder(dividingBy: 1)
        } else {
            hue = dark ? 0.645 : 0.065
        }
    }

    private static func sample(_ rgba: [UInt8], side: Int) -> (hue: CGFloat?, dark: Bool, colorful: Bool) {
        var votes = [CGFloat](repeating: 0, count: 36)
        var brightness: CGFloat = 0
        var weight: CGFloat = 0
        var area: CGFloat = 0
        let band = max(1, side / 8)
        for i in 0..<(rgba.count / 4) where side > 0 {
            let alpha = CGFloat(rgba[4 * i + 3]) / 255
            guard alpha > 0.1 else { continue }
            let r = CGFloat(rgba[4 * i]) / 255
            let g = CGFloat(rgba[4 * i + 1]) / 255
            let b = CGFloat(rgba[4 * i + 2]) / 255
            let x = i % side, y = i / side
            let edge: CGFloat = min(x, y, side - 1 - x, side - 1 - y) < band ? 3 : 1
            brightness += (0.2126 * r + 0.7152 * g + 0.0722 * b) * edge
            weight += alpha * edge
            area += alpha

            let peak = max(r, g, b)
            let chroma = peak - min(r, g, b)
            guard chroma > 0.08 * alpha else { continue }
            let sector: CGFloat
            if peak == r { sector = (g - b) / chroma }
            else if peak == g { sector = 2 + (b - r) / chroma }
            else { sector = 4 + (r - g) / chroma }
            let bin = Int(((sector + 6) * CGFloat(votes.count) / 6).rounded()) % votes.count
            votes[bin] += chroma * chroma / alpha
        }
        let strongest = votes.indices.max { votes[$0] < votes[$1] } ?? 0
        let hue = votes[strongest] > area * 0.004 ? CGFloat(strongest) / CGFloat(votes.count) : nil
        return (hue, weight == 0 || brightness >= weight * 0.52, votes.reduce(0, +) > area * 0.01)
    }
}
