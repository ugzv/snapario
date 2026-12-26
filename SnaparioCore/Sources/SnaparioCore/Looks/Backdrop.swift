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

/// Colours that run into one another behind a framed picture, under sheets that overlap. The
/// picture covers the middle, so what matters is what shows round the edges.
public struct Backdrop: Sendable {
    struct Spot: Sendable {
        /// From the top left, each 0 to 1.
        var x, y: Double
        var tint: Tint
        /// The same colour where a sheet catches the light.
        var lit: Tint
    }

    /// Everything within a wavy ring, lying on the larger ones.
    struct Sheet: Sendable {
        var radius: Double
        var phase: Double
        /// How far it leans toward the accent, from 0 for the back.
        var lean: Double = 0
    }

    /// Red, green, blue and alpha of each pixel, rows from the top, to show only within the outline.
    /// Without one it covers everything. Outlines are from the top left, each 0 to 1. The colours are
    /// finer than a screen's, as they are scaled up a long way, where whole shades would show as blocks.
    public struct Layer: Sendable {
        public let outline: [CGPoint]?
        public let pixels: [UInt16]
    }

    private let spots: [Spot]
    /// Largest first. A named background has none.
    private let sheets: [Sheet]
    /// From the edge of one sheet to the next.
    private let sheetWidth: Double
    /// How much darker a sheet is right beside the next one.
    private let shading: Double
    /// How much the edges of the sheets wave.
    private let swing: Double
    /// The colour the sheets lean toward as they come forward.
    private let front: SIMD3<Double>?
    /// The point the sheets are rings round.
    private let origin: SIMD2<Double>
    /// How far each colour reaches before the next takes over.
    private let reach: Double
    /// Where the bends in the colour fall, so two pictures do not get the same ones.
    private let phase: Double

    /// Colours from one corner to the opposite one.
    public init(ramp: [UInt32]) {
        let last = Double(max(ramp.count - 1, 1))
        spots = ramp.enumerated().map { i, hex in
            Spot(x: Double(i) / last, y: Double(i) / last, tint: Tint(hex: hex), lit: Tint(hex: hex))
        }
        sheets = []
        sheetWidth = 1
        shading = 0
        swing = 0
        front = nil
        origin = .zero
        reach = 0.7 / last
        phase = Double(ramp.first ?? 0).truncatingRemainder(dividingBy: 6)
    }

