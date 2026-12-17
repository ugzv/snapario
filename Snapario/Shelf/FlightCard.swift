import AppKit
import QuartzCore
import SnaparioCore

/// How a selection was let go, for the card that lifts off it. Counted from the top left of
/// what was taken.
struct Release {
    /// Where the hand was.
    var hand: CGPoint
    /// What was found in it: lines of writing, buttons, pictures.
    var things: [CGRect] = []
    var corner: CGFloat = 0
    /// The lines of writing alone, in reading order.
    var lines: [CGRect] = []
    /// How much of it its largest photo takes, from 0 to 1.
    var photo: CGFloat = 0
}

/// A captured picture as a card of Core Animation layers: it comes off the page showing what
/// was found in it, flies into its cell and is set down there. Core Animation moves it outside
/// the app, so it stays smooth while the capture is being saved and the shelf laid out. Rects
/// count from the bottom left of the layer it flies over.
final class FlightCard {
    static let liftTime = 0.28
    /// For the light to run over the picture. The shelf takes about as long to come up.
    static let shineTime = 0.44
    static let setDownTime = 0.2
    /// For the card to give way to the real cell, and the ripple round it to run out.
    static let leaveTime = 0.24

    /// The longer side of a big capture once it is off the page.
    private static let heldSide: CGFloat = 560
    /// The corner of a cell on the shelf.
    private static let cellCorner: CGFloat = 7

    /// How the card looks at one moment of the flight.
    private struct Look {
        var frame: CGRect
        /// Where the picture is drawn, from the card's top left.
        var picture: CGRect
        var corner: CGFloat
        var edge: CGFloat
        var edgeColor: CGColor
        var shadeColor = CGColor.black
        var shade: Float
        var blur: CGFloat
        var drop: CGFloat
    }

    private let stage: CALayer
    /// Casts the shadow, which the layer that clips the picture cannot.
    private let card = CALayer()
    private let face = CALayer()
    private let picture = CALayer()
    /// Light on the picture, and round its edge. Both are laid out at the size it was taken and
    /// scaled with it.
    private let light = CALayer()
    private let rim = CALayer()
    /// The colours round the edge, which stay while the capture is saved and go as it takes off.
    private var aura: CALayer?
    /// The picture's two colours, as light.
    private var colors: [CGColor] = []
    /// What was captured, and the picture's whole rect there.
    private let area: CGRect
    private let whole: CGRect
    private let weight: Flight.Weight
    /// What a beat put on the picture, which rides along and is gone as it lands.
    private var riders: [CALayer] = []
    /// A photo's subject, lifted off it.
    private var sticker: CALayer?
    /// What the cell says for a moment once the card is down.
    private var badge: Badge?
    /// Once it is on its way, a beat that comes late is left out.
    private(set) var flying = false

    enum Badge {
        /// Its text was read.
        case text
        /// This many private details were found in it.
        case privateDetails(Int)
    }

    /// Puts the card exactly over what was captured, looking like the page itself. `whole` is
    /// the picture's rect there, which is larger than `area` when it has wallpaper round it:
    /// that margin comes into view as the card lifts.
    init(_ image: CGImage, area: CGRect, whole: CGRect, on stage: CALayer, corner: CGFloat = 0, weight: Flight.Weight = .normal) {
        self.stage = stage
        self.area = area
        self.whole = whole
        self.weight = weight
        picture.contents = image
        // A big capture shrinks a long way, which without this shimmers.
        picture.minificationFilter = .trilinear
        face.masksToBounds = true
        face.cornerCurve = .continuous
        light.bounds = CGRect(origin: .zero, size: whole.size)
        rim.bounds = light.bounds
        // Core Animation would fade each of these in, and show the page through them.
        quietly {
            face.addSublayer(picture)
            face.addSublayer(light)
            card.addSublayer(face)
            card.addSublayer(rim)
            stage.addSublayer(card)
        }
        let shown = CGRect(x: whole.minX - area.minX, y: area.maxY - whole.maxY, width: whole.width, height: whole.height)
        take(Look(frame: area, picture: shown, corner: corner, edge: 0, edgeColor: .white, shade: 0, blur: 0, drop: 0))
    }

    /// Off the page at once, with a thin white edge and a soft shadow under it, which takes on
    /// `glow`. A small thing pops up a little larger, like a coin flipped; others come off a
    /// little smaller, and a window or the whole screen much smaller, lower and heavier.
    func lift(glow: CGColor = .black) {
        let size = CGSize(width: whole.width * heldScale, height: whole.height * heldScale)
        let heavy = weight == .heavy
        let spring = CASpringAnimation(perceptualDuration: heavy ? Self.liftTime * 1.3 : Self.liftTime, bounce: weight == .light ? 0.45 : heavy ? 0.1 : 0.3)
        spring.duration = spring.settlingDuration
        take(Look(
            frame: CGRect(x: whole.midX - size.width / 2, y: whole.midY - size.height / 2 + (weight == .light ? 4 : 10), width: size.width, height: size.height),
            picture: CGRect(origin: .zero, size: size),
            corner: heldCorner, edge: min(1.5, heldCorner / 6), edgeColor: CGColor(gray: 1, alpha: 0.85), shadeColor: glow,
            shade: heavy ? 0.55 : 0.42, blur: heavy ? 44 : weight == .light ? 12 : 24, drop: heavy ? 22 : weight == .light ? 5 : 10), with: spring)
    }

