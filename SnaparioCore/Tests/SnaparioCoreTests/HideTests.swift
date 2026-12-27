import CoreGraphics
import CoreText
import Foundation
import Testing
@testable import SnaparioCore

private let page = CGColor(srgbRed: 0.95, green: 0.96, blue: 0.97, alpha: 1), ink = CGColor(srgbRed: 0.1, green: 0.1, blue: 0.12, alpha: 1)

/// A 600 by 300 page, drawn from the top left.
private func picture(_ draw: (CGContext) -> Void) -> CGImage {
    let context = CGContext.rgba(600, 300)!
    context.translateBy(x: 0, y: 300)
    context.scaleBy(x: 1, y: -1)
    context.setFillColor(page)
    context.fill(CGRect(x: 0, y: 0, width: 600, height: 300))
    draw(context)
    return context.makeImage()!
}

/// Bars that stand like the letters of a word.
private func word(at x: CGFloat, _ y: CGFloat, letters: Int, in context: CGContext) {
    context.setFillColor(ink)
    for index in 0..<letters { context.fill(CGRect(x: x + CGFloat(index) * 7, y: y, width: 3, height: 20)) }
}

private func button(_ rect: CGRect, in context: CGContext) {
    for (inset, color) in [(0, CGColor(srgbRed: 0.7, green: 0.72, blue: 0.75, alpha: 1)), (2, CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))] {
        let box = rect.insetBy(dx: CGFloat(inset), dy: CGFloat(inset)), corner = 12 - CGFloat(inset)
        context.setFillColor(color)
        context.addPath(CGPath(roundedRect: box, cornerWidth: corner, cornerHeight: corner, transform: nil))
        context.fillPath()
    }
}

private let size = CGSize(width: 600, height: 300)

/// A pick that ended at the picture on a button cut the button in half, and one of two joined
/// buttons took a strip of the other.
@Test func aButtonIsTakenToTheEndOfItsOwnColorAndNoFurther() {
    let violet = CGColor(srgbRed: 0.36, green: 0.09, blue: 0.77, alpha: 1), button = CGRect(x: 60, y: 100, width: 220, height: 45)
    let pictured = picture {
        $0.setFillColor(violet)
        $0.fill(button)
        $0.fill(CGRect(x: 288, y: 100, width: 220, height: 45))
        $0.setFillColor(ink)
        $0.fill(CGRect(x: 200, y: 90, width: 50, height: 65))
    }
    #expect(ThingShape.whole(near: CGRect(x: 60, y: 100, width: 160, height: 45), in: pictured)?.rect.isClose(to: button, within: 1) == true)
    let joined = picture {
        $0.setFillColor(violet)
        $0.fill(button)
        $0.setFillColor(CGColor(srgbRed: 0.9, green: 0.5, blue: 0.1, alpha: 1))
        $0.fill(CGRect(x: 280, y: 100, width: 120, height: 45))
    }
    #expect(ThingShape.whole(near: CGRect(x: 60, y: 100, width: 238, height: 45), in: joined)?.rect.isClose(to: button, within: 1) == true)
    // Part of a page of one colour has no end to go to.
    #expect(ThingShape.whole(near: CGRect(x: 40, y: 220, width: 160, height: 45), in: joined) == nil)
}

@Test func aBoxDrawnThroughAWordHidesAllOfItAndNeverLess() {
    let image = picture { word(at: 100, 100, letters: 8, in: $0); word(at: 164, 100, letters: 4, in: $0) }
    // From the middle of the third letter to the middle of the sixth.
    let drawn = CGRect(x: 118, y: 104, width: 24, height: 10)
    let hidden = HideSpot.area(drawn: drawn.shares(of: size), in: image).scaled(to: size)
    #expect(hidden.contains(CGRect(x: 100, y: 100, width: 52, height: 20)), "no letter is cut: \(hidden)")
    #expect(hidden.maxX < 164, "the next word stays: \(hidden)")
    // With nothing to grow to, it is what was drawn.
    let blank = CGRect(x: 400, y: 200, width: 60, height: 40)
    #expect(HideSpot.area(drawn: blank.shares(of: size), in: image).scaled(to: size).insetBy(dx: -0.01, dy: -0.01).contains(blank))
}

