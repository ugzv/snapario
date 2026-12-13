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

/// A circular button used to be lost among the details of its icon. Its empty
/// corners belong to the card behind it.
@Test func roundButtonIsSelectableWithoutItsEmptyCorners() throws {
    let button = CGRect(x: 120, y: 80, width: 48, height: 48)
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.15, alpha: 1))
        context.fillEllipse(in: button)
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 134, y: 102, width: 20, height: 4))
        context.fill(CGRect(x: 142, y: 94, width: 4, height: 20))
    }
    let boxes = seen(image)
    let centre = SmartSelect.levels(at: CGPoint(x: 144, y: 104), in: boxes, window: nil)
    let pick = try #require(centre.first { $0.kind == .surface && $0.rect.isClose(to: button, within: 2) })
    #expect(centre[SmartSelect.likely(centre)] == pick)
    let corner = SmartSelect.levels(at: CGPoint(x: 122, y: 82), in: boxes, window: nil)
    #expect(!corner.contains(pick))
}

/// A short pill with an icon has too little straight border to look rectangular.
@Test func compactPillKeepsBothEndsAtRetinaScale() throws {
    let image = canvas { context in
        let pill = CGRect(x: 80, y: 80, width: 84, height: 64)
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.addPath(CGPath(roundedRect: pill, cornerWidth: 32, cornerHeight: 32, transform: nil))
        context.fillPath()
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        context.fill(CGRect(x: 110, y: 100, width: 24, height: 24))
    }
    let boxes = ScreenBoxes.find(in: image, size: CGSize(width: 300, height: 150))
    let levels = SmartSelect.levels(at: CGPoint(x: 60, y: 56), in: boxes, window: nil)
    let pick = try #require(levels.first { $0.kind == .surface && $0.rect.width == 42 })
    #expect(pick.cornerRadius == 16)
    #expect(levels[SmartSelect.likely(levels)] == pick)
}

/// A fixed highlight radius would round off a square card and cut across the ends
/// of a pill. Moving the result into screen coordinates must keep the same curve.
@Test func cornerRadiusFollowsTheOutline() throws {
    let boxes = ScreenBoxes.find(in: screen(), size: CGSize(width: 400, height: 300))
    for (rect, radius) in [(CGRect(x: 39, y: 29, width: 322, height: 162), 0.0),
                           (CGRect(x: 260, y: 140, width: 80, height: 30), 8.0),
                           (CGRect(x: 40, y: 220, width: 160, height: 44), 22.0)] {
        let box = try #require(boxes.first { $0.rect.isClose(to: rect, within: 2) })
        let measured = try #require(box.offsetBy(dx: 30, dy: 40).cornerRadius)
        #expect(abs(measured - radius) <= 2)
    }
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

/// A thumbnail with smooth sky and ground used to give two different crops depending
/// on which half the pointer was over. Only the small button has edges of its own.
@Test func thumbnailBandsAreNotButtons() {
    let photo = CGRect(x: 80, y: 80, width: 128, height: 96)
    let button = CGRect(x: 130, y: 118, width: 28, height: 20)
    let image = canvas { context in
        grain(context, photo)
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for y in [80, 146] {
            context.fill(CGRect(x: 84, y: y, width: 120, height: 30))
        }
        context.setFillColor(CGColor(gray: 0.95, alpha: 1))
        context.fill(button)
    }
    let boxes = seen(image)
    for (point, expected) in [(CGPoint(x: 100, y: 90), photo), (CGPoint(x: 100, y: 165), photo),
                              (CGPoint(x: button.midX, y: button.midY), button)] {
        let levels = SmartSelect.levels(at: point, in: boxes, window: nil)
        #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: expected, within: 2), "\(levels)")
    }
}

/// Without a hover background, scrolling up from a thumbnail used to skip the post
/// and go straight to the page. A divider in the other column must not cut the post.
@Test func feedPostsBetweenDividersAreReachable() {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.75, alpha: 1))
        context.fill(CGRect(x: 0, y: 29, width: 600, height: 1))
        for y in [145, 260] {
            context.fill(CGRect(x: 50, y: y, width: 320, height: 1))
        }
        // Closely spaced rules in a table lower down must not reach up to the header.
        for y in [160, 190, 220, 250] {
            context.fill(CGRect(x: 75, y: y, width: 130, height: 1))
        }
        context.fill(CGRect(x: 390, y: 80, width: 180, height: 1))
        for y in [50, 165] {
            context.fill(CGRect(x: 65, y: y, width: 140, height: 12))
            grain(context, CGRect(x: 250, y: y, width: 96, height: 72))
        }
    }
    let boxes = seen(image)
    #expect(!boxes.contains { $0.rect.isClose(to: CGRect(x: 75, y: 30, width: 130, height: 130), within: 2) })
    for y in [30, 146] {
        let levels = SmartSelect.levels(at: CGPoint(x: 300, y: y + 50), in: boxes, window: nil)
        let post = CGRect(x: 50, y: y, width: 320, height: 114)
        #expect(levels[SmartSelect.likely(levels)].kind == .picture)
        #expect(levels.dropFirst().first?.rect.isClose(to: post, within: 2) == true)
    }
}