    private var heldScale: CGFloat { weight == .light ? 1.08 : min(0.9, Self.heldSide / max(whole.width, whole.height)) }
    private var heldCorner: CGFloat { min(12, min(whole.width, whole.height) * heldScale / 6) }

    /// Light runs from the hand to the far corner, and what was found in the picture shows as it
    /// passes. The card comes off the page by the corner the hand was at.
    func shine(from release: Release, colors: [CGColor]) {
        guard let first = colors.first, let second = colors.last else { return }
        let place = self.place
        let (from, to) = corners(from: release)
        let length = max(1, hypot(to.x - from.x, to.y - from.y))
        let way = CGVector(dx: (to.x - from.x) / length, dy: (to.y - from.y) / length)
        // Away from the hand at once, and soft into the far corner.
        let pace = CAMediaTimingFunction(controlPoints: 0.3, 0.1, 0.4, 1)
        func run(_ layer: CALayer, _ key: String, _ values: [Any], at times: [Double]) {
            let motion = CAKeyframeAnimation(keyPath: key)
            motion.values = values
            motion.keyTimes = times.map { NSNumber(value: $0) }
            motion.duration = Self.shineTime
            motion.timingFunction = pace
            layer.add(motion, forKey: key)
        }

        self.colors = colors
        // As wide as it needs to be to read as light and not as a line.
        let width = max(120, length * 0.4)
        let band = CAGradientLayer()
        band.colors = [first.copy(alpha: 0), first.copy(alpha: 0.16), CGColor(gray: 1, alpha: 0.34), second.copy(alpha: 0.16), second.copy(alpha: 0)].compactMap { $0 }
        band.startPoint = CGPoint(x: 0, y: 0.5)
        band.endPoint = CGPoint(x: 1, y: 0.5)
        band.bounds = CGRect(x: 0, y: 0, width: width, height: length * 2)
        band.transform = CATransform3DMakeRotation(atan2(way.dy, way.dx), 0, 0, 1)
        band.position = CGPoint(x: to.x + way.dx * width, y: to.y + way.dy * width)
        run(band, "position", [CGPoint(x: from.x - way.dx * width / 2, y: from.y - way.dy * width / 2),
                               CGPoint(x: to.x + way.dx * width / 2, y: to.y + way.dy * width / 2)], at: [0, 1])
        /// When the light gets this far from the hand, of the whole way across.
        func reaches(_ point: CGPoint) -> Double {
            let along = ((point.x - from.x) * way.dx + (point.y - from.y) * way.dy) / length
            return Self.shineTime * 0.8 * pow(Double(min(1, max(0, along))), 1.3)
        }
        // Sizes that are to look the same however far the card has shrunk.
        let unit = 1 / heldScale
        let edge = place.insetBy(dx: -1, dy: -1), corner = heldCorner / heldScale + 1

        quietly {
            light.addSublayer(band)

            // Each thing found is outlined as the light reaches it, the largest of them only.
            for thing in release.things.sorted(by: { $0.width * $0.height > $1.width * $1.height }).prefix(Self.mostThings) {
                let spot = CALayer()
                spot.frame = CGRect(x: place.minX + thing.minX, y: place.maxY - thing.maxY, width: thing.width, height: thing.height)
                    .insetBy(dx: -3, dy: -2)
                let middle = CGPoint(x: spot.frame.midX, y: spot.frame.midY)
                let tint = reaches(middle) < Self.shineTime * 0.3 ? first : second
                spot.backgroundColor = tint.copy(alpha: 0.13)
                spot.borderColor = CGColor(gray: 1, alpha: 0.9)
                spot.borderWidth = 1.2 * unit
                spot.cornerRadius = min(6, spot.frame.height / 3)
                spot.cornerCurve = .continuous
                spot.shadowColor = tint
                spot.shadowRadius = 4 * unit
                spot.shadowOpacity = 1
                spot.shadowOffset = .zero
                spot.opacity = 0
                light.addSublayer(spot)
                flash(spot, after: reaches(middle), for: 0.3, grow: [1.05, 1, 1])
            }

            if let aura = Self.aura(round: edge, corner: corner, colors: colors, unit: unit, from: from) {
                rim.addSublayer(aura)
                let appear = CABasicAnimation(keyPath: "opacity")
                appear.fromValue = 0
                appear.duration = 0.16
                aura.add(appear, forKey: "appear")
                self.aura = aura
            }

            for (path, color) in zip(Self.ways(round: edge, from: from, corner: corner), [first, second]) {
                // A wide soft trail with a bright one on it, and a white head.
                for (thick, tint, strength, tail) in [(7.0, color, Float(0.35), 0.45), (3, color, 1, 0.4), (2, .white, 1, 0.12)] {
                    let trail = CAShapeLayer()
                    trail.path = path
                    trail.fillColor = nil
                    trail.strokeColor = tint
                    trail.lineWidth = thick
                    trail.lineCap = .round
                    trail.opacity = strength
                    trail.strokeStart = 1
                    rim.addSublayer(trail)
                    run(trail, "strokeEnd", [0, 1, 1], at: [0, 1 - tail * 0.6, 1])
                    run(trail, "strokeStart", [0, 0, 1], at: [0, tail * 0.6, 1])
                }
            }

            // Glints where the light turns the corners and where the two ways round meet.
            let far = CGPoint(x: edge.minX + edge.maxX - from.x, y: edge.minY + edge.maxY - from.y)
            let glints: [(CGPoint, CGFloat, CGColor)] = [
                (CGPoint(x: from.x, y: from.y), 18, first),
                (CGPoint(x: far.x, y: from.y), 13, first),
                (CGPoint(x: from.x, y: far.y), 11, second),
                (CGPoint(x: (from.x + far.x * 2) / 3, y: far.y), 9, second),
                (far, 21, second),
            ]
            for (point, size, color) in glints {
                // A little outside the edge, so it shows against the page and not the picture.
                let out = CGPoint(x: point.x + (point.x < edge.midX ? -5 : 5) * unit, y: point.y + (point.y < edge.midY ? -5 : 5) * unit)
                let glint = Self.glint(size * unit, glow: color)
                glint.position = out
                rim.addSublayer(glint)
                flash(glint, after: reaches(point) + 0.02, for: 0.42, grow: [0.2, 1, 0.2], turn: 0.7)
            }
        }

        peel(from: release)
    }

