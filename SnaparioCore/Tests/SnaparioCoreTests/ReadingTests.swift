import CoreGraphics
import Testing
@testable import SnaparioCore

/// Lines of words 8 points a letter, one under the other.
private func lines(_ texts: [String], step: CGFloat = 20, size: CGFloat = 16) -> [Reading.Line] {
    texts.enumerated().map { row, text in
        var x: CGFloat = 40
        let words = text.split(separator: " ")
        let rects = words.map { word in
            defer { x += CGFloat(word.count) * 8 + 5 }
            return CGRect(x: x, y: 100 + CGFloat(row) * step, width: CGFloat(word.count) * 8, height: 12)
        }
        return Reading.Line(rect: rects.dropFirst().reduce(rects[0]) { $0.union($1) }, words: rects,
                            shapes: words.map { Reading.Shape($0) }, size: size, letters: words.reduce(0) { $0 + $1.count })
    }
}

private func parts(_ lines: [Reading.Line]) -> [Int] { Reading.paragraphs(of: lines, walls: []).map(\.count) }

@Test func linesThatRanOutOfRoomAreOneParagraphAndAListIsNot() {
    #expect(parts(lines(["Some sentence goes on until there", "is no more room for another word", "and then it ends."])) == [3])
    #expect(parts(lines(["Getting started", "Installation guide", "Frequently asked questions", "Release notes"], step: 26)) == [1, 1, 1, 1])
}

@Test func figureSetApartFromTheLineAboveIsAFactOfItsOwn() {
    #expect(parts(lines(["Ciao Florentina", "2 hrs 17 mins"], step: 26)) == [1, 1])
    // A price under the name of what it is for, which a click on it used to take along.
    #expect(parts(lines(["Archive crew", "€60 EUR"], step: 26)) == [1, 1])
}

@Test func lineBehindAnIconDoesNotGoOnFromTheOneAbove() {
    var rows = lines(["One shared agent for marketing teams", "design tools and marketing"])
    rows[1].marked = true
    #expect(parts(rows) == [1, 1])
}

/// Links of a menu stand only a little further apart than the words of one of them.
@Test func linksOfAMenuArePartedAndWordsAreNot() {
    let menu: [(rect: CGRect, letters: Int)] = [(CGRect(x: 0, y: 0, width: 40, height: 12), 5), (CGRect(x: 44, y: 0, width: 47, height: 12), 6),
                                                (CGRect(x: 107, y: 0, width: 62, height: 12), 7)]
    let widest = Reading.widestGap(menu, size: 16)
    #expect(Reading.split(menu.map(\.rect), widest: widest).map(\.count) == [2, 1])
}

@Test func writingTakesOnlyTheRoomThereIs() {
    let block = CGRect(x: 100, y: 100, width: 200, height: 14)
    #expect(Reading.room(around: block, among: [block]) == SmartSelect.air)
    let near = Reading.room(around: block, among: [block, CGRect(x: 100, y: 118, width: 200, height: 14)])
    #expect(near < 4 && near >= 1)
}

/// A card whose photo fills its top has no edge of one colour. Its sides go on below the photo.
@Test func cardIsFoundFromThePhotoOnTopOfIt() throws {
    let card = CGRect(x: 60, y: 20, width: 240, height: 250), photo = CGRect(x: 60, y: 20, width: 240, height: 110)
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.95, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(card)
        grain(context, photo, base: 0.45)
    }
    let page = try #require(Reading.Page(image, size: CGSize(width: image.width, height: image.height)))
    #expect(page.cards(below: [ScreenBox(photo, .picture)]).contains { $0.rect.isClose(to: card, within: 2) })
    // The blank above a card has no sides, so it is not the top of one.
    #expect(page.cards(below: [ScreenBox(CGRect(x: 320, y: 20, width: 200, height: 60), .surface)]).isEmpty)
}

/// In a terminal the blank between words is wider than in other writing, so every word was
/// picked by itself. The ink of narrow letters leaves it uneven, the steps from word to word do not.
@Test func wordsOfATerminalLineStayTogetherAndItsColumnsDoNot() {
    func row(_ letters: [Int], at starts: [Int]) -> [(rect: CGRect, letters: Int)] {
        zip(letters, starts).map { (CGRect(x: CGFloat($1) * 8 + 1, y: 0, width: CGFloat($0) * 8 - 2.5, height: 12), $0) }
    }
    func parts(_ words: [(rect: CGRect, letters: Int)], cell: CGFloat? = nil) -> [Int] {
        Reading.split(words.map(\.rect), widest: Reading.widestGap(words, size: 15, cell: cell)).map(\.count)
    }
    let line = row([3, 4, 2, 6, 5], at: [0, 4, 9, 12, 19])
    #expect(Reading.evenStep(line) == 8)
    #expect(parts(line) == [5])
    #expect(parts(row([3, 4, 2, 6, 5, 4], at: [0, 4, 9, 12, 19, 29])) == [5, 1])
    // Too short to tell by itself, so it goes by the lines round it.
    #expect(Reading.evenStep(row([6, 4], at: [0, 7])) == nil)
    #expect(parts(row([6, 4], at: [0, 7]), cell: 8) == [2])
}

/// Prevents: the screen of a computer picked without the stand it is drawn on, since only the
/// screen has the grain of a photo. A caption right under a photo must stay its own.
@Test func aPictureTakesWhatIsDrawnAgainstIt() {
    func box(_ rect: CGRect, _ kind: ScreenBox.Kind, writing: Bool? = nil) -> ScreenBox {
        var box = ScreenBox(rect, kind)
        box.isWriting = writing
        return box
    }
    let screen = CGRect(x: 100, y: 100, width: 80, height: 50)
    let neck = CGRect(x: 132, y: 152, width: 16, height: 10), foot = CGRect(x: 120, y: 163, width: 40, height: 5)
    let drawn = Reading.whole([box(screen, .picture), box(neck, .content, writing: false), box(foot, .content, writing: false)])
    #expect(drawn.map(\.rect) == [screen.union(neck).union(foot)])
    #expect(drawn.first?.kind == .picture)

    let caption = box(CGRect(x: 100, y: 152, width: 70, height: 12), .content, writing: true)
    let beside = box(CGRect(x: 182, y: 100, width: 60, height: 50), .content, writing: false)
    let apart = Reading.whole([box(screen, .picture), caption, beside])
    #expect(apart.contains { $0.kind == .picture && $0.rect == screen }, "\(apart.map(\.rect))")
    #expect(apart.count == 3)
}

/// Prevents: a wall or a window in a photo picked as a button, because it is flat and has
/// straight edges. A tag with a word on it and a round button stay.
@Test func aFlatPatchOfAPhotoIsNoButton() {
    let photo = CGRect(x: 40, y: 40, width: 300, height: 220)
    var wall = ScreenBox(CGRect(x: 100, y: 90, width: 74, height: 43), .surface)
    wall.cornerRadius = 0
    var tag = ScreenBox(CGRect(x: 48, y: 228, width: 90, height: 22), .surface)
    tag.cornerRadius = 0
    var pill = ScreenBox(CGRect(x: 60, y: 54, width: 120, height: 32), .surface)
    pill.cornerRadius = 16
    var outside = ScreenBox(CGRect(x: 360, y: 90, width: 74, height: 43), .surface)
    outside.cornerRadius = 0
    let kept = Reading.withoutPatches([wall, tag, pill, outside], of: [photo], words: [CGRect(x: 54, y: 232, width: 40, height: 12)])
    #expect(kept.map(\.rect) == [tag.rect, pill.rect, outside.rect])
}

