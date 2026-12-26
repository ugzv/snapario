import SnaparioCore
import SwiftUI

/// A thing that is being hidden, as it looked, until it has gone.
struct Vanish: Identifiable {
    let area: HiddenArea
    var id: UUID { area.id }
    /// The thing with a little room round it, as it was shown, and where that is in shares of the picture.
    let old: CGImage
    let part: CGRect
    /// Where the hand was, in shares of the picture. It goes from there.
    let hand: CGPoint
    /// Its shape, for a thing found in a photo, and how round its corners are, as in `HideSpot.Spot`.
    let mask: CGImage?
    let corner: CGFloat?
    /// Shown again instead: what hid it only fades.
    let returns: Bool
    /// Up to two of its own colours.
    let colors: [Color]
    let motes: [Mote]
    let began: Date
    /// When the picture without it was ready.
    var gone: Date?

    /// A speck of the thing, in its own colour.
    struct Mote {
        let start: CGPoint
        let color: Color
        /// Two numbers from 0 to 1 that make it unlike the others.
        let a: Double, b: Double
    }

    /// How much of the picture round it is kept: what is painted runs a little past its edges.
    private static let room = 0.12

    init?(_ area: HiddenArea, in picture: CGImage, at place: CGRect, hand: CGPoint?, thing: HideAim.Thing? = nil, returns: Bool, motes most: Int, now: Date = .now) {
        let whole = CGSize(width: picture.width, height: picture.height), shown = place.scaled(to: whole)
        let box = area.rect.scaled(to: shown.size), more = max(box.width, box.height) * Self.room + 12
        let part = box.insetBy(dx: -more, dy: -more).intersection(CGRect(origin: .zero, size: shown.size)).integral
        guard box.width >= 1, box.height >= 1, let old = picture.cropping(to: part.offsetBy(dx: shown.minX, dy: shown.minY)) else { return nil }
        let near = hand.flatMap { area.rect.insetBy(dx: -area.rect.width / 2, dy: -area.rect.height / 2).contains($0) ? $0 : nil }
        self.area = area
        self.old = old
        self.part = part.shares(of: shown.size)
        self.hand = near.map { CGPoint(x: min(max($0.x, area.rect.minX), area.rect.maxX), y: min(max($0.y, area.rect.minY), area.rect.maxY)) }
            ?? CGPoint(x: area.rect.minX, y: area.rect.midY)
        let same = thing.flatMap { $0.spot.rect.isClose(to: area.rect, within: 0.001) ? $0 : nil }
        (mask, corner) = (same?.mask, same?.spot.corner)
        self.returns = returns
        began = now
        (colors, motes) = returns ? ([], []) : Self.specks(of: old, box: box.offsetBy(dx: -part.minX, dy: -part.minY), area: area.rect, mask: mask, most: most)
    }

