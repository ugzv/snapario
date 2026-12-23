import CoreGraphics
import Foundation
import Testing
@testable import SnaparioCore

/// A made-up window to scroll: a page of uneven lines under a header, with what else is asked for.
private struct Window {
    static let size = (width: 640, height: 480)
    static let space = CGColorSpace(name: CGColorSpace.sRGB)!
    var header = 0, footer = 0, side = 0
    /// A round button that floats over the page, and a scroll bar that shows while it moves.
    var button = false, scrollBar = false
    /// Wide gray stretches that go all the way across, as where an ad is to come.
    var bands = false
    /// Each line of the page looks like the next but for a number.
    var alike = false
    var page = 3000

    func context(_ height: Int) -> CGContext {
        let canvas = CGContext(data: nil, width: Self.size.width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: Self.space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        canvas.translateBy(x: 0, y: CGFloat(height))
        canvas.scaleBy(x: 1, y: -1)
        canvas.setShouldAntialias(false)
        return canvas
    }

    /// The window drawn `height` high, with the page scrolled by `offset`.
    /// `drawer` is how far a panel of its own has slid in over the page from the right.
    func draw(_ height: Int = Self.size.height, at offset: Int, moving: Bool = false, late: Bool = false, lit: Int? = nil, drawer: Int = 0) -> CGImage {
        let canvas = context(height), width = CGFloat(Self.size.width)
        func fill(_ gray: CGFloat, _ rect: CGRect) { canvas.setFillColor(gray: gray, alpha: 1); canvas.fill(rect) }
        fill(1, CGRect(x: 0, y: 0, width: width, height: CGFloat(height)))
        if bands { for band in 0..<page / 300 { fill(0.9, CGRect(x: 0, y: CGFloat(band * 300 + 120 + header - offset), width: width, height: 130)) } }
        for line in 0..<page / 24 {
            let y = CGFloat(line * 24 + 8 + header - offset)
            if lit == line { fill(0.9, CGRect(x: CGFloat(side), y: y - 8, width: width, height: 24)) }
            var seed = UInt64(alike ? 7 : line + 1)
            var x = CGFloat(side) + 24
            for word in 0..<9 {
                seed = seed &* 6364136223846793005 &+ 1442695040888963407
                let long = CGFloat(seed >> 58) + 8
                if x + long < width - 24 { fill(CGFloat(seed >> 40 & 63) / 160, CGRect(x: x, y: y, width: long, height: 10)) }
                x += long + 7
                if alike, word == 1 { fill(CGFloat(line % 11) / 14, CGRect(x: x, y: y, width: 16, height: 10)); x += 24 }
            }
            // A picture further down, which arrives after the words around it.
            if line == 40, !late { fill(0.3, CGRect(x: width - 200, y: y, width: 120, height: 96)) }
        }
        if side > 0 {
            fill(0.93, CGRect(x: 0, y: 0, width: CGFloat(side), height: CGFloat(height)))
            for item in 0..<8 { fill(0.4, CGRect(x: 16, y: CGFloat(header + 20 + item * 28), width: CGFloat(40 + item * 5), height: 9)) }
        }
        if header > 0 { fill(0.2, CGRect(x: 0, y: 0, width: width, height: CGFloat(header))); fill(0.8, CGRect(x: 20, y: 12, width: 90, height: 12)) }
        if footer > 0 { fill(0.85, CGRect(x: 0, y: CGFloat(height - footer), width: width, height: CGFloat(footer))); fill(0.1, CGRect(x: 60, y: CGFloat(height - footer + 14), width: 200, height: 8)) }
        if button { fill(0.45, CGRect(x: width - 80, y: CGFloat(height - footer - 90), width: 40, height: 40)); fill(1, CGRect(x: width - 68, y: CGFloat(height - footer - 74), width: 16, height: 8)) }
        if scrollBar, moving {
            let room = CGFloat(height - header - footer), long = room * room / CGFloat(page)
            // What passes under it shows through.
            canvas.setFillColor(gray: 0, alpha: 0.45)
            canvas.fill(CGRect(x: width - 9, y: CGFloat(header) + CGFloat(offset) / CGFloat(page) * room, width: 6, height: long))
        }
        if drawer > 0 {
            let left = width - CGFloat(drawer)
            // A soft shadow, a plain ground, and something written on it.
            for step in 0..<12 { fill(0.98 - CGFloat(step) * 0.02, CGRect(x: left - 12 + CGFloat(step), y: 130, width: 1, height: 220)) }
            fill(0.7, CGRect(x: left, y: 130, width: width, height: 220))
            for item in 0..<3 { fill(0.2, CGRect(x: left + 14, y: CGFloat(150 + item * 64), width: 60, height: 40)) }
        }
        return canvas.makeImage()!
    }

    func frame(at offset: Int, moving: Bool = false, late: Bool = false, lit: Int? = nil, drawer: Int = 0) -> ScrollFrame {
        ScrollFrame(draw(at: offset, moving: moving, late: late, lit: lit, drawer: drawer), space: Self.space)!
    }

    func start(at offset: Int = 0) -> LongPicture { LongPicture(first: frame(at: offset), scale: 1, space: Self.space)! }

    /// Scrolls through these places, and rests at the last.
    @discardableResult func scroll(_ picture: LongPicture, through offsets: [Int], from time: TimeInterval = 0) -> [LongPicture.Progress] {
        var now = time
        var said = offsets.map { offset in
            now += 1 / 30
            return picture.add(frame(at: offset, moving: true), at: now)
        }
        said.append(picture.add(frame(at: offsets.last!), at: now + 1))
        return said
    }
}

/// Rows in which the two differ, to say where a picture went wrong.
private func rowsApart(_ image: CGImage?, _ other: CGImage) -> [Int] {
    guard let image, image.width == other.width, image.height == other.height,
          let mine = image.rgbaBytes(width: image.width, height: image.height, space: Window.space),
          let theirs = other.rgbaBytes(width: other.width, height: other.height, space: Window.space) else { return [-1, image?.height ?? 0, other.height] }
    let row = image.width * 4
    return (0..<image.height).filter { y in (0..<row).contains { abs(Int(mine[y * row + $0]) - Int(theirs[y * row + $0])) > 2 } }
}

@Suite struct LongPictureTests {
    /// The picture must be the one a taller window would have shown, whatever stays put in it.
    @Test(arguments: [
        Window(), Window(header: 56), Window(header: 56, footer: 44), Window(header: 40, footer: 40, side: 150),
        Window(header: 56, button: true, scrollBar: true), Window(header: 30, alike: true),
    ])
    fileprivate func looksLikeATallerWindow(_ window: Window) {
        let picture = window.start()
        window.scroll(picture, through: Array(stride(from: 7, through: 900, by: 31)))
        let end = 7 + 31 * 28
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + end, at: 0)) == [])
    }

    /// A scroll bar that comes up as the page starts to move left its tip on the page.
    @Test func leavesNoTraceOfTheScrollBarOverSomethingWide() {
        let window = Window(header: 56, scrollBar: true, bands: true, page: 1500), picture = window.start()
        window.scroll(picture, through: Array(stride(from: 9, through: 900, by: 11)))
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 900, at: 0)) == [])
    }

    @Test func leavesNoTraceOfTheScrollBar() {
        let window = Window(header: 56, scrollBar: true), picture = window.start()
        window.scroll(picture, through: [40, 150, 270, 400, 520, 600])
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 600, at: 0)) == [])
    }

    /// A small shelf that slides in and out while the page moves was stamped all down its side.
    @Test(arguments: [false, true])
    func leavesOutWhatFloatsOverThePage(up: Bool) {
        
        let window = Window(header: 56), start = up ? 1200 : 0, picture = window.start(at: start)
        var time = 0.0
        for step in 1...40 {
            time += 1 / 30
            // It comes and goes, stays a while, and is gone before the end.
            let drawer = switch step { case 4..<12: (step - 4) * 14; case 12..<26: 100; case 26..<34: (34 - step) * 12; default: 0 }
            _ = picture.add(window.frame(at: start + (up ? -29 : 29) * step, drawer: drawer), at: time)
        }
        _ = picture.add(window.frame(at: start + (up ? -1160 : 1160)), at: time + 1)
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 1160, at: up ? 40 : 0)) == [])
    }

    /// One that never leaves shows once, whole, where it was at the end.
    @Test func showsWhatStaysOnce() {
        let window = Window(header: 56), picture = window.start()
        var time = 0.0
        for step in 1...30 { time += 1 / 30; _ = picture.add(window.frame(at: 29 * step, drawer: 90), at: time) }
        _ = picture.add(window.frame(at: 870, drawer: 90), at: time + 1)
        let rows = rowsApart(picture.picture(), window.draw(Window.size.height + 870, at: 0))
        #expect(rows.allSatisfy { (870 + 130..<870 + 350).contains($0) } && rows.count > 200, "\(rows.first ?? 0)...\(rows.last ?? 0)")
    }

    /// A side menu that goes along at first and then sticks was there twice at the top.
    @Test func showsAMenuThatSticksOnce() {
        func image(_ offset: Int) -> CGImage {
            let window = Window(header: 56), canvas = window.context(Window.size.height)
            canvas.translateBy(x: 0, y: CGFloat(Window.size.height)); canvas.scaleBy(x: 1, y: -1)
            canvas.draw(window.draw(at: offset), in: CGRect(x: 0, y: 0, width: Window.size.width, height: Window.size.height))
            canvas.scaleBy(x: 1, y: -1); canvas.translateBy(x: 0, y: -CGFloat(Window.size.height))
            let top = max(80, 170 - offset)
            canvas.setFillColor(gray: 1, alpha: 1); canvas.fill(CGRect(x: 0, y: top - 10, width: 170, height: 230))
            for item in 0..<9 { canvas.setFillColor(gray: 0.3, alpha: 1); canvas.fill(CGRect(x: 16, y: top + item * 24, width: 50 + item * 37 % 80, height: 9)) }
            return canvas.makeImage()!
        }
        func frame(_ offset: Int) -> ScrollFrame { ScrollFrame(image(offset), space: Window.space)! }
        let picture = LongPicture(first: frame(0), scale: 1, space: Window.space)!
        for step in 1...30 { _ = picture.add(frame(step * 27), at: Double(step) / 30) }
        _ = picture.add(frame(810), at: 3)
        // The first screenful is as it was, down to where the page went under the menu.
        let long = picture.picture()!.cropping(to: CGRect(x: 0, y: 0, width: Window.size.width, height: 390))!
        #expect(rowsApart(long, image(0).cropping(to: CGRect(x: 0, y: 0, width: Window.size.width, height: 390))!) == [])
    }

    @Test func growsUpwardsToo() {
        let window = Window(header: 56, footer: 44), picture = window.start(at: 800)
        window.scroll(picture, through: [780, 700, 610, 500, 430, 520, 640, 760, 850, 900])
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 470, at: 430)) == [])
    }

    /// A flick too fast to follow leaves no hole: it waits for the page to come back.
    @Test func waitsWhenItLosesItsPlace() {
        let window = Window(header: 56), picture = window.start()
        window.scroll(picture, through: [40, 90, 150])
        #expect(picture.add(window.frame(at: 1400), at: 2) == .lost)
        #expect(picture.rows == Window.size.height + 150)
        window.scroll(picture, through: [260, 330, 400], from: 3)
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 400, at: 0)) == [])
    }

    /// Lost far down, it goes on from any part of the page it knows, not only from the last one.
    @Test func findsItsPlaceAnywhereItHasBeen() {
        let window = Window(header: 56), picture = window.start(at: 1200)
        window.scroll(picture, through: Array(stride(from: 1240, through: 2600, by: 40)))
        var time = 3.0
        for _ in 0..<4 { time += 0.02; _ = picture.add(window.frame(at: 1330), at: time) }
        window.scroll(picture, through: Array(stride(from: 1290, through: 1090, by: -40)), from: 4)
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 1510, at: 1090)) == [])
    }

    /// Past its end a page shows bare ground for a moment, which is not part of it.
    @Test func leavesOutTheBounce() {
        let window = Window(header: 56, page: 1200), picture = window.start()
        let end = 1200 - (Window.size.height - 56)
        window.scroll(picture, through: Array(stride(from: 30, to: end, by: 40)) + [end + 30, end + 60, end + 40, end + 12, end])
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + end, at: 0)) == [])
    }

    /// A page that changed fits nowhere, and then one button that looked like another far away was
    /// taken for a jump there. All that followed was written over the top of the page.
    @Test func aFewSpotsThatFitFarAwayAreNoJump() {
        func frame(_ strength: CGFloat, buttonAt y: Int) -> ScrollFrame {
            let canvas = Window().context(Window.size.height), page = Window(page: 360).draw(at: -60)
            canvas.setFillColor(gray: 1, alpha: 1)
            canvas.fill(CGRect(x: 0, y: 0, width: Window.size.width, height: Window.size.height))
            canvas.setAlpha(strength)
            canvas.draw(page, in: CGRect(x: 0, y: 0, width: Window.size.width, height: Window.size.height))
            canvas.setAlpha(1)
            canvas.setFillColor(gray: 0.2, alpha: 1)
            canvas.fill(CGRect(x: 32, y: y, width: 320, height: 12))
            // Something at the very top that went as well.
            if strength == 1 { canvas.fill(CGRect(x: 400, y: 2, width: 40, height: 4)) }
            return ScrollFrame(canvas.makeImage()!, space: Window.space)!
        }
        let step = frame(0.5, buttonAt: 456).step(since: frame(1, buttonAt: 40), expected: 4)
        if case .moved(let far) = step { Issue.record("It jumped by \(far)") }
    }

    /// A menu that stays at first, and then slides away under a logo that gets smaller, left bits of
    /// both where the menu had been.
    @Test func keepsAMenuThatShrinksAsItWas() {
        func image(_ offset: Int) -> CGImage {
            let window = Window(), height = Window.size.height, canvas = window.context(height), width = Window.size.width
            let gone = max(0, offset - 100), bar = max(48, 70 - gone / 4)
            canvas.translateBy(x: 0, y: CGFloat(height)); canvas.scaleBy(x: 1, y: -1)
            canvas.draw(window.draw(at: offset - 250), in: CGRect(x: 0, y: 0, width: width, height: height))
            canvas.scaleBy(x: 1, y: -1); canvas.translateBy(x: 0, y: -CGFloat(height))
            func fill(_ gray: CGFloat, _ x: Int, _ y: Int, _ wide: Int, _ high: Int) { canvas.setFillColor(gray: gray, alpha: 1); canvas.fill(CGRect(x: x, y: y, width: wide, height: high)) }
            fill(0.95, 0, 140 - offset, width, 100)
            fill(1, 0, -gone, width, 140)
            for x in stride(from: 40, to: 560, by: 90) { fill(0.3, x, 80 - gone, 60, 14); fill(0.5, x + 20, 112 - gone, 50, 10) }
            fill(1, 0, 0, width, bar)
            for x in [20, 290, 540] { fill(0.1, x, bar / 2 - 14, 70, 28) }
            return canvas.makeImage()!
        }
        func frame(_ offset: Int) -> ScrollFrame { ScrollFrame(image(offset), space: Window.space)! }
        let picture = LongPicture(first: frame(0), scale: 1, space: Window.space)!
        for step in 1...80 { _ = picture.add(frame(step * 9), at: Double(step) / 60) }
        _ = picture.add(frame(720), at: 3)
        #expect(rowsApart(picture.picture()?.cropping(to: CGRect(x: 0, y: 0, width: Window.size.width, height: 480)), image(0)) == [])
    }

    @Test func takesAPictureThatLoadsLate() {
        let window = Window(), picture = window.start()
        var time = 0.0
        for offset in stride(from: 30, through: 720, by: 30) { time += 0.03; _ = picture.add(window.frame(at: offset, late: true), at: time) }
        _ = picture.add(window.frame(at: 720), at: time + 0.5)
        for offset in stride(from: 750, through: 990, by: 30) { time += 0.03; _ = picture.add(window.frame(at: offset), at: time + 1) }
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 990, at: 0)) == [])
    }

    @Test func leavesOutWhatLightsUpUnderThePointer() {
        let window = Window(), picture = window.start()
        window.scroll(picture, through: [30, 80, 140, 200])
        // Line 18 lies 232 to 256 pixels down.
        _ = picture.add(window.frame(at: 200, lit: 18), at: 3, pointer: CGPoint(x: 300, y: 244))
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 200, at: 0)) == [])
    }

    /// Something that plays on a page nobody scrolls must not start a long picture.
    @Test func staysAsItIsWhenNothingScrolls() {
        let window = Window(header: 56), picture = window.start()
        #expect(picture.add(window.frame(at: 0, late: true), at: 1) == .still)
        #expect(picture.add(window.frame(at: 0, lit: 5), at: 2) == .still)
        #expect(picture.grown == 0)
    }

    @Test func stopsAtItsLimit() {
        let window = Window(), picture = LongPicture(first: window.frame(at: 0), scale: 1, space: Window.space, limit: 700)!
        #expect(window.scroll(picture, through: [100, 200]).first == .followed)
        #expect(picture.add(window.frame(at: 300), at: 5) == .full)
        #expect(picture.rows == 680)
    }
}
