import Foundation
import Testing
@testable import SnaparioCore

/// A page that does what it is told a moment later, as an app does.
private struct Page {
    var length: Int
    var delay: Int
    /// It grows by so much each time its end has been in sight for half a second.
    var grows: Int, times: Int
    var losesAt: Int?
    private(set) var place = 0
    private var queue: [Int] = [], atEnd = 0, lost = 0
    private(set) var fastest = 0

    // Swift before 6.4 makes one that takes nothing, for the private values above.
    init(length: Int = 4000, delay: Int = 3, grows: Int = 0, times: Int = 0, losesAt: Int? = nil) {
        (self.length, self.delay, self.grows, self.times, self.losesAt) = (length, delay, grows, times, losesAt)
    }

    mutating func step(_ push: Int) {
        queue.append(push)
        guard queue.count > delay else { return }
        let move = queue.removeFirst(), next = min(max(place + move, 0), length)
        fastest = max(fastest, abs(next - place))
        place = next
        atEnd = place == length ? atEnd + 1 : 0
        if atEnd > 30, times > 0 { (length, times, atEnd) = (length + grows, times - 1, 0) }
        if let at = losesAt, place > at { (losesAt, lost) = (nil, place) }
        if lost > 0, place < lost - 60 { lost = 0 }
    }
    var isLost: Bool { lost > 0 }

    /// Runs it to its end. Returns how it ended and after how many seconds.
    mutating func run(height: Double = 800) -> (ScrollPilot.Step, Double) {
        var pilot = ScrollPilot(height: height), known = 0
        for tick in 0..<60 * 120 {
            let time = Double(tick) / 60
            if !isLost { known = place }
            switch pilot.next(at: time, place: known, isLost: isLost) {
            case .push(let points): step(points)
            case .wait: step(0)
            case let end: return (end, time)
            }
        }
        return (.wait, 120)
    }
}

struct ScrollPilotTests {
    // Prevents: one hard flick losing the page, and everyday scrolling feeling held back.
    @Test func onlyAHardFlickIsSlowed() {
        func most(_ speed: Double) -> (frame: Double, all: Double) {
            var brake = ScrollBrake(height: 1000), frames: [Double] = []
            for tick in 0..<60 {
                // Two events a frame, as a trackpad sends them.
                frames.append((0..<2).reduce(0) { $0 + abs(brake.pass(-speed / 120, at: Double(tick) / 60 + Double($1) / 120)) })
            }
            return (frames.max()!, frames.reduce(0, +))
        }
        #expect(abs(most(7000).all - 7000) < 1)
        #expect(most(40_000).frame <= 310 && most(40_000).all > 8000)
    }

    @Test func goesToTheEndAndStops() {
        var page = Page()
        let (end, seconds) = page.run()
        #expect(end == .ended && page.place == 4000)
        #expect(seconds < 8 && page.fastest < 60)
    }

    // Prevents: a feed cut off at the first stretch that had not loaded yet.
    @Test func waitsForWhatLoadsLate() {
        var page = Page(grows: 1500, times: 3)
        #expect(page.run().0 == .ended && page.place == 8500)
    }

    // Prevents: going up the page for ever where a mouse tool turns scrolling round.
    @Test func turnsRoundWhereScrollingIsReversed() {
        var pilot = ScrollPilot(height: 800), place = 1000, down = 0
        for tick in 0..<120 {
            if case .push(let points) = pilot.next(at: Double(tick) / 60, place: place, isLost: false) { place -= points; down = -points }
        }
        #expect(place > 1500 && down > 0)
    }

    @Test func givesUpWhereNothingMoves() {
        var page = Page(length: 0)
        let (end, seconds) = page.run()
        #expect(end == .stuck && seconds < 5)
    }

    // Prevents: a page left half done after one jump, or pushed on while its place is not known.
    @Test func goesBackForItsPlace() {
        var page = Page(losesAt: 1500)
        #expect(page.run().0 == .ended && page.place == 4000)
    }

    // Prevents: a slow app being sent so far ahead that it jumps past a whole screen.
    @Test func waitsForASlowApp() {
        var page = Page(delay: 25)
        #expect(page.run().0 == .ended && page.place == 4000)
    }
}
