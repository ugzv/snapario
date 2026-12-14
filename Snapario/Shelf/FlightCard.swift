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

/// A captured picture as a card of Core Animation layers: it comes off the page, flies into its
/// cell and is set down there. Core Animation moves it outside the app, so it stays smooth while
/// the capture is being saved and the shelf laid out. Rects count from the bottom left of the
/// layer it flies over.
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

        // As wide as it needs to be to read as light and not as a line.
        let width = max(140, length * 0.5)
        func band(_ colors: [CGColor?], at places: [NSNumber]? = nil) -> CAGradientLayer {
            let band = CAGradientLayer()
            band.colors = colors.compactMap { $0 }
            band.locations = places
            band.startPoint = CGPoint(x: 0, y: 0.5)
            band.endPoint = CGPoint(x: 1, y: 0.5)
            band.bounds = CGRect(x: 0, y: 0, width: width, height: length * 2)
            band.transform = CATransform3DMakeRotation(atan2(way.dy, way.dx), 0, 0, 1)
            band.position = CGPoint(x: to.x + way.dx * width, y: to.y + way.dy * width)
            run(band, "position", [CGPoint(x: from.x - way.dx * width / 2, y: from.y - way.dy * width / 2),
                                   CGPoint(x: to.x + way.dx * width / 2, y: to.y + way.dy * width / 2)], at: [0, 1])
            return band
        }

        quietly {
            light.addSublayer(band([first.copy(alpha: 0), first.copy(alpha: 0.28), CGColor(gray: 1, alpha: 0.4), second.copy(alpha: 0.28), second.copy(alpha: 0)]))

            // Seen only where the light is, so it reads along the lines.
            let found = CALayer()
            found.frame = light.bounds
            for thing in release.things {
                let spot = CALayer()
                spot.frame = CGRect(x: place.minX + thing.minX, y: place.maxY - thing.maxY, width: thing.width, height: thing.height)
                    .insetBy(dx: -2, dy: -2)
                let along = (spot.frame.midX - from.x) * way.dx + (spot.frame.midY - from.y) * way.dy
                spot.backgroundColor = along < length / 2 ? first : second
                spot.cornerRadius = min(5, spot.frame.height / 3)
                spot.cornerCurve = .continuous
                found.addSublayer(spot)
            }
            found.mask = band([CGColor(gray: 0, alpha: 0), CGColor(gray: 0, alpha: 0.55), CGColor(gray: 0, alpha: 0)], at: [0, 0.6, 0.85])
            light.addSublayer(found)

            for (path, color) in zip(Self.ways(round: place.insetBy(dx: -1, dy: -1), from: from, corner: heldCorner / heldScale + 1), [first, second]) {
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
