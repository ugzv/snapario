import CoreGraphics
import Testing
@testable import SnaparioCore

/// A made-up screen: a white card with a thin border on a grey page, a button on it, a faint
/// capsule with soft ends, and a line of letter-like strokes.
private func screen() -> CGImage {
    let context = CGContext(
        data: nil, width: 400, height: 300, bitsPerComponent: 8, bytesPerRow: 0,
        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    // Counted from the top, as the boxes are.
    context.translateBy(x: 0, y: 300)
    context.scaleBy(x: 1, y: -1)
    func fill(_ rect: CGRect, _ grey: CGFloat, radius: CGFloat = 0) {
        context.setFillColor(CGColor(srgbRed: grey, green: grey, blue: grey, alpha: 1))
        context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
        context.fillPath()
    }
    fill(CGRect(x: 0, y: 0, width: 400, height: 300), 0.93)
    fill(CGRect(x: 39, y: 29, width: 322, height: 162), 0.8)
    fill(CGRect(x: 40, y: 30, width: 320, height: 160), 1)
    fill(CGRect(x: 260, y: 140, width: 80, height: 30), 0.2, radius: 8)
    fill(CGRect(x: 40, y: 220, width: 160, height: 44), 0.89, radius: 22)
    for letter in 0..<12 { fill(CGRect(x: 60 + letter * 9, y: 60, width: 6, height: 12), 0.1) }
    return context.makeImage()!
}

/// Each case: what should be seen, and where.
private let seenCases: [(String, CGRect, ScreenBox.Kind)] = [
    ("the card, with its border", CGRect(x: 39, y: 29, width: 322, height: 162), .surface),
    ("the button", CGRect(x: 260, y: 140, width: 80, height: 30), .surface),
    // Prevents: a faint pill running into the page and never being found.
    ("the faint capsule", CGRect(x: 40, y: 220, width: 160, height: 44), .surface),
    // Prevents: letters seen one by one instead of as a line.
    ("the line of text", CGRect(x: 60, y: 60, width: 105, height: 12), .content),
]

/// Prevents: a window behind lending its things to the one in front, or being read at all
/// when none of it shows.
@Test func windowsAreReadByThemselves() {
    let screen = CGRect(x: 0, y: 0, width: 400, height: 300)
    let front = CGRect(x: 0, y: 0, width: 200, height: 300)
    let covered = CGRect(x: 20, y: 20, width: 100, height: 100)
    let beside = CGRect(x: 150, y: 0, width: 600, height: 300)
    let parts = ScreenBoxes.parts(of: screen, windows: [front, covered, beside])
    #expect(parts.map(\.rect) == [front, CGRect(x: 150, y: 0, width: 250, height: 300), screen])
    #expect(parts[1].front == [front, covered])
}

@Test(arguments: seenCases)
func thingsOnScreen(name: String, rect: CGRect, kind: ScreenBox.Kind) {
    let found = ScreenBoxes.find(in: screen(), size: CGSize(width: 400, height: 300))
    #expect(found.contains { $0.kind == kind && $0.rect.isClose(to: rect, within: 2) }, "\(name): \(found.map(\.rect))")
}

// MARK: Photos and rows

/// Fills `rect` with grain of the size a photo has, from a fixed seed.
private func grain(_ context: CGContext, _ rect: CGRect, base: CGFloat = 0.5) {
    var seed: UInt64 = 7
    for y in stride(from: Int(rect.minY), to: Int(rect.maxY), by: 1) {
        for x in stride(from: Int(rect.minX), to: Int(rect.maxX), by: 1) {
            seed = seed &* 6364136223846793005 &+ 1442695040888963407
            let noise = CGFloat((seed >> 33) % 40) / 255
            context.setFillColor(CGColor(srgbRed: base + noise, green: base + noise * 0.8, blue: base, alpha: 1))
            context.fill(CGRect(x: x, y: y, width: 1, height: 1))
        }
    }
}

private func canvas(_ draw: (CGContext) -> Void) -> CGImage {
    let context = CGContext(
        data: nil, width: 600, height: 300, bitsPerComponent: 8, bytesPerRow: 0,
        space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    context.translateBy(x: 0, y: 300)
    context.scaleBy(x: 1, y: -1)
    context.setFillColor(CGColor(gray: 1, alpha: 1))
    context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
    draw(context)
    return context.makeImage()!
}

private func seen(_ image: CGImage) -> [ScreenBox] {
    ScreenBoxes.find(in: image, size: CGSize(width: 600, height: 300))
}

/// Prevents: a photo cut in two by the soft margin beside it, which gave a capture of half a face.
@Test func aPhotoIsOneThing() {
    let image = canvas { context in
        // A card with a thin border and a soft backdrop, as a carousel has, on a white page.
        context.setFillColor(CGColor(gray: 0.8, alpha: 1))
        context.fill(CGRect(x: 39, y: 39, width: 302, height: 202))
        context.setFillColor(CGColor(srgbRed: 0.93, green: 0.92, blue: 0.91, alpha: 1))
        context.fill(CGRect(x: 40, y: 40, width: 300, height: 200))
        grain(context, CGRect(x: 120, y: 40, width: 150, height: 200), base: 0.66)
    }
    let found = seen(image)
    let photo = CGRect(x: 120, y: 40, width: 150, height: 200)
    // The photo, or its soft frame, is one picture.
    #expect(found.contains { $0.kind == .picture && $0.rect.insetBy(dx: -3, dy: -3).contains(photo) }, "\(found.map(\.rect))")
    // Nothing is left of its margins or runs from them part-way into it.
    #expect(!found.contains { $0.kind != .picture && photo.insetBy(dx: -40, dy: 0).intersects($0.rect) && $0.rect.width < 300 }, "\(found.map(\.rect))")
}

/// Prevents: a row of photos taken as one thing.
@Test func photosApartAreApart() {
    let image = canvas { context in
        for x in [40, 190, 340] { grain(context, CGRect(x: x, y: 60, width: 130, height: 130)) }
    }
    #expect(seen(image).filter { $0.kind == .picture }.count == 3)
}

/// Prevents: a gentle gradient taken for a photo, which hid the writing laid over it.
@Test func aGradientIsNoPicture() {
    let image = canvas { context in
        for x in 0..<600 {
            context.setFillColor(CGColor(gray: 0.1 + CGFloat(x) / 600 * 0.15, alpha: 1))
            context.fill(CGRect(x: x, y: 40, width: 1, height: 200))
        }
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        for letter in 0..<10 { context.fill(CGRect(x: 100 + letter * 9, y: 100, width: 6, height: 14)) }
    }
    let found = seen(image)
    #expect(!found.contains { $0.kind == .picture })
    #expect(found.contains { $0.kind == .content && $0.rect.isClose(to: CGRect(x: 100, y: 100, width: 87, height: 14), within: 3) }, "\(found.map(\.rect))")
}

/// Prevents: a bar of separate links taken as one line, because one button on it is taller.
@Test func separateLinksAreSeparate() {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for link in 0..<5 { context.fill(CGRect(x: 40 + link * 90, y: 50, width: 50, height: 11)) }
        context.fill(CGRect(x: 500, y: 42, width: 60, height: 28))
    }
    let widest = seen(image).filter { $0.kind == .content }.map(\.rect.width).max() ?? 0
    #expect(widest < 120, "widest \(widest)")
}
