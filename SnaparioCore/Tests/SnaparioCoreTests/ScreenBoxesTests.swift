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
