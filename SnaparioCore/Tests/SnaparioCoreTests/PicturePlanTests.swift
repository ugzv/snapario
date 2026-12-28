import CoreGraphics
import Foundation
import Testing
@testable import SnaparioCore

private let cell = CGSize(width: 200, height: 100)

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

/// Failure: a picture centred beside one of an odd height lies between pixels, which blurs its words.
@Test func combinedPicturesKeepEveryPixel() throws {
    let sizes = [CGSize(width: 721, height: 480), CGSize(width: 220, height: 581), CGSize(width: 160, height: 115)]
    for style in PicturePlan.Style.allCases {
        let plan = try #require(PicturePlan(sizes, style: style, gap: 12))
        for (frame, size) in zip(plan.frames, sizes) {
            #expect(frame.size == size && frame.origin == CGPoint(x: frame.minX.rounded(), y: frame.minY.rounded()))
        }
    }
}

/// Failure: noise shows up as a change, removed text does not, or two far apart become one.
@Test func changesAreThePartsThatDiffer() throws {
    let width = 200, height = 100
    var before = [UInt8](repeating: 255, count: width * height * 4)
    var after = before.enumerated().map { $0.offset % 4 == 3 ? 255 : $0.element - 10 }
    func paint(_ pixels: inout [UInt8], x: Int, y: Int) { for i in 0..<3 { pixels[(y * width + x) * 4 + i] = 0 } }
    for x in 20..<30 { paint(&before, x: x, y: 20) }
    for x in 150..<160 { paint(&after, x: x, y: 80) }
    let made = try #require(PicturePlan.changes(before, after, width: width))
    #expect(made.parts.count == 2)
    #expect(made.parts.contains { $0.contains(CGRect(x: 20, y: 20, width: 10, height: 1)) && $0.width < 30 })
    #expect(made.parts.contains { $0.contains(CGRect(x: 150, y: 80, width: 10, height: 1)) && $0.width < 30 })
    // What changed keeps its own look.
    #expect(made.pixels[(80 * width + 155) * 4] == 0)
    #expect(PicturePlan.changes(before, before, width: width)?.parts.isEmpty == true)
    #expect(PicturePlan.changes(before, [], width: width) == nil)
}