@Test func aBoxDrawnRoundAButtonHidesTheButtonUnlessThereIsMoreInIt() {
    let box = CGRect(x: 200, y: 100, width: 160, height: 48), drawn = box.insetBy(dx: -8, dy: -8)
    let alone = picture { button(box, in: $0); word(at: 240, 114, letters: 6, in: $0) }
    #expect(HideSpot.area(drawn: drawn.shares(of: size), in: alone).scaled(to: size).isClose(to: box, within: 1.5))
    // Faint writing just above it is in the box too, and must not be left out.
    let more = picture {
        button(box, in: $0)
        $0.setFillColor(CGColor(srgbRed: 0.88, green: 0.89, blue: 0.9, alpha: 1))
        $0.fill(CGRect(x: 240, y: 94, width: 30, height: 3))
    }
    #expect(HideSpot.area(drawn: drawn.shares(of: size), in: more).scaled(to: size).insetBy(dx: -0.01, dy: -0.01).contains(drawn))
}

@Test func aClickOnAWordOnAButtonHidesTheButton() {
    let box = CGRect(x: 200, y: 100, width: 160, height: 48), writing = CGRect(x: 240, y: 114, width: 45, height: 20)
    let image = picture { button(box, in: $0); word(at: 240, 114, letters: 6, in: $0) }
    var words = ScreenBox(writing, .content)
    words.isWriting = true
    let hidden = HideSpot.spot(at: CGPoint(x: 260, y: 124), in: [ScreenBox(box, .surface), words], size: size, image: image)?.rect.scaled(to: size)
    #expect(hidden?.isClose(to: box, within: 1.5) == true, "\(String(describing: hidden))")
}

/// As uneven as a photo: no colour is twice beside itself.
private func photo(in context: CGContext) {
    for y in stride(from: 0, to: 300, by: 6) {
        for x in stride(from: 0, to: 600, by: 6) {
            context.setFillColor(CGColor(srgbRed: CGFloat((x * 7 + y * 3) % 160) / 255, green: CGFloat((x * 3 + y * 11) % 150) / 255, blue: CGFloat((x + y * 5) % 140) / 255, alpha: 1))
            context.fill(CGRect(x: x, y: y, width: 6, height: 6))
        }
    }
}

@Test func aClickOnOneWordOfASeeThroughTagOnAPhotoHidesTheWholeTag() {
    let tag = CGRect(x: 200, y: 100, width: 150, height: 40), first = CGRect(x: 220, y: 110, width: 38, height: 20), second = CGRect(x: 276, y: 110, width: 45, height: 20)
    let image = picture {
        photo(in: $0)
        $0.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 0.93))
        $0.addPath(CGPath(roundedRect: tag, cornerWidth: 20, cornerHeight: 20, transform: nil))
        $0.fillPath()
        word(at: first.minX, first.minY, letters: 6, in: $0)
        word(at: second.minX, second.minY, letters: 7, in: $0)
    }
    let words = [first, second, first.union(second)].map { rect in
        var box = ScreenBox(rect, .content)
        box.isWriting = true
        return box
    }
    let hidden = HideSpot.spot(at: CGPoint(x: second.midX, y: second.midY), in: words, size: size, image: image)?.rect.scaled(to: size)
    #expect(hidden?.isClose(to: tag, within: 2.5) == true, "\(String(describing: hidden))")
}

/// Prevents a page from being searched for things in a photo, and half of a photo from being
/// taken for one of them.
@Test func onlyWhatIsInAPhotoCanBeSomethingElseThere() {
    let box = CGRect(x: 200, y: 100, width: 60, height: 60), icon = ScreenBox(box, .content), group = ScreenBox(box.insetBy(dx: -40, dy: -40), .group), point = CGPoint(x: box.midX, y: box.midY)
    func dot(_ context: CGContext) {
        context.setFillColor(ink)
        context.fillEllipse(in: box.insetBy(dx: 1, dy: 1))
    }
    let onPage = HideSpot.spot(at: point, in: [icon], size: size, image: picture(dot))
    #expect(onPage != nil && onPage?.photo == nil)
    let inPhoto = picture { photo(in: $0); dot($0) }
    #expect(HideSpot.spot(at: point, in: [icon], size: size, image: inPhoto)?.photo != nil)
    #expect(HideSpot.spot(at: point, in: [group], size: size, image: inPhoto) == nil)
}

