import Foundation
import CoreGraphics
import Testing
@testable import SnaparioCore

private func surface(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    ScreenBox(CGRect(x: x, y: y, width: width, height: height), .surface)
}

private func content(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    ScreenBox(CGRect(x: x, y: y, width: width, height: height), .content)
}

private func picture(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    ScreenBox(CGRect(x: x, y: y, width: width, height: height), .picture)
}

private func group(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    ScreenBox(CGRect(x: x, y: y, width: width, height: height), .group)
}

private let card = surface(100, 100, 600, 300)

/// Each case: what is on screen, where the pointer is, and what a click should take.
private let pickCases: [(String, [ScreenBox], CGPoint, CGRect)] = [
    ("the whole toolbar does not swallow a distinct item", [content(150, 40, 85, 24), content(70, 40, 1040, 24)],
     CGPoint(x: 180, y: 50), CGRect(x: 150, y: 40, width: 85, height: 24)),
    ("a headline stays separate from body copy", [content(80, 90, 262, 92), content(80, 90, 270, 180)],
     CGPoint(x: 160, y: 110), CGRect(x: 80, y: 90, width: 262, height: 92)),
    ("a tiny background behind part of a heading is not a button", [surface(130, 90, 40, 16), content(50, 90, 175, 18)],
     CGPoint(x: 150, y: 95), CGRect(x: 50, y: 90, width: 175, height: 18)),
    ("a short label does not expand across a wide navigation cell",
     [surface(80, 0, 204, 42), content(170, 15, 24, 12)], CGPoint(x: 180, y: 20), CGRect(x: 170, y: 15, width: 24, height: 12)),
    ("a line in the middle of a centered paragraph belongs to the paragraph",
     [content(60, 110, 510, 100), content(204, 151, 222, 14)], CGPoint(x: 260, y: 157), CGRect(x: 60, y: 110, width: 510, height: 100)),
    ("a tall texture fragment inside a banner takes the banner",
     [surface(0, 60, 920, 300), content(110, 63, 809, 294), content(601, 62, 316, 296)], CGPoint(x: 880, y: 340), CGRect(x: 0, y: 60, width: 920, height: 300)),
    // Prevents: a click on a button's word taking the word alone.
    ("a label stands for its button", [card, surface(500, 330, 90, 32), content(520, 340, 50, 12)],
     CGPoint(x: 540, y: 346), CGRect(x: 500, y: 330, width: 90, height: 32)),
    // Prevents: a click on a paragraph taking one of its lines.
    ("a line stands for its paragraph", [card, content(120, 150, 400, 48), content(120, 150, 400, 20)],
     CGPoint(x: 200, y: 158), CGRect(x: 120, y: 150, width: 400, height: 48)),
    // Prevents: a line of small text being skipped for the card around it.
    ("a lone line is itself", [card, content(120, 150, 400, 12)],
     CGPoint(x: 200, y: 155), CGRect(x: 120, y: 150, width: 400, height: 12)),
    ("a link does not select a whole navigation bar", [content(380, 78, 43, 11), content(89, 66, 1068, 26)],
     CGPoint(x: 402, y: 84), CGRect(x: 380, y: 78, width: 43, height: 11)),
    ("a digit stands for a pager button", [surface(100, 100, 32, 28), content(113, 109, 6, 10)],
     CGPoint(x: 116, y: 114), CGRect(x: 100, y: 100, width: 32, height: 28)),
    ("a coloured label still selects its button",
     [surface(100, 100, 92, 32), ScreenBox(CGRect(x: 119, y: 109, width: 54, height: 14), .label)],
     CGPoint(x: 142, y: 117), CGRect(x: 100, y: 100, width: 92, height: 32)),
    ("a column does not expand into its neighbour", [content(20, 20, 300, 58), content(20, 20, 680, 58)],
     CGPoint(x: 116, y: 36), CGRect(x: 20, y: 20, width: 300, height: 58)),
    ("a link wins over a word joined to its neighbour",
     [content(264, 90, 114, 15), ScreenBox(CGRect(x: 291, y: 90, width: 142, height: 15), .label)],
     CGPoint(x: 365, y: 96), CGRect(x: 291, y: 90, width: 142, height: 15)),
    ("a link wins over a similar sized fragment",
     [content(465, 90, 254, 14), ScreenBox(CGRect(x: 445, y: 90, width: 299, height: 14), .label)],
     CGPoint(x: 501, y: 96), CGRect(x: 445, y: 90, width: 299, height: 14)),
    // Prevents: a click on one of a list's short entries taking the whole list.
    ("a list's entry is itself", [card, content(120, 150, 90, 130), content(120, 150, 60, 14)],
     CGPoint(x: 140, y: 156), CGRect(x: 120, y: 150, width: 60, height: 14)),
    // Prevents: a click on a photo taking the caption block it sits in.
    ("a picture stays itself", [card, picture(120, 150, 200, 120), content(120, 150, 300, 160)],
     CGPoint(x: 200, y: 200), CGRect(x: 120, y: 150, width: 200, height: 120)),
    // Prevents: a click on a photo in a soft frame taking only the sharp part.
    ("a framed picture is the frame", [surface(100, 140, 300, 140), picture(150, 140, 200, 140)],
     CGPoint(x: 250, y: 200), CGRect(x: 100, y: 140, width: 300, height: 140)),
    ("a large photo does not select the card and its caption", [card, picture(115, 115, 570, 210)],
     CGPoint(x: 250, y: 200), CGRect(x: 115, y: 115, width: 570, height: 210)),
    // Prevents: the words of two pills close together being picked across both.
    ("a pill beside another is itself", [surface(100, 100, 60, 24), surface(162, 100, 60, 24), content(110, 106, 102, 12), content(110, 106, 40, 12)],
     CGPoint(x: 130, y: 112), CGRect(x: 100, y: 100, width: 60, height: 24)),
    // Prevents: one short word picked out of a sentence because it has no tall letters.
    ("a low word is part of its line", [content(300, 154, 24, 8), content(120, 150, 480, 17)],
     CGPoint(x: 310, y: 158), CGRect(x: 120, y: 150, width: 480, height: 17)),
    // Prevents: the blank between things taking only some of a small card, or all of a large one.
    ("the blank in a small card is the card", [surface(0, 0, 1440, 900), card, group(120, 120, 400, 160), content(120, 120, 150, 12), content(110, 360, 150, 12)],
     CGPoint(x: 300, y: 200), card.rect),
    ("the blank in a group of a large card is the group", [surface(0, 0, 1440, 900), card, group(120, 120, 200, 60), content(120, 120, 150, 12), content(120, 168, 150, 12)],
     CGPoint(x: 200, y: 150), CGRect(x: 120, y: 120, width: 200, height: 60)),
    // Prevents: a click on a card's empty space taking something inside it.
    ("empty space is the card", [card, content(120, 150, 400, 12)], CGPoint(x: 600, y: 350), card.rect),
]

