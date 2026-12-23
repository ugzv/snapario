import Foundation

/// Takes the edge off a hard flick, which would jump past what can be followed. Scrolling at an
/// everyday speed goes through as it is.
public struct ScrollBrake: Sendable {
    /// Points a second: about a seventh of what is in sight with each frame.
    private let most: Double
    private var left: Double
    private var before: TimeInterval?

    public init(height: Double) {
        most = height * 9
        left = most / 60
    }

    /// How much of a move of `distance` points may go through now.
    public mutating func pass(_ distance: Double, at time: TimeInterval) -> Double {
        left = min(most / 60, left + most * max(0, time - (before ?? time)))
        before = time
        let passed = min(abs(distance), left)
        left -= passed
        return distance < 0 ? -passed : passed
    }
}

/// Decides how to scroll a page to its end for someone: how far to push it next, when to wait and
/// when it is over. It only ever goes by what the page was seen to do, so it works for an app
/// that scrolls slowly, loads more as it goes, or takes scrolling the other way round.
public struct ScrollPilot: Sendable {
    public enum Step: Equatable, Sendable {
        /// Push the page on by so many points, or back when below zero.
        case push(Int)
        case wait
        /// The page does not go on any further.
        case ended
        /// It never moved, or lost its place for good. Someone has to do it by hand.
        case stuck
    }

    /// Points a second. A thing on the page stays in sight for most of a second, so that what loads
    /// late has loaded.
    private let speed: Double
    private let height: Double
    /// Less than one after it went too fast.
    private var care = 1.0
    /// Below zero where the page goes the other way than pushed.
    private var way = 1.0
    private var before: TimeInterval?
    /// Part of a point still to push.
    private var rest = 0.0
    private var began: TimeInterval?
    private var place = 0
    private var hasMoved = false
    private var movedAt: TimeInterval = 0
    /// Pushed since the page last moved.
    private var pushed = 0.0
    /// Since when nothing came of pushing, and how many times it was tried again.
    private var restingSince: TimeInterval?
    private var tries = 0
    private var lostSince: TimeInterval?
    private var losses = 0

    /// It takes a moment to reach full speed.
    private static let start: TimeInterval = 0.35
    /// Nothing moving for this long is a page at its end, or one that loads more.
    private static let patience: TimeInterval = 0.4
    /// The time it then gets to load.
    private static let loading: TimeInterval = 0.8

    /// `height` is how much of the page is in sight, in points.
    public init(height: Double) {
        self.height = height
        speed = min(max(height * 1.15, 320), 1400)
    }

    /// What to do now. `place` is how far down the page is known to be, in points.
    public mutating func next(at time: TimeInterval, place now: Int, isLost: Bool) -> Step {
        let passed = min(time - (before ?? time), 0.05)
        before = time
        if began == nil { (began, movedAt, place) = (time, time, now) }
        if now != place {
            // Wheels and tools can turn scrolling round. The first move tells.
            if !hasMoved, now < place { way = -way }
            (place, movedAt, hasMoved, pushed, restingSince, tries) = (now, time, true, 0, nil, 0)
        }
        if isLost { return findBack(at: time, passed) }
        if lostSince != nil {
            // Found again. From here on it goes more slowly for a while.
            (lostSince, movedAt, pushed, care, began) = (nil, time, 0, 0.5, time)
        }
        if hasMoved { losses = time - movedAt < 0.2 && care >= 1 ? 0 : losses }
        care = min(1, care + passed * 0.15)

        if let since = restingSince {
            guard time - since >= Self.loading else { return .wait }
            guard tries < 2 else { return hasMoved ? .ended : .stuck }
            (restingSince, movedAt, pushed) = (nil, time, 0)
        }
        if time - movedAt > Self.patience, pushed > 24 {
            (restingSince, tries) = (time, tries + 1)
            return .wait
        }
        // A slow app gets to catch up, or it would jump past what has been seen.
        guard pushed < height * 0.35 else { return .wait }
        let eased = min(1, 0.15 + (time - (began ?? time)) / Self.start)
        return push(speed * care * eased * passed)
    }

    /// Goes back a little to what is known.
    private mutating func findBack(at time: TimeInterval, _ passed: TimeInterval) -> Step {
        if lostSince == nil { (lostSince, losses, rest, pushed) = (time, losses + 1, 0, 0) }
        guard losses <= 4, let since = lostSince, time - since < 3 else { return .stuck }
        // Often the next frame is one it knows.
        guard time - since > 0.25, pushed < height * 0.8 else { return .wait }
        return push(-speed * 0.6 * passed)
    }

    private mutating func push(_ distance: Double) -> Step {
        rest += distance
        let whole = rest.rounded(.towardZero)
        rest -= whole
        pushed += abs(whole)
        return whole == 0 ? .wait : .push(Int(whole * way))
    }
}