/// A product image next to a label used to select the entire pill or its curved end.
@Test func largeIconInAPillIsSelectable() {
    let pill = CGRect(x: 60, y: 80, width: 220, height: 48)
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.addPath(CGPath(roundedRect: pill, cornerWidth: 24, cornerHeight: 24, transform: nil))
        context.fillPath()
        context.setFillColor(CGColor(gray: 0.3, alpha: 1))
        context.fillEllipse(in: CGRect(x: 80, y: 87, width: 26, height: 34))
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for i in 0..<14 { context.fill(CGRect(x: 124 + i * 9, y: 98, width: 6, height: 12)) }
    }
    let boxes = seen(image)
    let levels = SmartSelect.levels(at: CGPoint(x: 92, y: 105), in: boxes, window: nil)
    #expect(levels[SmartSelect.likely(levels)].kind == .picture)
    #expect(levels.contains { $0.rect.isClose(to: pill, within: 2) })
    let text = SmartSelect.levels(at: CGPoint(x: 155, y: 105), in: boxes, window: nil)
    #expect(text[SmartSelect.likely(text)].rect.isClose(to: pill, within: 2))
}

/// A tilted print should keep the whole frame even when its photo fills only the middle.
@Test func photoKeepsItsTiltedBorder() {
    let image = canvas { context in
        context.saveGState()
        context.translateBy(x: 200, y: 150)
        context.rotate(by: 0.15)
        context.setStrokeColor(CGColor(gray: 0.3, alpha: 1))
        context.stroke(CGRect(x: -80, y: -80, width: 160, height: 160), width: 4)
        context.restoreGState()
        grain(context, CGRect(x: 140, y: 90, width: 120, height: 120))
    }
    let boxes = seen(image)
    let levels = SmartSelect.levels(at: CGPoint(x: 200, y: 150), in: boxes, window: nil)
    let frame = CGRect(x: 107, y: 57, width: 186, height: 186)
    #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: frame, within: 3), "\(levels)")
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

/// A lightly textured background used to hide every line of text on the page.
@Test func grainOnAPageDoesNotHideItsHeading() {
    let title = CGRect(x: 180, y: 120, width: 220, height: 32)
    let image = canvas { context in
        let page = CGRect(x: 0, y: 0, width: 600, height: 300)
        grain(context, page)
        context.setFillColor(CGColor(gray: 1, alpha: 0.8))
        context.fill(page)
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for i in 0..<10 { context.fill(CGRect(x: 180 + i * 22, y: 120, width: 20, height: 32)) }
    }
    #expect(seen(image).contains { $0.kind == .content && $0.rect.isClose(to: title, within: 3) })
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

/// Strokes the size of letters. Every word has one letter more than the last, from two to seven.
private func write(_ context: CGContext, _ x: Int, _ y: Int, words: Int, letter: Double = 7, space: Double = 5) {
    context.setFillColor(CGColor(gray: 0.1, alpha: 1))
    var at = Double(x)
    for word in 0..<words {
        for _ in 0..<(2 + word % 6) {
            context.fill(CGRect(x: at.rounded(), y: Double(y), width: 5, height: 11))
            at += letter
        }
        at += space
    }
}

/// Prevents: a photo and its caption on a plain page only being reachable as the whole page.
@Test func photoWithItsCaptionIsReachable() {
    let image = canvas { context in
        for x in [40, 230, 420] {
            grain(context, CGRect(x: x, y: 40, width: 140, height: 100))
            write(context, x, 152, words: 3)
        }
    }
    let levels = SmartSelect.levels(at: CGPoint(x: 300, y: 90), in: seen(image), window: nil)
    #expect(levels.first?.kind == .picture)
    #expect(levels.contains { $0.rect.isClose(to: CGRect(x: 230, y: 40, width: 140, height: 123), within: 3) }, "\(levels)")
}

/// Prevents: a product on a plain tile picked as one piece of the product.
@Test func productOnAPlainTileIsThePicture() {
    let tile = CGRect(x: 60, y: 40, width: 200, height: 200)
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.95, alpha: 1))
        context.addPath(CGPath(roundedRect: tile, cornerWidth: 12, cornerHeight: 12, transform: nil))
        context.fillPath()
        // A box seen from its corner: a top and two sides, each of one colour.
        for (grey, corners) in [(0.75, [(100, 90), (170, 70), (225, 95), (150, 120)]), (0.35, [(100, 90), (150, 120), (152, 215), (104, 180)]),
                                (0.2, [(150, 120), (225, 95), (220, 185), (152, 215)])] {
            context.setFillColor(CGColor(gray: grey, alpha: 1))
            context.addLines(between: corners.map { CGPoint(x: $0.0, y: $0.1) })
            context.fillPath()
        }
    }
    let levels = SmartSelect.levels(at: CGPoint(x: 160, y: 140), in: seen(image), window: nil)
    #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: tile, within: 2), "\(levels)")
}

/// Prevents: two neighbouring rows of a list, or the whole list, picked for one of them. Rows
/// with no capitals or no descenders leave uneven blanks between evenly set lines.
@Test func rowsOfAListAreApart() {
    let rows = [3, 6, 2, 4, 3, 6]
    let image = canvas { context in
        for (row, words) in rows.enumerated() {
            write(context, 60, 40 + row * 20, words: words)
            if row % 2 == 0 { context.fill(CGRect(x: 74, y: 40 + row * 20, width: 4, height: 15)) }
        }
    }
    let boxes = seen(image)
    for row in rows.indices {
        let levels = SmartSelect.levels(at: CGPoint(x: 70, y: 45 + row * 20), in: boxes, window: nil)
        #expect(levels[SmartSelect.likely(levels)].rect.height <= 16, "row \(row): \(levels)")
    }
}

