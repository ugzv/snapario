import AppKit
import QuartzCore
import SnaparioCore

/// Scrolls the page under the pointer, as a hand on the trackpad would, for as long as the pointer
/// is on it. macOS gives scrolling to what is under the pointer, so moving off the page, to press
/// Done for one, holds it.
final class AutoScroll: NSObject {
    enum End { case pageEnd, stuck }

    /// The pointer is somewhere else, so the page stands still.
    private(set) var isHeld = false {
        didSet { if isHeld != oldValue { onHold(isHeld) } }
    }
    private var pilot: ScrollPilot
    private let whereabouts: () -> (place: Int, isLost: Bool)
    private let isOnPage: (CGPoint) -> Bool
    private let onHold: (Bool) -> Void
    private let onEnd: (End) -> Void
    private var link: CADisplayLink?
    /// Time spent held does not count.
    private var clock: TimeInterval = 0, last: TimeInterval?
    #if DEBUG
    /// Scrolls a page of a check's own instead of what is under your pointer.
    static var pushForTesting: ((Int) -> Void)?
    #endif

    /// Marks the scrolling as Snapario's own, to tell it from the person's.
    private static let mark: Int64 = 0x534E4150

    static func isOwn(_ event: NSEvent) -> Bool { event.cgEvent?.getIntegerValueField(.eventSourceUserData) == mark }

    /// macOS lets an app scroll another one once it is on the Accessibility list.
    static var isAllowed: Bool {
        #if DEBUG
        if pushForTesting != nil { return true }
        #endif
        return AXIsProcessTrusted()
    }

    /// Has macOS ask, with a button that opens the list.
    static func askForAccess() {
        _ = AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary)
    }

    /// `place` says how far down the page is known to be, in points, and whether that was lost.
    init(height: CGFloat, on screen: NSScreen, place: @escaping () -> (place: Int, isLost: Bool), isOnPage: @escaping (CGPoint) -> Bool,
         onHold: @escaping (Bool) -> Void, onEnd: @escaping (End) -> Void) {
        pilot = ScrollPilot(height: height)
        (whereabouts, self.isOnPage, self.onHold, self.onEnd) = (place, isOnPage, onHold, onEnd)
        super.init()
        link = screen.displayLink(target: self, selector: #selector(tick))
        link?.add(to: .main, forMode: .common)
    }

    func stop() {
        link?.invalidate()
        link = nil
    }

    @objc private func tick(_ link: CADisplayLink) {
        let now = link.timestamp
        defer { last = now }
        var pointer = CGEvent(source: nil)?.location ?? .zero
        #if DEBUG
        if Self.pushForTesting != nil { pointer = CGPoint(x: CGFloat.infinity, y: 0) }
        #endif
        isHeld = pointer.x.isFinite && !isOnPage(pointer)
        guard !isHeld else { return }
        clock += min(now - (last ?? now), 0.05)
        let (place, isLost) = whereabouts()
        switch pilot.next(at: clock, place: place, isLost: isLost) {
        case .wait: break
        case .push(let points): push(points)
        case .ended: end(.pageEnd)
        case .stuck: end(.stuck)
        }
    }

    private func end(_ how: End) {
        stop()
        onEnd(how)
    }

    private func push(_ points: Int) {
        #if DEBUG
        if let push = Self.pushForTesting { return push(points) }
        #endif
        // With no place of its own it goes to where the pointer is, and leaves the pointer there.
        guard let event = CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 1, wheel1: Int32(-points), wheel2: 0, wheel3: 0) else { return }
        event.setIntegerValueField(.eventSourceUserData, value: Self.mark)
        event.post(tap: .cgSessionEventTap)
    }
}
