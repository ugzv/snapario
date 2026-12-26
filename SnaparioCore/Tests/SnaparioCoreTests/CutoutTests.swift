import CoreGraphics
import Testing
@testable import SnaparioCore

@Test func everyBackgroundRemovesOnlyThePageOutsideMatchingRoundedCorners() throws {
    func card(_ bounds: CGRect, radius: CGFloat, extra: Bool = false) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: 0.3, alpha: 1))
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: radius, cornerHeight: radius, transform: nil))
            context.fillPath()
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

/// A page sets a photo off with a thin grey line. On a backdrop of its own that line, and the white
/// page round its corners, looked like a bad cut (a photo on 24ur.com, December 2026).
@Test func photoLosesThePagesHairlineButCardsAndFramesKeepTheirLines() throws {
    let bounds = CGRect(x: 0, y: 0, width: 600, height: 300)
    func picture(page: CGFloat = 1, line: CGColor = CGColor(gray: 0.9, alpha: 1), width: CGFloat = 2,
                 inside: CGFloat = 0, sky: CGFloat = 0) -> CGImage {
        canvas { context in
            context.setFillColor(CGColor(gray: page, alpha: 1))
            context.fill(bounds)
            context.setFillColor(line)
            context.addPath(CGPath(roundedRect: bounds, cornerWidth: 12, cornerHeight: 12, transform: nil))
            context.fillPath()
            let photo = bounds.insetBy(dx: width, dy: width)
            context.addPath(CGPath(roundedRect: photo, cornerWidth: 12 - width, cornerHeight: 12 - width, transform: nil))
            context.clip()
            context.setFillColor(CGColor(gray: inside, alpha: 1))
            context.fill(photo)
            // A pale sky the colour of the line, touching it along the top.
            context.setFillColor(line)
            context.fill(CGRect(x: 0, y: 0, width: 600, height: sky))
        }
    }
    // A crop can share the whole picture's memory, so read a copy.
    func bytes(_ image: CGImage) throws -> (UnsafePointer<UInt8>, Int, CGContext) {
        let copy = try #require(image.canvas())
        return (UnsafePointer(try #require(copy.data).assumingMemoryBound(to: UInt8.self)), copy.bytesPerRow, copy)
    }
    let frame = CaptureFrame(.studio)

    // Light line on white and dark line on black: it goes, with the page in the corners.
    for image in [picture(), picture(page: 0.1, line: CGColor(gray: 0.2, alpha: 1), inside: 0.8)] {
        let cut = try #require(frame.exportCutout(in: image))
        #expect(cut.rect == bounds.insetBy(dx: 2, dy: 2))
        let (pixels, row, data) = try bytes(cut.image)
        let source = try bytes(image)
        let photo = Int(source.0[150 * source.1 + 300 * 4])
        #expect(pixels[3] == 0 && pixels[row - 1] == 0)
        #expect(Int(pixels[300 * 4]) == photo && pixels[300 * 4 + 3] == 255)
        // No pixel of the line is left, also where the corners blend.
        for y in 0..<cut.image.height {
            for x in 0..<cut.image.width where pixels[y * row + x * 4 + 3] > 0 {
                let alpha = Int(pixels[y * row + x * 4 + 3]), red = Int(pixels[y * row + x * 4])
                #expect(abs(red - photo * alpha / 255) <= 3, "\(x), \(y)")
            }
        }
        _ = data
    }

    // A selection keeps the coordinates and makes the line see-through.
    let selection = try #require(frame.selectionCutout(in: picture()))
    #expect(selection.image.width == 600 && abs(selection.radius - 10) < 1)
    let (picked, stride, held) = try bytes(selection.image)
    #expect(picked[300 * 4 + 3] == 0 && picked[stride + 300 * 4 + 3] == 0)
    #expect(picked[2 * stride + 300 * 4 + 3] == 255 && picked[2 * stride + 300 * 4] == 0)
    _ = held

    // A drag that ended one pixel early on the right and cut the bottom line off gives the same
    // photo, with corners as round, though only the top left one is whole.
    let whole = try #require(frame.exportCutout(in: picture()))
    let tight = try #require(picture().cropping(to: CGRect(x: 0, y: 0, width: 599, height: 298)))
    let early = try #require(frame.exportCutout(in: tight))
    #expect(early.rect == whole.rect)
    let (a, rowA, dataA) = try bytes(whole.image), (b, rowB, dataB) = try bytes(early.image)
    for y in 0..<whole.image.height {
        #expect((0..<whole.image.width * 4).allSatisfy { abs(Int(a[y * rowA + $0]) - Int(b[y * rowB + $0])) <= 1 }, "row \(y)")
    }
    _ = (dataA, dataB)

    // A pale sky touching the line stays; only the line comes off.
    let sky = try #require(frame.exportCutout(in: picture(sky: 40)))
    #expect(sky.rect == bounds.insetBy(dx: 2, dy: 2))

    // A pale card, a focus ring and a wide frame keep their lines.
    for kept in [picture(inside: 0.98), picture(line: CGColor(srgbRed: 0, green: 0.48, blue: 1, alpha: 1)),
                 picture(width: 8)] {
        let cut = try #require(frame.exportCutout(in: kept))
        #expect(cut.rect == bounds)
        let (pixels, row, data) = try bytes(cut.image)
        #expect(pixels[300 * 4 + 3] == 255)
        #expect((0..<3).contains { pixels[300 * 4 + $0] != pixels[150 * row + 300 * 4 + $0] })
        _ = data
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
    let data = try #require(cut.dataProvider?.data)
    let pixels = try #require(CFDataGetBytePtr(data))
    for x in [0, cut.width - 1] { for y in [0, cut.height - 1] { #expect(pixels[y * cut.bytesPerRow + x * 4 + 3] == 0) } }
    #expect(pixels[150 * cut.bytesPerRow] < 200)
}

/// A page in a browser that rounds only the bottom of it came out with grey bits of the window in
/// those corners: the window's edge shades them, so they are not of one colour.
@Test func pageRoundedAtTheBottomLosesTheShadedWindowBehindIt() throws {
    let image = canvas { context in
        let shade = CGGradient(colorsSpace: context.colorSpace, colors: [CGColor(gray: 0.92, alpha: 1), CGColor(gray: 0.8, alpha: 1)] as CFArray, locations: nil)!
        for x in [0.0, 600] {
            context.saveGState()
            context.clip(to: CGRect(x: x == 0 ? 0 : 300, y: 0, width: 300, height: 300))
            context.drawRadialGradient(shade, startCenter: CGPoint(x: x, y: 300), startRadius: 0, endCenter: CGPoint(x: x, y: 300), endRadius: 26,
                                       options: .drawsAfterEndLocation)
            context.restoreGState()
        }
        context.addPath(CGPath(roundedRect: CGRect(x: 0, y: -100, width: 600, height: 400), cornerWidth: 26, cornerHeight: 26, transform: nil))
        context.clip()
        grain(context, CGRect(x: 0, y: 0, width: 600, height: 300), base: 0.3)
    }
    let edges = try #require(PhotoEdges.find(in: image))
    #expect(edges.rect == CGRect(x: 0, y: 0, width: 600, height: 300))
    #expect(abs(edges.radius - 26) <= 3)
}

@Test func drawingOrWritingKeepsItsMargin() {
    let drawing = canvas { context in
        context.setFillColor(CGColor(gray: 0.95, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
        context.setFillColor(CGColor(gray: 0.3, alpha: 1))
        context.fill(CGRect(x: 60, y: 60, width: 534, height: 150))
    }
    #expect(PhotoEdges.find(in: drawing) == nil)
    let writing = canvas { context in
        context.setFillColor(CGColor(gray: 1, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
        context.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for x in stride(from: 5, to: 590, by: 14) { context.fill(CGRect(x: x, y: 5, width: 5, height: 290)) }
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

/// A page of more than one colour, as a chat's wallpaper, with `draw` on it, cut to `area`.
private func onWallpaper(_ area: CGRect, _ draw: (CGContext) -> Void) -> CGImage {
    canvas { context in
        let colors = [CGColor(red: 0.86, green: 0.87, blue: 0.6, alpha: 1), CGColor(red: 0.42, green: 0.65, blue: 0.53, alpha: 1)]
        let blend = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: colors as CFArray, locations: nil)!
        context.drawLinearGradient(blend, start: .zero, end: CGPoint(x: 600, y: 200), options: [.drawsAfterEndLocation])
        draw(context)
    }.cropping(to: area)!
}

private func fill(_ rect: CGRect, radius: CGFloat, _ color: CGColor, in context: CGContext) {
    context.setFillColor(color)
    context.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
    context.fillPath()
}

@Test func aThingOnAWallpaperLosesThePageButNotItsTailItsWordsOrItsBorder() throws {
    let box = CGRect(x: 60, y: 60, width: 400, height: 90)
    let pale = CGColor(red: 0.94, green: 0.99, blue: 0.87, alpha: 1), dark = CGColor(gray: 0.1, alpha: 1)
    func alpha(_ image: CGImage) throws -> (Int, Int) -> UInt8 {
        let bytes = try #require(image.rgbaBytes(width: image.width, height: image.height))
        return { bytes[($1 * image.width + $0) * 4 + 3] }
    }
    // A bubble whose tail goes past its side, at the bottom right.
    let bubble = onWallpaper(CGRect(x: 60, y: 60, width: 412, height: 90)) { context in
        fill(box, radius: 20, pale, in: context)
        context.move(to: CGPoint(x: 440, y: 150))
        context.addLine(to: CGPoint(x: 472, y: 150))
        context.addQuadCurve(to: CGPoint(x: 460, y: 120), control: CGPoint(x: 460, y: 146))
        context.addLine(to: CGPoint(x: 440, y: 120))
        context.fillPath()
        context.setFillColor(dark)
        context.fill(CGRect(x: 90, y: 90, width: 200, height: 12))
    }
    for cut in [try #require(CaptureFrame(.adaptive).exportCutout(in: bubble)).image, try #require(CaptureFrame(.adaptive).selectionCutout(in: bubble)).image] {
        let at = try alpha(cut)
        #expect(at(1, 1) == 0 && at(1, 88) == 0 && at(408, 20) == 0)
        #expect(at(404, 88) == 255 && at(100, 35) == 255 && at(200, 1) == 255)
    }
    // A box with a thin border, with the margin a drag leaves.
    let line = CGColor(red: 0.8, green: 0.1, blue: 0.1, alpha: 1)
    let bordered = onWallpaper(box.insetBy(dx: -10, dy: -10)) { context in
        fill(box, radius: 14, line, in: context)
        fill(box.insetBy(dx: 2, dy: 2), radius: 12, pale, in: context)
    }
    let cut = try #require(CaptureFrame(.adaptive).exportCutout(in: bordered))
    #expect(cut.rect == CGRect(x: 10, y: 10, width: 400, height: 90))
    let bytes = try #require(cut.image.rgbaBytes(width: 400, height: 90))
    #expect(bytes[(45 * 400) * 4] > 180 && bytes[(45 * 400) * 4 + 1] < 60)
    // The margin is the person's own until it is shared.
    #expect(CaptureFrame(.adaptive).selectionCutout(in: bordered) == nil)
}

@Test func whatIsBesideAThingOnAWallpaperIsNeverCutOff() {
    let box = CGRect(x: 60, y: 80, width: 400, height: 90)
    let pale = CGColor(gray: 1, alpha: 1), dark = CGColor(gray: 0.15, alpha: 1)
    func words(_ context: CGContext, _ x: CGFloat, _ y: CGFloat) {
        context.setFillColor(dark)
        for i in 0..<8 { context.fill(CGRect(x: x + CGFloat(i) * 9, y: y, width: 5, height: 10)) }
    }
    let name = onWallpaper(CGRect(x: 60, y: 58, width: 400, height: 112)) { fill(box, radius: 16, pale, in: $0); words($0, 62, 62) }
    let reaction = onWallpaper(CGRect(x: 60, y: 80, width: 400, height: 104)) { context in
        fill(box, radius: 16, pale, in: context)
        fill(CGRect(x: 80, y: 160, width: 90, height: 24), radius: 12, CGColor(gray: 0.8, alpha: 1), in: context)
        words(context, 88, 171)
    }
    let bar = onWallpaper(CGRect(x: 54, y: 80, width: 406, height: 90)) { context in
        context.setFillColor(pale)
        context.fill(box)
        context.setFillColor(CGColor(red: 0.9, green: 0.2, blue: 0.2, alpha: 1))
        context.fill(CGRect(x: 54, y: 80, width: 6, height: 90))
    }
    for (what, image) in [("name", name), ("reaction", reaction), ("bar", bar)] {
        // Rounding the outer corners of all of it is fine. Taking a side off is not.
        let rect = CaptureFrame(.adaptive).exportCutout(in: image)?.rect
        #expect(rect == nil || rect == CGRect(x: 0, y: 0, width: image.width, height: image.height), "\(what)")
        #expect(CaptureFrame(.adaptive).selectionCutout(in: image) == nil, "\(what)")
    }
}

/// A white card on a white page: past its thin line, white belongs to the card.
@Test func thinBorderOnAPageOfTheCardsColourKeepsTheInsideWhole() throws {
    for line in [CGFloat(1), 2, 3] {
        for radius in [CGFloat(12), 20, 28] {
            let bounds = CGRect(x: 64, y: 10, width: 472, height: 280)
            let page = canvas { context in
                context.setStrokeColor(CGColor(gray: 0.88, alpha: 1))
                context.setLineWidth(line)
                context.addPath(CGPath(roundedRect: bounds.insetBy(dx: line / 2, dy: line / 2), cornerWidth: radius - line / 2,
                                       cornerHeight: radius - line / 2, transform: nil))
                context.strokePath()
                context.setFillColor(CGColor(red: 0, green: 0.7, blue: 0.8, alpha: 1))
                context.fill(bounds.insetBy(dx: 60, dy: 100))
            }
            let cut = try #require(CaptureFrame(.studio).exportCutout(in: page.cropping(to: bounds)!)?.image)
            let data = try #require(cut.dataProvider?.data)
            let pixels = try #require(CFDataGetBytePtr(data))
            var holes = 0
            for y in 0..<cut.height {
                for x in 0..<cut.width {
                    let dx = max(0, radius - CGFloat(min(x, cut.width - 1 - x)) - 0.5), dy = max(0, radius - CGFloat(min(y, cut.height - 1 - y)) - 0.5)
                    if (dx * dx + dy * dy).squareRoot() < radius - 1.5, pixels[y * cut.bytesPerRow + x * 4 + 3] < 255 { holes += 1 }
                }
            }
            #expect(holes == 0, "line \(line), radius \(radius)")
            #expect(pixels[3] == 0)
        }
    }
}

/// Prevents a button losing its border on the curves or where the pick cut it off, keeping page
/// round it, and getting ends it never had.
@Test func aButtonKeepsItsWholeBorderHoweverItWasPicked() throws {
    let page = CGColor(gray: 0.96, alpha: 1), white = CGColor(gray: 1, alpha: 1), line = CGColor(red: 0.1, green: 0.3, blue: 0.8, alpha: 1)
    let box = CGRect(x: 60, y: 60, width: 200, height: 76)
    func pick(_ area: CGRect, _ draw: (CGContext) -> Void) throws -> CGImage {
        let context = try #require(CGContext.rgba(400, 240))
        context.translateBy(x: 0, y: 240)
        context.scaleBy(x: 1, y: -1)
        context.setFillColor(page)
        context.fill(CGRect(x: 0, y: 0, width: 400, height: 240))
        draw(context)
        return try #require(context.makeImage()?.cropping(to: area))
    }
    func button(_ context: CGContext, radius: CGFloat) {
        fill(box, radius: radius, line, in: context)
        fill(box.insetBy(dx: 2, dy: 2), radius: radius - 2, white, in: context)
    }
    for radius in [12, 38] as [CGFloat] {
        // Loose and off to one side, exact, and with both ends shaved off.
        for (name, area) in [("loose", CGRect(x: 48, y: 50, width: 260, height: 110)), ("exact", box), ("short", box.insetBy(dx: 2, dy: 0))] {
            let image = try #require(CaptureFrame(.adaptive).exportCutout(in: pick(area) { button($0, radius: radius) })).image
            #expect(image.width == 200 && image.height == 76, "\(name) \(radius)")
            let bytes = try #require(image.rgbaBytes(width: image.width, height: image.height))
            func isLine(_ x: Int, _ y: Int) -> Bool { let i = (y * image.width + x) * 4; return bytes[i + 3] > 250 && bytes[i] < 90 }
            #expect(bytes[3] == 0 && isLine(0, 38) && isLine(199, 38) && isLine(100, 0) && isLine(100, 75), "\(name) \(radius)")
            // On the diagonal, the border is met before the inside.
            let first = try #require((0..<38).first { bytes[($0 * image.width + $0) * 4 + 3] > 250 })
            #expect(isLine(first, first), "\(name) \(radius)")
        }
    }
    // Cut off in the middle, it goes on there: that side stays square.
    let half = try #require(CaptureFrame(.adaptive).exportCutout(in: pick(CGRect(x: 60, y: 60, width: 120, height: 76)) { button($0, radius: 12) })).image
    let bytes = try #require(half.rgbaBytes(width: half.width, height: half.height))
    #expect(half.width == 120 && bytes[3] == 0 && bytes[119 * 4 + 3] == 255 && bytes[(75 * 120 + 119) * 4 + 3] == 255)
}

/// Prevents a row of a table becoming a box with made-up ends, a word being cut like a card, and
/// a stripe along the top of a card being taken for page.
@Test func whatOnlyLooksLikeABoxIsLeftAlone() throws {
    let white = CGColor(gray: 1, alpha: 1), dark = CGColor(gray: 0.1, alpha: 1)
    func picture(_ page: CGColor, _ draw: (CGContext) -> Void) throws -> CGImage {
        let context = try #require(CGContext.rgba(220, 90))
        context.translateBy(x: 0, y: 90)
        context.scaleBy(x: 1, y: -1)
        context.setFillColor(page)
        context.fill(CGRect(x: 0, y: 0, width: 220, height: 90))
        draw(context)
        return try #require(context.makeImage())
    }
    let row = try picture(white) { context in
        context.setFillColor(CGColor(gray: 0.85, alpha: 1))
        for y in [10, 78] { context.fill(CGRect(x: 0, y: y, width: 220, height: 2)) }
        context.setFillColor(dark)
        for i in 0..<6 { context.fill(CGRect(x: 60 + i * 14, y: 36, width: 9, height: 18)) }
    }
    if let cut = CaptureFrame(.adaptive).exportCutout(in: row) {
        #expect(cut.image.width <= 220)
        #expect(try #require(cut.image.rgbaBytes(width: cut.image.width, height: cut.image.height))[3] == 255)
    }
    let word = try picture(white) { context in
        for i in 0..<5 { fill(CGRect(x: 30 + i * 32, y: 20, width: 26, height: 50), radius: 13, dark, in: context) }
    }
    #expect(CaptureFrame(.adaptive).exportCutout(in: word) == nil)
    let card = try picture(CGColor(gray: 0.6, alpha: 1)) { context in
        fill(CGRect(x: 0, y: -20, width: 220, height: 110), radius: 10, white, in: context)
        context.setFillColor(CGColor(red: 0.1, green: 0.7, blue: 0.5, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 220, height: 8))
    }
    let rect = CaptureFrame(.adaptive).exportCutout(in: card)?.rect
    #expect(rect == nil || rect?.height == 90)
}