    /// Where what was captured is on the picture, which counts from its bottom left.
    private var place: CGRect {
        CGRect(x: area.minX - whole.minX, y: area.minY - whole.minY, width: area.width, height: area.height)
    }

    /// The corner of what was captured where the hand let go, and the one across from it.
    private func corners(from release: Release) -> (CGPoint, CGPoint) {
        let place = self.place
        let right = release.hand.x > area.width / 2, low = release.hand.y > area.height / 2
        let from = CGPoint(x: right ? place.maxX : place.minX, y: low ? place.minY : place.maxY)
        return (from, CGPoint(x: place.minX + place.maxX - from.x, y: place.minY + place.maxY - from.y))
    }

    /// A rect counted from the top left of what was captured, on the picture.
    func onPicture(_ rect: CGRect) -> CGRect {
        CGRect(x: place.minX + rect.minX, y: place.maxY - rect.maxY, width: rect.width, height: rect.height)
    }

    /// A rect given as shares of the whole picture from its bottom left, as Vision gives them.
    func onPicture(shares rect: CGRect) -> CGRect {
        CGRect(x: rect.minX * whole.width, y: rect.minY * whole.height, width: rect.width * whole.width, height: rect.height * whole.height)
    }

    /// The corner at the hand comes up first, and the rest follows.
    private func peel(from release: Release) {
        let (from, to) = corners(from: release)
        let length = max(1, hypot(to.x - from.x, to.y - from.y))
        let lean = CGVector(dx: (from.x - to.x) / length, dy: (from.y - to.y) / length)
        var tilted = CATransform3DIdentity
        tilted.m34 = -1 / 900
        tilted = CATransform3DRotate(tilted, weight == .heavy ? 0.1 : 0.2, lean.dy, -lean.dx, 0)
        let peel = CAKeyframeAnimation(keyPath: "transform")
        peel.values = [CATransform3DIdentity, tilted, CATransform3DIdentity]
        peel.keyTimes = [0, 0.3, 1]
        peel.duration = Self.shineTime
        peel.timingFunctions = [CAMediaTimingFunction(name: .easeOut), CAMediaTimingFunction(name: .easeInEaseOut)]
        card.add(peel, forKey: "peel")
    }

    /// Sizes that are to look the same however far the card has shrunk.
    private var unit: CGFloat { 1 / heldScale }

    /// A highlighter runs along each line that was read, in reading order. The marks stay on
    /// in flight and fade as it lands, where the cell says Aa for a moment. `lines` count from
    /// the picture's bottom left.
    func read(_ lines: [CGRect], from release: Release) {
        peel(from: release)
        badge = .text
        let shown = Array(lines.prefix(Self.mostThings))
        // The whole page is read in the time the light takes to cross a picture.
        let step = min(0.06, Self.shineTime * 0.6 / Double(max(1, shown.count)))
        quietly {
            for (index, line) in shown.enumerated() {
                let bar = CALayer()
                bar.anchorPoint = CGPoint(x: 0, y: 0.5)
                bar.frame = line.insetBy(dx: -2 * unit, dy: -max(1, line.height * 0.08))
                bar.backgroundColor = CGColor(srgbRed: 1, green: 0.8, blue: 0.16, alpha: 0.42)
                bar.cornerRadius = min(3 * unit, bar.frame.height / 4)
                bar.cornerCurve = .continuous
                light.addSublayer(bar)
                riders.append(bar)
                let sweep = CABasicAnimation(keyPath: "transform.scale.x")
                sweep.fromValue = 0
                sweep.toValue = 1
                sweep.duration = 0.16
                sweep.beginTime = bar.convertTime(CACurrentMediaTime(), from: nil) + Double(index) * step
                sweep.fillMode = .backwards
                sweep.timingFunction = CAMediaTimingFunction(name: .easeOut)
                bar.add(sweep, forKey: "sweep")
            }
        }
    }