    /// Specks of the thing itself, not of the page it is on: a word goes as ink, a button as its colour.
    private static func specks(of old: CGImage, box: CGRect, area: CGRect, mask: CGImage?, most: Int) -> ([Color], [Mote]) {
        let across = 200 / max(box.width, box.height)
        let columns = max(4, Int(box.width * across)), rows = max(4, Int(box.height * across))
        guard let thing = old.cropping(to: box.integral), let bytes = thing.rgbaBytes(width: columns, height: rows, quality: .none) else { return ([Brand.orange, .white], []) }
        func pixel(_ index: Int) -> SIMD3<Double> { SIMD3(Double(bytes[index * 4]), Double(bytes[index * 4 + 1]), Double(bytes[index * 4 + 2])) }
        // The page is what is round it: the edge of a button is still the button.
        guard let seen = old.rgbaBytes(width: 64, height: 64, quality: .none) else { return ([Brand.orange, .white], []) }
        let round = (0..<64 * 64).filter { index in
            !box.contains(CGPoint(x: (Double(index % 64) + 0.5) / 64 * Double(old.width), y: (Double(index / 64) + 0.5) / 64 * Double(old.height)))
        }
        let page = round.isEmpty ? .zero : SIMD3((0..<3).map { channel in Double(round.map { seen[$0 * 4 + channel] }.sorted()[round.count / 2]) })
        let shape = mask?.rgbaBytes(width: columns, height: rows)
        let all = (0..<columns * rows).filter { index in shape.map { $0[index * 4 + 3] > 127 } ?? true }
        guard !all.isEmpty else { return ([Brand.orange, .white], []) }
        let ink = all.filter { let off = pixel($0) - page; return max(off.max(), -off.min()) > 48 }
        var random = SplitMix(state: UInt64(columns * 7919 + rows))
        let motes = (mask == nil && ink.count > 24 ? ink : all).shuffled(using: &random).prefix(most).map { index in
            let c = pixel(index) / 255
            return Mote(start: CGPoint(x: area.minX + (Double(index % columns) + .random(in: 0...1, using: &random)) / Double(columns) * area.width,
                                       y: area.minY + (Double(index / columns) + .random(in: 0...1, using: &random)) / Double(rows) * area.height),
                        color: Color(.sRGB, red: c.x, green: c.y, blue: c.z), a: .random(in: 0...1, using: &random), b: .random(in: 0...1, using: &random))
        }
        // The colour that stands out most in it, made bright, and one beside it. Something grey gets a breath of Snapario's own.
        var tally = [(weight: Double, sum: SIMD3<Double>)](repeating: (0, .zero), count: 18)
        for index in all {
            let c = pixel(index) / 255, strength = c.max() - c.min()
            guard strength > 0.2 else { continue }
            let hue = NSColor(srgbRed: c.x, green: c.y, blue: c.z, alpha: 1).hueComponent, weight = strength * strength
            tally[min(17, Int(hue * 18))].weight += weight
            tally[min(17, Int(hue * 18))].sum += c * weight
        }
        let best = tally.max { $0.weight < $1.weight }!
        guard best.weight > Double(all.count) * 0.004 else { return ([Brand.orange.opacity(0.6), Color(hue: 0.93, saturation: 0.4, brightness: 1).opacity(0.6)], Array(motes)) }
        let c = best.sum / best.weight, own = NSColor(srgbRed: c.x, green: c.y, blue: c.z, alpha: 1), strong = min(0.75, max(0.4, own.saturationComponent))
        return ([Color(hue: own.hueComponent, saturation: strong, brightness: 1),
                 Color(hue: (own.hueComponent + 0.94).truncatingRemainder(dividingBy: 1), saturation: strong * 0.8, brightness: 1)], Array(motes))
    }

