import Foundation
import SnaparioCore

/// Where the shelf lives on disk, and how its lists are read and written. The agent server
/// reads the same files from its own process.
enum ShelfDisk {
    nonisolated static let folder: URL = {
        #if DEBUG
        if SelfCheck.isOn { return SelfCheck.folder }
        // SNAPARIO_DATA=<folder> keeps the shelf somewhere else, for scripted checks.
        if let other = ProcessInfo.processInfo.environment["SNAPARIO_DATA"] {
            return URL(fileURLWithPath: other, isDirectory: true)
        }
        #endif
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return base.appendingPathComponent("Snapario", isDirectory: true)
    }()
    /// Clipboard images are written here so they can be dragged as files.
    static let captures = folder.appendingPathComponent("Captures", isDirectory: true)
    static let copies = ScreenshotCopies(directory: folder)
    nonisolated static let exports = folder.appendingPathComponent("Exports", isDirectory: true)
    private static var itemsFile = SavedFile(folder.appendingPathComponent("items.json"))
    private static var rulesFile = SavedFile(folder.appendingPathComponent("hide-rules.json"))
    private static var sitesFile = SavedFile(folder.appendingPathComponent("project-sites.json"))

    // MARK: The lists

    /// The items as last saved, or nil when none of them could be read.
    static func items() -> [ShelfItem]? {
        let items: (kept: [ShelfItem], complete: Bool) = itemsFile.list()
        return items.kept.isEmpty && !items.complete ? nil : items.kept
    }

    /// The rules as last saved, or nil when any of them could not be read.
    static func rules() -> [HideRule]? {
        let rules: (kept: [HideRule], complete: Bool) = rulesFile.list()
        return rules.complete ? rules.kept : nil
    }

    /// Both lists as the app starts from them. A list that could not be read in full is kept
    /// aside, since the next save writes over it, and `notice` says so. With `isBlind` the items
    /// could not be read at all, so the shelf only looks empty.
    static func load() -> (items: [ShelfItem], rules: [HideRule], notice: String?, isBlind: Bool) {
        let items: (kept: [ShelfItem], complete: Bool) = itemsFile.list()
        let rules: (kept: [HideRule], complete: Bool) = rulesFile.list()
        var notice: String?
        if keptUnreadable(itemsFile, complete: items.complete) {
            notice = "Couldn’t load some items. Snapario kept a copy of the shelf list."
        }
        if keptUnreadable(rulesFile, complete: rules.complete) {
            notice = "Some privacy rules didn’t load. Check Settings → Privacy."
        }
        return (items.kept, rules.kept, notice, itemsFile.isUnreadable)
    }

    /// The sites the person has given to a project, by lower-case host.
    static func sites() -> [String: String] {
        sitesFile.read().flatMap { try? JSONDecoder().decode([String: String].self, from: $0) } ?? [:]
    }

    // Each is false when the list was not saved, such as on a full disk.
    static func save(sites: [String: String]) -> Bool { write(sites, to: &sitesFile) }
    static func save(_ items: [ShelfItem]) -> Bool { write(items, to: &itemsFile) }
    static func save(_ rules: [HideRule]) -> Bool { write(rules, to: &rulesFile) }

    private static func write(_ list: some Encodable, to file: inout SavedFile) -> Bool {
        guard let data = try? JSONEncoder().encode(list) else { return false }
        return file.write(data)
    }

    /// Returns true when part of a list could not be read. One that could not be opened cannot be
    /// copied either, and is moved aside by the next save.
    private static func keptUnreadable(_ file: SavedFile, complete: Bool) -> Bool {
        guard !complete else { return false }
        if !file.isUnreadable { try? FileManager.default.copyItem(at: file.url, to: file.aside) }
        return true
    }

    // MARK: Files

    /// Writes a new picture to the captures folder and gives an item for it, which is not on the
    /// shelf yet. Nil when it could not be written. The file gets a readable name, since that
    /// shows wherever it is dropped.
    static func keep(_ png: Data?, named name: String? = nil, source: ShelfItem.Source = .snapario, width: Int, height: Int) -> ShelfItem? {
        let now = Date()
        let file = unused(in: captures, name: name ?? ShelfItem.timeName("Screenshot", at: now), ext: "png")
        guard let png, (try? png.write(to: file, options: .atomic)) != nil else { return nil }
        pack(file)
        return ShelfItem(url: file, kind: .image, source: source, createdAt: now, pixelWidth: width, pixelHeight: height, ownsFile: true)
    }

    private static let packing = DispatchQueue(label: "com.futuristica.snapario.packing", qos: .utility)

    /// Makes a picture's file smaller in a moment, once it is ready to be pasted. On the way it is among
    /// the exports, which are cleared when Snapario starts, so quitting leaves no copy behind.
    static func pack(_ file: URL) {
        packing.async { [exports] in
            try? FileManager.default.createDirectory(at: exports, withIntermediateDirectories: true)
            PackedPNG.pack(fileAt: file, scratch: exports)
        }
    }

    static func newRecording(at date: Date) -> URL {
        unused(in: captures, name: ShelfItem.timeName("Recording", at: date), ext: "mp4")
    }

    /// Gives a new recording its readable name, before a paste can point at it. Returns where
    /// it is now, which is where it was when there is no name or it could not be moved.
    static func rename(_ file: URL, to name: String?) -> URL {
        guard let name else { return file }
        let named = unused(in: captures, name: name, ext: file.pathExtension)
        return (try? FileManager.default.moveItem(at: file, to: named)) == nil ? file : named
    }

    /// A file with this name that does not exist yet, numbered when the plain name is taken.
    nonisolated static func unused(in folder: URL, name: String, ext: String) -> URL {
        var url = folder.appendingPathComponent("\(name).\(ext)")
        var copy = 2
        while FileManager.default.fileExists(atPath: url.path) {
            url = folder.appendingPathComponent("\(name) \(copy).\(ext)")
            copy += 1
        }
        return url
    }

    /// Publish only a complete PNG. A simultaneous capture may take the same name.
    @concurrent static func saveCopy(_ file: URL?, in folder: URL, tracking: ScreenshotCopies?,
                                     beforeMove: @MainActor (String) -> Void) async -> Bool {
        guard let file else { return false }
        // Before the folder sees anything, as this takes a moment.
        let packed = (try? Data(contentsOf: file)).flatMap(PackedPNG.pack)
        let files = FileManager.default
        let temp = folder.appendingPathComponent(".\(UUID().uuidString).tmp")
        do {
            try files.copyItem(at: file, to: temp)
            try packed?.write(to: temp)
            let remember = tracking?.prepare(temp, at: Date())
            let name = file.deletingPathExtension().lastPathComponent
            while true {
                let target = unused(in: folder, name: name, ext: "png")
                await beforeMove(target.standardizedFileURL.path)
                do {
                    try files.moveItem(at: temp, to: target)
                    remember?(target)
                    return true
                } catch CocoaError.fileWriteFileExists where files.fileExists(atPath: target.path) {
                    continue
                }
            }
        } catch {
            try? files.removeItem(at: temp)
            return false
        }
    }

    /// A fresh folder for a finished picture: the file keeps a clean name, and nothing shows
    /// a stale copy.
    static func newExportFolder(for id: UUID) -> URL {
        exports.appendingPathComponent("\(id.uuidString)-\(UUID().uuidString.prefix(8))", isDirectory: true)
    }

    static func clearExports() {
        try? FileManager.default.removeItem(at: exports)
    }
}
