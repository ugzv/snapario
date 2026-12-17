import CoreGraphics
import Foundation
import Testing
@testable import SnaparioCore

/// Two beats at once is what the flight must never do: private details always win, so the
/// user sees them noticed, then a photo's subject, then text.
@Test func oneBeatInOrderOfWhatMattersMost() {
    #expect(Flight.beat(privateDetails: 1, subject: true, lines: 9) == .privateDetails)
    #expect(Flight.beat(privateDetails: 0, subject: true, lines: 9) == .subject)
    #expect(Flight.beat(privateDetails: 0, subject: false, lines: 2) == .reading)
    // A button's label is one line: that is no reading.
    #expect(Flight.beat(privateDetails: 0, subject: false, lines: 1) == .ring)
}

@Test func weightFollowsSize() {
    let screen = CGSize(width: 1512, height: 982)
    #expect(Flight.weight(of: CGSize(width: 140, height: 40), on: screen) == .light)
    #expect(Flight.weight(of: CGSize(width: 300, height: 200), on: screen) == .normal)
    #expect(Flight.weight(of: CGSize(width: 1200, height: 800), on: screen) == .heavy)
}

/// A flight that grows slower than the shelf takes to come up makes every capture wait.
@Test func noFlightOutlastsTheLongestGlide() {
    for distance in stride(from: CGFloat(0), through: 6000, by: 250) {
        for weight in [Flight.Weight.light, .normal, .heavy] {
            let full = Flight.glide(distance: distance, weight: weight, calm: .full)
            let short = Flight.glide(distance: distance, weight: weight, calm: .short)
            let slide = Flight.glide(distance: distance, weight: weight, calm: .slide)
            #expect(full <= Flight.longestGlide)
            #expect(slide <= short && short <= max(full, 0.45))
            #expect(Flight.rise(distance: distance, weight: weight, calm: .slide) == 0)
        }
        #expect(Flight.glide(distance: distance, weight: .light, calm: .full) <= Flight.glide(distance: distance, weight: .normal, calm: .full))
        #expect(Flight.glide(distance: distance, weight: .normal, calm: .full) <= Flight.glide(distance: distance, weight: .heavy, calm: .full))
    }
}

@Test func theShowCalmsDuringARunAndComesBackAfterAPause() {
    var pace = FlightPace()
    let start = Date(timeIntervalSinceReferenceDate: 1000)
    #expect(pace.next(at: start) == .full)
    #expect(pace.next(at: start + 3) == .short)
    #expect(pace.next(at: start + 5) == .slide)
    #expect(pace.next(at: start + 9) == .slide)
    #expect(pace.next(at: start + 9 + FlightPace.runGap) == .full)
    // A clock set back does not make a run.
    #expect(pace.next(at: start) == .full)
}

private func written(_ x: CGFloat, _ y: CGFloat, _ width: CGFloat, _ height: CGFloat) -> ScreenBox {
    var box = ScreenBox(CGRect(x: x, y: y, width: width, height: height), .content)
    box.isWriting = true
    return box
}

@Test func linesComeOnceEachInReadingOrder() {
    let area = CGRect(x: 100, y: 100, width: 600, height: 300)
    let boxes = [
        // A paragraph, its lines, and the words of each line.
        written(120, 120, 300, 60),
        written(120, 160, 280, 18), written(120, 160, 60, 18), written(200, 160, 80, 18),
        written(120, 120, 300, 18), written(120, 120, 70, 18),
        written(120, 140, 250, 18),
        // A label on the same row as the first line, to its right.
        written(500, 121, 90, 16),
        // Not writing, and writing outside the area.
        ScreenBox(CGRect(x: 120, y: 250, width: 200, height: 18), .content),
        written(800, 120, 90, 16),
    ]
    #expect(SmartSelect.lines(in: area, of: boxes) == [
        CGRect(x: 20, y: 20, width: 300, height: 18),
        CGRect(x: 400, y: 21, width: 90, height: 16),
        CGRect(x: 20, y: 40, width: 250, height: 18),
        CGRect(x: 20, y: 60, width: 280, height: 18),
    ])
}

@Test func photoShareCountsOnlyTheLargestPhotoInsideTheArea() {
    let area = CGRect(x: 0, y: 0, width: 200, height: 100)
    let boxes = [ScreenBox(CGRect(x: 100, y: 0, width: 200, height: 100), .picture),
                 ScreenBox(CGRect(x: 0, y: 0, width: 40, height: 40), .picture),
                 ScreenBox(CGRect(x: 0, y: 0, width: 200, height: 100), .surface)]
    #expect(SmartSelect.photoShare(in: area, of: boxes) == 0.5)
    #expect(SmartSelect.photoShare(in: area, of: []) == 0)
}
