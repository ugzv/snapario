import Foundation
import SnaparioCore

/// Switches default to on. The other keys use the same defaults as the original app.
nonisolated enum Setting {
    static let clipboard = "importClipboardImages"
    static let downloads = "importDownloads"
    static let screenshots = "importScreenshots"
    static let screenshotFolder = "screenshotFolder"
    static let copyDays = "screenshotCopyDays"
    static let nameImages = "nameImages"
    static let siteIcons = "downloadSiteIcons"
    static let opening = "shelfOpening"
    static let shelfDelay = "shelfDelay"
    static let keepDays = "shelfKeepDays"
    static let flight = "captureFlight"
    static let snapEdges = "snapEdges"
    static let magnifier = "magnifier"
    /// Whether scrolling right after a screenshot makes it longer, and how often that was said.
    static let keepScrolling = "keepScrolling"
    static let scrollHints = "scrollHints"
    static let autoScroll = "autoScroll"
    static let haptics = "selectionHaptics"
    /// The shape and colour used last while marking a capture, and whether its marks carry
    /// numbers. No colour means the one that stands out from the picture.
    static let markStyle = "markStyle"
    static let markColor = "markColor"
    static let markNumbers = "markNumbers"
    /// Whether every selection is held to be marked before it is copied. Off unless chosen.
    static let markFirst = "markFirst"
    static let showCursor = "recordCursor"
    static let recordingLimit = "recordingLimit"
    /// The system-wide shortcuts the person changed, by `ShortcutAction`. See `HotKeys`.
    static let shortcuts = "shortcuts"
    /// Where the first-run setup stands: absent, "open", or "done".
    static let setup = "setup"

    static var shelfOpening: ShelfOpening {
        UserDefaults.standard.string(forKey: opening).flatMap(ShelfOpening.init(rawValue:)) ?? .all
    }

    static let suggestTasks = "suggestTasks"
    /// Paths, when the person has chosen them. Otherwise they are found.
    static let projectFolders = "projectFolders"
    static let learnPicks = "learnPicks"
    static let branding = "branding"
    static let blendStrip = "blendStrip"
    static let contextStrip = "contextStrip"
    static let shrinkCaptures = "shrinkCaptures"
}

extension UserDefaults {
    /// True unless the switch was turned off.
    nonisolated func on(_ setting: String) -> Bool { object(forKey: setting) == nil || bool(forKey: setting) }
}
