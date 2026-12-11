import CoreGraphics
import Testing
@testable import SnaparioCore

private func surface(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    ScreenBox(CGRect(x: x, y: y, width: width, height: height), .surface)
}

private func content(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    ScreenBox(CGRect(x: x, y: y, width: width, height: height), .content)
}

private let card = surface(100, 100, 600, 300)

/// Each case: what is on screen, where the pointer is, and what a click should take.
private let pickCases: [(String, [ScreenBox], CGPoint, CGRect)] = [
    // Prevents: a click on a button's word taking the word alone.
    ("a label stands for its button", [card, surface(500, 330, 90, 32), content(520, 340, 50, 12)],
     CGPoint(x: 540, y: 346), CGRect(x: 500, y: 330, width: 90, height: 32)),
    // Prevents: a click on a paragraph taking one of its lines.
    ("a line stands for its paragraph", [card, content(120, 150, 400, 48), content(120, 150, 400, 20)],
     CGPoint(x: 200, y: 158), CGRect(x: 120, y: 150, width: 400, height: 48)),
    // Prevents: a line of small text being skipped for the card around it.
    ("a lone line is itself", [card, content(120, 150, 400, 12)],
     CGPoint(x: 200, y: 155), CGRect(x: 120, y: 150, width: 400, height: 12)),
    // Prevents: a click on a card's empty space taking something inside it.
    ("empty space is the card", [card, content(120, 150, 400, 12)], CGPoint(x: 600, y: 350), card.rect),
]

@Test(arguments: pickCases)
func likelyPick(name: String, boxes: [ScreenBox], point: CGPoint, expected: CGRect) {
    let levels = SmartSelect.levels(at: point, in: boxes, window: nil)
    #expect(levels[SmartSelect.likely(levels)].rect == expected, "\(name)")
}

/// Prevents: scrolling past the window, or stepping through boxes that look the same.
@Test func levelsEndAtTheWindow() {
    let window = CGRect(x: 50, y: 50, width: 800, height: 500)
    let boxes = [
        content(120, 150, 100, 20), content(120, 150, 104, 21), card,
        // Reaches out of the window, and all but fills it.
        surface(0, 0, 900, 700), surface(52, 52, 796, 496),
    ]
    let levels = SmartSelect.levels(at: CGPoint(x: 130, y: 160), in: boxes, window: window)
    #expect(levels.map(\.rect) == [boxes[0].rect, card.rect, window])
}

/// Prevents: text cut flush with its letters, or the air round it spilling out of its card.
@Test func detailGetsAirInsideItsHolder() {
    let levels = [content(102, 150, 100, 20), card]
    #expect(SmartSelect.cut(0, of: levels) == CGRect(x: 100, y: 144, width: 108, height: 32))
    #expect(SmartSelect.cut(1, of: levels) == card.rect)
}

/// Each case: the corner set, the pointer, and where the dragged corner should land.
private let snapCases: [(String, CGPoint?, CGPoint, CGPoint)] = [
    // Prevents: a crop a few points off the edge it was meant for.
    ("catches a card's edges", CGPoint(x: 40, y: 40), CGPoint(x: 703, y: 396), CGPoint(x: 700, y: 400)),
    // Prevents: an edge pulled to something it is nowhere near.
    ("leaves open space alone", CGPoint(x: 40, y: 40), CGPoint(x: 730, y: 430), CGPoint(x: 730, y: 430)),
    // Prevents: a lopsided crop round a thing.
    ("matches the margin on the other side", CGPoint(x: 80, y: 70), CGPoint(x: 724, y: 427), CGPoint(x: 720, y: 430)),
    ("catches the first corner too", nil, CGPoint(x: 97, y: 104), CGPoint(x: 100, y: 100)),
]

@Test(arguments: snapCases)
func snapping(name: String, anchor: CGPoint?, point: CGPoint, expected: CGPoint) {
    #expect(SmartSelect.snap(point, from: anchor, to: [card]).point == expected, "\(name)")
}