@Test(arguments: pickCases)
func likelyPick(name: String, boxes: [ScreenBox], point: CGPoint, expected: CGRect) {
    let levels = SmartSelect.levels(at: point, in: boxes, window: nil)
    #expect(levels[SmartSelect.likely(levels)].rect == expected, "\(name)")
}

@Test func highlightGlidesBetweenNeighboursButNeverSweepsAcrossTheScreen() {
    let button = surface(114, 147, 68, 32).rect
    #expect(SmartSelect.canGlide(from: button, to: surface(16, 147, 86, 32).rect))
    #expect(SmartSelect.canGlide(from: button, to: button.insetBy(dx: -38, dy: -16)))
    #expect(!SmartSelect.canGlide(from: button, to: button.offsetBy(dx: 0, dy: 450)))
    #expect(!SmartSelect.canGlide(from: card.rect, to: button))
    #expect(!SmartSelect.canGlide(from: button.insetBy(dx: -430, dy: -230), to: button))
}

/// Scrolling up from the top of a thumbnail must reach its card without clipping
/// the image to a line that happens to overlap it.
@Test func largerLevelsKeepTheWholePicture() {
    let photo = picture(540, 130, 128, 98)
    let header = content(120, 110, 560, 50)
    let levels = SmartSelect.levels(at: CGPoint(x: 600, y: 150), in: [photo, header, card], window: nil)
    #expect(levels == [photo, card])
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

private func word(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat = 40) -> ScreenBox {
    content(x, y, width, 12)
}

private let window = CGRect(x: 0, y: 0, width: 800, height: 500)

/// Two long lines whose words lie across each other near `x`, so no straight side there
/// runs between words on both.
private func lines(wordsAt x: CGFloat) -> [ScreenBox] {
    [word(100, 100, 500), word(100, 120, 500), word(x - 10, 100), word(x + 34, 100), word(x + 10, 120)]
}

private let video = [picture(106, 84, 522, 293), picture(106, 389, 36, 36),
                     content(150, 393, 425, 42), content(150, 438, 255, 14)]

/// Each case: what is on screen, the corners dragged, and the area meant.
private let cropCases: [(String, [ScreenBox], CGPoint, CGPoint, CGRect)] = [
    // Prevents: a crop a few points off the edges it was meant for.
    ("catches a card's edges", [card], CGPoint(x: 97, y: 104), CGPoint(x: 703, y: 396), card.rect),
    // Prevents: an edge pulled to something it is nowhere near.
    ("leaves open space alone", [card], CGPoint(x: 40, y: 40), CGPoint(x: 730, y: 430), CGRect(x: 40, y: 40, width: 690, height: 390)),
    // Prevents: a lopsided crop round a thing.
    ("leaves one margin all round", [card], CGPoint(x: 80, y: 70), CGPoint(x: 724, y: 427), card.rect.insetBy(dx: -25, dy: -25)),
    ("leaves one margin round a thumbnail and its caption", video,
     CGPoint(x: 100, y: 70), CGPoint(x: 638, y: 476), CGRect(x: 96, y: 74, width: 542, height: 388)),
    ("leaves the same margin when dragging up and left", video,
     CGPoint(x: 634, y: 466), CGPoint(x: 96, y: 60), CGRect(x: 96, y: 74, width: 542, height: 388)),
    // Prevents: a margin that takes in part of the thing next to it.
    ("narrows every margin for a close neighbour", [card, word(712, 200)],
     CGPoint(x: 80, y: 70), CGPoint(x: 708, y: 430), card.rect.insetBy(dx: -11, dy: -11)),
    // Prevents: a wide margin the press asked for evened out with a narrow one.
    ("keeps two margins set well apart", [card], CGPoint(x: 90, y: 60), CGPoint(x: 712, y: 436), card.rect.insetBy(dx: -10, dy: -40)),
    // Prevents: a table cut at one side because the drag began a little inside its border.
    ("takes a card pressed inside its edge", [card], CGPoint(x: 112, y: 96), CGPoint(x: 705, y: 403), card.rect),
    ("takes a table pressed inside its border all round", [card, surface(101, 101, 598, 30), surface(101, 369, 598, 30)],
     CGPoint(x: 112, y: 110), CGPoint(x: 689, y: 391), card.rect),
    // Prevents: what lies in a card widened to the card's own edge.
    ("leaves the inside of a card alone", [card], CGPoint(x: 112, y: 112), CGPoint(x: 688, y: 388), CGRect(x: 112, y: 112, width: 576, height: 276)),
    // Prevents: the blank strip above a photo taken for a neighbour, which left it no margin.
    ("ignores a blank strip touching the photo", [picture(100, 100, 300, 200), surface(110, 40, 280, 60)],
     CGPoint(x: 86, y: 85), CGPoint(x: 418, y: 312), CGRect(x: 85, y: 85, width: 330, height: 230)),
    // Prevents: a photo framed on its own widened to the caption it was dragged past.
    ("keeps a photo framed without its caption", video,
     CGPoint(x: 96, y: 74), CGPoint(x: 636, y: 386), CGRect(x: 96, y: 74, width: 542, height: 313)),
    // Prevents: a word sliced in two by the side that crosses it.
    ("takes the whole word", [word(300, 100)], CGPoint(x: 80, y: 80), CGPoint(x: 322, y: 140), CGRect(x: 80, y: 80, width: 266, height: 60)),
    // Prevents: an edge caught on one line's word running through the line below.
    ("catches no edge that cuts another line", [word(260, 100, 60), word(300, 120)], CGPoint(x: 80, y: 80), CGPoint(x: 322, y: 160),
     CGRect(x: 80, y: 80, width: 266, height: 80)),
    // Prevents: a line of text sliced along its middle.
    ("takes the whole line", [word(100, 200, 400)], CGPoint(x: 80, y: 80), CGPoint(x: 520, y: 205), CGRect(x: 80, y: 80, width: 440, height: 138)),
    // Prevents: sentences chopped off where lines leave no clean place to stop.
    ("runs on to the end of lines mostly held", lines(wordsAt: 440), CGPoint(x: 80, y: 80), CGPoint(x: 440, y: 140),
     CGRect(x: 80, y: 80, width: 526, height: 58)),
    // Prevents: a narrow crop of a long line widened to all of it.
    ("leaves a crop of a line's start alone", lines(wordsAt: 240), CGPoint(x: 80, y: 80), CGPoint(x: 240, y: 140),
     CGRect(x: 80, y: 80, width: 160, height: 58)),
    // Prevents: a snap that strips the room left beside a line.
    ("catches writing with room to breathe", [word(100, 100, 500)], CGPoint(x: 91, y: 70), CGPoint(x: 700, y: 170),
     CGRect(x: 94, y: 70, width: 606, height: 100)),
    // Prevents: a crop spilling a sliver of the next window.
    ("stops at the window", [], CGPoint(x: 400, y: 100), CGPoint(x: 818, y: 300), CGRect(x: 400, y: 100, width: 400, height: 200)),
]

@Test(arguments: cropCases)
func cropping(name: String, boxes: [ScreenBox], from: CGPoint, to: CGPoint, expected: CGRect) {
    #expect(SmartSelect.crop(from: from, to: to, in: boxes, window: window).rect == expected, "\(name)")
}

/// Prevents: the frame flickering between the hand and the fit at the edge of its reach, or
/// jumping to a fit the hand is nowhere near.
@Test func catchHoldsOnPastWhereItTookHold() {
    let start = CGPoint(x: 80, y: 80), far = CGPoint(x: 720, y: 420)
    for (off, fresh, held) in [(4.0, true, true), (12, false, true), (16, false, false)] {
        let point = CGPoint(x: far.x + off, y: far.y)
        let crop = SmartSelect.crop(from: start, to: point, in: [card], window: window)
        #expect(crop.held == card.rect && crop.rect == CGRect(from: start, to: far))
        #expect(SmartSelect.catches(crop, at: point, caught: false) == fresh)
        #expect(SmartSelect.catches(crop, at: point, caught: true) == held)
    }
}

/// Prevents: the light on a fresh capture picking out a whole panel or a patch of a photo, or
/// the same words twice.
@Test func thingsAreEachLineButtonAndPictureOnce() {
    let line = word(120, 350, 200), photo = picture(120, 120, 200, 150), button = surface(140, 130, 70, 24)
    let boxes = [card, line, word(120, 350, 60), photo, button, word(150, 136, 40), word(250, 200, 30), picture(260, 130, 40, 60), word(900, 350)]
    #expect(Set(SmartSelect.things(in: card.rect, of: boxes)) == Set([line, photo].map { $0.rect.offsetBy(dx: -100, dy: -100) }))
    let noPhoto = [card, line, surface(140, 130, 70, 24), word(150, 136, 40), surface(104, 380, 16, 16)]
    #expect(Set(SmartSelect.things(in: card.rect, of: noPhoto)) == Set([line, button].map { $0.rect.offsetBy(dx: -100, dy: -100) }))
}

@Test func predictedCornerDoesNotTakeOverTheDragOrFollowItToAnotherCard() {
    let start = CGPoint(x: 80, y: 70)
    let early = CGPoint(x: 120, y: 132)
    let result = SmartSelect.crop(from: start, to: early, in: [card], window: window, bounds: window)
    #expect(result.suggestion == CGPoint(x: 725, y: 425))
    #expect(result.rect == CGRect(from: start, to: early))
    let reverse = SmartSelect.crop(from: CGPoint(x: 720, y: 430), to: CGPoint(x: 640, y: 340),
                                   in: [card], window: window, bounds: window)
    #expect(reverse.suggestion == CGPoint(x: 75, y: 75))
    for point in [CGPoint(x: 770, y: 350), CGPoint(x: 40, y: 30)] {
        #expect(SmartSelect.crop(from: start, to: point, in: [card], window: window, bounds: window).suggestion == nil)
    }
}

@Test func extendingPastAThumbnailSuggestsItsCaptionButNotTheNextRow() {
    let start = CGPoint(x: 100, y: 78)
    let boxes = video + [picture(106, 470, 522, 293)]
    let early = SmartSelect.crop(from: start, to: CGPoint(x: 175, y: 115), in: boxes, window: window, bounds: window)
    #expect(early.suggestion == CGPoint(x: 628, y: 377))
    let below = SmartSelect.crop(from: start, to: CGPoint(x: 510, y: 401), in: boxes, window: window, bounds: window)
    #expect(below.suggestion == CGPoint(x: 634, y: 458))
    // A taller top gap would put the mirrored corner inside the avatar row.
    let full = SmartSelect.crop(from: CGPoint(x: 100, y: 70), to: CGPoint(x: 175, y: 115),
                                in: boxes, window: window, bounds: window)
    #expect(full.suggestion == CGPoint(x: 638, y: 462))
}

/// When another level arrives between hover and click the mark must stay on the
/// selected card. A new target must not inherit that choice.
@Test func scrollChoiceSurvivesNewLevelsOnlyOnTheSameTarget() {
    var cursor = SmartSelect.Cursor()
    let button = surface(120, 140, 80, 32)
    let levels = [button, card]
    #expect(cursor.index(in: levels) == 0)
    #expect(cursor.index(in: levels, step: 1) == 1)
    let expanded = [button, surface(110, 125, 220, 72), card]
    #expect(cursor.index(in: expanded) == 2)
    #expect(cursor.index(in: expanded, preferred: 1) == 2)
    #expect(cursor.index(in: expanded, step: 1) == 2)
    #expect(cursor.index(in: [surface(300, 150, 100, 36), card]) == 0)
    #expect(cursor.index(in: [], step: -1) == nil)
}

/// A long picture must not cut the text under a heading, take in the column beside it, stop
/// before the page's end, or start from something too small to follow.
@Test func longPictureFollowsTheColumnPointedAt() {
    func text(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
        var box = content(x, y, width, height)
        box.room = 6
        return box
    }
    let window = surface(0, 0, 1000, 800), heading = text(300, 100, 120, 30)
    let boxes = [heading, text(300, 150, 500, 90), text(40, 300, 200, 400), text(820, 300, 170, 200)]
    let column = SmartSelect.column(from: 0, of: [heading, window], in: boxes)
    #expect(column.level == 0)
    #expect(column.rect == CGRect(x: 294, y: 94, width: 512, height: 706))
    let card = surface(300, 200, 400, 120)
    #expect(SmartSelect.column(from: 0, of: [surface(320, 220, 60, 30), card, window], in: []) == (1, CGRect(x: 300, y: 200, width: 400, height: 600)))
    #expect(SmartSelect.column(from: 0, of: [surface(300, 700, 400, 60), window], in: []) == (1, window.rect))
}

/// An area drawn for a long page could miss the page's end, or be too small to follow and quietly
/// come out as a short screenshot.
@Test func aDrawnPageCanBeFollowedToItsEnd() {
    let window = CGRect(x: 100, y: 100, width: 800, height: 700)
    func followed(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat, toEnd: Bool = true) -> CGRect {
        SmartSelect.followed(CGRect(x: x, y: y, width: width, height: height), in: window, toEnd: toEnd)
    }
    #expect(followed(300, 200, 400, 100) == CGRect(x: 300, y: 200, width: 400, height: 600))
    #expect(followed(300, 200, 60, 100) == CGRect(x: 250, y: 200, width: 160, height: 600))
    #expect(followed(110, 750, 60, 20) == CGRect(x: 100, y: 640, width: 160, height: 160))
    #expect(followed(300, 200, 400, 300, toEnd: false) == CGRect(x: 300, y: 200, width: 400, height: 300))
}

@Test func loupeKeepsSnappedCornerUnderCrosshairAtRetinaEdges() throws {
    let area = CGRect(x: 0, y: 30, width: 120, height: 70)
    let screen = CGSize(width: 200, height: 100)
    let pixels = CGSize(width: 400, height: 200)
    let sample = try #require(SmartSelect.loupe(area, pointer: CGPoint(x: 2, y: 98), screen: screen, pixels: pixels, radius: 12))
    #expect(sample.crop == CGRect(x: 0, y: 176, width: 24, height: 24))
    #expect(sample.offset == CGPoint(x: 12, y: 0))
    let interior = try #require(SmartSelect.loupe(area, pointer: CGPoint(x: 124, y: 29), screen: screen, pixels: pixels, radius: 12))
    #expect(interior.crop == CGRect(x: 216, y: 36, width: 48, height: 48))
    #expect(interior.offset == .zero)
}

@Test func correctionsStayLocalAndNeverExpandIntoTheWindow() throws {
    let line = content(16, 20, 244, 18)
    let paragraph = content(16, 20, 266, 96)
    let levels = [line, paragraph, surface(0, 0, 700, 500)]
    var history = PickHistory()
    let smaller = try #require(PickHistory.Choice(levels, selected: 0))
    let source = "scope A"
    history.learn(smaller, source: source)
    #expect(history.preferred(levels, source: source) == nil)
    history.learn(smaller, source: source)
    let restored = try JSONDecoder().decode(PickHistory.self, from: JSONEncoder().encode(history))
    #expect(restored.preferred(levels, source: source) == 0)
    #expect(restored.preferred(levels, source: "scope B") == nil)
    #expect(restored.preferred([paragraph, levels[2]], source: source) == nil)
    #expect(restored.preferred([picture(16, 20, 244, 18), paragraph, levels[2]], source: source) == nil)
    #expect(PickHistory.Choice(levels, selected: 2) == nil)
    #expect(history.preferred(levels, source: source, now: Date().addingTimeInterval(PickHistory.lifetime + 1)) == nil)
    history.learn(try #require(PickHistory.Choice(levels, selected: 1)), source: source)
    #expect(history.preferred(levels, source: source) == nil)
}

@Test func changingScreenOrUndoingAPickKeepsBatchOrder() {
    var picks = FrozenPicks()
    let rect = CGRect(x: 0, y: 1, width: 120, height: 110)
    picks.toggle(screen: 1, rect: rect)
    picks.toggle(screen: 2, rect: rect)
    picks.toggle(screen: 1, rect: rect)
    #expect(picks.items.map(\.screen) == [2])
    picks.toggle(screen: 2, rect: .zero)
    picks.toggle(screen: 1, rect: rect)
    #expect(picks.items.map(\.screen) == [2, 1])
    picks.undo()
    #expect(picks.items.map(\.screen) == [2])
}

/// The foot of a card is picked as the card, while one half of a switch stays itself.
@Test func blankStripOfACardMeansTheWholeCard() {
    let screen = surface(0, 0, 1440, 900)
    let foot = surface(100, 400, 280, 70), body = surface(100, 270, 280, 200), card = surface(100, 100, 280, 370)
    #expect(SmartSelect.likely([foot, body, card, screen]) == 2)
    #expect(SmartSelect.likely([surface(100, 100, 60, 32), surface(100, 100, 120, 32), screen]) == 0)
    #expect(SmartSelect.likely([surface(0, 0, 240, 900), screen]) == 0)
}

/// A right first pick must be felt, and slipping off it and back must not keep tapping.
@Test func trackpadTapsForWhatIsFoundChangedAndTaken() {
    let a = CGRect(x: 0, y: 0, width: 100, height: 40), b = CGRect(x: 0, y: 60, width: 100, height: 40)
    var feel = Feel()
    func tap(_ rect: CGRect, _ time: Double, _ moment: Feel.Moment) -> Bool { feel.taps(on: rect, at: time, for: moment) }

    #expect(tap(a, 1, .found))
    #expect(!tap(a, 9, .found))
    // Slipped off and back, then truly gone and back.
    feel.leaves(a, at: 10)
    #expect(!tap(a, 10.5, .found))
    feel.leaves(a, at: 11)
    #expect(tap(a, 13, .found))
    // Too soon after the last one, but not lost.
    #expect(!tap(b, 13.1, .found))
    #expect(tap(b, 13.3, .found))
    // Each step is felt, also back to what was felt before.
    #expect(tap(a, 14, .stepped))
    #expect(tap(b, 14.1, .stepped))
    // Taken at once it was already felt. Taken later, or before it was felt, it is confirmed.
    #expect(!tap(b, 14.3, .taken))
    #expect(tap(b, 15, .taken))
    feel.startAgain()
    #expect(tap(a, 15.1, .taken))
}

/// The label names what a click takes. The sizes are from real pages where it was easy to be wrong.
@Test func thingsAreNamedByHowTheyWereSeenAndTheirSize() {
    func thing(_ kind: ScreenBox.Kind, _ width: CGFloat, _ height: CGFloat) -> Thing {
        Thing(ScreenBox(CGRect(x: 0, y: 0, width: width, height: height), kind))
    }
    #expect(thing(.content, 36, 18) == .text)
    #expect(thing(.content, 20, 18) == .icon)
    #expect(thing(.content, 600, 480) == .text)
    #expect(thing(.surface, 120, 40) == .button)
    #expect(thing(.surface, 1440, 48) == .bar)
    #expect(thing(.surface, 300, 200) == .card)
    #expect(thing(.picture, 32, 32) == .icon)
    #expect(thing(.picture, 400, 300) == .image)
    // Once the picture is read, three dots are an icon and a short word is text, whatever their shape.
    func read(_ width: CGFloat, _ height: CGFloat, writing: Bool) -> Thing {
        var box = ScreenBox(CGRect(x: 0, y: 0, width: width, height: height), .content)
        box.isWriting = writing
        return Thing(box)
    }
    #expect(read(16, 4, writing: false) == .icon)
    #expect(read(8, 12, writing: false) == .icon)
    #expect(read(100, 110, writing: false) == .image)
    #expect(read(240, 14, writing: false) == .text)
    #expect(read(18, 16, writing: true) == .text)
}
