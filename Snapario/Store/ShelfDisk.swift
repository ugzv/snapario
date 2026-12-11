import Foundation
import SnaparioCore

/// Where the shelf lives on disk, and how its lists are read and written. The agent server
/// reads the same files from its own process.
enum ShelfDisk {
    static let folder: URL = {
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
    private static let exports = folder.appendingPathComponent("Exports", isDirectory: true)
    private static let itemsFile = folder.appendingPathComponent("items.json")
    private static let rulesFile = folder.appendingPathComponent("hide-rules.json")
    private static let sitesFile = folder.appendingPathComponent("project-sites.json")

    // MARK: The lists

    /// The items as last saved.
    static func items() -> [ShelfItem] { read(itemsFile).kept }
    static func rules() -> [HideRule] { read(rulesFile).kept }

    /// Both lists as the app starts from them. A list that could not be read in full is
    /// copied aside first, since the next save writes over it, and `notice` says so.
    static func load() -> (items: [ShelfItem], rules: [HideRule], notice: String?) {
        let items: (kept: [ShelfItem], complete: Bool) = read(itemsFile)
        let rules: (kept: [HideRule], complete: Bool) = read(rulesFile)
        var notice: String?
        if keptUnreadable(itemsFile, complete: items.complete) {
            notice = "Part of the shelf could not be read. A copy of the list was kept."
        }
        if keptUnreadable(rulesFile, complete: rules.complete) {
            notice = "Check Hidden Automatically in Settings: part of it could not be read."
        }
        return (items.kept, rules.kept, notice)
    }

    /// The sites the person has given to a project, by lower-case host.
    static func sites() -> [String: String] {
        (try? Data(contentsOf: sitesFile)).flatMap { try? JSONDecoder().decode([String: String].self, from: $0) } ?? [:]
    }

    static func save(sites: [String: String]) {
        if let data = try? JSONEncoder().encode(sites) { try? data.write(to: sitesFile, options: .atomic) }
    }

    static func save(_ items: [ShelfItem]) { write(items, to: itemsFile) }
    static func save(_ rules: [HideRule]) { write(rules, to: rulesFile) }

    private static func read<Entry: Decodable>(_ file: URL) -> (kept: [Entry], complete: Bool) {
        guard let data = try? Data(contentsOf: file) else { return ([], true) }
        return [Entry].salvaged(from: data)
    }

    private static func write(_ list: [some Encodable], to file: URL) {
        if let data = try? JSONEncoder().encode(list) { try? data.write(to: file, options: .atomic) }
    }

    /// Returns true when a copy of an unreadable list was needed.
    private static func keptUnreadable(_ file: URL, complete: Bool) -> Bool {
        guard !complete else { return false }
        let copy = file.deletingPathExtension().path + " (" + ShelfItem.timeName("unreadable", at: Date()) + ").json"
        try? FileManager.default.copyItem(atPath: file.path, toPath: copy)
        return true
    }

    // MARK: Files

    /// A readable, unused file name in the captures folder, since the name shows wherever
    /// the file is dropped.
    static func newCapture(named name: String?, at date: Date) -> URL {
        unused(in: captures, name: name ?? ShelfItem.timeName("Screenshot", at: date), ext: "png")
    }

    static func newRecording(at date: Date) -> URL {
        unused(in: captures, name: ShelfItem.timeName("Recording", at: date), ext: "mp4")
    }

    /// A file with this name that does not exist yet, numbered when the plain name is taken.
    static func unused(in folder: URL, name: String, ext: String) -> URL {
        var url = folder.appendingPathComponent("\(name).\(ext)")
        var copy = 2
        while FileManager.default.fileExists(atPath: url.path) {
            url = folder.appendingPathComponent("\(name) \(copy).\(ext)")
            copy += 1
        }
        return url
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
