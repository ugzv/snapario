import CoreGraphics
import Foundation

/// The true outline of a thing that was picked: its edges, its corners and its border. A pick is
/// read from a coarse picture and can be a few pixels off, which shows as soon as a line is drawn
/// round it or it is covered.
public struct ThingShape: Equatable, Sendable {
    /// In pixels from the top left.
    public let rect: CGRect
    /// At the top left, top right, bottom left and bottom right. 0 is square.
    public let radii: [CGFloat]
    /// How wide its border is, and 0 without one.
    public let border: CGFloat
    public var radius: CGFloat { radii.max() ?? 0 }

    /// The box that `rect` was meant for, or nil when there is none that is certain. `within` is
    /// how many pixels a side may be off.
    public static func find(near rect: CGRect, within: CGFloat = 10, in image: CGImage) -> ThingShape? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        // Some page has to be seen round it, but not what is next to it.
        // The sides of a card can have been read only from where its corners end, so a large box is
        // looked for further out when it is not where it was said to be.
        let far: [CGFloat] = min(rect.width, rect.height) >= 120 && within >= 10 ? [20] : []
        for reach in [10, 6, 3] + far {
            let within = reach > 10 ? 18 : within
            let area = rect.insetBy(dx: -reach, dy: -reach).integral.intersection(bounds)
            guard area.width >= 14, area.height >= 14, let crop = image.cropping(to: area), let context = crop.canvas(), let data = context.data else { continue }
            let grid = PixelGrid(width: context.width, height: context.height, pixels: data.assumingMemoryBound(to: SIMD4<UInt8>.self))
            func shape(_ rect: CGRect, _ radii: [CGFloat], _ border: CGFloat) -> ThingShape? {
                let found = rect.offsetBy(dx: area.minX, dy: area.minY)
                guard bounds.insetBy(dx: -1, dy: -1).contains(found) else { return nil }
                return ThingShape(rect: found, radii: radii, border: border)
            }
            if let box = FittedBox.find(in: grid), let found = shape(box.rect, box.radii, box.wide), found.rect.isClose(to: rect, within: min(within, reach + 1)) { return found }
            // Beside a round button there can be more than the page: the edge of the bar it is in.
            if reach < 10, let box = RoundedOutline.find(in: grid), box.miss < 0.06, let found = shape(box.rect, box.radii, 0),
               found.rect.isClose(to: rect, within: min(within, reach + 1)) { return found }
        }
        return nil
    }

    /// As `find`, and also for a button that `rect` stops short of, or runs out of into the next one.
    public static func whole(near rect: CGRect, within: CGFloat = 10, in image: CGImage) -> ThingShape? {
        if let found = find(near: rect, within: within, in: image) { return found }
        guard let whole = OwnColor.fit(rect, in: image) else { return nil }
        return find(near: whole, within: 4, in: image) ?? ThingShape(rect: whole, radii: [0, 0, 0, 0], border: 0)
    }

    /// The boxes with the true edges and corners of the buttons, cards and photos among them. They
    /// are measured in `size`.
    public static func sharpen(_ boxes: [ScreenBox], in image: CGImage, size: CGSize) -> [ScreenBox] {
        let pixels = CGSize(width: image.width, height: image.height), across = pixels.width / max(size.width, 1)
        var sharp = boxes
        sharp.withUnsafeMutableBufferPointer { sharp in
            nonisolated(unsafe) let out = sharp
            DispatchQueue.concurrentPerform(iterations: out.count) { index in
                let box = out[index]
                // An icon is not the ring or the button round it.
                guard box.isWriting != true else { return }
                let read = box.rect.shares(of: size).scaled(to: pixels)
                guard let shape = box.isDetail ? find(near: read, within: 2 * across, in: image) : whole(near: read, in: image) else { return }
                out[index].rect = shape.rect.shares(of: pixels).scaled(to: size)
                out[index].cornerRadius = shape.radius / across
                out[index].isExact = true
            }
        }
        return sharp
    }

    /// Whether the middle of a pixel is so far inside its edge.
    public func contains(_ x: Int, _ y: Int, inset: CGFloat) -> Bool {
        let x = CGFloat(x) + 0.5, y = CGFloat(y) + 0.5
        let right = x > rect.midX, low = y > rect.midY, r = radii[(right ? 1 : 0) + (low ? 2 : 0)]
        let a = right ? rect.maxX - x : x - rect.minX, b = low ? rect.maxY - y : y - rect.minY
        return (a < r && b < r ? r - hypot(r - a, r - b) : min(a, b)) >= inset
    }

    /// Its outline, so far inside the edge.
    public func path(inset: CGFloat = 0) -> CGPath {
        let box = rect.insetBy(dx: inset, dy: inset), path = CGMutablePath()
        let r = radii.map { min(max(0, $0 - inset), min(box.width, box.height) / 2) }
        path.move(to: CGPoint(x: box.midX, y: box.minY))
        path.addArc(tangent1End: CGPoint(x: box.maxX, y: box.minY), tangent2End: CGPoint(x: box.maxX, y: box.midY), radius: r[1])
        path.addArc(tangent1End: CGPoint(x: box.maxX, y: box.maxY), tangent2End: CGPoint(x: box.midX, y: box.maxY), radius: r[3])
        path.addArc(tangent1End: CGPoint(x: box.minX, y: box.maxY), tangent2End: CGPoint(x: box.minX, y: box.midY), radius: r[2])
        path.addArc(tangent1End: CGPoint(x: box.minX, y: box.minY), tangent2End: CGPoint(x: box.midX, y: box.minY), radius: r[0])
        path.closeSubpath()
        return path
    }
}
