import Foundation

/// The names of the switches in the menu. Each is on unless turned off.
enum Setting {
    static let suggestTasks = "suggestTasks"
    static let learnPicks = "learnPicks"
    static let contextStrip = "contextStrip"
    static let shrinkCaptures = "shrinkCaptures"
    static let frameWindowCaptures = "frameWindowCaptures"
}

extension UserDefaults {
    /// True unless the switch was turned off.
    nonisolated func on(_ setting: String) -> Bool { object(forKey: setting) as? Bool ?? true }
}
