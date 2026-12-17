import Foundation

/// Measured on the covered picture, in premultiplied RGBA.
public struct AdaptivePalette: Sendable {
    public let hue: CGFloat
    public let secondary: CGFloat
    public let intensity: CGFloat
    public let center: CGPoint
    /// How much goes on in the picture, from 0 for a plain page to 1 for a photo or a mix of
    /// strong colours.
    public let busyness: CGFloat
    /// From 0 for black to 1 for white, as at the picture's edges.
    public let brightness: CGFloat
    /// How strong the main colour is where it shows, from 0 for a tint of cream to 1 for a pure
    /// one. Leather and brick are in between, and call for softer colours than a blue button.
    public let vividness: CGFloat
    /// A third colour, clearly apart from the main one: a yellow sun on a blue card, a red pin on
    /// a map, or the site's own colour. Nil when nothing stands out.
    public let accent: CGFloat?

    /// The hues as the eye spaces them, for mixing in a `Backdrop`.
    var tintHue: Double { Self.tintHue(hue) }
    var secondTintHue: Double { Self.tintHue(secondary) }
    var accentTintHue: Double? { accent.map(Self.tintHue) }

    private static func tintHue(_ hue: CGFloat) -> Double {
        func channel(_ offset: Double) -> Double {
            min(1, max(0, abs((Double(hue) * 6 + offset).truncatingRemainder(dividingBy: 6) - 3) - 1))
        }
        return Tint(red: channel(0), green: channel(4), blue: channel(2)).hue
    }

    public init(rgba: [UInt8], side: Int, icon: [UInt8] = []) {
        let picture = Sample(rgba, side: side)
        // The site's colour, when its icon has one. A black or white logo has none.
        let site = icon.isEmpty ? nil : Sample(icon, side: side)
        let brand = site.flatMap { $0.energy > 0.02 ? $0.hue : nil }
        // A page with hardly any colour of its own, such as a document, a form or a terminal,
        // takes the site's colour. Without one, neutral pages range from warm paper to cool
        // graphite as the ink coverage grows.
        let plain = picture.hue == nil || picture.energy < 0.006
        let hue = (plain ? brand : nil) ?? picture.hue ?? (picture.brightness > 0.88 ? CGFloat(0.095) : 0.45)
        self.hue = hue
        let led = plain && brand != nil
        intensity = led ? 0.5 : min(1, sqrt(picture.energy) * 2)
        center = picture.center
        brightness = picture.brightness
        vividness = led ? max(picture.vividness, site?.vividness ?? 0) : picture.vividness
        busyness = min(1, max(0, picture.detail * 30 + picture.energy * (picture.hues - 1) * 3 - 0.6))

        // On mostly neutral screens a smaller accent can be far from the main
        // hue. Keep both, so the colours run from one to the other.
        let sparse = picture.energy < 0.01
        let distances: ClosedRange<CGFloat> = sparse ? 0.1...0.5 : 0.05...0.21
        let neighbor = picture.votes.indices.filter {
            distances.contains(abs(Self.delta(CGFloat($0) / CGFloat(Self.binCount) - hue)))
        }.max { picture.votes[$0] < picture.votes[$1] }
        var drift: CGFloat = hue < 0.32 || hue > 0.8 ? -0.07 : 0.07
        if !led, picture.hue != nil, let neighbor, picture.votes[neighbor] > picture.total * (sparse ? 0.03 : 0.08) {
            drift = Self.delta(CGFloat(neighbor) / CGFloat(Self.binCount) - hue)
        }
        // A site's colour that is close to the picture's leans the second hue its way.
        let shift = brand.map { Self.delta($0 - hue - drift) * 0.25 } ?? 0
        secondary = (hue + drift + shift + 1).truncatingRemainder(dividingBy: 1)

        // The accent is the picture's own when it has one, else the site's, as long as it is
        // clearly apart from the main hue. On a site-led page, the page's own colour is it.
        func apart(_ other: CGFloat?) -> CGFloat? {
            other.flatMap { abs(Self.delta($0 - hue)) >= 0.1 ? $0 : nil }
        }
        accent = led ? apart(picture.hue) ?? apart(picture.accent) : apart(picture.accent) ?? apart(brand)
    }

    private static let binCount = 36

    private static func delta(_ h: CGFloat) -> CGFloat { h - h.rounded() }