    private struct SplitMix: RandomNumberGenerator {
        var state: UInt64
        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }
    }

    // MARK: Drawing

    /// How long the light takes from the hand to the far corner. A big thing takes a little longer.
    private func crossing(_ box: CGRect) -> Double { returns ? 0.2 : 0.4 + min(0.3, hypot(box.width, box.height) / 2600) }
    private static let drift = 0.8
    /// Over 1, it gathers pace as it goes.
    private static let pace = 1.2

    func isOver(at time: Date, in size: CGSize) -> Bool {
        gone.map { time.timeIntervalSince($0) > crossing(area.rect.scaled(to: size)) + (returns ? 0 : Self.drift) } == true
    }

    /// `size` is the picture's on screen.
    func draw(in context: GraphicsContext, size: CGSize, at time: Date) {
        let box = area.rect.scaled(to: size), outer = part.scaled(to: size), hand = CGPoint(x: self.hand.x * size.width, y: self.hand.y * size.height)
        let image = Image(decorative: old, scale: 1), waited = time.timeIntervalSince(began), crossing = crossing(box)
        let since = gone.map { time.timeIntervalSince($0) }
        if returns {
            var faded = context
            faded.opacity = 1 - min(1, max(0, (since ?? 0) / crossing))
            return faded.draw(image, in: outer)
        }
        let far = [CGPoint(x: outer.minX, y: outer.minY), CGPoint(x: outer.maxX, y: outer.minY), CGPoint(x: outer.minX, y: outer.maxY), CGPoint(x: outer.maxX, y: outer.maxY)]
            .map { hypot($0.x - hand.x, $0.y - hand.y) }.max() ?? 1
        let band = min(56, max(12, far * 0.2)), reach = far + band
        let front = since.map { pow(min(1, max(0, $0 / crossing)), Self.pace) * reach }

        // The thing, up to where the light has come.
        if front ?? 0 < reach {
            context.drawLayer { layer in
                if let front {
                    layer.clipToLayer { mask in
                        mask.fill(Path(outer), with: .radialGradient(Gradient(stops: [.init(color: .clear, location: max(0, front - band) / reach), .init(color: .black, location: front / reach)]),
                                                                     center: hand, startRadius: 0, endRadius: reach))
                    }
                }
                layer.draw(image, in: outer)
            }
        }

        // While the picture behind it is being painted, its own colours run round it.
        let wait = min(1, max(0, (waited - 0.05) / 0.2)) * (since.map { max(0, 1 - $0 / 0.18) } ?? 1)
        sheen: if wait > 0 {
            var ring = context
            ring.opacity = wait
            let shape = Path(roundedRect: box.insetBy(dx: -2, dy: -2), cornerRadius: corner.map { $0 * size.width + 2 } ?? min(8, min(box.width, box.height) / 4))
            let turning = GraphicsContext.Shading.conicGradient(Gradient(colors: [colors[0], colors[1], .white, colors[0].opacity(0.15), colors[0]]),
                                                                center: CGPoint(x: box.midX, y: box.midY), angle: .radians(waited * 5))
            ring.drawLayer { glow in
                glow.addFilter(.blur(radius: 5))
                if let mask { HideOutline.rim(mask, wide: 3, with: turning, in: glow, box) } else { glow.stroke(shape, with: turning, lineWidth: 5) }
            }
            if let mask { HideOutline.rim(mask, wide: 1.75, with: turning, in: ring, box) } else { ring.stroke(shape, with: turning, lineWidth: 1.5) }
            // A sheen passes over it now and then.
            let sweep = (waited * 0.9).truncatingRemainder(dividingBy: 1) * 1.6 - 0.3
            let sheen = GraphicsContext.Shading.linearGradient(Gradient(stops: [
                .init(color: .white.opacity(0), location: max(0, min(1, sweep - 0.22))), .init(color: .white.opacity(0.38), location: max(0, min(1, sweep))),
                .init(color: .white.opacity(0), location: max(0, min(1, sweep + 0.22))),
            ]), startPoint: CGPoint(x: box.minX, y: box.minY), endPoint: CGPoint(x: box.maxX, y: box.maxY))
            guard let mask else { ring.fill(shape, with: sheen); break sheen }
            ring.drawLayer { layer in
                layer.draw(Image(decorative: mask, scale: 1), in: box)
                layer.blendMode = .sourceIn
                layer.fill(Path(box), with: sheen)
            }
        }

        // The light itself.
        if let front, front > 0, front < reach {
            context.drawLayer { layer in
                layer.clipToLayer { mask in
                    mask.addFilter(.blur(radius: 6))
                    mask.fill(Path(roundedRect: box.insetBy(dx: -2, dy: -2), cornerRadius: 6), with: .color(.black))
                }
                func at(_ off: CGFloat) -> CGFloat { min(1, max(0, (front + off * band) / reach)) }
                layer.fill(Path(outer), with: .radialGradient(Gradient(stops: [
                    .init(color: colors[0].opacity(0), location: at(-0.9)), .init(color: colors[0].opacity(0.3), location: at(-0.35)),
                    .init(color: .white.opacity(0.9), location: at(-0.06)), .init(color: .white.opacity(0.9), location: at(0.02)),
                    .init(color: colors[1].opacity(0.35), location: at(0.2)), .init(color: colors[1].opacity(0), location: at(0.6)),
                ]), center: hand, startRadius: 0, endRadius: reach))
            }
        }

        // What it was made of comes loose as the light passes, drifts up and is gone.
        guard let since else { return }
        let wide = sqrt(box.width * box.height), grain = min(2, max(0.9, wide / 90)), spread = min(1, max(0.5, wide / 80))
        // A word is not a cloud.
        for mote in motes.prefix(Int(60 + wide * wide / 6)) {
            let start = CGPoint(x: mote.start.x * size.width, y: mote.start.y * size.height)
            let away = hypot(start.x - hand.x, start.y - hand.y)
            let age = since - pow(away / reach, 1 / Self.pace) * crossing, life = Self.drift * (0.45 + 0.55 * mote.a)
            guard age > 0, age < life else { continue }
            let t = age / life, out = 1 - pow(1 - t, 2.2), throwing = (8 + 26 * mote.b) * spread
            let turn = sin(t * 4 + mote.a * 6.3) * 5 * t
            let at = CGPoint(x: start.x + (away > 0 ? (start.x - hand.x) / away : 0) * out * throwing + turn,
                             y: start.y + (away > 0 ? (start.y - hand.y) / away : 0) * out * throwing * 0.6 - pow(t, 1.6) * (14 + 30 * mote.a) * spread)
            let side = grain * (0.6 + 0.8 * mote.b) * pow(1 - t, 0.7)
            var speck = context
            speck.opacity = pow(1 - t, 1.1)
            if mote.b > 0.985 {
                speck.fill(Self.star(at, side * 5), with: .color(colors[0].opacity(0.3)))
                speck.fill(Self.star(at, side * 3.2), with: .color(.white))
            } else {
                speck.fill(Path(ellipseIn: CGRect(x: at.x - side / 2, y: at.y - side / 2, width: side, height: side)), with: .color(mote.color))
            }
        }
    }

    private static func star(_ center: CGPoint, _ side: CGFloat) -> Path {
        Path { path in
            for step in 0..<4 {
                let angle = Double(step) * .pi / 2, next = angle + .pi / 2
                let tip = CGPoint(x: center.x + cos(angle) * side, y: center.y + sin(angle) * side)
                if step == 0 { path.move(to: tip) }
                path.addQuadCurve(to: CGPoint(x: center.x + cos(next) * side, y: center.y + sin(next) * side), control: center)
            }
        }
    }
}

