import AppKit

/// Taps the trackpad. `Feel` decides when the selection does; the shelf taps once as a capture
/// lands on it and once as another app takes what was dragged there.
enum Trackpad {
    private static var last = -TimeInterval.infinity
    /// Several captures that land together are felt as one.
    private static let apart = 0.3

    /// A check presses and drags with nobody's hand on it, so it must not be felt.
    static var isOn: Bool {
        #if DEBUG
        if SelfCheck.isOn { return false }
        #endif
        return UserDefaults.standard.on(Setting.haptics) && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
    }

    static func tap(_ pattern: NSHapticFeedbackManager.FeedbackPattern) {
        guard isOn else { return }
        last = ProcessInfo.processInfo.systemUptime
        NSHapticFeedbackManager.defaultPerformer.perform(pattern, performanceTime: .now)
    }

    /// A capture has come down into its place on the shelf. Not felt while the next one is being
    /// picked, where a tap says something was found.
    static func landed() {
        guard ProcessInfo.processInfo.systemUptime - last >= apart,
              !NSApp.windows.contains(where: { $0 is SelectionPanel && $0.isVisible }) else { return }
        tap(.alignment)
    }

    /// Another app has taken what was dragged to it.
    static func delivered() { tap(.generic) }
}