/// Prevents: a line in a terminal picked one word at a time. Its spaces are as wide as a
/// letter, which on a page is enough to part two links.
@Test func terminalLineIsWhole() {
    let image = canvas { context in
        for line in 0..<8 { write(context, 24 + line % 3 * 8, 20 + line * 34, words: 10 - line % 2, letter: 8, space: 8) }
    }
    let boxes = seen(image)
    for x in [40, 120, 300] {
        let levels = SmartSelect.levels(at: CGPoint(x: x, y: 25), in: boxes, window: nil)
        #expect(levels[SmartSelect.likely(levels)].rect.width > 380, "\(x): \(levels)")
    }
}

/// A link in prose, a title beside a muted source, and a time beside a separator
/// should each be selectable without the rest of the line.
@Test func inlineLabelsKeepTheirOwnBoundaries() {
    let image = canvas { context in
        func words(_ x: Int, _ y: Int, _ count: Int, _ colour: CGColor) {
            context.setFillColor(colour)
            for i in 0..<count { context.fill(CGRect(x: x + i * 8, y: y, width: 5, height: 12)) }
        }
        let black = CGColor(gray: 0.1, alpha: 1), muted = CGColor(gray: 0.55, alpha: 1)
        words(40, 40, 8, black)
        words(108, 40, 8, CGColor(srgbRed: 0.1, green: 0.3, blue: 0.85, alpha: 1))
        words(176, 40, 10, black)
        words(40, 90, 14, black)
        words(156, 90, 9, muted)
        words(40, 140, 7, muted)
        context.fill(CGRect(x: 100, y: 138, width: 1, height: 16))
        words(108, 140, 6, muted)
    }
    let boxes = seen(image)
    for (x, y, width) in [(108, 40, 61), (40, 90, 109), (156, 90, 69), (40, 140, 53)] {
        let rect = CGRect(x: x, y: y, width: width, height: 12)
        let levels = SmartSelect.levels(at: CGPoint(x: rect.midX, y: rect.midY), in: boxes, window: nil)
        #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: rect, within: 2), "\(levels)")
    }
}

@Test func paragraphKeepsShortLastLineAcrossWiderLeading() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for (row, length) in [36, 34, 36, 8].enumerated() {
            for i in 0..<length { context.fill(CGRect(x: 80 + i * 8, y: 40 + row * 24, width: 5, height: 12)) }
        }
    }
    let levels = SmartSelect.levels(at: CGPoint(x: 150, y: 70), in: seen(image), window: nil)
    try #require(!levels.isEmpty)
    #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: CGRect(x: 80, y: 40, width: 285, height: 84), within: 3))
}

@Test func slantedPanelEdgeDoesNotSwallowItsLabel() {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.2, alpha: 1))
        context.move(to: CGPoint(x: 310, y: 50))
        context.addLine(to: CGPoint(x: 600, y: 50))
        context.addLine(to: CGPoint(x: 600, y: 270))
        context.addLine(to: CGPoint(x: 220, y: 270))
        context.fillPath()
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        for i in 0..<15 { context.fill(CGRect(x: 360 + i * 9, y: 115, width: 5, height: 16)) }
    }
    #expect(seen(image).contains { $0.rect.isClose(to: CGRect(x: 360, y: 115, width: 131, height: 16), within: 2) })
}

@Test func illustrationStraddlingACardIsOneTarget() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.fill(CGRect(x: 125, y: 145, width: 350, height: 155))
        context.setFillColor(CGColor(srgbRed: 0.2, green: 0.4, blue: 0.85, alpha: 1))
        context.fillEllipse(in: CGRect(x: 210, y: 55, width: 180, height: 180))
        context.setFillColor(CGColor(srgbRed: 0.9, green: 0.4, blue: 0.1, alpha: 1))
        context.fillEllipse(in: CGRect(x: 245, y: 100, width: 115, height: 100))
        // Detail wider than the silhouette where it crosses the panel.
        context.fill(CGRect(x: 195, y: 88, width: 210, height: 15))
    }
    let boxes = seen(image)
    for y in [90, 145, 190] {
        let levels = SmartSelect.levels(at: CGPoint(x: 300, y: y), in: boxes, window: nil)
        try #require(!levels.isEmpty)
        #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: CGRect(x: 195, y: 55, width: 210, height: 180), within: 4))
    }
}

@Test func pairedLinkAndSubtitleRemainSeparateInsideACompactPanel() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.93, alpha: 1))
        context.fill(CGRect(x: 120, y: 50, width: 168, height: 60))
        for (row, ink) in [CGColor(srgbRed: 0.1, green: 0.3, blue: 1, alpha: 1), CGColor(gray: 0.1, alpha: 1)].enumerated() {
            context.setFillColor(ink)
            for i in 0..<15 { context.fill(CGRect(x: 145 + i * 8, y: 60 + row * 26, width: 5, height: 14)) }
        }
    }
    let boxes = seen(image)
    for y in [67, 93] {
        let levels = SmartSelect.levels(at: CGPoint(x: 180, y: y), in: boxes, window: nil)
        try #require(!levels.isEmpty)
        let pick = levels[SmartSelect.likely(levels)]
        #expect(pick.rect.height < 37 && pick.rect.width >= 155)
        #expect(levels.contains { $0.rect.height >= 57 && $0.rect.width < 175 })
    }
}

