import CoreGraphics
import Foundation
import Testing
@testable import SnaparioCore

@Test func adaptiveTakesItsHueFromThePictureAndIgnoresTransparentPixels() {
    let blue: [UInt8] = [50, 165, 255, 255]
    let black: [UInt8] = [10, 10, 10, 255]
    #expect((0.5...0.68).contains(AdaptivePalette(rgba: Array(repeating: blue, count: 25).flatMap { $0 }, side: 5).hue))
    let orange: [UInt8] = [175, 70, 5, 255]
    #expect(AdaptivePalette(rgba: orange + [0, 0, 0, 0] + black + orange, side: 2).hue < 0.16)
}

/// What shows of a backdrop, with how far down each colour sits, 0 to 1.
private func shown(_ backdrop: Backdrop, flow: Double) -> [(tint: Tint, light: Double, y: Double)] {
    let side = 24
    let layers = backdrop.layers(side: side, flow: flow).map { layer in
        (pixels: layer.pixels, path: layer.outline.map { points in
            let path = CGMutablePath()
            path.addLines(between: points)
            return path
        })
    }
    return (0..<(side * side)).compactMap { at in
        let x = (Double(at % side) + 0.5) / Double(side), y = (Double(at / side) + 0.5) / Double(side)
        guard let top = layers.last(where: { $0.path?.contains(CGPoint(x: x, y: y)) ?? true }) else { return nil }
        let red = Double(top.pixels[at * 4]) / 255, green = Double(top.pixels[at * 4 + 1]) / 255, blue = Double(top.pixels[at * 4 + 2]) / 255
        return (Tint(red: red, green: green, blue: blue),
                (0.2126 * red * red + 0.7152 * green * green + 0.0722 * blue * blue).squareRoot(), y)
    }
}

/// `color` and `other` by turns, pixel by pixel, or `color` in the middle of `other`.
private func subject(_ color: [UInt8], _ other: [UInt8], busy: Bool) -> AdaptivePalette {
    let side = 16
    return AdaptivePalette(rgba: (0..<(side * side)).flatMap { i in
        let x = i % side, y = i / side
        return (busy ? (x + y) % 2 == 0 : (5...10).contains(x) && (5...10).contains(y)) ? color : other
    }, side: side)
}

private let white: [UInt8] = [255, 255, 255, 255], ink: [UInt8] = [16, 18, 24, 255]

