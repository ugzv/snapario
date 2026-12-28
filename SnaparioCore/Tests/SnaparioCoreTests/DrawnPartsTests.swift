import CoreGraphics
import Testing
@testable import SnaparioCore

/// A clear window must be told from a faint one, or picking takes an empty window or passes over a real one.
@Test func aWindowIsDrawnOnlyWhereSomethingShows() throws {
    func parts(_ draw: (CGContext) -> Void) throws -> DrawnParts {
        let canvas = try #require(CGContext.rgba(3200, 1600))
        draw(canvas)
        let picture = try #require(canvas.makeImage())
        return try #require(DrawnParts(picture))
    }
    let all = CGRect(x: 0, y: 0, width: 1, height: 1), whole = CGRect(x: 0, y: 0, width: 3200, height: 1600)
    #expect(try parts { _ in }.share == 0)
    // Enough to be clicked on, and not to be seen.
    #expect(try parts { $0.setFillColor(gray: 0, alpha: 0.01); $0.fill(whole) }.share == 0)
    #expect(try parts { $0.setFillColor(gray: 1, alpha: 0.2); $0.fill(whole) }.share == 1)
    // A control at the top left, which Core Graphics counts from the bottom.
    let control = try parts { $0.setFillColor(gray: 1, alpha: 1); $0.fill(CGRect(x: 0, y: 1200, width: 800, height: 400)) }
    #expect(control.share(of: CGRect(x: 0.1, y: 0.1, width: 0, height: 0)) == 1)
    #expect(control.share(of: CGRect(x: 0.1, y: 0.9, width: 0, height: 0)) == 0)
    #expect(control.share(of: CGRect(x: 1, y: 1, width: 0, height: 0)) == 0)
    #expect(control.share == control.share(of: all) && abs(control.share - 1.0 / 16) < 0.01)
    // A line two pixels wide counts where it is.
    let line = try parts { $0.setFillColor(gray: 1, alpha: 1); $0.fill(CGRect(x: 1600, y: 0, width: 2, height: 1600)) }
    #expect(line.share(of: CGRect(x: 0.5, y: 0.5, width: 0, height: 0)) == 1)
}