@Test func photoCaptionRequiresTwoAlignedLinesAndKeepsPhotoReachable() throws {
    let photo = CGRect(x: 60, y: 30, width: 320, height: 245)
    let image = canvas { context in
        grain(context, photo, base: 0.3)
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        for (row, count) in [18, 14].enumerated() {
            for i in 0..<count { context.fill(CGRect(x: 80 + i * 10, y: 208 + row * 26, width: 6, height: 17)) }
        }
    }
    let boxes = seen(image)
    let levels = SmartSelect.levels(at: CGPoint(x: 110, y: 220), in: boxes, window: nil)
    try #require(!levels.isEmpty)
    #expect(levels[SmartSelect.likely(levels)].rect.width < 220)
    #expect(levels.contains { $0.kind == .picture && $0.rect.isClose(to: photo, within: 3) })
    let above = SmartSelect.levels(at: CGPoint(x: 90, y: 100), in: boxes, window: nil)
    #expect(above[SmartSelect.likely(above)].kind == .picture)
}

@Test func borderlessHeaderStaysSeparateFromPageAndKeepsItsControls() {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.3, alpha: 1))
        for x in [20, 200, 470, 520] {
            for i in 0..<4 { context.fill(CGRect(x: x + i * 9, y: 17, width: 6, height: 20)) }
        }
        context.fill(CGRect(x: 60, y: 82, width: 170, height: 20))
    }
    let boxes = seen(image)
    let header = SmartSelect.levels(at: CGPoint(x: 12, y: 6), in: boxes, window: nil)
    #expect(header.contains { $0.rect.width == 600 && (50...60).contains($0.rect.height) })
    let link = SmartSelect.levels(at: CGPoint(x: 208, y: 23), in: boxes, window: nil)
    #expect(link.first.map { $0.rect.width < 80 } == true)
}

@Test func panelConnectedToHeaderCanBePickedByItsEmptyMargin() {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 40))
        context.fill(CGRect(x: 30, y: 40, width: 150, height: 114))
        // A decoration touching the lower corner extends the bottom rule.
        context.fill(CGRect(x: 180, y: 154, width: 25, height: 30))
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 60, y: 80, width: 84, height: 26))
    }
    let boxes = seen(image)
    #expect(boxes.contains { $0.rect.isClose(to: CGRect(x: 30, y: 40, width: 150, height: 114), within: 3) })
}

@Test func clippedCardsEndAtFloatingFooterEvenWithOpenBottomEdges() {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.45, alpha: 1))
        for x in [32, 212, 392] {
            context.fill(CGRect(x: x, y: 140, width: 155, height: 1))
            for side in [x, x + 154] { context.fill(CGRect(x: side, y: 143, width: 1, height: 102)) }
        }
        context.setFillColor(CGColor(gray: 0.8, alpha: 1))
        context.fill(CGRect(x: 0, y: 245, width: 600, height: 55))
    }
    let boxes = seen(image)
    #expect(boxes.contains { $0.rect.isClose(to: CGRect(x: 212, y: 140, width: 155, height: 105), within: 3) })
    #expect(!boxes.contains { $0.rect.minY >= 139 && $0.rect.minY <= 142 && $0.rect.maxY > 245 })
}

@Test func checklistKeepsEachMarkerWithItsOwnLine() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for y in [70, 96, 122] {
            context.fillEllipse(in: CGRect(x: 30, y: y + 3, width: 9, height: 9))
            for i in 0..<28 { context.fill(CGRect(x: 55 + i * 9, y: y, width: 6, height: 15)) }
        }
    }
    let boxes = seen(image)
    let levels = SmartSelect.levels(at: CGPoint(x: 150, y: 102), in: boxes, window: nil)
    try #require(!levels.isEmpty)
    let row = levels[SmartSelect.likely(levels)].rect
    #expect(row.contains(CGPoint(x: 34, y: 103)))
    #expect(row.maxY < 122 && row.minY > 85)
}

@Test func spaceBetweenDisplayWordsStillSelectsTheHeading() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        // Draw two words in thick H-shaped strokes. A row of filled rectangles is a toolbar.
        for start in [46, 234] {
            for i in 0..<4 {
                let x = start + i * 41
                context.fill(CGRect(x: x, y: 58, width: 9, height: 55))
                context.fill(CGRect(x: x + 26, y: 58, width: 9, height: 55))
                context.fill(CGRect(x: x, y: 80, width: 35, height: 10))
            }
        }
    }
    let boxes = seen(image)
    let levels = SmartSelect.levels(at: CGPoint(x: 218, y: 80), in: boxes, window: nil)
    try #require(!levels.isEmpty)
    #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: CGRect(x: 46, y: 58, width: 346, height: 55), within: 3), "\(boxes)")
}

