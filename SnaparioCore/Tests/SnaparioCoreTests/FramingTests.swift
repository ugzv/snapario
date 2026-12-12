import CoreGraphics
import Testing
@testable import SnaparioCore

private let cell = CGSize(width: 200, height: 100)

private func shape(_ width: CGFloat, _ height: CGFloat, known: Bool = true) -> CellShape {
    CellShape(aspect: width / height, trueSize: known ? CGSize(width: width, height: height) : nil)
}

private let frameCases: [(String, CellShape, CGSize, CGRect)] = [
    // Prevents: a picture stretched out of shape to match its cell.
    ("same shape fills the cell", shape(800, 400), cell, CGRect(x: 0, y: 0, width: 200, height: 100)),
    // Prevents: a wide strip blown up to the cell's height, which made it blurry.
    ("small strip keeps its true size", shape(700, 50), cell, CGRect(x: 0, y: 25, width: 700, height: 50)),
    // Prevents: a small picture stretched to fill a big cell.
    ("small picture sits in the middle", shape(80, 40), cell, CGRect(x: 60, y: 30, width: 80, height: 40)),
    // Prevents: a long page showing its middle and not its top.
    ("tall picture keeps its top", shape(400, 4000), cell, CGRect(x: 0, y: 0, width: 200, height: 2000)),
    // Prevents: a wide picture showing its middle and not where its lines start.
    ("wide picture keeps its left", shape(4000, 400), cell, CGRect(x: 0, y: 0, width: 1000, height: 100)),
    // Prevents: a video or document, whose size is not on file, left uncovered or misplaced.
    ("unknown size covers the cell", shape(16, 9, known: false), cell, CGRect(x: 0, y: 0, width: 200, height: 112.5)),
]

@Test(arguments: frameCases)
func pictureFrame(name: String, shape: CellShape, cell: CGSize, expected: CGRect) {
    let frame = Framing.frame(of: shape, in: cell)
    #expect(abs(frame.minX - expected.minX) < 0.01 && abs(frame.minY - expected.minY) < 0.01, "\(name)")
    #expect(abs(frame.width - expected.width) < 0.01 && abs(frame.height - expected.height) < 0.01, "\(name)")
}

private let widest = Framing.aspectLimits.upperBound
private let narrowest = Framing.aspectLimits.lowerBound

/// Each case: the pictures, and the size expected for each cell in a row 240 wide, at most
/// 120 tall, with gaps of 4.
private let rowCases: [(String, [CellShape], [CGSize])] = [
    // Prevents: a row that does not reach both edges.
    ("two pictures share the width", [shape(1000, 1000), shape(1000, 1000)], [CGSize(width: 118, height: 118), CGSize(width: 118, height: 118)]),
    // Prevents: a lone screenshot stopping just short of the row's edge, a lopsided margin.
    ("row just short of the width fills it", [shape(1800, 1000)], [CGSize(width: 240, height: 120)]),
    // Prevents: filling that margin by stretching a picture past its true size.
    ("filling never passes true size", [shape(216, 120)], [CGSize(width: 216, height: 120)]),
    // Prevents: one narrow picture growing as tall as the row is wide.
    ("row stops at its tallest", [shape(1000, 1000)], [CGSize(width: 120, height: 120)]),
    // Prevents: an extreme picture getting a sliver of a cell or a whole row to itself.
    ("extreme shapes stay within limits", [shape(300, 3000), shape(1000, 1000)],
     [CGSize(width: narrowest * 120, height: 120), CGSize(width: 120, height: 120)]),
    // Prevents: a cell taller than its small picture, which stretched it or left bands.
    ("small picture gets a small row", [shape(180, 60)], [CGSize(width: 180, height: 60)]),
    // Prevents: a thin strip shown as a narrow cell with the row's width unused.
    ("strip takes the spare width", [shape(900, 60)], [CGSize(width: 240, height: 60)]),
    // Prevents: a cell too short for the buttons shown on a picture.
    ("tiny picture keeps a usable row", [shape(40, 10)], [CGSize(width: Framing.minRowHeight * widest, height: Framing.minRowHeight)]),
    // Prevents: one small picture shrinking the big ones beside it.
    ("big neighbour sets the height", [shape(40, 20), shape(1000, 1000)],
     [CGSize(width: 236.0 / 3 * 2, height: 236.0 / 3), CGSize(width: 236.0 / 3, height: 236.0 / 3)]),
]

