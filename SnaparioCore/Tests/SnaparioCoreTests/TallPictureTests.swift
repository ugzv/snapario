import CoreGraphics
import Testing
@testable import SnaparioCore

@Suite struct TallPictureTests {
    /// A line of text on the seam must be whole in one of the two stretches.
    @Test func stretchesCoverEverythingAndOverlap() {
        #expect(TallPicture.stretches(height: 900, each: 1500, overlap: 150) == [0..<900])
        let found = TallPicture.stretches(height: 4000, each: 1500, overlap: 150)
        #expect(found.first?.lowerBound == 0 && found.last?.upperBound == 4000)
        for (one, next) in zip(found, found.dropFirst()) { #expect(one.upperBound - next.lowerBound == 150) }
    }

    @Test func partsAreCutBetweenLines() {
        let canvas = CGContext.rgba(300, 3000)!
        canvas.setFillColor(gray: 1, alpha: 1)
        canvas.fill(CGRect(x: 0, y: 0, width: 300, height: 3000))
        canvas.setFillColor(gray: 0, alpha: 1)
        // Lines 30 rows high, 14 apart.
        let lines = stride(from: 10, to: 2960, by: 44).map { $0..<$0 + 30 }
        for line in lines { canvas.fill(CGRect(x: 20, y: 3000 - line.upperBound, width: 200, height: 30)) }
        let parts = TallPicture.parts(of: canvas.makeImage()!, most: 700)
        #expect(parts.first?.lowerBound == 0 && parts.last?.upperBound == 3000)
        #expect(parts.allSatisfy { $0.count <= 700 } && zip(parts, parts.dropFirst()).allSatisfy { $0.upperBound == $1.lowerBound })
        for cut in parts.dropLast().map(\.upperBound) { #expect(!lines.contains { $0.contains(cut) }) }
    }
}
