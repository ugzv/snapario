import AppKit
import SnaparioCore

/// Taps the trackpad. A tap says Snapario did something for the hand on it, never only that the
/// hand moved. While something is picked `Feel` decides; after that, a capture is felt as it
/// lands on the shelf, a hidden thing as it goes, and a drag as it turns into the finished
/// picture and as an app takes it.
enum Trackpad {
    private static var last = -TimeInterval.infinity
    /// A landing this soon after another tap would blur into it.
    private static let apart = 0.3

    #if DEBUG
    /// What a check would have felt. It presses and drags with nobody's hand on it, so its taps
    /// are written down and the trackpad stays still.
    static var felt: [NSHapticFeedbackManager.FeedbackPattern] = []
    #endif

    private static var isOn: Bool {
        #if DEBUG
        if SelfCheck.isOn { return true }
        #endif
        return UserDefaults.standard.on(Setting.haptics) && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
    }

    /// Something was found, changed or taken, if `feel` says it is to be felt.
    static func tap(on rect: CGRect, for moment: Feel.Moment, by feel: inout Feel) {
        guard isOn, feel.taps(on: rect, at: ProcessInfo.processInfo.systemUptime, for: moment) else { return }
        switch moment {
        case .found: tap(.alignment)
        case .stepped: tap(.levelChange)
        case .taken: tap(.generic)
        }
    }

    /// A capture has come down into its place. Not felt once the next one is being picked, where
    /// a tap means something was found.
    static func landed() {
        guard ProcessInfo.processInfo.systemUptime - last >= apart,
              !NSApp.windows.contains(where: { $0 is SelectionPanel && $0.isVisible && !$0.ignoresMouseEvents }) else { return }
        tap(.alignment)
    }

    /// The thumbnail being dragged has become the picture as it will be sent.
    static func dressed() { tap(.levelChange) }

    /// What was hidden has gone from the picture.
    static func vanished() { tap(.levelChange) }

    /// Another app has taken what was dropped on it.
    static func delivered() { tap(.generic) }

    private static func tap(_ pattern: NSHapticFeedbackManager.FeedbackPattern) {
        guard isOn else { return }
        last = ProcessInfo.processInfo.systemUptime
        #if DEBUG
        if SelfCheck.isOn { return felt.append(pattern) }
        #endif
        NSHapticFeedbackManager.defaultPerformer.perform(pattern, performanceTime: .now)
    }
}
