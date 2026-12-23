import AppKit

/// Taps the trackpad. `Feel` decides when.
enum Trackpad {
    /// A check presses and drags with nobody's hand on it, so it must not be felt.
    static var isOn: Bool {
        #if DEBUG
        if SelfCheck.isOn { return false }
        #endif
        return UserDefaults.standard.on(Setting.haptics) && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
    }

    static func tap(_ pattern: NSHapticFeedbackManager.FeedbackPattern) {
        guard isOn else { return }
        NSHapticFeedbackManager.defaultPerformer.perform(pattern, performanceTime: .now)
    }
}
