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
    static let sharpIconsSince = "sharpIconsSince"
    static let opening = "shelfOpening"
    static let shelfDelay = "shelfDelay"
    static let keepDays = "shelfKeepDays"
    static let flight = "captureFlight"
    static let draggedOne = "draggedOne"
    static let draggedSet = "draggedSet"
    static let snapEdges = "snapEdges"
    static let magnifier = "magnifier"
    /// Whether scrolling right after a screenshot makes it longer, and how often that was said.
    static let keepScrolling = "keepScrolling"
    static let scrollHints = "scrollHints"
    /// Whether Snapario may scroll pages itself, and how often that was offered. See `AutoScroll`.
    static let autoScroll = "autoScroll"
    static let autoScrollOffers = "autoScrollOffers"
    static let haptics = "selectionHaptics"
    /// The shape and colour used last while marking a capture, and whether its marks carry
    /// numbers. No colour means the one that stands out from the picture.
    static let markStyle = "markStyle"
    static let markColor = "markColor"
    static let markNumbers = "markNumbers"
    /// Whether what is hidden is erased, with the background closed over it.
    static let eraseHidden = "eraseHidden"
    /// Whether every selection is held to be marked before it is copied. Off unless chosen.
    static let markFirst = "markFirst"
    static let showCursor = "recordCursor"
    static let recordingLimit = "recordingLimit"
    /// The system-wide shortcuts the person changed, by `ShortcutAction`. See `HotKeys`.
    static let shortcuts = "shortcuts"
    /// Where the first-run setup stands: absent, "open", or "done".
    static let setup = "setup"

    /// Whether marks get numbers: what was chosen last, on a capture or in the editor. Off until then.
    static var numbersMarks: Bool {
        get { isChecking ? false : UserDefaults.standard.bool(forKey: markNumbers) }
        set { if !isChecking { UserDefaults.standard.set(newValue, forKey: markNumbers) } }
    }

    /// The colour marks get, chosen last on a capture or in the editor. Nil is the one that stands out.
    static var markingColor: Int? {
        get { isChecking ? nil : UserDefaults.standard.object(forKey: markColor) as? Int }
        set { if !isChecking { UserDefaults.standard.set(newValue, forKey: markColor) } }
    }

    static var erases: Bool {
        get { isChecking || UserDefaults.standard.object(forKey: eraseHidden) as? Bool ?? true }
        set { if !isChecking { UserDefaults.standard.set(newValue, forKey: eraseHidden) } }
    }

    /// A check shares your settings, and must neither go by them nor change them.
    static var isChecking: Bool {
        #if DEBUG
        SelfCheck.isOn
        #else
        false
        #endif
    }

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
    static let shareLight = "shareLight"
}

extension UserDefaults {
    /// True unless the switch was turned off.
    nonisolated func on(_ setting: String) -> Bool { object(forKey: setting) == nil || bool(forKey: setting) }
}