@Test func bannerCaptionCombinesOnlyAlignedLinesAndLeavesThumbnailWhole() {
    let banner = CGRect(x: 0, y: 80, width: 900, height: 310)
    let heading = CGRect(x: 24, y: 100, width: 240, height: 48)
    let second = CGRect(x: 25, y: 160, width: 340, height: 47)
    let label = CGRect(x: 24, y: 240, width: 180, height: 14)
    let words = [heading, second, label, CGRect(x: 660, y: 234, width: 118, height: 15)]
    let found = Pictures.overlays(words, in: banner)
    #expect(found.contains { $0.rect == heading.union(second) })
    #expect(found.contains { $0.rect == label })
    #expect(!found.contains { $0.rect.intersects(label) && $0.rect.intersects(heading) })
    let inset = CGRect(x: 54, y: 146, width: 140, height: 38)
    #expect(Pictures.overlays([heading, inset], in: banner).map(\.rect) == [heading.union(inset)])
    let thumbnail = CGRect(x: 10, y: 180, width: 224, height: 104)
    #expect(Pictures.overlays(words, in: thumbnail).isEmpty)
}

@Test func wideButtonOnLargePhotoIsNotMistakenForAStripOfBackground() throws {
    let button = CGRect(x: 126, y: 180, width: 248, height: 40)
    let image = canvas { context in
        grain(context, CGRect(x: 0, y: 0, width: 600, height: 300), base: 0.45)
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.fill(button)
    }
    let levels = SmartSelect.levels(at: CGPoint(x: 210, y: 200), in: seen(image), window: nil)
    try #require(!levels.isEmpty)
    #expect(levels[SmartSelect.likely(levels)].rect.isClose(to: button, within: 3))
}

@Test func adaptiveExportRemovesOnlyThePageOutsideMatchingRoundedCorners() throws {
    var frame = CaptureFrame(.adaptive)
    func card(_ bounds: CGRect, radius: CGFloat, extra: Bool = false) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: 0.3, alpha: 1))
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.fillPath()
            if extra { context.fill(CGRect(x: 2, y: 80, width: 4, height: 6)) }
        }
    }
    for bounds in [CGRect(x: 0, y: 0, width: 599, height: 300), CGRect(x: 26, y: 12, width: 568, height: 276)] {
        let fit = try #require(frame.roundedSubject(in: card(bounds, radius: 12)))
        #expect(fit.rect == bounds)
        #expect(abs(fit.radius - 12) <= 2)
        #expect(frame.roundedSubject(in: card(bounds, radius: 0)) == nil)
    }
    let inset = CGRect(x: 12, y: 12, width: 576, height: 276)
    #expect(frame.roundedSubject(in: card(inset, radius: 12, extra: true)) == nil)
    frame.rounding = 0
    #expect(frame.roundedSubject(in: card(inset, radius: 12)) == nil)
}

@Test func exportClearsThePageAndClippedDividerButKeepsWhiteDetailsAndOutsideMarks() throws {
    let bounds = CGRect(x: 24, y: 16, width: 564, height: 272)
    func photo(radius: CGFloat, mark: Bool = false) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: 0.9, alpha: 1))
            context.fill(CGRect(x: 24, y: 0, width: 576, height: 2))
            context.setFillColor(CGColor(gray: 0.3, alpha: 1))
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.fillPath()
            if mark { context.fill(CGRect(x: 4, y: 80, width: 6, height: 6)) }
            context.setFillColor(CGColor(gray: 1, alpha: 1))
            context.fill(CGRect(x: 120, y: 108, width: 36, height: 20))
        }
    }
    for style in [CaptureFrame.Background.adaptive, .transparent] {
        var frame = CaptureFrame(style)
        for radius: CGFloat in [0, 12] {
            let image = photo(radius: radius)
            let cut = try #require(frame.exportCutout(in: image))
            #expect(cut.rect == bounds)
            let data = try #require(cut.image.dataProvider?.data)
            let pixels = try #require(CFDataGetBytePtr(data))
            #expect(pixels[3] == (radius > 0 ? 0 : 255))
            let white = 100 * cut.image.bytesPerRow + 100 * 4
            #expect((0..<4).allSatisfy { pixels[white + $0] == 255 })
            #expect(frame.exportCutout(in: photo(radius: radius, mark: true)) == nil)
            #expect(frame.selectionCutout(in: image) == nil)
        }
        frame.rounding = 0
        #expect(frame.exportCutout(in: photo(radius: 12)) == nil)
    }
}

@Test func clippedBottomAndRightEdgesDoNotLeaveSquarePageCornersOnDrop() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.addPath(CGPath(roundedRect: CGRect(x: 0, y: 0, width: 601, height: 302),
                               cornerWidth: 12, cornerHeight: 12, transform: nil))
        context.fillPath()
    }
    let cut = try #require(CaptureFrame(.adaptive).exportCutout(in: image))
    let data = try #require(cut.image.dataProvider?.data)
    let pixels = try #require(CFDataGetBytePtr(data))
    for x in [0, image.width - 1] {
        for y in [0, image.height - 1] {
            #expect(pixels[y * cut.image.bytesPerRow + x * 4 + 3] == 0)
        }
    }
}

