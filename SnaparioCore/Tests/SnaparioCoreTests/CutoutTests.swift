import CoreGraphics
import Testing
@testable import SnaparioCore

private extension CGContext {
    func fill(_ rect: CGRect, gray: CGFloat, radius: CGFloat = 0) {
        setFillColor(CGColor(gray: gray, alpha: 1))
        addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
        fillPath()
    }
}

/// A picture's pixels, copied, since a crop can share the whole picture's memory.
private struct Drawn {
    let width: Int
    let height: Int
    let bytes: [UInt8]

    init(_ image: CGImage) throws {
        width = image.width
        height = image.height
        bytes = try #require(image.rgbaBytes(width: image.width, height: image.height, space: image.colorSpace))
    }

    func red(_ x: Int, _ y: Int) -> Int { Int(bytes[(y * width + x) * 4]) }
    func alpha(_ x: Int, _ y: Int) -> Int { Int(bytes[(y * width + x) * 4 + 3]) }
    func colour(_ x: Int, _ y: Int) -> [UInt8] { Array(bytes[(y * width + x) * 4..<(y * width + x) * 4 + 4]) }
    var cornersAreClear: Bool { [0, width - 1].allSatisfy { x in [0, height - 1].allSatisfy { alpha(x, $0) == 0 } } }
}

@Test func everyBackgroundRemovesOnlyThePageOutsideMatchingRoundedCorners() throws {
    func card(_ bounds: CGRect, radius: CGFloat, extra: Bool = false) -> CGImage {
        canvas { context in
            context.fill(bounds, gray: 0.3, radius: radius)
            if extra { context.fill(CGRect(x: 2, y: 80, width: 4, height: 6)) }
        }
    }
    for bounds in [CGRect(x: 0, y: 0, width: 599, height: 300), CGRect(x: 26, y: 12, width: 568, height: 276)] {
        let fit = try #require(Card.find(in: card(bounds, radius: 12))?.first)
        #expect(fit.rect == bounds)
        #expect(abs(fit.radius - 12) <= 2)
        #expect(Card.find(in: card(bounds, radius: 0)) == nil)
    }
    let inset = CGRect(x: 12, y: 12, width: 576, height: 276)
    #expect(Card.find(in: card(inset, radius: 12, extra: true)) == nil)
    // The page in the corners is never part of the picture, whatever it is put on.
    for background in CaptureFrame.Background.allCases {
        var frame = CaptureFrame(background)
        #expect(frame.exportCutout(in: card(inset, radius: 12)) != nil, "\(background)")
        #expect(frame.selectionCutout(in: card(inset, radius: 12)) != nil, "\(background)")
        frame.rounding = 0
        #expect(frame.exportCutout(in: card(inset, radius: 12)) == nil)
    }
}

@Test func exportClearsThePageAndClippedDividerButKeepsWhiteDetailsAndOutsideMarks() throws {
    let bounds = CGRect(x: 24, y: 16, width: 564, height: 272)
    func photo(radius: CGFloat, mark: Bool = false) -> CGImage {
        canvas { context in
            context.fill(CGRect(x: 24, y: 0, width: 576, height: 2), gray: 0.9)
            context.fill(bounds, gray: 0.3, radius: radius)
            if mark { context.fill(CGRect(x: 4, y: 80, width: 6, height: 6)) }
            context.fill(CGRect(x: 120, y: 108, width: 36, height: 20), gray: 1)
        }
    }
    for style in [CaptureFrame.Background.adaptive, .transparent] {
        var frame = CaptureFrame(style)
        for radius: CGFloat in [0, 12] {
            let image = photo(radius: radius)
            let cut = try #require(frame.exportCutout(in: image))
            #expect(cut.rect == bounds)
            let drawn = try Drawn(cut.image)
            #expect(drawn.alpha(0, 0) == (radius > 0 ? 0 : 255))
            #expect(drawn.colour(100, 100) == [255, 255, 255, 255])
            #expect(frame.exportCutout(in: photo(radius: radius, mark: true)) == nil)
            #expect(frame.selectionCutout(in: image) == nil)
        }
        frame.rounding = 0
        #expect(frame.exportCutout(in: photo(radius: 12)) == nil)
    }
}