@Test func whatIsErasedLeavesThePageAndTheLinesThatRunThroughIt() throws {
    let line = CGColor(srgbRed: 0.6, green: 0.62, blue: 0.65, alpha: 1), box = CGRect(x: 200, y: 100, width: 160, height: 48)
    let bare = picture { $0.setFillColor(line); $0.fill(CGRect(x: 0, y: 124, width: 600, height: 2)) }
    let image = picture { $0.setFillColor(line); $0.fill(CGRect(x: 0, y: 124, width: 600, height: 2)); button(box, in: $0) }
    let patch = try #require(Fill.patch(over: box, in: image))
    #expect(patch.rect.contains(box))
    let made = try #require(patch.image.rgbaBytes(width: patch.image.width, height: patch.image.height))
    let wanted = try #require(bare.cropping(to: patch.rect)?.rgbaBytes(width: patch.image.width, height: patch.image.height))
    let off = zip(made, wanted).enumerated().filter { abs(Int($1.0) - Int($1.1)) > 2 }.map(\.offset)
    #expect(off.isEmpty, "\(patch.rect): \(off.count) of \(made.count), first at row \((off.first ?? 0) / 4 / patch.image.width)")
}

/// On the screen an icon went cleanly, but in the picture taken of it, where it touched the edge,
/// the letters under it were drawn on over it as stripes.
@Test(arguments: [CGRect(x: 60, y: 100, width: 400, height: 150), CGRect(x: 200, y: 100, width: 260, height: 150), CGRect(x: 200, y: 100, width: 80, height: 150)])
func whatIsErasedAtTheEdgeOfAPictureTakesNothingFromTheLettersBesideIt(taken: CGRect) throws {
    let icon = CGRect(x: 200, y: 100, width: 80, height: 50), line = CGRect(x: 262, y: 0, width: 2, height: 300)
    let whole = picture {
        $0.setFillColor(CGColor(srgbRed: 0.8, green: 0.1, blue: 0.1, alpha: 1))
        $0.fill(icon)
        word(at: 205, 151, letters: 7, in: $0)
        $0.setFillColor(ink)
        $0.fill(line)
    }
    let image = try #require(whole.cropping(to: taken))
    let patch = try #require(Fill.patch(over: icon.offsetBy(dx: -taken.minX, dy: -taken.minY), in: image))
    let made = try #require(patch.image.rgbaBytes(width: patch.image.width, height: patch.image.height))
    for x in 0..<patch.image.width {
        let there = CGFloat(x) + patch.rect.minX + taken.minX, runs = there >= line.minX && there < line.maxX
        // Halfway up, and at the edge.
        for y in [0, 25] { #expect(made[(y * patch.image.width + x) * 4] == (runs ? 26 : 242), "\(there), \(y)") }
    }
}

/// What was erased can be private, so what is put there may depend on nothing that was there,
/// nor on another part that is still to go.
@Test(arguments: [(false, false), (true, false), (true, true)]) func anErasedPartIsMadeOnlyFromWhatIsRoundIt(photo: Bool, painted: Bool) throws {
    let box = CGRect(x: 240, y: 110, width: 80, height: 50), other = CGRect(x: 326, y: 110, width: 60, height: 50)
    func scene(_ secret: CGColor, _ next: CGColor) -> CGImage {
        picture { context in
            if photo {
                var seed: UInt32 = 5
                for y in stride(from: 0, to: 300, by: 3) { for x in stride(from: 0, to: 600, by: 3) {
                    seed = seed &* 1_664_525 &+ 1_013_904_223
                    context.setFillColor(CGColor(srgbRed: CGFloat(seed >> 24) / 255, green: CGFloat(x) / 600, blue: CGFloat(y) / 300, alpha: 1))
                    context.fill(CGRect(x: x, y: y, width: 3, height: 3))
                } }
            }
            context.setFillColor(secret)
            context.fill(box)
            context.setFillColor(next)
            context.fill(other)
        }
    }
    let red = CGColor(srgbRed: 1, green: 0, blue: 0, alpha: 1), blue = CGColor(srgbRed: 0, green: 0, blue: 1, alpha: 1)
    // Hands back all it is given, so anything it should not have seen is in the picture.
    let echo: PhotoFill.Painter = { input in Array(input[(PhotoFill.side * PhotoFill.side)...]) }
    let patches = try [scene(red, blue), scene(blue, red)].map { image in
        let patch = try #require(Fill.patch(over: box, avoiding: [other], in: image, painter: painted ? echo : nil))
        #expect(patch.rect.contains(box))
        return try #require(patch.image.rgbaBytes(width: patch.image.width, height: patch.image.height))
    }
    #expect(patches[0] == patches[1])
}

@Test func aShapeIsErasedWithoutATraceAndWhatIsBesideItStays() throws {
    let box = CGRect(x: 200, y: 80, width: 160, height: 120)
    func scene(_ secret: CGColor) -> CGImage {
        var seed: UInt32 = 5
        return picture { context in
            for y in stride(from: 0, to: 300, by: 3) { for x in stride(from: 0, to: 600, by: 3) {
                seed = seed &* 1_664_525 &+ 1_013_904_223
                context.setFillColor(CGColor(gray: CGFloat(seed >> 24) / 255, alpha: 1))
                context.fill(CGRect(x: x, y: y, width: 3, height: 3))
            } }
            context.setFillColor(secret)
            context.fillEllipse(in: box)
        }
    }
    let outline = try #require(CGContext.rgba(160, 120))
    outline.fillEllipse(in: CGRect(x: 0, y: 0, width: 160, height: 120))
    let drawn = try #require(outline.makeImage())
    let shape = try #require(ShapeMask(drawn))
    // The shelf's file keeps it.
    #expect(try JSONDecoder().decode(ShapeMask.self, from: JSONEncoder().encode(shape)) == shape)
    let echo: PhotoFill.Painter = { input in Array(input[(PhotoFill.side * PhotoFill.side)...]) }
    let scenes = [CGColor(srgbRed: 1, green: 0, blue: 0, alpha: 1), CGColor(srgbRed: 0, green: 0, blue: 1, alpha: 1)].map(scene)
    let patches = try scenes.map { try #require(Fill.patch(over: box, shape: shape, in: $0, painter: echo)) }
    let bytes = try patches.map { try #require($0.image.rgbaBytes(width: $0.image.width, height: $0.image.height)) }
    #expect(bytes[0] == bytes[1])
    let place = patches[0].rect, before = try #require(scenes[0].cropping(to: place)?.rgbaBytes(width: Int(place.width), height: Int(place.height)))
    let corner = (Int(box.minY - place.minY) * Int(place.width) + Int(box.minX - place.minX)) * 4
    #expect(bytes[0][corner..<corner + 4] == before[corner..<corner + 4])
}

@Test func aSoftShadowGoesWithWhatThrewItAndWhatLiesInItStays() throws {
    let box = CGRect(x: 230, y: 90, width: 120, height: 120), page: CGFloat = 0.7
    /// A dark disc on a page with one lighter line across, in a shadow that fades out.
    func scene(shadow: Bool) -> CGImage {
        picture { context in
            for y in 0..<300 { for x in 0..<600 {
                let off = hypot(CGFloat(x) - box.midX, CGFloat(y) - box.midY) - 60, dark = shadow ? 0.5 * exp(-max(0, off) / 14) : 0
                context.setFillColor(CGColor(gray: off < 0 ? 0.1 : (y == 150 ? 0.8 : page) * (1 - dark), alpha: 1))
                context.fill(CGRect(x: x, y: y, width: 1, height: 1))
            } }
        }
    }
    let outline = try #require(CGContext.rgba(120, 120))
    outline.fillEllipse(in: CGRect(x: 0, y: 0, width: 120, height: 120))
    let drawn = try #require(outline.makeImage())
    let echo: PhotoFill.Painter = { input in Array(input[(PhotoFill.side * PhotoFill.side)...]) }
    let patch = try #require(Fill.patch(over: box, shape: ShapeMask(drawn), in: scene(shadow: true), painter: echo))
    let bytes = try #require(patch.image.rgbaBytes(width: patch.image.width, height: patch.image.height))
    /// Right beside the disc, in a row of the picture.
    func beside(_ y: Int) -> [Int] {
        (Int(box.maxX) + 16..<Int(box.maxX) + 40).map { Int(bytes[((y - Int(patch.rect.minY)) * patch.image.width + $0 - Int(patch.rect.minX)) * 4]) }
    }
    try #require(patch.rect.maxX >= box.maxX + 40)
    // As light close to it as further away.
    #expect(beside(130).max()! - beside(130).min()! < 8)
    #expect((145...155).contains { y in zip(beside(y), beside(130)).allSatisfy { $0 - $1 > 12 } })
    // Without a shadow there is nothing to do round it.
    #expect(try #require(Fill.patch(over: box, shape: ShapeMask(drawn), in: scene(shadow: false), painter: echo)).rect.maxX < box.maxX + 20)
}

@Test func aPictureThatIsAllErasedHasNothingToGoBy() {
    #expect(Fill.patch(over: CGRect(origin: .zero, size: size), in: picture { word(at: 100, 100, letters: 8, in: $0) }) == nil)
}

@Test func aPainterThatFailsLeavesThePhotoToThePieces() throws {
    var seed: UInt32 = 5
    let image = picture { context in
        for y in stride(from: 0, to: 300, by: 3) { for x in stride(from: 0, to: 600, by: 3) {
            seed = seed &* 1_664_525 &+ 1_013_904_223
            context.setFillColor(CGColor(gray: CGFloat(seed >> 24) / 255, alpha: 1))
            context.fill(CGRect(x: x, y: y, width: 3, height: 3))
        } }
    }
    let box = CGRect(x: 240, y: 110, width: 80, height: 50)
    let plain = try #require(Fill.patch(over: box, in: image)?.image.dataProvider?.data as Data?)
    for bad: [Float]? in [nil, [], [Float](repeating: .nan, count: PhotoFill.side * PhotoFill.side * 3)] {
        #expect(Fill.patch(over: box, in: image, painter: { _ in bad })?.image.dataProvider?.data as Data? == plain)
    }
}

@Test func anErasedPartOnFoundDetailsIsErasedAndNotOnlyCovered() {
    let found = HiddenArea(CGRect(x: 0.1, y: 0.1, width: 0.3, height: 0.1), standIn: "name@example.com", off: true)
    var areas = [found]
    areas.cover(CGRect(x: 0.15, y: 0.12, width: 0.1, height: 0.05))
    #expect(areas.count == 1 && areas.covered.count == 1)
    areas.cover(CGRect(x: 0.15, y: 0.12, width: 0.1, height: 0.05), erasing: true)
    #expect(areas.count == 2 && areas.last?.erased == true)
}

/// What vanished on the screen has to be gone from the part that is then taken, at the same place
/// and in the same shape, also when that part cuts through it.
@Test func aHiddenAreaMovesOntoAPartOfThePicture() throws {
    let canvas = try #require(CGContext.rgba(40, 40))
    canvas.setFillColor(CGColor(gray: 0, alpha: 1))
    // The left half of the box.
    canvas.fill(CGRect(x: 0, y: 0, width: 20, height: 40))
    let shape = try #require(canvas.makeImage().flatMap(ShapeMask.init))
    let area = HiddenArea(CGRect(x: 0.4, y: 0.4, width: 0.2, height: 0.2), erased: true, shape: shape)
    let whole = try #require(area.inside(CGRect(x: 0.2, y: 0.2, width: 0.5, height: 0.5)))
    #expect(whole.rect.isClose(to: CGRect(x: 0.4, y: 0.4, width: 0.4, height: 0.4), within: 0.0001))
    #expect(whole.shape == shape && whole.erased == true && whole.id == area.id)
    let cut = try #require(area.inside(CGRect(x: 0.45, y: 0, width: 0.5, height: 1)))
    #expect(cut.rect.isClose(to: CGRect(x: 0, y: 0.4, width: 0.3, height: 0.2), within: 0.0001))
    #expect(cut.shape?.contains(0.2, 0.5) == true && cut.shape?.contains(0.5, 0.5) == false)
    // Its box reaches in there, but the thing does not.
    #expect(area.inside(CGRect(x: 0.51, y: 0, width: 0.4, height: 1)) == nil)
    #expect(area.inside(CGRect(x: 0.7, y: 0, width: 0.3, height: 1)) == nil)
}

/// On the shelf a part that vanished was painted again from the little that was taken, and was not
/// what had been on the screen.
@Test func whatWasPaintedOnTheScreenGoesAlongAtItsPlace() throws {
    let image = picture { $0.setFillColor(ink); $0.fill(CGRect(x: 100, y: 50, width: 20, height: 40)) }
    let painted = try #require(image.cropping(to: CGRect(x: 80, y: 40, width: 100, height: 80)))
    // The picture taken cuts through it at the left.
    let part = try #require(PaintedPart(painted, at: CGRect(x: 80, y: 40, width: 100, height: 80), in: CGRect(x: 110, y: 0, width: 200, height: 200)))
    #expect(part.rect.scaled(to: CGSize(width: 200, height: 200)).isClose(to: CGRect(x: 0, y: 40, width: 70, height: 80), within: 0.001))
    let read = try JSONDecoder().decode(PaintedPart.self, from: JSONEncoder().encode(part))
    let bytes = try #require(read.image?.rgbaBytes(width: 70, height: 80))
    #expect(bytes[(20 * 70 + 5) * 4] < 60 && bytes[(20 * 70 + 15) * 4] > 230 && bytes[(5 * 70 + 5) * 4] > 230)
    #expect(PaintedPart(painted, at: CGRect(x: 80, y: 40, width: 100, height: 80), in: CGRect(x: 300, y: 0, width: 50, height: 50)) == nil)
}

/// What lay over a window can be taken off it, and the page behind it is then real. A button that
/// is only lit under the pointer is the page's own, and would come straight back.
@Test func whatLiesOverAWindowIsToldFromTheWindow() throws {
    func page(_ draw: (CGContext) -> Void) throws -> CGImage {
        let canvas = try #require(CGContext.rgba(400, 200))
        canvas.setFillColor(CGColor(gray: 1, alpha: 1))
        canvas.fill(CGRect(x: 0, y: 0, width: 400, height: 200))
        canvas.setFillColor(CGColor(gray: 0.1, alpha: 1))
        for row in 0..<9 { canvas.fill(CGRect(x: 20, y: 12 + row * 20, width: 300 - row * 17, height: 8)) }
        draw(canvas)
        return try #require(canvas.makeImage())
    }
    func button(_ canvas: CGContext, _ blue: CGFloat) {
        canvas.setFillColor(CGColor(red: 0.1, green: 0.3, blue: blue, alpha: 1))
        canvas.fill(CGRect(x: 80, y: 40, width: 240, height: 120))
        canvas.setFillColor(CGColor(gray: 1, alpha: 1))
        canvas.fill(CGRect(x: 160, y: 90, width: 80, height: 20))
    }
    func note(_ canvas: CGContext, _ gray: CGFloat) {
        canvas.setFillColor(CGColor(gray: gray, alpha: 1))
        canvas.fill(CGRect(x: 80, y: 40, width: 240, height: 120))
        canvas.setFillColor(CGColor(red: 0.9, green: 0.4, blue: 0.2, alpha: 1))
        canvas.fill(CGRect(x: 95, y: 80, width: 40, height: 40))
    }
    let box = CGRect(x: 0.2, y: 0.2, width: 0.6, height: 0.6), text = try page { _ in }
    #expect(try page { note($0, 0.97) }.isCovered(over: text, at: box))
    #expect(try page { note($0, 0.15) }.isCovered(over: text, at: box))
    #expect(!text.isCovered(over: text, at: box))
    #expect(try !page { button($0, 0.9) }.isCovered(over: page { button($0, 0.6) }, at: box))
    // A page that has moved on since is no longer what was behind it.
    let other = try page { $0.setFillColor(CGColor(gray: 0.2, alpha: 1)); $0.fill(CGRect(x: 0, y: 0, width: 400, height: 200)) }
    #expect(try !page { note($0, 0.97) }.isCovered(over: other, at: box))
}
