import Foundation

/// A colour by how it looks: its lightness, how strong it is and its hue, in turns. Mixing two
/// of these keeps them clean, where mixing plain RGB turns orange into brown and blue into grey.
public struct Tint: Equatable, Sendable {
    public var lightness: Double
    public var chroma: Double
    public var hue: Double

    public init(lightness: Double, chroma: Double, hue: Double) {
        self.lightness = lightness
        self.chroma = chroma
        self.hue = hue
    }

    /// From sRGB, each channel 0 to 1.
    public init(red: Double, green: Double, blue: Double) {
        func linear(_ c: Double) -> Double { c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4) }
        let r = linear(red), g = linear(green), b = linear(blue)
        let l = cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
        let m = cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
        let s = cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
        let a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s
        let c = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s
        self.init(lightness: 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                  chroma: hypot(a, c), hue: atan2(c, a) / (2 * .pi))
    }

    public init(hex: UInt32) {
        self.init(red: Double(hex >> 16 & 255) / 255, green: Double(hex >> 8 & 255) / 255, blue: Double(hex & 255) / 255)
    }

    /// OKLab, the space the mixing is done in.
    var lab: SIMD3<Double> {
        SIMD3(lightness, chroma * cos(2 * .pi * hue), chroma * sin(2 * .pi * hue))
    }

    /// Linear sRGB, which may fall outside 0 to 1.
    static func linear(_ lab: SIMD3<Double>) -> SIMD3<Double> {
        let l = pow(lab.x + 0.3963377774 * lab.y + 0.2158037573 * lab.z, 3)
        let m = pow(lab.x - 0.1055613458 * lab.y - 0.0638541728 * lab.z, 3)
        let s = pow(lab.x - 0.0894841775 * lab.y - 1.2914855480 * lab.z, 3)
        return SIMD3(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
                     -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
                     -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s)
    }

    /// The same lightness and hue, only as strong as a screen can show. Clipping the channels
    /// instead would shift the hue.
    var shown: Tint {
        func fits(_ chroma: Double) -> Bool {
            let c = Self.linear(Tint(lightness: lightness, chroma: chroma, hue: hue).lab)
            return c.min() >= -0.0005 && c.max() <= 1.0005
        }
        if fits(chroma) { return self }
        var low = 0.0, high = chroma
        for _ in 0..<12 {
            let middle = (low + high) / 2
            if fits(middle) { low = middle } else { high = middle }
        }
        return Tint(lightness: lightness, chroma: low, hue: hue)
    }
}

/// Soft colours that run into one another behind a framed picture. The picture covers the
/// middle, so the colours sit round the edges, where they are seen.
public struct Backdrop: Sendable {
    struct Spot: Sendable {
        /// From the top left, each 0 to 1.
        var x, y: Double
        var tint: Tint
    }

    let spots: [Spot]
    /// How far each colour reaches before the next takes over.
    private let reach: Double
    /// Where the bends in the colour fall, so two pictures do not get the same ones.
    private let phase: Double

    /// Colours from one corner to the opposite one.
    public init(ramp: [UInt32]) {
        let last = Double(max(ramp.count - 1, 1))
        spots = ramp.enumerated().map { i, hex in
            Spot(x: Double(i) / last, y: Double(i) / last, tint: Tint(hex: hex))
        }
        reach = 0.7 / last
        phase = Double(ramp.first ?? 0).truncatingRemainder(dividingBy: 6)
    }

    /// Colours that go with a picture: its own hue, the second one in it and the hues between.
    /// `deep` is a stronger, darker set.
    public init(_ palette: AdaptivePalette, deep: Bool = false) {
        func turn(_ hue: Double) -> Double { hue - hue.rounded() }
        let main = palette.tintHue
        let toSecond = turn(palette.secondTintHue - main)
        // Two hues close together look like one flat colour, so they are drawn further apart. How
        // far still depends on the picture, or every one of the same hue would look the same.
        let travel = (toSecond < 0 ? -1 : 1) * (0.17 + 0.66 * abs(toSecond))
        // Light leans to yellow and shade leans away from it, as in daylight. The other way
        // round, the shade of an orange is brown and that of a yellow is mud.
        let yellow = 0.3
        let start = main - travel * 0.15, end = main + travel * 0.85
        let lightFirst = abs(turn(start - yellow)) < abs(turn(end - yellow))
        let light = lightFirst ? start : end, across = lightFirst ? travel : -travel
        // Neutral pages get softer colour than pictures that are full of it.
        let strength = 0.8 + 0.2 * Double(palette.intensity)
        func tint(_ shade: Double, _ lightness: Double, _ chroma: Double) -> Tint {
            Tint(lightness: lightness - (deep ? 0.06 + 0.14 * shade : 0), chroma: chroma * strength, hue: light + across * shade).shown
        }
        // The strongest colour goes to the upper corner nearest the colour in the picture.
        // The lower edge stays light enough for the footer's dark type.
        let left = palette.center.x < 0.5
        func spot(_ x: Double, _ y: Double, _ tint: Tint) -> Spot { Spot(x: left ? x : 1 - x, y: y, tint: tint) }
        spots = [
            spot(0, 0, tint(1, 0.68, 0.19)),
            spot(0.55, 0, tint(0.72, 0.77, 0.16)),
            spot(1, 0.05, tint(0.2, 0.89, 0.10)),
            spot(1, 0.7, tint(0, 0.88, 0.12)),
            spot(0.55, 1, tint(0.4, 0.85, 0.12)),
            spot(0, 0.85, tint(0.8, 0.82, 0.13)),
        ]
        reach = 0.4
        phase = Double(palette.center.x + palette.center.y) * 5 + Double(palette.intensity) * 3 + main * 6
    }

    /// Four bytes a pixel, rows from the top. `flow` bends the colours, from 0 for straight
    /// blends to 1.
    public func pixels(width: Int, height: Int, flow: Double) -> [UInt8] {
        let labs = spots.map(\.tint.lab)
        var bytes = [UInt8](repeating: 255, count: width * height * 4)
        for row in 0..<height {
            let v = (Double(row) + 0.5) / Double(height)
            for column in 0..<width {
                let u = (Double(column) + 0.5) / Double(width)
                let x = u + flow * (0.34 * sin(4.2 * v + phase) + 0.12 * sin(7.5 * v - 3 * u + 2 * phase))
                let y = v + flow * (0.34 * sin(3.8 * u - phase) + 0.12 * cos(6.5 * u + 3 * v + phase))
                var mixed = SIMD3<Double>.zero, total = 0.0
                for (spot, lab) in zip(spots, labs) {
                    let dx = x - spot.x, dy = y - spot.y
                    let weight = exp(-(dx * dx + dy * dy) / (reach * reach))
                    mixed += lab * weight
                    total += weight
                }
                let color = Tint.linear(mixed / total)
                let at = (row * width + column) * 4
                for channel in 0..<3 {
                    let c = min(1, max(0, color[channel]))
                    bytes[at + channel] = UInt8(255 * (c <= 0.0031308 ? 12.92 * c : 1.055 * pow(c, 1 / 2.4) - 0.055) + 0.5)
                }
            }
        }
        return bytes
    }
}
