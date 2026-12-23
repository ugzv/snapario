import CoreGraphics
import Foundation

/// One file on the shelf.
public struct ShelfItem: Identifiable, Codable, Hashable, Sendable {
    public enum Kind: String, Codable, Sendable {
        case image, video, file
    }

    /// Where the item came from. Captures and files never share a set.
    public enum Source: String, Codable, Sendable {
        /// `snapario` is a capture taken with Snapario's own shortcut.
        case clipboard, screenshotFolder, snapario, downloads, dropped

        public var isCapture: Bool { self == .clipboard || self == .screenshotFolder || self == .snapario }
    }

    /// Fixed membership after a manual merge. Missing on automatically grouped items.
    public var setID: UUID?
    /// A set pinned on the shelf stays at the top and out of automatic cleanup.
    public var pinned: Bool?
    public var id: UUID
    public var url: URL
    public var kind: Kind
    public var source: Source
    public var createdAt: Date
    /// Name of the app in front when the item arrived.
    public var sourceApp: String?
    /// That app's bundle identifier, used to show its icon.
    public var sourceBundleID: String?
    /// The site a download came from or a capture shows, such as "github.com".
    public var sourceHost: String?
    /// A short name for what a capture shows: its page or window title, or one made on device.
    public var title: String?
    /// The name, without its extension, that the item goes out under when its title came
    /// after its file was written. Nil goes out under the file's own name. See `Naming`.
    public var fileName: String?
    /// The project the item is from, by its folder's name. Nil for none.
    public var project: String?
    /// What its project rests on. Nil until it has been looked for.
    public var projectFrom: ProjectEvidence?
    /// The full address of the page a capture shows.
    public var pageURL: String?
    /// Numbered spots the user marked on the picture, each with a note.
    public var markers: [Marker]?
    /// Whether the marks carry numbers. Nil for no choice, which is without.
    public var numbering: Numbering?
    /// Parts of the picture covered up before it is handed out, such as an email or a key.
    /// Areas that are switched off stay on file, so showing them again and hiding them again
    /// are both one click.
    public var hidden: [HiddenArea]?
    private var searchedForPrivate: Bool?
    private var searchedForPeople: Bool?
    /// The levels the picture has been searched for.
    public var searched: PrivacyLevel {
        get {
            var levels: PrivacyLevel = []
            if searchedForPrivate == true { levels.insert(.details) }
            if searchedForPeople == true { levels.insert(.people) }
            return levels
        }
        set {
            searchedForPrivate = newValue.contains(.details) ? true : nil
            searchedForPeople = newValue.contains(.people) ? true : nil
        }
    }
    /// True while a capture from a source set to be hidden is still being checked. Nothing
    /// of it goes out until then.
    public var awaitingCheck: Bool?
    /// True for a capture from such a source: its words stay in, even with nothing covered.
    public var guarded: Bool?
    /// When notes or hidden parts were last changed by hand. A picture that was worked on
    /// is finished business: later captures start a new set instead of joining its set.
    public var markedUpAt: Date?
    /// Where on the screens a Snapario capture was taken, in points from the top left of
    /// the main screen, so the same place can be captured again.
    public var capturedArea: Area?
    /// The window a Snapario capture picked, while that window is still open.
    public var capturedWindow: UInt32?
    /// Presentation for exports. Legacy screenshots already contain their original framing.
    public var frame: CaptureFrame?
    public var desktopImage: UUID?
    /// How long a recording runs, in seconds.
    public var duration: Double?
    /// Pixel size, used to spot the same capture arriving twice.
    public var pixelWidth: Int?
    public var pixelHeight: Int?
    /// Set when the item was dragged out or copied.
    public var usedAt: Date?
    /// The app it went to, by bundle identifier, when a drop or a paste told.
    public var usedIn: String?
    /// True when the file lives in Snapario's own folder and may be deleted with the item.
    public var ownsFile: Bool

    /// Whether the marks are numbered where the picture is shown and sent.
    public var showsNumbers: Bool { Numbering.shows(numbering, markers: markers?.count ?? 0) }

    public init(
        id: UUID = UUID(), url: URL, kind: Kind, source: Source, createdAt: Date,
        sourceApp: String? = nil, pixelWidth: Int? = nil, pixelHeight: Int? = nil,
        usedAt: Date? = nil, ownsFile: Bool = false
    ) {
        self.id = id
        self.url = url
        self.kind = kind
        self.source = source
        self.createdAt = createdAt
        self.sourceApp = sourceApp
        self.pixelWidth = pixelWidth
        self.pixelHeight = pixelHeight
        self.usedAt = usedAt
        self.ownsFile = ownsFile
    }
}

/// A plain box on the screens, in points.
public struct Area: Codable, Hashable, Sendable {
    public var x: Double
    public var y: Double
    public var width: Double
    public var height: Double

    public init(_ rect: CGRect) {
        (x, y, width, height) = (rect.minX, rect.minY, rect.width, rect.height)
    }

    public var rect: CGRect { CGRect(x: x, y: y, width: width, height: height) }
}

public extension ShelfItem {
    /// The title, or the file's name while it has none.
    var displayName: String { title ?? url.lastPathComponent }

    /// The name, without its extension, that the item goes out under while its words may go.
    var fileStem: String { fileName ?? url.deletingPathExtension().lastPathComponent }

    /// True when the title gives no more than the app does, so a model may name the picture.
    var titleSaysLittle: Bool { Naming.saysLittle(title, app: sourceApp) }

    /// A picture that may be shown, changed and handed out: not one still being checked.
    var isReadyPicture: Bool { kind == .image && awaitingCheck != true }

    /// Records that the picture was just worked on, or that it is back to plain.
    mutating func stampMarkup() {
        markedUpAt = (markers ?? []).isEmpty && covered.isEmpty ? nil : Date()
    }

    /// The areas that are covered right now.
    var covered: [HiddenArea] { (hidden ?? []).covered }

    /// What one press of "hide or show private details" should do next.
    enum PrivacyStep: Sendable {
        /// Something is covered: show it all again.
        case show
        /// Areas are on file but none is covered: cover them all.
        case hide
        /// Nothing on file and the picture was never searched: search it, then cover.
        case search
        /// Searched, and nothing private is in it.
        case nothing
    }

    func privacyStep(_ level: PrivacyLevel = .details, onlyFound: Bool = false) -> PrivacyStep {
        let areas = (hidden ?? []).at(level, onlyFound: onlyFound)
        if !areas.covered.isEmpty { return .show }
        if !areas.isEmpty { return .hide }
        return searched.contains(level) ? .nothing : .search
    }
}
