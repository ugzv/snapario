import CoreGraphics
import Foundation
import Testing
@testable import SnaparioCore

private let cell = CGSize(width: 200, height: 100)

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

/// Failure: a fixed shape stretches the picture by a hair or lays it between pixels, which blurs its words.
@Test func aFixedShapeKeepsEveryPixelOfThePicture() throws {
    var frame = CaptureFrame(.adaptive)
    for canvas in [CaptureFrame.Canvas.original, .square, .portrait, .wide, .story] {
        frame.canvas = canvas
        for source in [CGSize(width: 1601, height: 1003), CGSize(width: 2400, height: 1500), CGSize(width: 333, height: 1400)] {
            for footer in [0.0, 57, 140] {
                let plan = try #require(frame.layout(for: source, footer: footer))
                #expect(plan.picture.size == source, "\(canvas) with a strip of \(footer)")
                #expect(plan.picture.minX == plan.picture.minX.rounded() && plan.picture.minY == plan.picture.minY.rounded())
                #expect(plan.picture.minY >= footer && CGRect(origin: .zero, size: plan.size).contains(plan.picture))
            }
        }
    }
    // Too large for the canvas at its largest, so here it has to give.
    frame.canvas = .wide
    let large = try #require(frame.layout(for: CGSize(width: 7000, height: 4000), footer: 140))
    #expect(large.size.width <= CGFloat(CaptureFrame.maximumSide) && large.picture.width < 7000)
}

@Test func applyingOneDesignAcrossASetKeepsEachPicturesCornerMeasurements() {
    var card = ScreenBox(CGRect(x: 0, y: 0, width: 520, height: 160), .surface)
    card.cornerRadius = 16
    let frame = CaptureFrame.selection(card)
    var design = CaptureFrame(.tide)
    design.canvas = .portrait
    #expect(design.applying(to: frame).radius(shortSide: 160) == 16)
    #expect(design.applying(to: nil).radius(shortSide: 160) == 0)
}

/// Failure: the one-click button sticks on a background, or lands on one that is not offered.
@Test func steppingThroughBackgroundsVisitsEachDrawnOneAndComesRound() {
    for start in CaptureFrame.Background.allCases {
        var frame = CaptureFrame(start), seen: [CaptureFrame.Background] = []
        for _ in 0..<CaptureFrame.looks.count - 2 {
            frame = frame.next
            seen.append(frame.background)
        }
        #expect(Set(seen) == Set(CaptureFrame.looks).subtracting([.clean, .desktop]), "from \(start)")
    }
}

/// Failure: changing the background loses the shape.
@Test func anotherBackgroundKeepsTheDesign() {
    var frame = CaptureFrame(.custom)
    frame.wallpaper = UUID()
    (frame.canvas, frame.insetShare, frame.footer, frame.watermark) = (.square, 0.2, false, UUID())
    var expected = frame
    (expected.background, expected.wallpaper) = (.ember, nil)
    #expect(frame.on(.ember) == expected)
}

/// Failure: a capture saved with a choice that is gone cannot be read, and leaves the shelf.
@Test func aSavedFrameWithRemovedChoicesIsStillRead() throws {
    let saved = #"{"background":"sunset","padding":"regular","shadow":true,"device":false,"tone":"natural","cornerShare":0.1,"rounding":0.2}"#
    let frame = try JSONDecoder().decode(CaptureFrame.self, from: Data(saved.utf8))
    #expect(frame.background == .adaptive && frame.rounding == 0.2)
}

/// Version 0.1.123 drops a whole item when one of these is missing. Its agent server can still be
/// running after an update.
@Test func anEarlierVersionCanReadASavedFrame() throws {
    let saved = try JSONSerialization.jsonObject(with: JSONEncoder().encode(CaptureFrame(.studio))) as? [String: Any]
    #expect(saved?["padding"] as? String == "regular" && saved?["shadow"] as? Bool == true && saved?["cornerShare"] is Double)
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