@Test func clippedBottomAndRightEdgesDoNotLeaveSquarePageCornersOnDrop() throws {
    let image = canvas { $0.fill(CGRect(x: 0, y: 0, width: 601, height: 302), gray: 0.9, radius: 12) }
    let cut = try #require(CaptureFrame(.adaptive).exportCutout(in: image))
    let drawn = try Drawn(cut.image)
    for x in [0, image.width - 1] { for y in [0, image.height - 1] { #expect(drawn.alpha(x, y) == 0) } }
}

/// A photo with a thin line round it and round corners, filling a page of 600 by 300.
private func lined(page: CGFloat = 1, line: CGColor = CGColor(gray: 0.9, alpha: 1), width: CGFloat = 2,
                   inside: CGFloat = 0, sky: CGFloat = 0) -> CGImage {
    canvas { context in
        let bounds = CGRect(x: 0, y: 0, width: 600, height: 300)
        context.fill(bounds, gray: page)
        context.setFillColor(line)
        context.addPath(CGPath(roundedRect: bounds, cornerWidth: 12, cornerHeight: 12, transform: nil))
        context.fillPath()
        let photo = bounds.insetBy(dx: width, dy: width)
        context.addPath(CGPath(roundedRect: photo, cornerWidth: 12 - width, cornerHeight: 12 - width, transform: nil))
        context.clip()
        context.fill(photo, gray: inside)
        // A pale sky the colour of the line, touching it along the top.
        context.setFillColor(line)
        context.fill(CGRect(x: 0, y: 0, width: 600, height: sky))
    }
}

/// A page sets a photo off with a thin grey line. On a backdrop of its own that line, and the white
/// page round its corners, looked like a bad cut (a photo on 24ur.com, December 2026).
@Test func photoLosesThePagesHairline() throws {
    let frame = CaptureFrame(.studio)
    let inner = CGRect(x: 2, y: 2, width: 596, height: 296)
    // Light line on white and dark line on black: it goes, with the page in the corners.
    for image in [lined(), lined(page: 0.1, line: CGColor(gray: 0.2, alpha: 1), inside: 0.8)] {
        let cut = try #require(frame.exportCutout(in: image))
        #expect(cut.rect == inner)
        let drawn = try Drawn(cut.image)
        let photo = try Drawn(image).red(300, 150)
        #expect(drawn.alpha(0, 0) == 0 && drawn.alpha(drawn.width - 1, 0) == 0)
        #expect(drawn.red(300, 0) == photo && drawn.alpha(300, 0) == 255)
        // No pixel of the line is left, also where the corners blend.
        let left = stride(from: 0, to: drawn.bytes.count, by: 4).filter {
            abs(Int(drawn.bytes[$0]) - photo * Int(drawn.bytes[$0 + 3]) / 255) > 3
        }
        #expect(left.isEmpty)
    }
    // A pale sky touching the line stays; only the line comes off.
    #expect(frame.exportCutout(in: lined(sky: 40))?.rect == inner)
    // A selection keeps the coordinates and makes the line see-through.
    let selection = try #require(frame.selectionCutout(in: lined()))
    #expect(selection.image.width == 600 && abs(selection.radius - 10) < 1)
    let picked = try Drawn(selection.image)
    #expect([0, 1, 2].map { picked.alpha(300, $0) } == [0, 0, 255] && picked.red(300, 2) == 0)
}

/// A drag that ended one pixel early on the right and cut the bottom line off gives the same
/// photo, with corners as round, though only the top left one is whole.
@Test func hairlineComesOffAPhotoDraggedShort() throws {
    let frame = CaptureFrame(.studio)
    let whole = try #require(frame.exportCutout(in: lined()))
    let tight = try #require(lined().cropping(to: CGRect(x: 0, y: 0, width: 599, height: 298)))
    let early = try #require(frame.exportCutout(in: tight))
    #expect(early.rect == whole.rect)
    let expected = try Drawn(whole.image).bytes
    let found = try Drawn(early.image).bytes
    let same = found.count == expected.count && zip(found, expected).allSatisfy { abs(Int($0) - Int($1)) <= 1 }
    #expect(same)
}

@Test func cardsFocusRingsAndWideFramesKeepTheirLines() throws {
    let ring = CGColor(srgbRed: 0, green: 0.48, blue: 1, alpha: 1)
    for kept in [lined(inside: 0.98), lined(line: ring), lined(width: 8)] {
        let cut = try #require(CaptureFrame(.studio).exportCutout(in: kept))
        #expect(cut.rect == CGRect(x: 0, y: 0, width: 600, height: 300))
        let drawn = try Drawn(cut.image)
        #expect(drawn.alpha(300, 0) == 255 && drawn.colour(300, 0) != drawn.colour(300, 150))
    }
}

@Test func retinaSelectionKeepsTheEntireCardBeforeACropCanLosePhotoRows() throws {
    let bounds = CGRect(x: 21, y: 20, width: 553, height: 254)
    func screen(radius: CGFloat = 12, extra: Bool = false) -> CGImage {
        canvas { context in
            context.fill(bounds, gray: 0.9, radius: radius)
            context.fill(bounds.insetBy(dx: 2, dy: 2), gray: 0.25, radius: radius - 2)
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
        context.fill(bounds, gray: 0.9, radius: 12)
        // Pale photo pixels can look exactly like a blend of the rim and page.
        context.fill(bounds.insetBy(dx: 2, dy: 2), gray: 0.97, radius: 10)
    }
    let frame = CaptureFrame(.adaptive)
    let expected = try #require(frame.exportCutout(in: page))
    let whole = try Drawn(expected.image)
    for crop in [bounds.insetBy(dx: -1, dy: 2), bounds.insetBy(dx: 2, dy: -1)] {
        let tight = try #require(page.cropping(to: crop))
        let cut = try #require(frame.exportCutout(in: tight))
        let drawn = try Drawn(cut.image)
        let same = drawn.width == whole.width && drawn.bytes == whole.bytes
        #expect(same)
    }
}

@Test func adaptiveGridClearsOnlyThePageBetweenCardsAndKeepsWhiteText() throws {
    func grid(mark: Bool) -> CGImage {
        canvas { context in
            for rect in [CGRect(x: 12, y: 12, width: 280, height: 276), CGRect(x: 304, y: 12, width: 284, height: 132),
                         CGRect(x: 304, y: 156, width: 136, height: 130), CGRect(x: 452, y: 156, width: 136, height: 130)] {
                context.fill(rect, gray: 0.25, radius: 12)
            }
            if mark { context.fill(CGRect(x: 296, y: 100, width: 3, height: 5)) }
            context.fill(CGRect(x: 60, y: 36, width: 40, height: 8), gray: 1)
        }
    }
    let frame = CaptureFrame(.adaptive)
    let cut = try #require(frame.exportCutout(in: grid(mark: false)))
    #expect(cut.rect == CGRect(x: 12, y: 12, width: 576, height: 276))
    let drawn = try Drawn(cut.image)
    func alpha(_ x: Int, _ y: Int) -> Int { drawn.alpha(x - 12, y - 12) }
    #expect(alpha(298, 70) == 0 && alpha(410, 150) == 0 && alpha(446, 200) == 0)
    #expect(alpha(70, 40) == 255 && alpha(310, 80) == 255 && alpha(490, 260) == 255)
    #expect(frame.exportCutout(in: grid(mark: true)) == nil)
}

@Test func selectionRemovesPageTintFromRetinaEdgesWithoutErasingMatchingInteriorPixels() throws {
    let bounds = CGRect(x: 24, y: 40, width: 240, height: 96)
    let frame = CaptureFrame.selection(ScreenBox(bounds, .surface))
    func pick(radius: CGFloat, badge: Bool = false) -> CGImage {
        canvas { context in
            context.fill(bounds, gray: 0.2, radius: radius)
            if badge { context.fill(CGRect(x: bounds.minX, y: bounds.minY, width: 6, height: 6)) }
            context.fill(CGRect(x: bounds.midX, y: bounds.midY, width: 8, height: 8), gray: 1)
        }.cropping(to: bounds)!
    }
    let (cut, radius) = try #require(frame.selectionCutout(in: pick(radius: 24)))
    #expect(abs(radius - 24) <= 2)
    let drawn = try Drawn(cut)
    #expect(drawn.alpha(0, 0) == 0 && drawn.alpha(239, 95) == 0)
    #expect(drawn.alpha(124, 52) == 255)
    let edge = try #require((0..<24).first { (1...254).contains(drawn.alpha($0, 6)) })
    #expect(drawn.red(edge, 6) < drawn.alpha(edge, 6) / 2)
    // Along a near-horizontal arc, one row can contain many blended pixels.
    for x in 0..<24 where drawn.alpha(x, 0) > 10 { #expect(drawn.red(x, 0) < drawn.alpha(x, 0) / 2) }
    #expect(frame.selectionCutout(in: pick(radius: 0)) == nil)
    #expect(frame.selectionCutout(in: pick(radius: 24, badge: true)) == nil)
}

@Test func automaticRoundingOnlyClipsEmptyCornersAndRespectsSquareOverrides() {
    let plain = canvas { _ in }
    var frame = CaptureFrame(.adaptive)
    func radius(_ image: CGImage) -> CGFloat { frame.radius(shortSide: CGFloat(image.height), in: image) }
    #expect(radius(plain) > 0)
    for x in [0, plain.width - 1] {
        for y in [0, plain.height - 1] {
            #expect(radius(canvas { $0.fill(CGRect(x: x, y: y, width: 1, height: 1), gray: 0) }) == 0)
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

@Test(arguments: [false, true])
func softShadowDoesNotBecomeAnOpaqueHaloAroundAPaleControl(dark: Bool) throws {
    let bounds = CGRect(x: 24, y: 26, width: 260, height: 128)
    func tone(_ gray: CGFloat) -> CGFloat { dark ? 1 - gray : gray }
    func badge(extra: Bool) -> CGImage {
        canvas { context in
            func fill(_ rect: CGRect, _ gray: CGFloat, radius: CGFloat = 0) {
                context.setFillColor(gray: gray, alpha: 1)
                context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
                context.fillPath()
            }
            fill(CGRect(x: 0, y: 0, width: 600, height: 300), tone(1))
            context.saveGState()
            context.setShadow(offset: CGSize(width: 0, height: 4), blur: 12, color: CGColor(gray: tone(0), alpha: 0.1))
            fill(bounds, dark ? 0.1 : 0.9, radius: 32)
            context.restoreGState()
            // The bottom of a blurred outline can fade over two extra rows.
            fill(CGRect(x: 56, y: 154, width: 196, height: 1), tone(0.92))
            fill(CGRect(x: 56, y: 155, width: 196, height: 1), tone(0.94))
            fill(bounds.insetBy(dx: 2, dy: 2), tone(1), radius: 30)
            fill(CGRect(x: 130, y: 65, width: 12, height: 55), tone(0))
            if extra { fill(CGRect(x: 5, y: 65, width: 6, height: 10), tone(0)) }
        }.cropping(to: CGRect(x: 0, y: 0, width: 306, height: 180))!
    }
    let frame = CaptureFrame(.adaptive)
    let cut = try #require(frame.exportCutout(in: badge(extra: false)))
    #expect(cut.rect == bounds)
    #expect(frame.exportCutout(in: badge(extra: true)) == nil)
    let selection = try #require(frame.selectionCutout(in: badge(extra: false))).image
    let saved = try #require(frame.exportCutout(in: selection)).image
    let same = try Drawn(saved).bytes == Drawn(cut.image).bytes
    #expect(same)
    let drawn = try Drawn(selection)
    #expect(drawn.alpha(18, 90) == 0 && drawn.alpha(130, 160) == 0)
    #expect(drawn.alpha(70, 90) == 255 && drawn.red(70, 90) == (dark ? 0 : 255))
    #expect(drawn.alpha(135, 90) == 255 && drawn.red(135, 90) == (dark ? 255 : 0))
    #expect((25..<54).count { y in (22..<54).contains { x in (1...254).contains(drawn.alpha(x, y)) } } > 15)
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
    let drawn = try Drawn(selection.image)
    #expect(drawn.alpha(240, 60) == 255)
    #expect(drawn.alpha(240, 110) == 0)
    #expect((1...254).contains(drawn.alpha(204, 110)))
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
    let drawn = try Drawn(cut)
    #expect(drawn.alpha(0, 0) == 0)
    #expect(drawn.alpha(54, 16) == 0)
    #expect(drawn.alpha(68, 16) == 255)
    #expect((56..<80).contains { (1...254).contains(drawn.alpha($0, 5)) })
    #expect(drawn.alpha(40, 44) == 255)
    #expect(frame.avatarCutout(in: avatar(square: true)) == nil)
}

/// The photo on top of a card came out with white page corners, square ones below and a sliver
/// of the card's border along its side.
@Test func photoFromTheTopOfACardGetsFourRoundCornersAndNoSliver() throws {
    let image = canvas { context in
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
        context.addPath(CGPath(roundedRect: CGRect(x: 4, y: 0, width: 596, height: 400), cornerWidth: 24, cornerHeight: 24, transform: nil))
        context.clip()
        grain(context, CGRect(x: 4, y: 0, width: 596, height: 300), base: 0.45)
    }
    let edges = try #require(PhotoEdges.find(in: image))
    #expect(edges.rect == CGRect(x: 4, y: 0, width: 596, height: 300))
    #expect(abs(edges.radius - 24) <= 3)
    let cut = try #require(CaptureFrame(.adaptive).exportCutout(in: image)).image
    let drawn = try Drawn(cut)
    #expect(drawn.cornersAreClear)
    #expect(drawn.red(0, 150) < 200)
}

@Test func drawingOrWritingKeepsItsMargin() {
    let drawing = canvas { context in
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 300), gray: 0.95)
        context.fill(CGRect(x: 60, y: 60, width: 534, height: 150), gray: 0.3)
    }
    #expect(PhotoEdges.find(in: drawing) == nil)
    let writing = canvas { context in
        for x in stride(from: 5, to: 590, by: 14) { context.fill(CGRect(x: x, y: 5, width: 5, height: 290), gray: 0.1) }
    }
    #expect(PhotoEdges.find(in: writing) == nil)
}

/// A glass menu pictured alone is grey. It must get the screen's colours inside its own outline
/// only, the right way up, and never show the window lying over it.
@Test func aMenuTakesItsColoursFromTheScreenButKeepsItsOutline() throws {
    let context = try #require(CGContext.rgba(40, 20, space: CGColorSpace(name: CGColorSpace.sRGB)))
    func paint(alpha: CGFloat, _ rect: CGRect) {
        context.clear(rect)
        context.setFillColor(CGColor(srgbRed: 0.5, green: 0.5, blue: 0.5, alpha: alpha))
        context.fill(rect)
    }
    paint(alpha: 1, CGRect(x: 0, y: 0, width: 40, height: 20))
    paint(alpha: 0, CGRect(x: 0, y: 16, width: 4, height: 4))
    paint(alpha: 0.5, CGRect(x: 36, y: 16, width: 4, height: 4))
    let menu = try #require(context.makeImage())
    // The menu lies across the screen's right edge: red above, blue below.
    let screen = canvas { context in
        context.setFillColor(CGColor(srgbRed: 1, green: 0, blue: 0, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 110))
        context.setFillColor(CGColor(srgbRed: 0, green: 0, blue: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 110, width: 600, height: 190))
    }
    func pixels(at x: CGFloat, except covers: [CGRect]) throws -> (Int, Int) -> [UInt8] {
        let image = try #require(menu.coloured(from: screen, at: CGPoint(x: x, y: 100), except: covers))
        let bytes = try #require(image.rgbaBytes(width: 40, height: 20, space: menu.colorSpace))
        return { x, y in Array(bytes[(y * 40 + x) * 4..<(y * 40 + x) * 4 + 4]) }
    }
    let grey = [UInt8](repeating: 128, count: 3) + [255]
    let whole = try pixels(at: 300, except: [])
    #expect(whole(20, 2) == [255, 0, 0, 255] && whole(20, 17) == [0, 0, 255, 255])
    #expect(whole(1, 1) == [0, 0, 0, 0])
    #expect(whole(38, 1)[3] == 128 && whole(38, 1)[1] == 0)
    let covered = try pixels(at: 300, except: [CGRect(x: 290, y: 90, width: 20, height: 15), CGRect(x: 305, y: 95, width: 10, height: 10)])
    #expect(covered(7, 4) == grey && covered(12, 4) == grey)
    #expect(covered(20, 4) == [255, 0, 0, 255] && covered(7, 6) == [255, 0, 0, 255])
    let across = try pixels(at: 580, except: [])
    #expect(across(10, 2) == [255, 0, 0, 255] && across(30, 2) == grey)
}
