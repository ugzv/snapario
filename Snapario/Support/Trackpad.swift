import AppKit
import SnaparioCore

/// Taps the trackpad, when `Feel` says something picked is to be felt.
enum Trackpad {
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

    private static func tap(_ pattern: NSHapticFeedbackManager.FeedbackPattern) {
        guard isOn else { return }
        #if DEBUG
        if SelfCheck.isOn { return felt.append(pattern) }
        #endif
        NSHapticFeedbackManager.defaultPerformer.perform(pattern, performanceTime: .now)
    }
}