@Test(arguments: rowCases)
func rowCells(name: String, shapes: [CellShape], expected: [CGSize]) {
    let frames = Framing.row(shapes, width: 240, maxHeight: 120, spacing: 4)
    #expect(frames.count == expected.count, "\(name)")
    for (frame, size) in zip(frames, expected) {
        #expect(abs(frame.width - size.width) < 0.01 && abs(frame.height - size.height) < 0.01, "\(name)")
    }
    // Prevents: cells that overlap or spill out of the row.
    for (left, right) in zip(frames, frames.dropFirst()) { #expect(abs(right.minX - left.maxX - 4) < 0.01, "\(name)") }
    #expect((frames.last?.maxX ?? 0) <= 240.01, "\(name)")
}

// A full first row, and a shorter second row that leaves room on its right. Y grows down.
private let grid = [
    CGRect(x: 0, y: 0, width: 100, height: 50), CGRect(x: 105, y: 0, width: 95, height: 50),
    CGRect(x: 0, y: 55, width: 80, height: 40),
]

private let pointerCases: [(String, CGPoint, Int?)] = [
    ("on a picture", CGPoint(x: 150, y: 20), 1),
    // Prevents: the whole set lighting up each time the pointer crosses a gap.
    ("gap between pictures", CGPoint(x: 102, y: 20), 0),
    ("gap between rows", CGPoint(x: 150, y: 52), 1),
    // Prevents: the whole set lighting up beside a shorter last row.
    ("room beside a short row", CGPoint(x: 180, y: 80), 2),
    ("margin under the pictures", CGPoint(x: 40, y: 104), 2),
    ("raised edge below the heading", CGPoint(x: 150, y: -grid[1].height * (Framing.lift - 1) / 2), 1),
    // The heading is where the whole set is meant.
    ("above the pictures", CGPoint(x: 40, y: -10), nil),
]

@Test(arguments: pointerCases)
func pointerCell(name: String, point: CGPoint, expected: Int?) {
    #expect(Framing.cell(at: point, in: grid, yUp: false) == expected, "\(name)")
}

@Test func pointerCellWithYUpTreatsTheTopAsLargestY() {
    let flipped = grid.map { CGRect(x: $0.minX, y: 100 - $0.maxY, width: $0.width, height: $0.height) }
    let gap = flipped[0].maxY + Framing.headingGap
    #expect(Framing.cell(at: CGPoint(x: 40, y: gap), in: flipped, yUp: true) == 0)
    #expect(Framing.cell(at: CGPoint(x: 40, y: 110), in: flipped, yUp: true) == nil)
    #expect(Framing.cell(at: CGPoint(x: 180, y: 20), in: flipped, yUp: true) == 2)
}

/// Prevents: a preview with too few pixels for the cell it ends up in, the cause of blur.
@Test(arguments: [0.05, 0.4, 1, 1.6, 2.4, 3.2, 14] as [CGFloat], [1, 2] as [CGFloat])
func previewCoversItsLargestCell(aspect: CGFloat, scale: CGFloat) {
    let largest = CGSize(width: 264, height: 132)
    let side = CGFloat(Framing.pixelSide(aspect: aspect, largestCell: largest, scale: scale))
    let pixels = CGSize(width: aspect >= 1 ? side : side * aspect, height: aspect >= 1 ? side / aspect : side)
    let lone = Framing.row([CellShape(aspect: aspect)], width: largest.width, maxHeight: largest.height, spacing: 0)[0].size
    let drawn = Framing.frame(of: CellShape(aspect: aspect), in: lone)
    let capped = side >= CGFloat(Framing.maxPixelSide)
    #expect(capped || pixels.width >= drawn.width * Framing.lift * scale - 1)
    #expect(capped || pixels.height >= drawn.height * Framing.lift * scale - 1)
}

@Test("Every row of a set gets a picture, and the rows come out about equally wide", arguments: [
    (aspects: [1, 1, 1, 1], rows: 2, expected: [2, 2]),
    (aspects: [2, 1, 1], rows: 2, expected: [1, 2]),
    // The wide one takes more than its share, but the last row is never left empty.
    (aspects: [1, 1, 2.4], rows: 3, expected: [1, 1, 1]),
    (aspects: [1, 1], rows: 5, expected: [1, 1]),
    (aspects: [], rows: 2, expected: [0]),
])
func rowsOfASet(aspects: [CGFloat], rows: Int, expected: [Int]) {
    #expect(Framing.rowCounts(aspects.map { CellShape(aspect: $0) }, rows: rows) == expected)
}

@Test func compositionFitsMixedShapesWithoutCroppingOrOverlaps() throws {
    let sizes = [CGSize(width: 720, height: 480), CGSize(width: 220, height: 580), CGSize(width: 160, height: 115)]
    for style in PicturePlan.Style.allCases {
        let plan = try #require(PicturePlan(sizes, style: style, gap: 12, limit: 900))
        #expect(plan.frames.count == sizes.count)
        #expect(max(plan.size.width, plan.size.height) <= 900)
        for (i, frame) in plan.frames.enumerated() {
            #expect(CGRect(origin: .zero, size: plan.size).contains(frame))
            #expect(!plan.frames.prefix(i).contains { $0.intersects(frame) })
            #expect(abs(frame.width / frame.height - sizes[i].width / sizes[i].height) < 0.001)
        }
    }
    #expect(PicturePlan([cell, .zero], style: .row, gap: 0) == nil)
}

@Test func changesIgnoreCompressionNoiseButShowRemovedText() throws {
    let before: [UInt8] = [70, 80, 90, 255, 0, 0, 0, 255]
    let after: [UInt8] = [72, 81, 89, 255, 255, 255, 255, 255]
    let delta = try #require(PicturePlan.changes(before, after))
    #expect(delta.count == 1)
    #expect(delta.pixels[0] == delta.pixels[1])
    #expect(delta.pixels[4] > delta.pixels[5])
    #expect(PicturePlan.changes(before, []) == nil)
}

@Test func smartFramesPreserveMeasuredCornersAndLeavePicturesAndWritingClean() {
    var box = ScreenBox(CGRect(x: 0, y: 0, width: 732, height: 180), .surface)
    box.cornerRadius = 16
    let card = CaptureFrame.selection(box)
    #expect(card.background == .adaptive)
    #expect(card.radius(shortSide: 360) == 32)
    box.rect.size = CGSize(width: 92, height: 32)
    let button = CaptureFrame.selection(box)
    #expect(button.background == .adaptive)
    #expect(button.inset(shortSide: 64) < card.inset(shortSide: 360))
    for kind in [ScreenBox.Kind.label, .content, .picture] {
        let frame = CaptureFrame.selection(ScreenBox(box.rect, kind))
        #expect(frame.background == .clean)
        #expect(frame.inset(shortSide: 64) == 0)
    }
}

@Test func extraPaddingStopsEnlargingTheShadowOnSmallControls() throws {
    let frame = CaptureFrame(.adaptive)
    let small = try #require(frame.shadowStyle(shortSide: 64, clearance: 16, backgroundLight: 1))
    let wide = try #require(frame.shadowStyle(shortSide: 64, clearance: 32, backgroundLight: 1))
    let tight = try #require(frame.shadowStyle(shortSide: 64, clearance: 4, backgroundLight: 1))
    #expect(wide.blur == small.blur && wide.drop == small.drop)
    #expect(tight.blur < small.blur && tight.drop < small.drop)
}

@Test func backgroundBrightnessOnlyChangesAutomaticShadowStrength() throws {
    var frame = CaptureFrame(.solid)
    func strength(_ light: CGFloat) -> CGFloat? {
        frame.shadowStyle(shortSide: 400, clearance: 36, backgroundLight: light)?.strength
    }
    let light = try #require(strength(1))
    let dark = try #require(strength(0))
    #expect(light < dark)
    frame.shadowStrength = dark
    #expect(strength(1) == dark)
    frame.shadowStrength = 0
    #expect(strength(0) == nil)
    frame.shadowStrength = nil
    frame.shadow = false
    #expect(strength(0) == nil)
}

@Test func automaticFooterCannotSwallowASmallCrop() {
    var frame = CaptureFrame()
    let small = CGSize(width: 256, height: 86)
    #expect(!frame.includesStrip(size: small, height: 98, enabled: true))
    #expect(frame.includesStrip(size: CGSize(width: 1464, height: 360), height: 132, enabled: true))
    frame.footer = false
    #expect(!frame.includesStrip(size: CGSize(width: 1464, height: 360), height: 132, enabled: true))
    frame.footer = true
    #expect(frame.includesStrip(size: small, height: 98, enabled: false))
}

@Test func fixedCanvasFitsTheEntireImageAndFooterWithoutChangingTheAspectRatio() throws {
    var frame = CaptureFrame(.studio)
    for (canvas, ratio) in [(CaptureFrame.Canvas.square, 1.0), (.portrait, 0.8), (.story, 9.0 / 16), (.wide, 16.0 / 9)] {
        frame.canvas = canvas
        for source in [CGSize(width: 720, height: 190), CGSize(width: 320, height: 1400)] {
            let plan = try #require(frame.layout(for: source, footer: 56))
            #expect(abs(plan.size.width / plan.size.height - ratio) < 0.00001)
            #expect(CGRect(origin: .zero, size: plan.size).contains(plan.picture))
            #expect(plan.picture.minY >= 56)
            #expect(abs(plan.picture.width / plan.picture.height - source.width / source.height) < 0.00001)
        }
    }
    frame.canvas = .custom
    frame.customSize = CGSize(width: 1080, height: 720)
    #expect(frame.layout(for: cell)?.size == frame.customSize)
    frame.customSize = CGSize(width: 0, height: -42)
    #expect(frame.layout(for: cell) == nil)
    frame.customSize = CGSize(width: 99999, height: 99999)
    #expect(frame.layout(for: cell) == nil)
}

@Test func applyingOneDesignAcrossASetKeepsEachPicturesCornerMeasurements() {
    var card = ScreenBox(CGRect(x: 0, y: 0, width: 520, height: 160), .surface)
    card.cornerRadius = 16
    let frame = CaptureFrame.selection(card)
    let design = CaptureFrame.Preset.social.frame
    #expect(design.applying(to: frame).radius(shortSide: 160) == 16)
    #expect(design.applying(to: nil).radius(shortSide: 160) == 0)
    #expect(CaptureFrame.Preset.agent.frame.footer == false)
}

@Test func adaptiveBackgroundContrastsWithTheEdgesAndIgnoresTransparentPixels() {
    let blue: [UInt8] = [50, 165, 255, 255]
    let black: [UInt8] = [10, 10, 10, 255]
    let dark = AdaptivePalette(rgba: Array(repeating: blue, count: 25).flatMap { $0 }, side: 5)
    #expect((0.5...0.68).contains(dark.hue) && dark.dark)
    let orange: [UInt8] = [175, 70, 5, 255]
    let light = AdaptivePalette(rgba: (orange + [0, 0, 0, 0] + black + orange), side: 2)
    #expect(light.hue < 0.16 && !light.dark)
    var white = Array(repeating: UInt8(255), count: 100)
    for y in 1...3 {
        for x in 1...3 {
            let start = (y * 5 + x) * 4
            white.replaceSubrange(start..<(start + 4), with: black)
        }
    }
    #expect(AdaptivePalette(rgba: white, side: 5).dark)
    #expect(!AdaptivePalette(rgba: black, side: 1).dark)
    #expect(AdaptivePalette(rgba: [0, 0, 0, 0] + blue + blue + blue, side: 2).dark)
}

@Test func adaptivePatternUsesVisibleColorAcrossHuesAndIgnoresSmallAccents() {
    let white: [UInt8] = [255, 255, 255, 255]
    let red: [UInt8] = [255, 0, 0, 255]
    let blue: [UInt8] = [0, 0, 255, 255]
    let clear: [UInt8] = [0, 0, 0, 0]
    func pattern(_ pixels: [[UInt8]]) -> AdaptivePalette.Pattern {
        AdaptivePalette(rgba: pixels.flatMap { $0 }, side: 10).pattern
    }
    #expect(pattern([red] + Array(repeating: white, count: 99)) == .mist)
    #expect(pattern(Array(repeating: [red, blue], count: 50).flatMap { $0 }) == .wash)
    #expect(pattern([red] + Array(repeating: clear, count: 99)) == .wash)
    #expect(pattern(Array(repeating: clear, count: 100)) == .mist)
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
    #expect((0.63...0.72).contains(card.hue) && card.dark)
    #expect((0.63...0.72).contains(banner.hue) && !banner.dark)
    #expect(card.pattern != banner.pattern)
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

@Test func adaptiveLimitsIconTintEvenOnWhitePages() {
    let white = [UInt8](repeating: 255, count: 16)
    let red: [UInt8] = [255, 0, 0, 255]
    let plain = AdaptivePalette(rgba: white, side: 2)
    let page = AdaptivePalette(rgba: white, side: 2, icon: red)
    #expect(page.dark && page.hue == plain.hue)
    #expect(abs(page.secondary - plain.secondary) <= 6 / 360.0)
    #expect(AdaptivePalette(rgba: white, side: 2, icon: white).hue == plain.hue)
}

@Test func footerDropsTheWholeCreditBeforeTakingSpaceFromTheMetadata() {
    let frame = CaptureFrame(.adaptive)
    let exact = frame.footerLayout(available: 300, title: 100, details: 230, credit: 70)
    #expect(exact.showCredit && exact.inset == 0)
    let narrow = frame.footerLayout(available: 299, title: 100, details: 230, credit: 70)
    let hidden = frame.footerLayout(available: 299, title: 100, details: 230, credit: 0)
    #expect(!narrow.showCredit && !hidden.showCredit && narrow.inset == hidden.inset)
    let longTitle = frame.footerLayout(available: 600, title: 450, details: 230, credit: 70)
    #expect(longTitle.showCredit && longTitle.inset == 75)
    let plain = CaptureFrame(.solid).footerLayout(available: 600, title: 450, details: 230, credit: 70)
    #expect(plain.showCredit && plain.inset == 0)
}
