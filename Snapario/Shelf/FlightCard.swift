import AppKit
import QuartzCore

/// How a selection was let go, for the card that lifts off it. Counted from the top left of
/// what was taken.
struct Release {
    /// Where the hand was.
    var hand: CGPoint
    /// What was found in it: lines of writing, buttons, pictures.
    var things: [CGRect] = []
    var corner: CGFloat = 0
}

/// A captured picture as a card of Core Animation layers: it comes off the page in a ring of
/// moving colour, flies into its cell leaving motes of light, and is set down there. Core
/// Animation moves it outside the app, so it stays smooth while the capture is being saved and
/// the shelf laid out. Rects count from the bottom left of the layer it flies over.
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

    /// Puts the card exactly over what was captured, looking like the page itself. `whole` is
    /// the picture's rect there, which is larger than `area` when it has wallpaper round it:
    /// that margin comes into view as the card lifts.
    init(_ image: CGImage, area: CGRect, whole: CGRect, on stage: CALayer, corner: CGFloat = 0) {
        self.stage = stage
        self.area = area
        self.whole = whole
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

    /// Off the page at once: a little smaller, much smaller for a big capture, with a thin white
    /// edge and a soft shadow under it, which takes on `glow`.
    func lift(glow: CGColor = .black) {
        let size = CGSize(width: whole.width * heldScale, height: whole.height * heldScale)
        let spring = CASpringAnimation(perceptualDuration: Self.liftTime, bounce: 0.3)
        spring.duration = spring.settlingDuration
        take(Look(
            frame: CGRect(x: whole.midX - size.width / 2, y: whole.midY - size.height / 2 + 10, width: size.width, height: size.height),
            picture: CGRect(origin: .zero, size: size),
            corner: heldCorner, edge: min(1.5, heldCorner / 6), edgeColor: CGColor(gray: 1, alpha: 0.85), shadeColor: glow, shade: 0.42, blur: 24, drop: 10), with: spring)
    }

    private var heldScale: CGFloat { min(0.9, Self.heldSide / max(whole.width, whole.height)) }
    private var heldCorner: CGFloat { min(12, min(whole.width, whole.height) * heldScale / 6) }

    /// Light runs from the hand to the far corner, and what was found in the picture shows as it
    /// passes. The card comes off the page by the corner the hand was at.
    func shine(from release: Release, colors: [CGColor]) {
        guard let first = colors.first, let second = colors.last else { return }
        let place = CGRect(x: area.minX - whole.minX, y: area.minY - whole.minY, width: area.width, height: area.height)
        let right = release.hand.x > area.width / 2, low = release.hand.y > area.height / 2
        let from = CGPoint(x: right ? place.maxX : place.minX, y: low ? place.minY : place.maxY)
        let to = CGPoint(x: place.minX + place.maxX - from.x, y: place.minY + place.maxY - from.y)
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

        // The corner at the hand comes up first, and the rest follows.
        let lean = CGVector(dx: -way.dx, dy: -way.dy)
        var tilted = CATransform3DIdentity
        tilted.m34 = -1 / 900
        tilted = CATransform3DRotate(tilted, 0.2, lean.dy, -lean.dx, 0)
        let peel = CAKeyframeAnimation(keyPath: "transform")
        peel.values = [CATransform3DIdentity, tilted, CATransform3DIdentity]
        peel.keyTimes = [0, 0.3, 1]
        peel.duration = Self.shineTime
        peel.timingFunctions = [CAMediaTimingFunction(name: .easeOut), CAMediaTimingFunction(name: .easeInEaseOut)]
        card.add(peel, forKey: "peel")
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
    /// cell itself. `shown` is where the cell draws the picture, from its top left. Returns how
    /// long that takes.
    func fly(into cell: CGRect, picture shown: CGRect, edgeColor: CGColor) -> TimeInterval {
        let start = (card.presentation() ?? card).position
        let end = CGPoint(x: cell.midX, y: cell.midY)
        let distance = hypot(end.x - start.x, end.y - start.y)
        let glide = CABasicAnimation()
        // Longer the farther it goes, or a flight across a wide screen reads as a jump.
        glide.duration = min(0.42 + distance / 10_000, 0.65)
        // Slow off the mark, quick across, soft into the box.
        glide.timingFunction = CAMediaTimingFunction(controlPoints: 0.45, 0, 0.2, 1)
        take(Look(
            frame: cell, picture: shown, corner: Self.cellCorner, edge: 0.5, edgeColor: edgeColor,
            shade: 0.14, blur: 1.5, drop: 0.5), with: glide)

        // Replaces the straight line with one that comes down on the cell from above.
        let arc = CGMutablePath()
        arc.move(to: start)
        let rise = min(150, distance * 0.3)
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
        shed(along: arc, like: along)

        let lean = CAKeyframeAnimation(keyPath: "transform.rotation.z")
        lean.values = [0, max(-0.09, min((start.x - end.x) / 6000, 0.09)), 0]
        lean.keyTimes = [0, 0.4, 1]
        lean.duration = glide.duration
        lean.timingFunctions = [CAMediaTimingFunction(name: .easeInEaseOut), CAMediaTimingFunction(name: .easeInEaseOut)]
        card.add(lean, forKey: "lean")
        return glide.duration
    }

    /// Pressed into its place as it arrives, with a ripple round the cell that shows where it went.
    func setDown(ripple color: CGColor) {
        let press = CAKeyframeAnimation(keyPath: "transform.scale")
        press.values = [1, 0.94, 1.02, 1]
        press.duration = Self.setDownTime
        card.add(press, forKey: "press")

        let ripple = CALayer()
        let spread: CGFloat = 9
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