    /// Each private detail is outlined, with a lock beside it, as the light reaches it. They
    /// are found, not hidden: the marks go as it lands, and the cell counts them for a moment.
    /// `details` count from the picture's bottom left.
    func mark(_ details: [CGRect], from release: Release) {
        peel(from: release)
        badge = .privateDetails(details.count)
        let orange = CGColor(srgbRed: 1, green: 0.33, blue: 0.14, alpha: 1)
        let (from, _) = corners(from: release)
        let reach = max(1, hypot(place.width, place.height))
        quietly {
            for detail in details.prefix(Self.mostThings) {
                let spot = CALayer()
                spot.frame = detail.insetBy(dx: -3 * unit, dy: -max(1.5 * unit, detail.height * 0.15))
                spot.backgroundColor = orange.copy(alpha: 0.16)
                spot.borderColor = orange
                spot.borderWidth = 1.5 * unit
                spot.cornerRadius = min(4 * unit, spot.frame.height / 3)
                spot.cornerCurve = .continuous
                let lock = Self.lock(side: min(14 * unit, spot.frame.height * 0.9), color: orange)
                lock.position = CGPoint(x: spot.frame.maxX + lock.bounds.width * 0.7, y: spot.frame.midY)
                light.addSublayer(spot)
                light.addSublayer(lock)
                riders += [spot, lock]
                // Nearer the hand first, as the light would reach it.
                let wait = Self.shineTime * 0.6 * Double(min(1, hypot(spot.frame.midX - from.x, spot.frame.midY - from.y) / reach))
                for (layer, grow) in [(spot, [1.12, 1] as [CGFloat]), (lock, [0.3, 1.25, 1])] {
                    let fade = CABasicAnimation(keyPath: "opacity")
                    fade.fromValue = 0
                    let size = CAKeyframeAnimation(keyPath: "transform.scale")
                    size.values = grow
                    let all = CAAnimationGroup()
                    all.animations = [fade, size]
                    all.duration = 0.2
                    all.beginTime = layer.convertTime(CACurrentMediaTime(), from: nil) + wait
                    all.fillMode = .backwards
                    all.timingFunction = CAMediaTimingFunction(name: .easeOut)
                    layer.add(all, forKey: "appear")
                }
            }
        }
    }

    /// The subject steps off the photo with a white edge as the rest dims, leads the flight a
    /// little, and settles back into it in the cell. `subject` is the picture with all but the
    /// subject clear.
    func lift(subject: CGImage, from release: Release) {
        peel(from: release)
        let veil = CALayer()
        let holder = CALayer(), cut = CALayer()
        quietly {
            veil.frame = light.bounds
            veil.backgroundColor = CGColor(gray: 0.05, alpha: 0.48)
            light.addSublayer(veil)
            riders.append(veil)
            holder.frame = rim.bounds
            holder.shadowColor = .black
            holder.shadowOpacity = 0.4
            holder.shadowRadius = 10 * unit
            holder.shadowOffset = CGSize(width: 0, height: -6 * unit)
            cut.frame = holder.bounds
            cut.contents = subject
            // The shadow follows the subject's own outline: a white edge round it.
            cut.shadowColor = .white
            cut.shadowOpacity = 1
            cut.shadowRadius = 2 * unit
            cut.shadowOffset = .zero
            holder.addSublayer(cut)
            rim.addSublayer(holder)
        }
        let dim = CABasicAnimation(keyPath: "opacity")
        dim.fromValue = 0
        dim.duration = 0.2
        veil.add(dim, forKey: "dim")
        let raised = CATransform3DScale(CATransform3DMakeTranslation(0, 18 * unit, 0), 1.07, 1.07, 1)
        let rise = CASpringAnimation(perceptualDuration: 0.3, bounce: 0.35)
        rise.duration = rise.settlingDuration
        quietly { move(holder, "transform", to: raised, with: rise) }
        sticker = holder
    }

    /// More outlines than this are a flicker, not things.
    private static let mostThings = 24

    /// Shows a layer for a moment, `delay` from now. It is unseen before and after.
    private func flash(_ layer: CALayer, after delay: Double, for time: Double, grow: [CGFloat], turn: CGFloat = 0) {
        let fade = CAKeyframeAnimation(keyPath: "opacity")
        fade.values = [0, 1, 1, 0]
        fade.keyTimes = [0, 0.25, 0.55, 1]
        let size = CAKeyframeAnimation(keyPath: "transform.scale")
        size.values = grow
        let spin = CABasicAnimation(keyPath: "transform.rotation.z")
        spin.fromValue = -turn / 2
        spin.toValue = turn / 2
        let all = CAAnimationGroup()
        all.animations = [fade, size, spin]
        all.duration = time
        all.beginTime = layer.convertTime(CACurrentMediaTime(), from: nil) + delay
        all.fillMode = .backwards
        all.timingFunction = CAMediaTimingFunction(name: .easeOut)
        layer.add(all, forKey: "flash")
    }