    /// Colours that go with a picture: its own hue, the second one in it and the hues between.
    /// The more goes on in the picture, the less goes on behind it: closer hues, softer light and
    /// fewer sheets than `room` allows. A dark picture gets deeper colours, so it does not sit on
    /// pale ones, and `deep` makes them deep for any picture.
    public init(_ palette: AdaptivePalette, deep: Bool = false, room: Int = Backdrop.mostSheets) {
        let busy = Double(palette.busyness)
        let depth = deep ? 1 : 0.75 * min(1, max(0, 1 - Double(palette.brightness) / 0.4))
        func turn(_ hue: Double) -> Double { hue - hue.rounded() }
        let main = palette.tintHue
        let toSecond = turn(palette.secondTintHue - main)
        // The picture's own hue holds the middle of the blend. Its neighbours go most of the way
        // to the second hue, and further than that when the two are close: one hue alone looks
        // flat. How far still depends on the picture, or every one of a hue would look the same.
        let span = (0.13 + 0.5 * abs(toSecond)) * (1 - 0.5 * busy)
        let toward = toSecond < 0 ? -1.0 : 1.0
        let start = main - toward * span * 0.35, end = main + toward * span * 0.65
        // Light leans to yellow and shade leans away from it, as in daylight. The other way
        // round, the shade of an orange is brown and that of a yellow is mud.
        let yellow = 0.3
        let lightFirst = abs(turn(start - yellow)) < abs(turn(end - yellow))
        let light = lightFirst ? start : end, across = lightFirst ? end - start : start - end
        // Leather and cream get softer colour than a blue button, and a photo softer than a page.
        let vivid = min(1, Double(palette.vividness) / 0.6)
        let strength = (0.66 + 0.14 * Double(palette.intensity) + 0.2 * vivid) * (1 - 0.28 * busy)
        // The strongest colour goes to the upper corner nearest the colour in the picture.
        // The lower edge stays light enough for the footer's dark type.
        let left = palette.center.x < 0.5
        // The accent takes the lower corner across from the strongest colour.
        let accent = palette.accentTintHue
        func spot(_ x: Double, _ y: Double, _ shade: Double, _ lightness: Double, _ chroma: Double, hue fixed: Double? = nil) -> Spot {
            func tint(_ shade: Double, _ lightness: Double, _ chroma: Double) -> Tint {
                let hue = fixed ?? light + across * shade
                // Yellow is only clean when it is light. Any darker, it is khaki.
                let yellowness = max(0, 1 - abs(turn(hue - yellow)) / 0.14)
                let lift = 0.8 * yellowness * max(0, 0.9 - lightness)
                let drop = depth * (0.08 + 0.17 * shade) * max(0, 1 - 1.15 * y) * (1 - yellowness)
                // Deep, and still a colour once a fold shades it.
                return Tint(lightness: max(deep ? 0.36 : 0.5, lightness + lift - drop), chroma: chroma * strength, hue: hue).shown
            }
            let lightness = lightness + (0.86 - lightness) * 0.65 * busy
            // A fold catches the light in colour: a little lighter and no paler.
            return Spot(x: left ? x : 1 - x, y: y, tint: tint(shade, lightness, chroma),
                        lit: tint(shade - 0.2, min(0.94, lightness + 0.07 - 0.05 * y), chroma * 1.05))
        }
        spots = [
            spot(0, 0, 1, 0.55, 0.23),
            spot(0.55, 0, 0.72, 0.62, 0.21),
            spot(1, 0.05, 0.4, 0.72, 0.18),
            accent.map { spot(1, 0.72, 0.12, 0.78, 0.19, hue: $0) } ?? spot(1, 0.7, 0.12, 0.83, 0.13),
            accent.map { spot(0.62, 1, 0.3, 0.87, 0.12, hue: $0) } ?? spot(0.55, 1, 0.3, 0.88, 0.09),
            spot(0, 0.85, 0.6, 0.84, 0.12),
        ]
        reach = 0.4
        let phase = Double(palette.center.x + palette.center.y) * 5 + Double(palette.intensity) * 3 + main * 6
        self.phase = phase
        // The sheets rise from below the other side and stop short of the strongest corner.
        let aside = 1.02 + 0.13 * sin(phase * 2)
        origin = SIMD2(left ? aside : 1 - aside, 1.2)
        let count = Int((Double(room) * (1 - 0.5 * busy)).rounded())
        // The largest leaves the far corner bare and the smallest is still a hill, not a bump at
        // the lower edge. Fewer are further apart, so they still cross the whole canvas.
        let gap = count > 1 ? 0.58 / Double(count - 1) : 0.5
        let largest = hypot(aside, 1.2) - (count > 1 ? 0.45 : 0.6)
        // Each sheet further forward takes more of the accent, so the second colour shows in
        // the folds and not only in its corner.
        sheets = (0..<count).map { i in
            Sheet(radius: largest - gap * Double(i), phase: phase + 0.7 * Double(i),
                  lean: count > 0 ? 0.5 * Double(i + 1) / Double(count) : 0)
        }
        front = accent == nil ? nil : spots[3].lit.lab
        sheetWidth = min(gap, 0.4)
        shading = 0.2 * (1 - 0.5 * busy)
        // A calm page of straight lines gets bold, sweeping folds; a busy photo gentle ones.
        swing = 0.26 - 0.14 * busy
    }

    public static let mostSheets = 3

    /// How many sheets suit a canvas this many pixels on its shorter side. Round a button they
    /// are only noise in a thin margin, so it gets none, and a small card gets one or two.
    public static func sheetCount(shortSide: CGFloat) -> Int {
        min(mostSheets, max(0, Int(shortSide / 160) - 1))
    }