    private struct Sample {
        var votes = [CGFloat](repeating: 0, count: AdaptivePalette.binCount)
        var hue: CGFloat?
        var total: CGFloat = 0
        var energy: CGFloat = 0
        var center = CGPoint(x: 0.5, y: 0.5)
        var brightness: CGFloat = 1
        /// How much neighbouring pixels differ, on average.
        var detail: CGFloat = 0
        /// How many hues share the colour in the picture.
        var hues: CGFloat = 1
        /// How strong the main hue is in the pixels that have it.
        var vividness: CGFloat = 0
        /// The strongest other colour, when it takes up enough to count.
        var accent: CGFloat?

        init(_ rgba: [UInt8], side: Int) {
            guard side > 0 else { return }
            var light: CGFloat = 0, weight: CGFloat = 0, area: CGFloat = 0
            var above = [CGFloat?](repeating: nil, count: side), before: CGFloat?
            var steps: CGFloat = 0, pairs: CGFloat = 0
            var moment = CGPoint.zero
            var strengths = votes
            let band = max(1, side / 8)
            for i in 0..<(rgba.count / 4) {
                let alpha = CGFloat(rgba[4 * i + 3]) / 255
                if i % side == 0 { before = nil }
                guard alpha > 0.1 else { before = nil; above[i % side] = nil; continue }
                let r = CGFloat(rgba[4 * i]) / 255
                let g = CGFloat(rgba[4 * i + 1]) / 255
                let b = CGFloat(rgba[4 * i + 2]) / 255
                let x = i % side, y = i / side
                let dx = min(x, side - 1 - x), dy = min(y, side - 1 - y)
                let edge: CGFloat = min(dx, dy) < band ? 3 : 1
                let tone = 0.2126 * r + 0.7152 * g + 0.0722 * b
                // One hard edge, as round a card, counts no more than a soft one.
                for neighbor in [before, above[x]] {
                    if let neighbor { steps += min(0.25, abs(tone - neighbor)); pairs += 1 }
                }
                before = tone
                above[x] = tone
                light += tone * edge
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
                strengths[bin] += vote * chroma / alpha
                moment.x += vote * (CGFloat(x) + 0.5)
                moment.y += vote * (CGFloat(y) + 0.5)
            }
            if weight > 0 { brightness = light / weight }
            if pairs > 0 { detail = steps / pairs }
            total = votes.reduce(0, +)
            guard total > 0 else { return }
            energy = total / area
            hues = exp(votes.reduce(0) { $1 > 0 ? $0 - $1 / total * log($1 / total) : $0 })
            center = CGPoint(x: moment.x / total / CGFloat(side), y: moment.y / total / CGFloat(side))
            let strongest = votes.indices.max { votes[$0] < votes[$1] } ?? 0
            let near = [strongest + votes.count - 1, strongest, strongest + 1].map { $0 % votes.count }
            vividness = near.reduce(0) { $0 + strengths[$1] } / near.reduce(0) { $0 + votes[$1] }
            // Even a light cream panel can carry a consistent tint.
            if energy > 0.001 { hue = CGFloat(strongest) / CGFloat(votes.count) }
            // Neighbouring bins are one colour, so peaks are found on their sums. An accent
            // must be some way round the wheel and more than a speck.
            let n = votes.count
            let summed = votes.indices.map { votes[($0 + n - 1) % n] + votes[$0] + votes[($0 + 1) % n] }
            let other = summed.indices.filter { i in
                let away = abs(i - strongest) % n
                return min(away, n - away) >= 4 && summed[i] >= summed[(i + 1) % n] && summed[i] >= summed[(i + n - 1) % n]
            }.max { summed[$0] < summed[$1] }
            // A pure colour counts in smaller amounts, as a yellow sun does on a blue card.
            if let other {
                let near = [other + n - 1, other, other + 1].map { $0 % n }
                let purity = near.reduce(0) { $0 + strengths[$1] } / summed[other]
                // Bins are ten degrees wide. Weigh the three, or a golden sun reads as lime.
                let lean = (votes[near[2]] - votes[near[0]]) / summed[other]
                if summed[other] > total * (purity > 0.4 ? 0.004 : 0.012) {
                    accent = ((CGFloat(other) + lean) / CGFloat(n) + 1).truncatingRemainder(dividingBy: 1)
                }
            }
        }
    }
}
