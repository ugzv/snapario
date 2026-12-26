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

@Test func changesIgnoreCompressionNoiseButShowRemovedText() throws {
    let before: [UInt8] = [70, 80, 90, 255, 0, 0, 0, 255]
    let after: [UInt8] = [72, 81, 89, 255, 255, 255, 255, 255]
    let delta = try #require(PicturePlan.changes(before, after))
    #expect(delta.count == 1)
    #expect(delta.pixels[0] == delta.pixels[1])
    #expect(delta.pixels[4] > delta.pixels[5])
    #expect(PicturePlan.changes(before, []) == nil)
}