@Test func darkPhotoDoesNotTurnItsSolidLightBorderTransparent() throws {
    let image = canvas { context in
        let bounds = CGRect(x: 0, y: 0, width: 600, height: 300)
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.addPath(CGPath(roundedRect: bounds, cornerWidth: 12, cornerHeight: 12, transform: nil))
        context.fillPath()
        context.setFillColor(CGColor(gray: 0, alpha: 1))
        context.addPath(CGPath(roundedRect: bounds.insetBy(dx: 2, dy: 2), cornerWidth: 10, cornerHeight: 10, transform: nil))
        context.fillPath()
    }
    let cut = try #require(CaptureFrame(.adaptive).exportCutout(in: image))
    let data = try #require(cut.image.dataProvider?.data)
    let pixels = try #require(CFDataGetBytePtr(data))
    let border = cut.image.bytesPerRow + 10 * 4
    #expect(pixels[border + 3] == 255)
    #expect(pixels[border] == pixels[100 * 4])
    // A drag ended one pixel early on the right and two early at the bottom.
    let tight = try #require(image.cropping(to: CGRect(x: 0, y: 0, width: 599, height: 298)))
    let restored = try #require(CaptureFrame(.adaptive).exportCutout(in: tight))
    try #require(restored.image.width == image.width && restored.image.height == image.height)
    let fixed = try #require(restored.image.dataProvider?.data)
    let result = try #require(CFDataGetBytePtr(fixed))
    for y in 0..<image.height {
        let start = y * restored.image.bytesPerRow
        #expect((0..<image.width).allSatisfy { result[start + $0 * 4 + 3] == pixels[y * cut.image.bytesPerRow + $0 * 4 + 3] })
    }
    for (x, y) in [(0, 100), (100, 0), (599, 100), (100, 299), (598, 100), (100, 298), (100, 297)] {
        let i = y * restored.image.bytesPerRow + x * 4
        #expect((0..<4).allSatisfy { result[i + $0] == pixels[i + $0] })
    }
}

@Test func retinaSelectionKeepsTheEntireCardBeforeACropCanLosePhotoRows() throws {
    let bounds = CGRect(x: 21, y: 20, width: 553, height: 254)
    func screen(radius: CGFloat = 12, extra: Bool = false) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: 0.9, alpha: 1))
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.fillPath()
            context.setFillColor(CGColor(gray: 0.25, alpha: 1))
            context.addPath(CGPath(roundedRect: bounds.insetBy(dx: 2, dy: 2), cornerWidth: radius - 2,
                                   cornerHeight: radius - 2, transform: nil))
            context.fillPath()
            if extra { context.fill(CGRect(x: 16, y: 80, width: 3, height: 4)) }
        }
    }
    let size = CGSize(width: 300, height: 150)
    let exact = CGRect(x: 10.5, y: 10, width: 276.5, height: 127)
    let image = screen()
    // The top and both sides cut through the rim. The bottom also loses two rows of photo.
    let tight = CGRect(x: 11, y: 11, width: 275, height: 124)
    for candidate in [tight, exact.integral, exact.insetBy(dx: -2, dy: -2)] {
        let card = try #require(SmartSelect.card(near: candidate, in: image, screen: size))
        #expect(card.rect == exact)
        #expect(abs(card.radius - 6) < 1)
    }
    #expect(SmartSelect.card(near: tight, in: screen(extra: true), screen: size) == nil)
    #expect(SmartSelect.card(near: tight, in: screen(radius: 2), screen: size) == nil)
    #expect(SmartSelect.card(near: exact.insetBy(dx: 8, dy: 5), in: image, screen: size) == nil)
}

@Test func missingOppositeBordersMatchTheWholeCardEvenWithPageOnTheOtherSides() throws {
    let bounds = CGRect(x: 12, y: 12, width: 576, height: 276)
    let page = canvas { context in
        context.setFillColor(CGColor(gray: 0.9, alpha: 1))
        context.addPath(CGPath(roundedRect: bounds, cornerWidth: 12, cornerHeight: 12, transform: nil))
        context.fillPath()
        // Pale photo pixels can look exactly like a blend of the rim and page.
        context.setFillColor(CGColor(gray: 0.97, alpha: 1))
        context.addPath(CGPath(roundedRect: bounds.insetBy(dx: 2, dy: 2), cornerWidth: 10, cornerHeight: 10, transform: nil))
        context.fillPath()
    }
    let frame = CaptureFrame(.adaptive)
    let whole = try #require(frame.exportCutout(in: page))
    let expected = try #require(whole.image.dataProvider?.data)
    let bytes = try #require(CFDataGetBytePtr(expected))
    for crop in [bounds.insetBy(dx: -1, dy: 2), bounds.insetBy(dx: 2, dy: -1)] {
        let tight = try #require(page.cropping(to: crop))
        let cut = try #require(frame.exportCutout(in: tight))
        try #require(cut.image.width == whole.image.width && cut.image.height == whole.image.height)
        let data = try #require(cut.image.dataProvider?.data)
        let pixels = try #require(CFDataGetBytePtr(data))
        for y in 0..<cut.image.height {
            let row = UnsafeBufferPointer(start: pixels + y * cut.image.bytesPerRow, count: cut.image.width * 4)
            let reference = UnsafeBufferPointer(start: bytes + y * whole.image.bytesPerRow, count: row.count)
            #expect(row.elementsEqual(reference))
        }
    }
}

