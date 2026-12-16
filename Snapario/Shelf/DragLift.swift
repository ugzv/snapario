import AppKit

/// A picture on its way out of the shelf. It starts as its thumbnail, where that sits, and
/// turns into what is being handed over, held under the pointer: the picture on its background,
/// as the other app will get it. Several are held as a stack that shows how many they are.
struct DragLift {
    /// The file handed over, which is how a drag tells its pictures apart.
    let file: URL
    /// Its thumbnail's frame in the row's view when the drag began.
    let start: NSRect
    let thumbnail: NSImage
    /// What goes out, small. Nil when that is the file as it is, which the thumbnail shows.
    let face: NSImage?
    /// Its place in the stack, the top one first, and how many are in it.
    let place: Int
    let count: Int
    /// Where the pointer is on it, each 0 to 1 from the frame's origin.
    let grip: CGPoint
    /// The screen's pixels to a point.
    let scale: CGFloat

    /// For the thumbnail to become the picture in the hand.
    static let time = 0.22
    /// Room round the picture for its shadow and the count.
    static let margin: CGFloat = 16
    /// The longer side of a picture in the hand: large enough to know, small enough to see
    /// where it is going.
    private static let longSide: CGFloat = 200

    init(file: URL, start: NSRect, thumbnail: NSImage, face: CGImage?, place: Int, count: Int, grabbedAt pointer: NSPoint, scale: CGFloat) {
        (self.file, self.start, self.thumbnail, self.place, self.count, self.scale) = (file, start, thumbnail, place, count, scale)
        self.face = face.map { NSImage(cgImage: $0, size: NSSize(width: $0.width, height: $0.height)) }
        // One that was not under the pointer is held by its middle.
        let on = start.contains(pointer) && start.width > 0 && start.height > 0
        grip = on ? CGPoint(x: min(0.85, max(0.15, (pointer.x - start.minX) / start.width)),
                            y: min(0.85, max(0.15, (pointer.y - start.minY) / start.height))) : CGPoint(x: 0.5, y: 0.5)
    }

    /// The size it is held at: its own shape, and no larger than it really is.
    private var held: NSSize {
        let (width, height) = face.map { ($0.size.width, $0.size.height) } ?? (start.width * scale, start.height * scale)
        let long = min(count > 1 ? Self.longSide * 0.85 : Self.longSide, max(width, height) / scale)
        let fit = long / max(width, height, 1)
        return NSSize(width: max(1, width * fit), height: max(1, height * fit))
    }

    private func size(at progress: CGFloat) -> NSSize {
        NSSize(width: start.width + (held.width - start.width) * progress, height: start.height + (held.height - start.height) * progress)
    }

    /// Its frame in the row's view, shadow included, with the pointer now at `pointer`. At 0
    /// it is as far from the pointer as its thumbnail was when grabbed at `grabbed`, and at 1
    /// it is in the hand. `flipped` says the view counts down from its top.
    func frame(at progress: CGFloat, pointer: NSPoint, grabbed: NSPoint, flipped: Bool) -> NSRect {
        let size = size(at: progress)
        // Those under the top one show at its lower right.
        let step = CGFloat(min(place, 3)) * 7
        let from = NSPoint(x: pointer.x + start.minX - grabbed.x, y: pointer.y + start.minY - grabbed.y)
        let to = NSPoint(x: pointer.x - grip.x * held.width + step, y: pointer.y - grip.y * held.height + (flipped ? step : -step))
        return NSRect(x: from.x + (to.x - from.x) * progress, y: from.y + (to.y - from.y) * progress, width: size.width, height: size.height)
            .insetBy(dx: -Self.margin, dy: -Self.margin)
    }

    /// How it looks then, for a frame of that size.
    func image(at progress: CGFloat) -> NSImage {
        let inner = size(at: progress)
        let outer = NSSize(width: inner.width + 2 * Self.margin, height: inner.height + 2 * Self.margin)
        // Flipped, so the top means the same here as on the shelf.
        return NSImage(size: outer, flipped: true) { rect in
            let picture = rect.insetBy(dx: Self.margin, dy: Self.margin)
            let corner = 7 + 2 * progress
            let shape = NSBezierPath(roundedRect: picture, xRadius: corner, yRadius: corner)
            if progress > 0 {
                // In the hand it casts a shadow, which it did not on the shelf. Only outside
                // itself, so a picture that is see-through stays so.
                NSGraphicsContext.saveGraphicsState()
                let outside = NSBezierPath(rect: rect)
                outside.append(shape)
                outside.windingRule = .evenOdd
                outside.addClip()
                let shadow = NSShadow()
                shadow.shadowColor = NSColor.black.withAlphaComponent(0.36 * progress)
                shadow.shadowBlurRadius = 11 * progress
                // Downwards: this drawing counts from the top.
                shadow.shadowOffset = NSSize(width: 0, height: 4 * progress)
                shadow.set()
                NSColor.black.setFill()
                shape.fill()
                NSGraphicsContext.restoreGraphicsState()
            }
            NSGraphicsContext.saveGraphicsState()
            shape.addClip()
            Self.fill(picture, with: thumbnail, strength: face == nil ? 1 : 1 - progress)
            if let face { Self.fill(picture, with: face, strength: progress) }
            NSGraphicsContext.restoreGraphicsState()
            NSColor.black.withAlphaComponent(0.14).setStroke()
            shape.lineWidth = 0.5
            shape.stroke()

            // How many are in the hand, on the top one's corner.
            let shown = min(1, max(0, (progress - 0.4) / 0.6))
            if count > 1, place == 0, shown > 0 {
                let words = NSAttributedString(string: "\(count)", attributes: [
                    .font: NSFont.systemFont(ofSize: 11, weight: .bold), .foregroundColor: NSColor.white.withAlphaComponent(shown),
                ])
                let width = max(20, words.size().width + 11)
                let badge = NSRect(x: picture.maxX - width + 7, y: picture.minY - 7, width: width, height: 20)
                let pill = NSBezierPath(roundedRect: badge, xRadius: 10, yRadius: 10)
                NSColor(Brand.orange).withAlphaComponent(shown).setFill()
                pill.fill()
                NSColor.white.withAlphaComponent(shown).setStroke()
                pill.lineWidth = 1.5
                pill.stroke()
                words.draw(at: NSPoint(x: badge.midX - words.size().width / 2, y: badge.midY - words.size().height / 2))
            }
            return true
        }
    }

    /// Covers `rect` with the picture, cut evenly at the sides that do not fit.
    private static func fill(_ rect: NSRect, with image: NSImage, strength: CGFloat) {
        guard strength > 0, image.size.width > 0, image.size.height > 0 else { return }
        let fit = max(rect.width / image.size.width, rect.height / image.size.height)
        let size = NSSize(width: image.size.width * fit, height: image.size.height * fit)
        image.draw(in: NSRect(x: rect.midX - size.width / 2, y: rect.midY - size.height / 2, width: size.width, height: size.height),
                   from: .zero, operation: .sourceOver, fraction: strength, respectFlipped: true,
                   hints: [.interpolation: NSImageInterpolation.high.rawValue])
    }
}