    /// How far from the origin the edge of a sheet is in this direction.
    private func edge(_ sheet: Sheet, _ angle: Double, _ flow: Double) -> Double {
        sheet.radius + flow * (swing * sin(2 * angle + sheet.phase) + 0.3 * swing * sin(4 * angle - 2 * sheet.phase))
    }

    /// From the back to the front. `flow` bends the colours and the edges, from 0 for straight
    /// blends and plain arcs to 1.
    public func layers(side: Int, flow: Double) -> [Layer] {
        [Layer(outline: nil, pixels: pixels(side, flow, nil))] + sheets.indices.map { index in
            // Close enough together to stay round when a long page stretches them.
            let outline = (0..<1440).map { step in
                let angle = Double(step) / 720 * .pi
                let away = edge(sheets[index], angle, flow)
                return CGPoint(x: origin.x + away * cos(angle), y: origin.y + away * sin(angle))
            }
            return Layer(outline: outline, pixels: pixels(side, flow, index))
        }
    }

    /// One sheet, or what lies under them all.
    private func pixels(_ side: Int, _ flow: Double, _ index: Int?) -> [UInt16] {
        let body = spots.map(\.tint.lab), lit = spots.map(\.lit.lab)
        let sheet = index.map { sheets[$0] }
        let next = index.map { $0 + 1 } ?? 0
        let above = next < sheets.count ? sheets[next] : nil
        let phase = sheet?.phase ?? phase
        var shades = [UInt16](repeating: .max, count: side * side * 4)
        for row in 0..<side {
            let v = (Double(row) + 0.5) / Double(side)
            for column in 0..<side {
                let u = (Double(column) + 0.5) / Double(side)
                let x = u + flow * (0.34 * sin(4.2 * v + phase) + 0.12 * sin(7.5 * v - 3 * u + 2 * phase))
                let y = v + flow * (0.34 * sin(3.8 * u - phase) + 0.12 * cos(6.5 * u + 3 * v + phase))
                let angle = atan2(v - origin.y, u - origin.x), away = hypot(u - origin.x, v - origin.y)
                // Light falls along the sheet's own edge, and the next one shades it. Without any
                // sheets it is even, which keeps a small canvas calm.
                let glow = sheet.map { exp(-2.4 * max(0, edge($0, angle, flow) - away) / sheetWidth) } ?? (sheets.isEmpty ? 0.5 : 0)
                let shade = above.map { sheet -> Double in
                    // Close under the fold and soft further out, as a sheet lying on another.
                    let out = max(0, away - edge(sheet, angle, flow))
                    return 0.6 * exp(-out / 0.03) + 0.4 * exp(-out / 0.13)
                } ?? 0
                var mixed = SIMD3<Double>.zero, total = 0.0, strength = 0.0
                for i in spots.indices {
                    let dx = x - spots[i].x, dy = y - spots[i].y
                    let weight = exp(-(dx * dx + dy * dy) / (reach * reach))
                    let color = body[i] + (lit[i] - body[i]) * glow
                    mixed += color * weight
                    strength += hypot(color.y, color.z) * weight
                    total += weight
                }
                mixed /= total
                // Where far-apart hues meet they cancel out to grey. Turn what they lose into
                // light instead, so blue and yellow meet in a bright seam rather than mud.
                if let front, let lean = sheet?.lean {
                    let reach = lean * (0.35 + 0.65 * glow)
                    strength = strength / total * (1 - reach) + hypot(front.y, front.z) * reach
                    mixed += (front - mixed) * reach
                    total = 1
                }
                let lost = strength / total - hypot(mixed.y, mixed.z)
                mixed.x = min(0.97, mixed.x + 0.9 * lost)
                mixed.x *= 1 - shading * (1 - 0.65 * v) * shade
                let color = Tint.linear(mixed)
                let at = (row * side + column) * 4
                for channel in 0..<3 {
                    let c = min(1, max(0, color[channel]))
                    shades[at + channel] = UInt16(65535 * (c <= 0.0031308 ? 12.92 * c : 1.055 * pow(c, 1 / 2.4) - 0.055) + 0.5)
                }
            }
        }
        return shades
    }
}