/// Orange captures used to get brown edges, yellow ones khaki and white ones a smear of near black.
@Test(arguments: [false, true], [1, Backdrop.mostSheets])
func backdropsStayColourfulAndBrightForEveryHue(deep: Bool, room: Int) {
    // The odd steps hold the hues that come closest to each limit.
    for step in stride(from: 1, to: 18, by: 2) {
        let rgb = Tint.linear(Tint(lightness: 0.7, chroma: 0.1, hue: Double(step) / 18).shown.lab)
        let color = (0..<3).map { UInt8(255 * pow(min(1, max(0, rgb[$0])), 1 / 2.2)) } + [255]
        for palette in [subject(color, white, busy: false), subject(color, ink, busy: false), subject(color, white, busy: true)] {
            for flow in [0.5, 1] {
                for (tint, light, y) in shown(Backdrop(palette, deep: deep, room: room), flow: flow) {
                    // Studio may go as deep as Ember and Tide do, and no deeper.
                    #expect(tint.chroma > 0.02 && tint.lightness > (deep ? 0.28 : 0.4))
                    let fromYellow = tint.hue - 0.3
                    if abs(fromYellow - fromYellow.rounded()) < 0.03 { #expect(tint.lightness > 0.65) }
                    // Under the picture the footer's dark type needs this much light, or the app
                    // fades the colours to white there.
                    if !deep, flow <= 0.5, y > 0.9 { #expect(light > 0.67) }
                }
            }
        }
    }
}

/// A photo used to compete with as much contrast and as many folds as an empty page gets.
@Test func theBackdropQuietensAsThePictureGetsBusier() {
    let blue: [UInt8] = [40, 110, 220, 255]
    let page = subject(blue, white, busy: false), photo = subject(blue, white, busy: true)
    #expect(page.busyness < 0.2 && photo.busyness > 0.8)
    func spread(_ palette: AdaptivePalette) -> Double {
        let lights = shown(Backdrop(palette), flow: 0.5).map(\.tint.lightness)
        return lights.max()! - lights.min()!
    }
    #expect(spread(photo) < spread(page) * 0.75)
    let sheets = Backdrop(photo).layers(side: 4, flow: 0.5).count - 1
    #expect((1..<Backdrop.mostSheets).contains(sheets))
}

/// Strong colours side by side are busy even when each of them is flat.
@Test func aMixOfFlatColoursCountsAsBusy() {
    let colors: [[UInt8]] = [[230, 46, 46, 255], [46, 200, 46, 255], [46, 46, 230, 255], [240, 200, 30, 255]]
    let chart = AdaptivePalette(rgba: (0..<(16 * 16)).flatMap { colors[$0 % 16 / 4] }, side: 16)
    let flat = AdaptivePalette(rgba: Array(repeating: colors[2], count: 16 * 16).flatMap { $0 }, side: 16)
    #expect(chart.busyness > 0.8 && flat.busyness == 0)
}

@Test func aDarkPictureGetsDeeperColoursThanALightOne() {
    let blue: [UInt8] = [40, 110, 220, 255]
    func darkest(_ page: [UInt8]) -> Double {
        shown(Backdrop(subject(blue, page, busy: false)), flow: 0.5).map(\.tint.lightness).min()!
    }
    #expect(darkest(ink) < darkest(white) - 0.05)
}

/// Sheets that miss the canvas leave a flat blend, and the same ones for all look like a stock picture.
@Test func everyPictureGetsItsOwnSheetsAcrossTheEdges() {
    for count in 1...Backdrop.mostSheets {
        var seen: [[CGPoint]] = []
        for color in [[230, 46, 46, 255], [46, 230, 46, 255], [46, 46, 230, 255]] as [[UInt8]] {
            for left in [true, false] {
                let picture = (0..<(16 * 16)).flatMap { pixel -> [UInt8] in
                    let isTop = pixel / 16 < 6, isLeft = pixel % 16 < 8
                    return isTop && isLeft == left ? color : white
                }
                let backdrop = Backdrop(AdaptivePalette(rgba: picture, side: 16), room: count)
                let sheets = backdrop.layers(side: 4, flow: 0.5).compactMap(\.outline)
                #expect(sheets.count == count)
                for sheet in sheets {
                    #expect(sheet.contains { (0...1).contains($0.x) && (0...1).contains($0.y) })
                }
                #expect(!seen.contains(sheets[0]))
                seen.append(sheets[0])
            }
        }
    }
    #expect(Backdrop(ramp: [0xffffff, 0]).layers(side: 4, flow: 0.5).count == 1)
}

/// Folds round a button are noise in a thin margin, and a dialog without them looks flat.
@Test func sheetsComeWithTheRoomRoundThePicture() throws {
    func count(_ width: CGFloat, _ height: CGFloat) throws -> Int {
        let canvas = try #require(CaptureFrame(.adaptive).layout(for: CGSize(width: width, height: height))).size
        return Backdrop.sheetCount(shortSide: min(canvas.width, canvas.height))
    }
    #expect(try count(216, 72) == 0)
    #expect(try count(1500, 96) == 0)
    #expect((1..<Backdrop.mostSheets).contains(try count(640, 360)))
    #expect(try count(1300, 900) == Backdrop.mostSheets)
    #expect(try count(12, 8) == 0)
}

@Test func adaptiveKeepsPurpleCardsPurpleAndVariesTheFrameWithCoverage() {
    let yellow: [UInt8] = [255, 195, 30, 255]
    let purple: [UInt8] = [104, 96, 246, 255]
    let paper: [UInt8] = [235, 239, 255, 255]
    func frame(_ count: Int) -> AdaptivePalette {
        let pixels = Array(repeating: purple, count: count) + Array(repeating: paper, count: 100 - count)
        return AdaptivePalette(rgba: pixels.flatMap { $0 }, side: 10, icon: yellow)
    }
    let card = frame(12), banner = frame(84)
    #expect((0.63...0.72).contains(card.hue) && (0.63...0.72).contains(banner.hue))
    #expect(card.accent.map { (0.1...0.16).contains($0) } == true)
    #expect(card.intensity < banner.intensity)
}

@Test func adaptiveRecognizesPaleCreamOnAnOtherwiseWhitePage() {
    let white: [UInt8] = [255, 255, 255, 255]
    let cream: [UInt8] = [255, 246, 232, 255]
    let card = AdaptivePalette(rgba: cream + white + white + white, side: 2)
    #expect((0.05...0.13).contains(card.hue))
}

@Test func adaptiveTracksWhereTheColorSitsEvenWithTheSameSiteIcon() {
    let teal: [UInt8] = [20, 188, 180, 255]
    let paper: [UInt8] = [250, 250, 250, 255]
    let top = AdaptivePalette(rgba: teal + teal + paper + paper, side: 2, icon: teal)
    let bottom = AdaptivePalette(rgba: paper + paper + teal + teal, side: 2, icon: teal)
    #expect(top.hue == bottom.hue && top.center.y < bottom.center.y)
}

@Test func discardedCornersCannotTurnACreamCardBlue() {
    let white: [UInt8] = [255, 255, 255, 255]
    let cream: [UInt8] = [255, 246, 232, 255]
    let blue: [UInt8] = [0, 100, 255, 255]
    var card = Array(repeating: white, count: 32 * 32)
    for i in 320..<640 { card[i] = cream }
    let plain = AdaptivePalette(rgba: card.flatMap { $0 }, side: 32)
    card[0] = blue
    let rounded = AdaptivePalette(rgba: card.flatMap { $0 }, side: 32)
    #expect(rounded.hue == plain.hue && rounded.secondary == plain.secondary)
}

@Test func sparseBlueControlsDoNotMakeEveryNeutralPageBlue() {
    let white: [UInt8] = [255, 255, 255, 255]
    let blue: [UInt8] = [0, 100, 255, 255]
    let amber: [UInt8] = [255, 154, 50, 255]
    let paper = AdaptivePalette(rgba: white, side: 1)
    #expect(!(0.5...0.7).contains(paper.hue))
    let controls = Array(repeating: blue, count: 10) + [amber] + Array(repeating: white, count: 1589)
    let mixed = AdaptivePalette(rgba: controls.flatMap { $0 }, side: 40)
    #expect((0.5...0.7).contains(mixed.hue))
    #expect((0.02...0.15).contains(mixed.secondary))
}

@Test func aSiteColourLeadsOnlyWhereThePageHasNone() {
    let white = [UInt8](repeating: 255, count: 16)
    let red: [UInt8] = [255, 0, 0, 255]
    let plain = AdaptivePalette(rgba: white, side: 2)
    let page = AdaptivePalette(rgba: white, side: 2, icon: red)
    #expect(page.hue < 0.05 || page.hue > 0.95)
    // A black or white logo has no colour to give.
    #expect(AdaptivePalette(rgba: white, side: 2, icon: white).hue == plain.hue)
    #expect(AdaptivePalette(rgba: white, side: 2, icon: [0, 0, 0, 255]).hue == plain.hue)
    // On a page with colour of its own, the site's stays an accent.
    let blue: [UInt8] = [0, 100, 255, 255]
    let card = AdaptivePalette(rgba: Array(repeating: blue, count: 4).flatMap { $0 }, side: 2, icon: red)
    #expect((0.5...0.7).contains(card.hue))
    #expect(card.accent.map { $0 < 0.05 || $0 > 0.95 } == true)
}

@Test func aSmallPureColourBecomesTheAccent() {
    let blue: [UInt8] = [40, 120, 220, 255]
    let sun: [UInt8] = [255, 210, 63, 255]
    let grey: [UInt8] = [150, 150, 150, 255]
    // Ten suns on a blue card count; ten grey-yellow specks would not.
    let card = AdaptivePalette(rgba: (Array(repeating: sun, count: 10) + Array(repeating: blue, count: 1590)).flatMap { $0 }, side: 40)
    #expect(card.accent.map { (0.1...0.16).contains($0) } == true)
    let plain = AdaptivePalette(rgba: (Array(repeating: grey, count: 10) + Array(repeating: blue, count: 1590)).flatMap { $0 }, side: 40)
    #expect(plain.accent == nil)
}
