import AppKit
import QuartzCore

/// A captured picture as a card of Core Animation layers: it comes off the page, flies into its
/// cell and is set down there. Core Animation moves it outside the app, so it stays smooth while
/// the capture is being saved and the shelf laid out. Rects count from the bottom left of the
/// layer it flies over.
final class FlightCard {
    static let liftTime = 0.28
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
        var shade: Float
        var blur: CGFloat
        var drop: CGFloat
    }

    private let stage: CALayer
    /// Casts the shadow, which the layer that clips the picture cannot.
    private let card = CALayer()
    private let face = CALayer()
    private let picture = CALayer()
    /// The picture's whole rect where it was taken.
    private let whole: CGRect

    /// Puts the card exactly over what was captured, looking like the page itself. `whole` is
    /// the picture's rect there, which is larger than `area` when it has wallpaper round it:
    /// that margin comes into view as the card lifts.
    init(_ image: CGImage, area: CGRect, whole: CGRect, on stage: CALayer) {
        self.stage = stage
        self.whole = whole
        picture.contents = image
        // A big capture shrinks a long way, which without this shimmers.
        picture.minificationFilter = .trilinear
        face.masksToBounds = true
        face.cornerCurve = .continuous
        face.addSublayer(picture)
        card.addSublayer(face)
        stage.addSublayer(card)
        let shown = CGRect(x: whole.minX - area.minX, y: area.maxY - whole.maxY, width: whole.width, height: whole.height)
        take(Look(frame: area, picture: shown, corner: 0, edge: 0, edgeColor: .white, shade: 0, blur: 0, drop: 0))
    }

    /// Off the page at once: a little smaller, much smaller for a big capture, with a white
    /// edge and a soft shadow under it.
    func lift() {
        let scale = min(0.9, Self.heldSide / max(whole.width, whole.height))
        let size = CGSize(width: whole.width * scale, height: whole.height * scale)
        let spring = CASpringAnimation(perceptualDuration: Self.liftTime, bounce: 0.3)
        spring.duration = spring.settlingDuration
        // Thinner on a small capture, which a wide edge would swallow.
        let short = min(size.width, size.height)
        take(Look(
            frame: CGRect(x: whole.midX - size.width / 2, y: whole.midY - size.height / 2 + 10, width: size.width, height: size.height),
            picture: CGRect(origin: .zero, size: size),
            corner: min(12, short / 6), edge: min(4, short / 30), edgeColor: .white, shade: 0.3, blur: 24, drop: 14), with: spring)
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
        ]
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