@Test func adaptiveGridClearsOnlyThePageBetweenCardsAndKeepsWhiteText() throws {
    func grid(mark: Bool) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: 0.25, alpha: 1))
            for rect in [CGRect(x: 12, y: 12, width: 280, height: 276),
                         CGRect(x: 304, y: 12, width: 284, height: 132),
                         CGRect(x: 304, y: 156, width: 136, height: 130),
                         CGRect(x: 452, y: 156, width: 136, height: 130)] {
                context.addPath(CGPath(roundedRect: rect, cornerWidth: 12, cornerHeight: 12, transform: nil))
                context.fillPath()
            }
            if mark { context.fill(CGRect(x: 296, y: 100, width: 3, height: 5)) }
            context.setFillColor(CGColor(gray: 1, alpha: 1))
            context.fill(CGRect(x: 60, y: 36, width: 40, height: 8))
        }
    }
    let frame = CaptureFrame(.adaptive)
    let cut = try #require(frame.exportCutout(in: grid(mark: false)))
    #expect(cut.rect == CGRect(x: 12, y: 12, width: 576, height: 276))
    let data = try #require(cut.image.dataProvider?.data)
    let pixels = try #require(CFDataGetBytePtr(data))
    func alpha(_ x: Int, _ y: Int) -> UInt8 { pixels[(y - 12) * cut.image.bytesPerRow + (x - 12) * 4 + 3] }
    #expect(alpha(298, 70) == 0 && alpha(410, 150) == 0 && alpha(446, 200) == 0)
    #expect(alpha(70, 40) == 255 && alpha(310, 80) == 255 && alpha(490, 260) == 255)
    #expect(frame.exportCutout(in: grid(mark: true)) == nil)
}

@Test func selectionRemovesPageTintFromRetinaEdgesWithoutErasingMatchingInteriorPixels() throws {
    let bounds = CGRect(x: 24, y: 40, width: 240, height: 96)
    let frame = CaptureFrame.selection(ScreenBox(bounds, .surface))
    func pick(radius: CGFloat, badge: Bool = false) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: 0.2, alpha: 1))
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.fillPath()
            if badge { context.fill(CGRect(x: bounds.minX, y: bounds.minY, width: 6, height: 6)) }
            context.setFillColor(CGColor(gray: 1, alpha: 1))
            context.fill(CGRect(x: bounds.midX, y: bounds.midY, width: 8, height: 8))
        }.cropping(to: bounds)!
    }
    let (cut, radius) = try #require(frame.selectionCutout(in: pick(radius: 24)))
    #expect(abs(radius - 24) <= 2)
    let data = try #require(cut.dataProvider?.data)
    let pixels = try #require(CFDataGetBytePtr(data))
    func alpha(_ x: Int, _ y: Int) -> UInt8 { pixels[y * cut.bytesPerRow + x * 4 + 3] }
    #expect(alpha(0, 0) == 0 && alpha(239, 95) == 0)
    #expect(alpha(124, 52) == 255)
    let edge = try #require((0..<24).first { (1...254).contains(alpha($0, 6)) })
    #expect(pixels[6 * cut.bytesPerRow + edge * 4] < alpha(edge, 6) / 2)
    // Along a near-horizontal arc, one row can contain many blended pixels.
    for x in 0..<24 where alpha(x, 0) > 10 {
        #expect(pixels[x * 4] < alpha(x, 0) / 2)
    }
    #expect(frame.selectionCutout(in: pick(radius: 0)) == nil)
    #expect(frame.selectionCutout(in: pick(radius: 24, badge: true)) == nil)
    #expect(CaptureFrame().selectionCutout(in: pick(radius: 24)) == nil)
}

@Test func automaticRoundingOnlyClipsEmptyCornersAndRespectsSquareOverrides() {
    let plain = canvas { _ in }
    var frame = CaptureFrame(.adaptive)
    func radius(_ image: CGImage) -> CGFloat { frame.radius(shortSide: CGFloat(image.height), in: image) }
    #expect(radius(plain) > 0)
    for x in [0, plain.width - 1] {
        for y in [0, plain.height - 1] {
            let marked = canvas { context in
                context.setFillColor(CGColor(gray: 0, alpha: 1))
                context.fill(CGRect(x: x, y: y, width: 1, height: 1))
            }
            #expect(radius(marked) == 0)
        }
    }
    let cutout = canvas { $0.clear(CGRect(x: 0, y: 0, width: 12, height: 12)) }
    #expect(radius(cutout) == 0)
    frame.rounding = 0
    #expect(radius(plain) == 0)
    frame.rounding = nil
    frame.insetShare = 0
    #expect(radius(plain) == 0)
    for background in [CaptureFrame.Background.clean, .transparent, .studio] {
        frame = CaptureFrame(background)
        #expect(radius(plain) == 0)
    }
}

