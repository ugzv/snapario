import Foundation

/// Measured on the covered picture, in premultiplied RGBA.
public struct AdaptivePalette: Sendable {
    public enum Pattern: Sendable { case mist, halftone, wash }

    public let hue: CGFloat
    public let secondary: CGFloat
    public let intensity: CGFloat
    public let center: CGPoint
    public let dark: Bool
    public let sparse: Bool
    public let pattern: Pattern

    public init(rgba: [UInt8], side: Int, icon: [UInt8] = []) {
        let picture = Sample(rgba, side: side)
        dark = picture.dark
        // Neutral pages range from warm paper to cool graphite as the ink coverage grows.
        let hue = picture.hue ?? (picture.brightness > 0.88 ? CGFloat(0.095) : 0.45)
        self.hue = hue
        intensity = min(1, sqrt(picture.energy) * 2)
        center = picture.center
        if picture.energy > 0.1 {
            pattern = .wash
        } else if picture.energy > 0.01 && picture.concentration > 0.6 {
            pattern = .halftone
        } else {
            pattern = .mist
        }

        // On mostly neutral screens a smaller accent can be far from the main
        // hue. Keep it in the light and shadow stops, with a soft transition.
        sparse = picture.energy < 0.01
        let distances: ClosedRange<CGFloat> = sparse ? 0.1...0.5 : 0.05...0.21
        let neighbor = picture.votes.indices.filter {
            distances.contains(abs(Self.delta(CGFloat($0) / CGFloat(Self.binCount) - hue)))
        }.max { picture.votes[$0] < picture.votes[$1] }
        var drift: CGFloat = hue < 0.32 || hue > 0.8 ? -0.07 : 0.07
        if picture.hue != nil, let neighbor, picture.votes[neighbor] > picture.total * (sparse ? 0.03 : 0.08) {
            drift = Self.delta(CGFloat(neighbor) / CGFloat(Self.binCount) - hue)
        }
        // A site may nudge only the secondary color by at most six degrees.
        let tint = icon.isEmpty ? nil : Sample(icon, side: side).hue
        let shift = tint.map { Self.delta($0 - hue - drift) * 0.033 } ?? 0
        secondary = (hue + drift + shift + 1).truncatingRemainder(dividingBy: 1)
    }

    private static let binCount = 36

    private static func delta(_ h: CGFloat) -> CGFloat { h - h.rounded() }

    private struct Sample {
        var votes = [CGFloat](repeating: 0, count: AdaptivePalette.binCount)
        var hue: CGFloat?
        var total: CGFloat = 0
        var energy: CGFloat = 0
        var concentration: CGFloat = 0
        var center = CGPoint(x: 0.5, y: 0.5)
        var brightness: CGFloat = 1
        var dark: Bool { brightness >= 0.57 }

        init(_ rgba: [UInt8], side: Int) {
            guard side > 0 else { return }
            var light: CGFloat = 0, weight: CGFloat = 0, area: CGFloat = 0
            var moment = CGPoint.zero
            let band = max(1, side / 8)
            for i in 0..<(rgba.count / 4) {
                let alpha = CGFloat(rgba[4 * i + 3]) / 255
                guard alpha > 0.1 else { continue }
                let r = CGFloat(rgba[4 * i]) / 255
                let g = CGFloat(rgba[4 * i + 1]) / 255
                let b = CGFloat(rgba[4 * i + 2]) / 255
                let x = i % side, y = i / side
                let dx = min(x, side - 1 - x), dy = min(y, side - 1 - y)
                let edge: CGFloat = min(dx, dy) < band ? 3 : 1
                light += (0.2126 * r + 0.7152 * g + 0.0722 * b) * edge
                weight += alpha * edge
                // The corners of a rounded card can still contain the surrounding page.
                if max(dx, dy) < side / 16 { continue }
                area += alpha

                let peak = max(r, g, b)
                let chroma = peak - min(r, g, b)
                guard chroma > 0.08 * alpha else { continue }
                let sector: CGFloat
                if peak == r { sector = (g - b) / chroma }
                else if peak == g { sector = 2 + (b - r) / chroma }
                else { sector = 4 + (r - g) / chroma }
                let bin = Int(((sector + 6) * CGFloat(votes.count) / 6).rounded()) % votes.count
                let vote = chroma * chroma / alpha
                votes[bin] += vote
                moment.x += vote * (CGFloat(x) + 0.5)
                moment.y += vote * (CGFloat(y) + 0.5)
            }
            if weight > 0 { brightness = light / weight }
            total = votes.reduce(0, +)
            guard total > 0 else { return }
            energy = total / area
            center = CGPoint(x: moment.x / total / CGFloat(side), y: moment.y / total / CGFloat(side))
            let strongest = votes.indices.max { votes[$0] < votes[$1] } ?? 0
            concentration = votes[strongest] / total
            // Even a light cream panel can carry a consistent tint.
            if energy > 0.001 { hue = CGFloat(strongest) / CGFloat(votes.count) }
        }
    }
}