/// Lies over a picture and lets what is hidden in it go: the old look stays until the new picture
/// is ready, and then light runs from the hand and takes the thing with it.
struct VanishLayer: View {
    let hidden: [HiddenArea]
    /// What `picture` is already without.
    let covered: [HiddenArea]
    /// As it is shown now, and where in it the original lies.
    let picture: CGImage?
    var place = CGRect(x: 0, y: 0, width: 1, height: 1)
    let hand: CGPoint?
    /// What was found there, to know its shape.
    let thing: HideAim.Thing?

    @State private var going: [Vanish] = []
    @Environment(\.accessibilityReduceMotion) private var calm
    /// Room for what drifts past the picture's edge.
    private static let around: CGFloat = 60

    var body: some View {
        GeometryReader { room in
            ZStack(alignment: .topLeading) {
                // Without the effect, grey until the picture is ready, so it never looks as if nothing happened.
                ForEach(hidden.filter { area in area.off != true && !covered.contains(area) && !going.contains { $0.area == area } }) { area in
                    let box = area.rect.scaled(to: room.size)
                    RoundedRectangle(cornerRadius: 3)
                        .fill(.gray.opacity(0.55))
                        .frame(width: box.width, height: box.height)
                        .offset(x: box.minX, y: box.minY)
                }
                if !going.isEmpty {
                    TimelineView(.animation) { clock in
                        Canvas { context, _ in
                            context.translateBy(x: Self.around, y: Self.around)
                            for one in going { one.draw(in: context, size: room.size, at: clock.date) }
                        }
                    }
                    .frame(width: room.size.width + 2 * Self.around, height: room.size.height + 2 * Self.around)
                    .offset(x: -Self.around, y: -Self.around)
                }
            }
            .onChange(of: covered) { settle(in: room.size) }
        }
        .allowsHitTesting(false)
        .onChange(of: hidden) { before, now in begin(from: before, to: now) }
    }

    private func begin(from before: [HiddenArea], to now: [HiddenArea]) {
        guard !calm, let picture else { return }
        let was = before.filter { $0.off != true }, will = now.filter { $0.off != true }
        let new = will.filter { !was.contains($0) }, back = was.filter { old in !will.contains { $0.id == old.id } }
        going.removeAll { one in (new + back).contains { $0.id == one.id } }
        // A whole page of details at once is a quiet affair.
        guard new.count <= 12 else { return }
        going += new.compactMap { Vanish($0, in: picture, at: place, hand: hand, thing: thing, returns: false, motes: 900 / new.count) }
        // Taken back before it had gone: there is nothing to fade.
        going += back.filter(covered.contains).compactMap { Vanish($0, in: picture, at: place, hand: nil, returns: true, motes: 0) }
    }

    /// Lets those go that the picture is now without.
    private func settle(in size: CGSize) {
        let ready = going.indices.filter { going[$0].gone == nil && covered.contains(going[$0].area) != going[$0].returns }
        guard !ready.isEmpty else { return }
        for index in ready { going[index].gone = .now }
        if ready.contains(where: { !going[$0].returns }) { Trackpad.vanished() }
        Task {
            while going.contains(where: { $0.gone != nil }) {
                try? await Task.sleep(for: .milliseconds(200))
                going.removeAll { $0.isOver(at: .now, in: size) }
            }
        }
    }
}