@Test func softShadowDoesNotBecomeAnOpaqueHaloAroundAPaleControl() throws {
    let bounds = CGRect(x: 24, y: 26, width: 260, height: 128)
    func badge(dark: Bool, extra: Bool = false) -> CGImage {
        canvas { context in
            let paper: CGFloat = dark ? 0 : 1
            context.setFillColor(gray: paper, alpha: 1)
            context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
            context.saveGState()
            context.setShadow(offset: CGSize(width: 0, height: 4), blur: 12, color: CGColor(gray: 1 - paper, alpha: 0.1))
            context.setFillColor(gray: dark ? 0.1 : 0.9, alpha: 1)
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: 32, cornerHeight: 32, transform: nil))
            context.fillPath()
            context.restoreGState()
            // The bottom of a blurred outline can fade over two extra rows.
            for (row, shade) in [0.92, 0.94].enumerated() {
                context.setFillColor(gray: dark ? 1 - shade : shade, alpha: 1)
                context.fill(CGRect(x: 56, y: 154 + row, width: 196, height: 1))
            }
            context.setFillColor(gray: paper, alpha: 1)
            context.addPath(CGPath(roundedRect: bounds.insetBy(dx: 2, dy: 2), cornerWidth: 30, cornerHeight: 30, transform: nil))
            context.fillPath()
            context.setFillColor(gray: 1 - paper, alpha: 1)
            context.fill(CGRect(x: 130, y: 65, width: 12, height: 55))
            if extra { context.fill(CGRect(x: 5, y: 65, width: 6, height: 10)) }
        }.cropping(to: CGRect(x: 0, y: 0, width: 306, height: 180))!
    }
    for dark in [false, true] {
        let frame = CaptureFrame(.adaptive)
        let source = badge(dark: dark)
        let cut = try #require(frame.exportCutout(in: source))
        #expect(cut.rect == bounds)
        let selection = try #require(frame.selectionCutout(in: source))
        let saved = try #require(frame.exportCutout(in: selection.image))
        #expect(saved.rect == cut.rect)
        #expect(CFEqual(saved.image.dataProvider?.data, cut.image.dataProvider?.data))
        let data = try #require(selection.image.dataProvider?.data)
        let bytes = try #require(CFDataGetBytePtr(data))
        func pixel(_ x: Int, _ y: Int) -> UnsafePointer<UInt8> {
            bytes + y * selection.image.bytesPerRow + x * 4
        }
        #expect(pixel(18, 90)[3] == 0 && pixel(130, 160)[3] == 0)
        #expect(pixel(70, 90)[3] == 255 && pixel(70, 90)[0] == (dark ? 0 : 255))
        #expect(pixel(135, 90)[3] == 255 && pixel(135, 90)[0] == (dark ? 255 : 0))
        #expect((25..<54).count { y in (22..<54).contains { x in (1...254).contains(pixel(x, y)[3]) } } > 15)
        #expect(frame.exportCutout(in: badge(dark: dark, extra: true)) == nil)
        #expect(CaptureFrame().exportCutout(in: source) == nil)
    }
}

@Test func softShadowFollowsARecessInsteadOfCoveringItWithPagePixels() throws {
    let image = canvas { context in
        context.setShadow(offset: CGSize(width: 0, height: 4), blur: 12, color: CGColor(gray: 0, alpha: 0.1))
        context.setFillColor(gray: 0.25, alpha: 1)
        context.addRects([CGRect(x: 24, y: 26, width: 180, height: 128),
                          CGRect(x: 204, y: 26, width: 80, height: 54)])
        context.fillPath()
    }.cropping(to: CGRect(x: 0, y: 0, width: 306, height: 180))!
    let selection = try #require(CaptureFrame(.adaptive).selectionCutout(in: image))
    let data = try #require(selection.image.dataProvider?.data)
    let bytes = try #require(CFDataGetBytePtr(data))
    func alpha(_ x: Int, _ y: Int) -> UInt8 { bytes[y * selection.image.bytesPerRow + x * 4 + 3] }
    #expect(alpha(240, 60) == 255)
    #expect(alpha(240, 110) == 0)
    #expect((1...254).contains(alpha(204, 110)))
}

@Test func avatarCutoutKeepsTheBadgeAndEnclosedPageColors() throws {
    let frame = CaptureFrame(.adaptive)
    func avatar(square: Bool) -> CGImage {
        let image = canvas { context in
            context.setFillColor(CGColor(gray: 0.25, alpha: 1))
            let face = CGRect(x: 4, y: 8, width: 72, height: 72)
            if square { context.fill(face) } else { context.fillEllipse(in: face) }
            context.setFillColor(CGColor(gray: 1, alpha: 1))
            context.fillEllipse(in: CGRect(x: 52, y: 0, width: 32, height: 32))
            context.fill(CGRect(x: 32, y: 36, width: 16, height: 16))
            context.setFillColor(CGColor(gray: 0.1, alpha: 1))
            context.fillEllipse(in: CGRect(x: 56, y: 4, width: 24, height: 24))
        }
        return image.cropping(to: CGRect(x: 0, y: 0, width: 84, height: 84))!
    }
    let cut = try #require(frame.avatarCutout(in: avatar(square: false)))
    let mask = try #require(CGContext(data: nil, width: cut.width, height: cut.height, bitsPerComponent: 8,
                                      bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
    mask.draw(cut, in: CGRect(x: 0, y: 0, width: cut.width, height: cut.height))
    let bytes = try #require(mask.data).assumingMemoryBound(to: UInt8.self)
    func alpha(_ x: Int, _ y: Int) -> UInt8 { bytes[y * mask.bytesPerRow + x * 4 + 3] }
    #expect(alpha(0, 0) == 0)
    #expect(alpha(54, 16) == 0)
    #expect(alpha(68, 16) == 255)
    #expect((56..<80).contains { (1...254).contains(alpha($0, 5)) })
    #expect(alpha(40, 44) == 255)
    #expect(frame.avatarCutout(in: avatar(square: true)) == nil)
}