    /// A four-pointed glint of white light, edged and haloed in `color` so it shows on a white
    /// page too. It is unseen until flashed.
    private static func glint(_ size: CGFloat, glow color: CGColor) -> CAShapeLayer {
        let glint = CAShapeLayer()
        glint.path = star(size)
        glint.fillColor = .white
        glint.strokeColor = color
        glint.lineWidth = max(0.75, size / 14)
        glint.shadowColor = color
        glint.shadowRadius = size / 3
        glint.shadowOpacity = 1
        glint.shadowOffset = .zero
        glint.opacity = 0
        return glint
    }

    /// Four points with hollow sides, round the origin.
    private static func star(_ size: CGFloat) -> CGPath {
        let r = size / 2, path = CGMutablePath()
        path.move(to: CGPoint(x: 0, y: r))
        for tip in [CGPoint(x: r, y: 0), CGPoint(x: 0, y: -r), CGPoint(x: -r, y: 0), CGPoint(x: 0, y: r)] {
            path.addQuadCurve(to: tip, control: .zero)
        }
        return path
    }

    /// The outline of `box` in colours that keep turning, bright along the line and fading to
    /// both sides. `unit` is a screen point once the card is held, and white starts at `start`.
    private static func aura(round box: CGRect, corner: CGFloat, colors: [CGColor], unit: CGFloat, from start: CGPoint) -> CALayer? {
        let line = 2 * unit, soft = 11 * unit, margin = soft * 2.5
        let frame = box.insetBy(dx: -margin, dy: -margin)
        // Drawn small for a big capture: it only masks colour, and is shown smaller still.
        let detail = min(2, 800 / max(frame.width, frame.height))
        guard let context = CGContext(data: nil, width: Int((frame.width * detail).rounded(.up)), height: Int((frame.height * detail).rounded(.up)),
                                      bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.scaleBy(x: detail, y: detail)
        let r = min(max(corner, 0.1), box.width / 2, box.height / 2)
        context.setStrokeColor(.white)
        context.setLineWidth(line)
        context.setShadow(offset: .zero, blur: soft * detail, color: .white)
        // Twice, for a halo strong enough to carry colour.
        for _ in 0..<2 {
            context.addPath(CGPath(roundedRect: CGRect(x: margin, y: margin, width: box.width, height: box.height), cornerWidth: r, cornerHeight: r, transform: nil))
            context.strokePath()
        }
        guard let glow = context.makeImage() else { return nil }

        let aura = CALayer()
        aura.frame = frame
        let mask = CALayer()
        mask.frame = aura.bounds
        mask.contents = glow
        aura.mask = mask
        // Square and as wide as the diagonal, so it covers the outline whichever way it is turned.
        let turning = CAGradientLayer()
        turning.type = .conic
        turning.startPoint = CGPoint(x: 0.5, y: 0.5)
        turning.endPoint = CGPoint(x: 1, y: 0.5)
        let side = hypot(frame.width, frame.height)
        turning.bounds = CGRect(x: 0, y: 0, width: side, height: side)
        turning.position = CGPoint(x: frame.width / 2, y: frame.height / 2)
        // Each colour twice round, with white between, and the same at both ends of the turn.
        let once = colors.flatMap { [CGColor.white, $0] }
        turning.colors = once + once + [CGColor.white]
        aura.addSublayer(turning)
        // The colours keep going round for as long as the capture takes to save.
        let angle = atan2(start.y - box.midY, start.x - box.midX)
        let turn = CABasicAnimation(keyPath: "transform.rotation.z")
        turn.fromValue = angle
        turn.toValue = angle - 2 * .pi
        turn.duration = 3.2
        turn.repeatCount = .infinity
        turning.add(turn, forKey: "turn")
        return aura
    }

    /// Motes of light in the picture's colours, shed along the way and gone in a moment.
    private func shed(along path: CGPath, like flight: CAAnimation) {
        guard let first = colors.first, let second = colors.last else { return }
        let motes = CAEmitterLayer()
        motes.frame = stage.bounds
        motes.emitterShape = .circle
        motes.emitterSize = CGSize(width: 24, height: 24)
        motes.emitterPosition = path.currentPoint
        motes.birthRate = 0
        motes.emitterCells = [(first, Self.mote, 70.0, 0.2), (second, Self.mote, 70, 0.2), (CGColor.white, Self.spark, 16, 0.42)].map { color, shape, rate, size in
            let cell = CAEmitterCell()
            cell.contents = shape
            cell.color = color
            cell.birthRate = Float(rate)
            cell.lifetime = 0.5
            cell.lifetimeRange = 0.2
            cell.velocity = 16
            cell.velocityRange = 14
            cell.emissionRange = 2 * .pi
            cell.scale = size
            cell.scaleRange = size / 2
            cell.scaleSpeed = -size
            cell.alphaSpeed = -1.9
            cell.spinRange = 2
            return cell
        }
        // Under the card, whatever order the layers are drawn in.
        motes.zPosition = -1
        quietly { stage.insertSublayer(motes, below: card) }
        let along = CAKeyframeAnimation(keyPath: "emitterPosition")
        along.path = path
        let flow = CAKeyframeAnimation(keyPath: "birthRate")
        // Few while it is slow off the mark, or they gather in a clump.
        flow.values = [0, 1, 1, 0]
        flow.keyTimes = [0, 0.35, 0.85, 1]
        for motion in [along, flow] {
            motion.duration = flight.duration
            motion.timingFunction = flight.timingFunction
        }
        motes.add(along, forKey: "along")
        motes.add(flow, forKey: "flow")
    }

    /// A soft round mote and a small four-pointed spark, white, to be tinted.
    private static let mote = drawn(32) { context in
        guard let fade = CGGradient(colorsSpace: nil, colors: [CGColor.white, CGColor(gray: 1, alpha: 0)] as CFArray, locations: [0.25, 1]) else { return }
        context.drawRadialGradient(fade, startCenter: CGPoint(x: 16, y: 16), startRadius: 0, endCenter: CGPoint(x: 16, y: 16), endRadius: 16, options: [])
    }
    private static let spark = drawn(32) { context in
        context.translateBy(x: 16, y: 16)
        context.addPath(star(30))
        context.setFillColor(.white)
        context.fillPath()
    }

    private static func drawn(_ side: Int, _ draw: (CGContext) -> Void) -> CGImage? {
        guard let context = CGContext(data: nil, width: side, height: side, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        draw(context)
        return context.makeImage()
    }

    /// The two ways round a box from one corner to the one across from it.
    private static func ways(round box: CGRect, from corner: CGPoint, corner radius: CGFloat) -> [CGPath] {
        let r = min(max(radius, 0.1), box.width / 2, box.height / 2)
        // Drawn from the origin, first along the bottom and then up, and turned into place.
        func path(_ width: CGFloat, _ height: CGFloat, _ turn: CGAffineTransform) -> CGPath {
            let path = CGMutablePath()
            path.addArc(center: CGPoint(x: r, y: r), radius: r, startAngle: .pi * 1.25, endAngle: .pi * 1.5, clockwise: false, transform: turn)
            path.addArc(center: CGPoint(x: width - r, y: r), radius: r, startAngle: .pi * 1.5, endAngle: .pi * 2, clockwise: false, transform: turn)
            path.addArc(center: CGPoint(x: width - r, y: height - r), radius: r, startAngle: 0, endAngle: .pi * 0.25, clockwise: false, transform: turn)
            return path
        }
        let right = corner.x > box.midX, top = corner.y > box.midY
        let into = CGAffineTransform(a: right ? -1 : 1, b: 0, c: 0, d: top ? -1 : 1, tx: right ? box.maxX : box.minX, ty: top ? box.maxY : box.minY)
        let flipped = CGAffineTransform(a: 0, b: 1, c: 1, d: 0, tx: 0, ty: 0).concatenating(into)
        return [path(box.width, box.height, into), path(box.height, box.width, flipped)]
    }

    /// Over in an arc and down into `cell`, leaning the way it goes, until it looks like the
    /// cell itself. `shown` is where the cell draws the picture, from its top left. The later in
    /// a run, the lower the arc and the less it does. Returns how long that takes.
    func fly(into cell: CGRect, picture shown: CGRect, edgeColor: CGColor, calm: Flight.Calm = .full) -> TimeInterval {
        flying = true
        let start = (card.presentation() ?? card).position
        let end = CGPoint(x: cell.midX, y: cell.midY)
        let distance = hypot(end.x - start.x, end.y - start.y)
        let glide = CABasicAnimation()
        glide.duration = Flight.glide(distance: distance, weight: weight, calm: calm)
        // Slow off the mark, quick across, soft into the box. Straight in when it slides.
        glide.timingFunction = calm == .slide ? CAMediaTimingFunction(controlPoints: 0.3, 0, 0.2, 1)
            : CAMediaTimingFunction(controlPoints: weight == .heavy ? 0.55 : 0.45, 0, 0.2, 1)
        take(Look(
            frame: cell, picture: shown, corner: Self.cellCorner, edge: 0.5, edgeColor: edgeColor,
            shade: 0.14, blur: 1.5, drop: 0.5), with: glide)

        // Replaces the straight line with one that comes down on the cell from above.
        let arc = CGMutablePath()
        arc.move(to: start)
        let rise = Flight.rise(distance: distance, weight: weight, calm: calm)
        arc.addQuadCurve(to: end, control: CGPoint(x: start.x + (end.x - start.x) * 0.75, y: max(start.y, end.y) + rise))
        let along = CAKeyframeAnimation(keyPath: "position")
        along.path = arc
        along.duration = glide.duration
        along.timingFunction = glide.timingFunction
        card.add(along, forKey: "position")
        if let aura {
            let fade = CABasicAnimation()
            fade.duration = 0.24
            quietly { move(aura, "opacity", to: 0, with: fade) }
        }
        // What the beat put on the picture stays for most of the way, and goes as it lands.
        func fadeLate(_ layer: CALayer) {
            let late = CABasicAnimation()
            late.duration = glide.duration * 0.4
            late.beginTime = layer.convertTime(CACurrentMediaTime(), from: nil) + glide.duration * 0.6
            late.fillMode = .backwards
            quietly { move(layer, "opacity", to: 0, with: late) }
        }
        riders.forEach(fadeLate)
        if let sticker {
            // A little ahead of its photo the way it goes, then back into it.
            let ahead = CATransform3DTranslate((sticker.presentation() ?? sticker).transform,
                                               max(-24, min(24, (end.x - start.x) / 30)) * unit, 10 * unit, 0)
            let lead = CAKeyframeAnimation(keyPath: "transform")
            lead.values = [(sticker.presentation() ?? sticker).transform, ahead, CATransform3DIdentity]
            lead.keyTimes = [0, 0.5, 1]
            lead.duration = glide.duration
            lead.timingFunctions = [CAMediaTimingFunction(name: .easeOut), CAMediaTimingFunction(name: .easeIn)]
            quietly { sticker.transform = CATransform3DIdentity }
            sticker.add(lead, forKey: "transform")
            fadeLate(sticker)
        }
        if calm == .full { shed(along: arc, like: along) }
        guard calm != .slide else { return glide.duration }

        let lean = CAKeyframeAnimation(keyPath: "transform.rotation.z")
        let most = weight == .heavy ? 0.04 : 0.09
        lean.values = [0, max(-most, min((start.x - end.x) / 6000, most)), 0]
        lean.keyTimes = [0, 0.4, 1]
        lean.duration = glide.duration
        lean.timingFunctions = [CAMediaTimingFunction(name: .easeInEaseOut), CAMediaTimingFunction(name: .easeInEaseOut)]
        card.add(lean, forKey: "lean")
        return glide.duration
    }

    /// Pressed into its place as it arrives, with a ripple round the cell that shows where it
    /// went. A small thing squashes and springs back, a big one settles without a bounce. One
    /// that slid in late in a run just stops.
    func setDown(ripple color: CGColor, calm: Flight.Calm = .full) {
        guard calm != .slide else { return }
        switch weight {
        case .light:
            let squash = CAKeyframeAnimation(keyPath: "transform")
            squash.values = ([(1, 1), (1.14, 0.84), (0.95, 1.06), (1, 1)] as [(CGFloat, CGFloat)]).map { CATransform3DMakeScale($0.0, $0.1, 1) }
            squash.duration = Self.setDownTime
            card.add(squash, forKey: "press")
        case .normal, .heavy:
            let press = CAKeyframeAnimation(keyPath: "transform.scale")
            press.values = weight == .heavy ? [1, 0.95, 1] : [1, 0.94, 1.02, 1]
            press.duration = Self.setDownTime
            card.add(press, forKey: "press")
        }
        if let badge, calm == .full { show(badge) }

        let ripple = CALayer()
        let spread: CGFloat = weight == .heavy ? 13 : 9
        quietly {
            ripple.frame = card.frame.insetBy(dx: -spread, dy: -spread)
            ripple.cornerRadius = Self.cellCorner + spread
            ripple.cornerCurve = .continuous
            ripple.borderWidth = 2
            ripple.borderColor = color
            ripple.opacity = 0
            stage.insertSublayer(ripple, below: card)
        }
        let grow = CABasicAnimation(keyPath: "bounds")
        grow.fromValue = CGRect(origin: .zero, size: card.bounds.size)
        let round = CABasicAnimation(keyPath: "cornerRadius")
        round.fromValue = Self.cellCorner
        let fade = CABasicAnimation(keyPath: "opacity")
        fade.fromValue = 0.9
        let wave = CAAnimationGroup()
        wave.animations = [grow, round, fade]
        wave.duration = Self.setDownTime + Self.leaveTime
        wave.timingFunction = CAMediaTimingFunction(name: .easeOut)
        ripple.add(wave, forKey: "wave")

        guard calm == .full else { return }
        // Two glints off its corners, to say it is here.
        let place = card.frame
        for (at, size, tint, wait) in [(CGPoint(x: place.maxX + 2, y: place.maxY + 2), 14.0, colors.first, 0.02), (CGPoint(x: place.minX - 2, y: place.minY - 1), 9, colors.last, 0.1)] {
            let glint = Self.glint(size, glow: tint ?? color)
            quietly {
                glint.position = at
                stage.addSublayer(glint)
            }
            flash(glint, after: wait, for: 0.4, grow: [0.2, 1, 0.2], turn: 0.7)
        }
    }

    /// A small dark label on the cell's lower right corner, there for a moment.
    private func show(_ badge: Badge) {
        let pill = CALayer()
        let height: CGFloat = 16
        var parts: [CALayer] = []
        if case .privateDetails = badge { parts.append(Self.lock(side: 9, color: .white)) }
        let words = CATextLayer()
        words.string = switch badge {
        case .text: "Aa"
        case .privateDetails(let count): "\(count)"
        }
        words.font = NSFont.systemFont(ofSize: 10, weight: .bold)
        words.fontSize = 10
        words.foregroundColor = .white
        words.contentsScale = stage.contentsScale > 0 ? stage.contentsScale : 2
        words.alignmentMode = .center
        words.bounds = CGRect(x: 0, y: 0, width: words.preferredFrameSize().width, height: 13)
        parts.append(words)
        let width = parts.reduce(10) { $0 + $1.bounds.width } + CGFloat(parts.count - 1) * 3
        let place = card.frame
        quietly {
            pill.bounds = CGRect(x: 0, y: 0, width: width, height: height)
            pill.position = CGPoint(x: place.maxX - width / 2 - 3, y: place.minY + height / 2 + 3)
            pill.cornerRadius = height / 2
            pill.backgroundColor = CGColor(gray: 0.1, alpha: 0.88)
            pill.borderColor = CGColor(gray: 1, alpha: 0.28)
            pill.borderWidth = 0.5
            var x: CGFloat = 5
            for part in parts {
                part.position = CGPoint(x: x + part.bounds.width / 2, y: height / 2 - (part is CATextLayer ? 1 : 0))
                x += part.bounds.width + 3
                pill.addSublayer(part)
            }
            pill.opacity = 0
            stage.addSublayer(pill)
        }
        flash(pill, after: 0.04, for: Self.setDownTime + Self.leaveTime + 0.05, grow: [0.6, 1.08, 1, 1])
    }

    /// A small padlock, `side` points tall.
    private static func lock(side: CGFloat, color: CGColor) -> CAShapeLayer {
        let lock = CAShapeLayer()
        let path = CGMutablePath()
        let w = side * 0.78, body = side * 0.56
        path.addRoundedRect(in: CGRect(x: 0, y: 0, width: w, height: body), cornerWidth: side * 0.12, cornerHeight: side * 0.12)
        let shackle = CGMutablePath()
        shackle.addArc(center: CGPoint(x: w / 2, y: body + side * 0.04), radius: w * 0.3, startAngle: .pi, endAngle: 0, clockwise: true)
        shackle.move(to: CGPoint(x: w / 2 - w * 0.3, y: body))
        shackle.addLine(to: CGPoint(x: w / 2 - w * 0.3, y: body + side * 0.04))
        shackle.move(to: CGPoint(x: w / 2 + w * 0.3, y: body))
        shackle.addLine(to: CGPoint(x: w / 2 + w * 0.3, y: body + side * 0.04))
        path.addPath(shackle.copy(strokingWithWidth: max(1, side * 0.13), lineCap: .round, lineJoin: .round, miterLimit: 1))
        lock.path = path
        lock.fillColor = color
        lock.bounds = CGRect(x: 0, y: 0, width: w, height: side)
        return lock
    }

    /// Gives way to the real cell, which is drawn by now.
    func leave() {
        let fade = CABasicAnimation()
        fade.duration = 0.12
        quietly { move(card, "opacity", to: 0, with: fade) }
    }

    /// With nowhere to land, it sinks back and is gone.
    func vanish() {
        let fade = CABasicAnimation()
        fade.duration = Self.leaveTime
        fade.timingFunction = CAMediaTimingFunction(name: .easeIn)
        quietly {
            move(card, "opacity", to: 0, with: fade)
            move(card, "transform.scale", to: 0.9, with: fade)
        }
    }

    /// Changes the card to `look`, at once or with a motion.
    private func take(_ look: Look, with motion: CABasicAnimation? = nil) {
        let size = look.frame.size
        let corner = min(max(look.corner, 0.1), size.width / 2, size.height / 2)
        let middle = CGPoint(x: size.width / 2, y: size.height / 2)
        let changes: [(CALayer, String, Any)] = [
            (card, "position", CGPoint(x: look.frame.midX, y: look.frame.midY)),
            (card, "bounds", CGRect(origin: .zero, size: size)),
            (card, "shadowPath", CGPath(roundedRect: CGRect(origin: .zero, size: size), cornerWidth: corner, cornerHeight: corner, transform: nil)),
            (card, "shadowColor", look.shadeColor),
            (card, "shadowOpacity", look.shade),
            (card, "shadowRadius", look.blur),
            (card, "shadowOffset", CGSize(width: 0, height: -look.drop)),
            (face, "position", middle),
            (face, "bounds", CGRect(origin: .zero, size: size)),
            (face, "cornerRadius", corner),
            (face, "borderWidth", look.edge),
            (face, "borderColor", look.edgeColor),
            // Layers count from the bottom, the picture's place from the top.
            (self.picture, "position", CGPoint(x: look.picture.midX, y: size.height - look.picture.midY)),
            (self.picture, "bounds", CGRect(origin: .zero, size: look.picture.size)),
        ] + [light, rim].flatMap { layer -> [(CALayer, String, Any)] in [
            (layer, "position", CGPoint(x: look.picture.midX, y: size.height - look.picture.midY)),
            (layer, "transform.scale", look.picture.width / whole.width),
        ] }
        quietly {
            for (layer, key, value) in changes {
                if let motion { move(layer, key, to: value, with: motion) } else { layer.setValue(value, forKeyPath: key) }
            }
        }
    }

    /// Sets a layer's value and moves it there from what is on screen now.
    private func move(_ layer: CALayer, _ key: String, to value: Any, with motion: CABasicAnimation) {
        guard let animation = motion.copy() as? CABasicAnimation else { return }
        animation.keyPath = key
        animation.fromValue = (layer.presentation() ?? layer).value(forKeyPath: key)
        layer.setValue(value, forKeyPath: key)
        layer.add(animation, forKey: key)
    }

    /// Without Core Animation's own animations, so only the ones asked for run.
    private func quietly(_ change: () -> Void) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        change()
        CATransaction.commit()
    }
}
