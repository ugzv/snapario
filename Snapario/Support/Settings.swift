import Foundation

/// The names of the switches in Settings. Each is on unless turned off.
nonisolated enum Setting {
    static let suggestTasks = "suggestTasks"
    static let learnPicks = "learnPicks"
    static let smartFrames = "smartFrames"
    static let branding = "branding"
    static let contextStrip = "contextStrip"
    static let shrinkCaptures = "shrinkCaptures"
    static let frameWindowCaptures = "frameWindowCaptures"
}

extension UserDefaults {
    /// True unless the switch was turned off.
    nonisolated func on(_ setting: String) -> Bool { object(forKey: setting) == nil || bool(forKey: setting) }
}
