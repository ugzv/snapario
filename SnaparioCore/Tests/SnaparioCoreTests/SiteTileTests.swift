import Foundation
import Testing
@testable import SnaparioCore

/// Failure: a mark disappears into the background it is shown on, or a finished icon loses its colours.
@Test func everyIconBecomesATileItsMarkStandsOutOn() throws {
    let side = SiteTile.side
    func tile(_ draw: (Double, Double) -> SIMD3<Double>?) -> SiteTile? {
        SiteTile((0..<side * side).flatMap { at -> [UInt8] in
            guard let c = draw(Double(at % side) - 31.5, Double(at / side) - 31.5) else { return [0, 0, 0, 0] }
            return [UInt8(c.x * 255), UInt8(c.y * 255), UInt8(c.z * 255), 255]
        })
    }
    let clay = SIMD3(0.8, 0.4, 0.2), white = SIMD3(repeating: 1.0)
    func cross(_ x: Double, _ y: Double) -> Bool { min(abs(x), abs(y)) < 5 && max(abs(x), abs(y)) < 20 }

    let mark = try #require(tile { cross($0, $1) ? clay : nil })
    #expect(abs(mark.plate.x - clay.x) < 0.01 && abs(mark.plate.z - clay.z) < 0.01 && mark.ink == white)
    #expect(abs(mark.mark.midX - 0.5) < 0.01 && abs(mark.mark.width - 40.0 / 64) < 0.01)
    // White would not show on yellow.
    let yellow = try #require(tile { cross($0, $1) ? SIMD3(1, 0.9, 0.1) : nil }?.ink)
    #expect(yellow.max() < 0.3)
    let black = try #require(tile { cross($0, $1) ? .zero : nil })
    #expect(black.plate.max() < 0.2 && black.ink == white)
    let colorful = try #require(tile { cross($0, $1) ? ($0 < 0 ? clay : SIMD3(0.1, 0.3, 0.9)) : nil })
    #expect(colorful.plate == white && colorful.ink == nil)
    let pale = try #require(tile { cross($0, $1) ? white : nil })
    #expect(pale.plate.max() < 0.2)

    #expect(try #require(tile { _, _ in clay }).isWhole)
    // A finished disc fills the tile, in the colour of its rim.
    let disc = try #require(tile { hypot($0, $1) < 24 ? (hypot($0, $1) < 8 ? white : clay) : nil })
    #expect(abs(disc.plate.x - clay.x) < 0.01 && disc.ink == nil && disc.share == 1 && disc.mark.width < 0.8)
    #expect(tile { _, _ in nil } == nil)
}
