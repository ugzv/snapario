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
    /// The scroll bar has a strip of its own beside the page.
    var gutter = false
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
    /// `drawer` is how far a panel of its own has slid in over the page from the right, and `over`
    /// draws what else lies on top.
    func draw(_ height: Int = Self.size.height, at offset: Int, moving: Bool = false, late: Bool = false, lit: Int? = nil, drawer: Int = 0, over: (((CGFloat, CGRect) -> Void) -> Void)? = nil) -> CGImage {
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
        if gutter {
            // Dark parts of the page go up to the strip, and the thumb in it goes its own way.
            for part in 0..<page / 500 { fill(0.1, CGRect(x: width - 60, y: CGFloat(part * 500 + 300 + header - offset), width: 60, height: 160)) }
            fill(0.98, CGRect(x: width - 15, y: 0, width: 15, height: CGFloat(height)))
            fill(0.93, CGRect(x: width - 12, y: 0, width: 9, height: CGFloat(height)))
            if height == Self.size.height { fill(0.5, CGRect(x: width - 12, y: 2 + CGFloat(offset) / CGFloat(page) * CGFloat(height), width: 9, height: CGFloat(height * height / page))) }
        }
        if drawer > 0 {
            let left = width - CGFloat(drawer)
            // A soft shadow, a plain ground, and something written on it.
            for step in 0..<12 { fill(0.98 - CGFloat(step) * 0.02, CGRect(x: left - 12 + CGFloat(step), y: 130, width: 1, height: 220)) }
            fill(0.7, CGRect(x: left, y: 130, width: width, height: 220))
            for item in 0..<3 { fill(0.2, CGRect(x: left + 14, y: CGFloat(150 + item * 64), width: 60, height: 40)) }
        }
        over?(fill)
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

    /// With a mouse the scroll bar is always there, in a strip of its own, and pieces of it were
    /// left all the way down.
    @Test func leavesTheStripOfTheScrollBarBare() {
        let window = Window(header: 56, gutter: true), picture = window.start()
        window.scroll(picture, through: Array(stride(from: 20, through: 1400, by: 60)))
        #expect(rowsApart(picture.picture(), window.draw(Window.size.height + 1400, at: 0)) == [])
        // A dark part of a page without such a strip is no scroll bar.
        let plain = Window(gutter: false, page: 1200), long = plain.start()
        plain.scroll(long, through: Array(stride(from: 20, through: 700, by: 40)))
        #expect(rowsApart(long.picture(), plain.draw(Window.size.height + 700, at: 0)) == [])
    }

    /// The strip was given up for a page when the thumb began against the end of it, and when it jumped
    /// up just as far as the page went, as it can when a page gets longer.
    @Test(arguments: [[4, 9, 14, 19, 24, 29], [100, 110, 120, 60, 65, 70]])
    func knowsTheThumbOfAScrollBar(thumb: [Int]) {
        func frame(_ i: Int) -> ScrollFrame {
            let canvas = Window().context(480)
            canvas.saveGState()
            canvas.translateBy(x: 0, y: 480)
            canvas.scaleBy(x: 1, y: -1)
            canvas.draw(Window(header: 56).draw(at: i * 60), in: CGRect(x: 0, y: 0, width: 640, height: 480))
            canvas.restoreGState()
            // White around a gray track that is round at its ends.
            func fill(_ gray: CGFloat, _ x: Int, _ y: Int, _ width: Int, _ height: Int) {
                canvas.setFillColor(gray: gray, alpha: 1)
                canvas.fill(CGRect(x: x, y: y, width: width, height: height))
            }
            fill(1, 625, 0, 15, 480)
            fill(0.95, 628, 11, 9, 458)
            fill(0.95, 630, 4, 5, 472)
            fill(0.5, 628, thumb[i] + 7, 9, 62)
            fill(0.5, 630, thumb[i], 5, 76)
            return ScrollFrame(canvas.makeImage()!, space: Window.space)!
        }
        var gutter = ScrollGutter(frame(0), scale: 1)
        for i in 1..<thumb.count { gutter.take(frame(i), shift: 60) }
        #expect((628..<637).allSatisfy { gutter.color($0, at: 300) != nil && gutter.color($0, at: 477) != nil })
    }

    /// A browser lets a box that sticks waver by a pixel while the page moves. It was taken for a part of
    /// the page, and pieces of it were left all the way down.
    @Test func knowsABoxThatWavers() {
        func draw(_ height: Int, _ offset: Int, _ sway: Int) -> CGImage {
            Window(header: 56).draw(height, at: offset) { fill in
                fill(1, CGRect(x: 470, y: 56, width: 170, height: height))
                fill(0.93, CGRect(x: 480, y: 76 + sway, width: 140, height: 110))
                for line in 0..<4 { fill(0.1, CGRect(x: 494, y: 90 + sway + line * 24, width: 60 + line * 9, height: 10)) }
            }
        }
        func frame(_ offset: Int, _ sway: Int) -> ScrollFrame { ScrollFrame(draw(480, offset, sway), space: Window.space)! }
        let picture = LongPicture(first: frame(0, 0), scale: 1, space: Window.space)!
        var offset = 0
        for i in 1...40 {
            offset += 11 + i * 17 % 40
            _ = picture.add(frame(offset, i * 7 % 3 == 0 ? 1 : 0), at: Double(i) / 30)
        }
        _ = picture.add(frame(offset, 0), at: 3)
        #expect(rowsApart(picture.picture(), draw(480 + offset, 0, 0)) == [])
    }

    /// A thin edge all the way down a window, past its title bar too, was taken for the bare strip, and
    /// the end of the title bar was painted over.
    @Test func keepsTheTitleBarAboveTheScrollBar() {
        func draw(_ height: Int, _ offset: Int) -> CGImage {
            Window(header: 56, gutter: true).draw(height, at: offset) { fill in
                fill(0.89, CGRect(x: 0, y: 0, width: 640, height: 30))
                fill(0.05, CGRect(x: 618, y: 10, width: 11, height: 11))
                fill(0.38, CGRect(x: 639, y: 0, width: 1, height: height))
            }
        }
        let picture = LongPicture(first: ScrollFrame(draw(480, 0), space: Window.space)!, scale: 1, space: Window.space)!
        for i in 1...20 { _ = picture.add(ScrollFrame(draw(480, i * 60), space: Window.space)!, at: Double(i) / 30) }
        #expect(rowsApart(picture.picture(), draw(480 + 1200, 0)).filter { $0 < 30 } == [])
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

    /// The lists beside an article that stay under the header left slices of themselves all the way
    /// down, and with a quick flick they took the lines between them for one thing with themselves.
    @Test(arguments: [(23, false), (23, true), (61, true), (97, true)])
    func leavesAListThatStaysAtTheTop(by step: Int, both: Bool) {
        func image(_ offset: Int, list: Bool = true, _ tall: Int = Window.size.height) -> CGImage {
            let window = Window(header: 56), canvas = window.context(tall)
            canvas.translateBy(x: 0, y: CGFloat(tall)); canvas.scaleBy(x: 1, y: -1)
            canvas.draw(window.draw(tall, at: offset), in: CGRect(x: 0, y: 0, width: Window.size.width, height: tall))
            canvas.clip(to: CGRect(x: 0, y: 0, width: 200, height: tall - 56))
            canvas.setFillColor(gray: 1, alpha: 1); canvas.fill(CGRect(x: 0, y: 0, width: 200, height: tall))
            canvas.setFillColor(gray: 0.3, alpha: 1)
            if both {
                canvas.resetClip()
                canvas.setFillColor(gray: 1, alpha: 1); canvas.fill(CGRect(x: 500, y: 0, width: 140, height: tall - 56))
                canvas.setFillColor(gray: 0.3, alpha: 1)
                if list { for item in 0..<9 { canvas.fill(CGRect(x: 520, y: tall - 72 - item * 24, width: 40 + item * 37 % 50, height: 9)) } }
            }
            if list { for item in 0..<22 { for word in 0..<1 + item % 3 { canvas.fill(CGRect(x: 40 + word * 34, y: tall - 72 - item * 20, width: 14 + (item * 37 + word * 11) % 18, height: 9)) } } }
            return canvas.makeImage()!
        }
        func frame(_ offset: Int) -> ScrollFrame { ScrollFrame(image(offset), space: Window.space)! }
        let picture = LongPicture(first: frame(0), scale: 1, space: Window.space)!
        let end = 1380 / step * step
        for i in 1...end / step { _ = picture.add(frame(i * step), at: Double(i) / 60) }
        _ = picture.add(frame(end), at: 3)
        let below = CGRect(x: 0, y: 480, width: Window.size.width, height: end - 420)
        #expect(rowsApart(picture.picture()?.cropping(to: below), image(0, list: false, 480 + end).cropping(to: below)!) == [])
        #expect(rowsApart(picture.picture()?.cropping(to: CGRect(x: 0, y: 0, width: Window.size.width, height: 480)), image(0)) == [])
    }

    /// A header and lists that go along at first and then stick go less far than the page in the frame
    /// in which they do. Nothing explained that frame, nor any after it. With few words between the
    /// lists, their rows were taken for bars, and words were left out.
    @Test(arguments: [30, 50, 90], [1, 3])
    func followsThePageAsItsSidesStick(by step: Int, every: Int) {
        func image(_ offset: Int, _ tall: Int = Window.size.height) -> CGImage {
            let canvas = Window().context(tall), stuck = max(0, 70 - offset)
            func fill(_ gray: CGFloat, _ x: Int, _ y: Int, _ width: Int, _ height: Int) { canvas.setFillColor(gray: gray, alpha: 1); canvas.fill(CGRect(x: x, y: y, width: width, height: height)) }
            fill(1, 0, 0, 640, tall)
            for line in stride(from: 0, to: 90, by: every) { for word in 0..<4 { fill(CGFloat((line * 7 + word * 3) % 8) / 16, 220 + word * 62 + line * 5 % 9, 130 + line * 24 - offset, 18 + (line * 13 + word * 29) % 38, 10) } }
            fill(1, 0, stuck, 200, tall); fill(1, 490, stuck, 150, tall)
            for item in 0..<24 { for word in 0..<1 + item % 3 { fill(0.3, 30 + word * 44, stuck + 60 + item * 20, 16 + (item * 37 + word * 11) % 24, 9) } }
            for item in 0..<10 { fill(0.3, 510, stuck + 60 + item * 22, 40 + item * 37 % 60, 9) }
            fill(0.9, 0, stuck, 640, 44); fill(0.2, 20, stuck + 14, 90, 14); fill(0.2, 300, stuck + 14, 180, 14)
            return canvas.makeImage()!
        }
        let picture = LongPicture(first: ScrollFrame(image(0), space: Window.space)!, scale: 1, space: Window.space)!
        let end = 900 / step * step
        for i in 1...end / step { #expect(picture.add(ScrollFrame(image(i * step), space: Window.space)!, at: Double(i) / 60) == .followed) }
        _ = picture.add(ScrollFrame(image(end), space: Window.space)!, at: 3)
        #expect(picture.place == end)
        let page = CGRect(x: 208, y: 120, width: 272, height: 360 + end)
        #expect(rowsApart(picture.picture()?.cropping(to: page), image(0, 480 + end).cropping(to: page)!) == [])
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
    /// A photo that comes in at the bottom has more to go by than all the words above it, and those
    /// were outvoted: a quick flick then lost its place.
    @Test func followsTheWordsWhenAPhotoComesIn() {
        func frame(_ offset: Int) -> ScrollFrame {
            let canvas = Window().context(480)
            canvas.setFillColor(gray: 1, alpha: 1); canvas.fill(CGRect(x: 0, y: 0, width: 640, height: 480))
            for line in 0..<7 { for word in 0..<5 {
                canvas.setFillColor(gray: 0.2, alpha: 1)
                canvas.fill(CGRect(x: 40 + word * 90 + line * 7, y: 160 + line * 34 - offset, width: 20 + (line * 5 + word * 3) % 7 * 7, height: 9))
            } }
            for y in 0..<100 { for x in 0..<80 {
                let mixed: Int = y * 7919 + x * 104_729 + y * x * 31
                canvas.setFillColor(gray: CGFloat(mixed % 97) / 97, alpha: 1)
                canvas.fill(CGRect(x: x * 8, y: 480 + y * 4 - offset, width: 8, height: 4))
            } }
            return ScrollFrame(canvas.makeImage()!, space: Window.space)!
        }
        #expect(frame(130).step(since: frame(0), expected: 60) == .moved(130))
        // Once the place is lost, so few words may be others that look the same, further down.
        let picture = LongPicture(first: frame(0), scale: 1, space: Window.space)!
        #expect(picture.add(frame(420), at: 1) == .lost)
        #expect(picture.add(frame(130), at: 2) == .lost)
    }

    /// While a page goes fast, a browser puts each photo on the row nearest to it. With some of them a
    /// row further than the words, not enough fitted and the place was lost.
    @Test func followsPhotosThatAreARowOff() {
        var number: UInt32 = 7
        let tones = (0..<8 * 150 * 8).map { _ in
            number = number &* 1_664_525 &+ 1_013_904_223
            return CGFloat(number >> 24) / 255
        }
        func frame(at offset: Int, off: Int) -> ScrollFrame {
            let canvas = Window().context(480)
            canvas.setFillColor(gray: 1, alpha: 1)
            canvas.fill(CGRect(x: 0, y: 0, width: 640, height: 480))
            for photo in 0..<8 {
                for y in 0..<150 { for x in 0..<8 {
                    canvas.setFillColor(gray: tones[(photo * 150 + y) * 8 + x], alpha: 1)
                    let top = photo / 4 * 320 + 20 + y * 2 - offset + (photo % 2 == 0 ? 0 : off)
                    canvas.fill(CGRect(x: photo % 4 * 160 + 16 + x * 16, y: top, width: 16, height: 2))
                } }
            }
            return ScrollFrame(canvas.makeImage()!, space: Window.space)!
        }
        let step = frame(at: 160, off: 1).step(since: frame(at: 0, off: 0), expected: 90)
        #expect(step == .moved(160) || step == .moved(159))
    }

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

    /// An ad that opens pushes everything below it down. Half of the words were kept from before
    /// and half from after.
    @Test(arguments: [(9, 14, 0), (40, 14, 0), (120, 14, 0), (120, 90, 0), (40, 30, 4), (0, 14, 0), (0, 90, 0)])
    func staysWholeWhenThePageMakesRoom(_ speed: Int, _ gap: Int, _ steps: Int) {
        let height = Window.size.height, width = Window.size.width, ad = 760
        func image(_ offset: Int, _ open: Int, _ tall: Int = Window.size.height) -> CGImage {
            let window = Window(), canvas = window.context(tall)
            canvas.translateBy(x: 0, y: CGFloat(tall)); canvas.scaleBy(x: 1, y: -1)
            func part(_ rows: Range<Int>, _ at: Int) {
                let seen = rows.clamped(to: 0..<tall)
                guard !seen.isEmpty else { return }
                canvas.saveGState()
                canvas.clip(to: CGRect(x: 0, y: tall - seen.upperBound, width: width, height: seen.count))
                canvas.draw(window.draw(tall, at: at), in: CGRect(x: 0, y: 0, width: width, height: tall))
                canvas.restoreGState()
            }
            let from = ad - offset
            part(min(0, from)..<from, offset)
            part(from + 60 + open..<max(from + 61 + open, tall), offset - 60 - open)
            canvas.setFillColor(gray: 0.85, alpha: 1)
            canvas.fill(CGRect(x: 0, y: tall - from - 60 - open, width: width, height: 60 + open))
            return canvas.makeImage()!
        }
        func frame(_ offset: Int, _ open: Int) -> ScrollFrame { ScrollFrame(image(offset, open), space: Window.space)! }
        // It opens once the words below it are halfway up the window.
        for opens in [500, 560, 640] {
            let picture = LongPicture(first: frame(0, 0), scale: 1, space: Window.space)!
            var offset = 0, open = 0, now = 0.0
            func add() { now += 1 / 60; _ = picture.add(frame(offset, open), at: now) }
            while offset < opens { offset += min(max(speed, 20), opens - offset); add() }
            if speed == 0 { for _ in 0..<4 { add() } }
            for step in 1...max(1, steps) { open = gap * step / max(1, steps); offset += speed; add() }
            if speed == 0 { for _ in 0..<4 { add() } }
            while offset < 1400 { offset += min(max(speed, 20), 1400 - offset); add() }
            now += 1; add()
            // What opened as the last of it left the window may be missing, but never a word.
            let missing = height + 1400 - picture.rows
            #expect(missing == 0 || missing <= gap && opens == 640 || opens == 500 && speed == 120)
            #expect(rowsApart(picture.picture(), image(0, gap - missing, picture.rows)) == [], "opened at \(opens)")
        }
    }

    /// A line of news that moves up by itself was taken for the page moving, and all that followed
    /// lay that much too low.
    @Test func aThingThatMovesOnAPageAtRestIsNotThePage() {
        let window = Window(header: 40)
        func frame(_ offset: Int, _ news: Int) -> ScrollFrame {
            let height = Window.size.height, canvas = window.context(height)
            canvas.translateBy(x: 0, y: CGFloat(height)); canvas.scaleBy(x: 1, y: -1)
            canvas.draw(window.draw(at: offset), in: CGRect(x: 0, y: 0, width: Window.size.width, height: height))
            canvas.clip(to: CGRect(x: 300, y: height - 700 + offset, width: 200, height: 72))
            canvas.setFillColor(gray: 1, alpha: 1); canvas.fill(CGRect(x: 0, y: 0, width: 640, height: height))
            canvas.setFillColor(gray: 0.1, alpha: 1)
            for line in 0..<12 { canvas.fill(CGRect(x: 304 + line * 31 % 50, y: height - 700 + offset + 80 - line * 18 + news, width: 90 + line * 17 % 50, height: 9)) }
            return ScrollFrame(canvas.makeImage()!, space: Window.space)!
        }
        #expect(frame(400, 7).step(since: frame(400, 0), expected: 8) == .still)
        // The page itself is followed all the same.
        #expect(frame(412, 7).step(since: frame(400, 0), expected: 8) == .moved(12))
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
