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

    static func isOwn(_ event: CGEvent) -> Bool { event.getIntegerValueField(.eventSourceUserData) == mark }

    /// Whether it was switched on. Nothing says it exists before that, but for `mayOffer`. macOS is
    /// only ever asked for this, so having allowed it is a yes too.
    static var isOn: Bool { UserDefaults.standard.object(forKey: Setting.autoScroll) as? Bool ?? isAllowed }
    static var isReady: Bool { isOn && isAllowed }

    /// Whether to offer it to someone who is scrolling a long page by hand: three times in all, and
    /// never once it was switched off.
    static var mayOffer: Bool {
        guard !isReady, UserDefaults.standard.object(forKey: Setting.autoScroll) as? Bool != false else { return false }
        return UserDefaults.standard.integer(forKey: Setting.autoScrollOffers) < 3
    }

    static func offered() {
        guard !Setting.isChecking else { return }
        UserDefaults.standard.set(UserDefaults.standard.integer(forKey: Setting.autoScrollOffers) + 1, forKey: Setting.autoScrollOffers)
    }

    /// macOS lets an app scroll another one once it is on the Accessibility list, which 27.3 renamed
    /// System & App Protection Override. There an app can also be given a few apps only, which is
    /// not enough to scroll whatever is under the pointer.
    static var isAllowed: Bool {
        #if DEBUG
        // A check goes by what someone new would have.
        if SelfCheck.isOn { return pushForTesting != nil }
        #endif
        if #available(macOS 27.3, *) {
            return AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionTargetBundleIdentifier: kAXTrustedCheckTargetAllApplications] as CFDictionary)
        }
        return AXIsProcessTrusted()
    }

    /// Opens the list in System Settings. Asking comes first, for macOS to know Snapario there. Its
    /// own prompt can't be relied on: it shows once at most, and from 27.3 not at all.
    static func askForAccess() {
        _ = AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary)
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }

    /// What to do on the list, in the words macOS has there.
    static var howToAllow: String {
        if #available(macOS 27.3, *) { return "Add Snapario with +, then choose Override System Protections." }
        return "Turn on Snapario under Accessibility."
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

/// Holds back a flick that is too hard to follow, over the page while it is captured. It takes the
/// same access as scrolling by itself.
final class ScrollSlower {
    private var brake: ScrollBrake
    private let area: CGRect
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?

    /// Nil where macOS does not allow it.
    init?(over area: CGRect) {
        self.area = area
        brake = ScrollBrake(height: area.height)
        let me = Unmanaged.passUnretained(self).toOpaque()
        tap = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .defaultTap, eventsOfInterest: 1 << CGEventType.scrollWheel.rawValue, callback: { _, type, event, me in
            // On the main run loop, as it was added there.
            MainActor.assumeIsolated { Unmanaged<ScrollSlower>.fromOpaque(me!).takeUnretainedValue().see(event, type) }
            return Unmanaged.passUnretained(event)
        }, userInfo: me)
        guard let tap else { return nil }
        source = CFMachPortCreateRunLoopSource(nil, tap, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
    }

    func stop() {
        guard let tap else { return }
        CGEvent.tapEnable(tap: tap, enable: false)
        CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes)
        CFMachPortInvalidate(tap)
        (self.tap, source) = (nil, nil)
    }

    private func see(_ event: CGEvent, _ type: CGEventType) {
        // macOS turns off one that was slow to answer.
        if type == .tapDisabledByTimeout, let tap { return CGEvent.tapEnable(tap: tap, enable: true) }
        guard type == .scrollWheel, area.contains(event.location), !AutoScroll.isOwn(event) else { return }
        let points = event.getDoubleValueField(.scrollWheelEventPointDeltaAxis1)
        let passed = brake.pass(points, at: ProcessInfo.processInfo.systemUptime)
        guard abs(passed) < abs(points) else { return }
        let lines = event.getDoubleValueField(.scrollWheelEventFixedPtDeltaAxis1)
        // Setting the lines sets the others too, so they come first.
        event.setIntegerValueField(.scrollWheelEventDeltaAxis1, value: Int64(lines * passed / points))
        event.setDoubleValueField(.scrollWheelEventFixedPtDeltaAxis1, value: lines * passed / points)
        event.setDoubleValueField(.scrollWheelEventPointDeltaAxis1, value: passed.rounded())
    }
}
