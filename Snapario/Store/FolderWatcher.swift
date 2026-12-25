import Foundation
import SnaparioCore

/// Reports files that appear in one folder, once they are complete. It sleeps until the system
/// says the folder changed, and works off the main thread: asking who has a file open takes long.
nonisolated final class FolderWatcher: @unchecked Sendable {
    private let folder: URL
    private let accepts: @Sendable (URL) -> Bool
    private let onNew: @MainActor (URL) -> Void
    private let onRename: @MainActor (_ from: URL, _ to: URL) -> Void
    private let queue = DispatchQueue(label: "FolderWatcher", qos: .utility)
    private let source: DispatchSourceFileSystemObject
    /// Only used on the queue, as is `nextLook`.
    private var arrivals: Arrivals
    private var nextLook: DispatchWorkItem?

    /// Returns nil when the folder is missing or macOS denied access to it.
    init?(folder: URL, accepts: @escaping @Sendable (URL) -> Bool = { _ in true },
          onNew: @escaping @MainActor (URL) -> Void, onRename: @escaping @MainActor (_ from: URL, _ to: URL) -> Void) {
        guard let present = Self.contents(of: folder) else { return nil }
        let descriptor = open(folder.path, O_EVTONLY)
        guard descriptor >= 0 else { return nil }
        self.folder = folder
        self.accepts = accepts
        self.onNew = onNew
        self.onRename = onRename
        arrivals = Arrivals(present: present)
        source = DispatchSource.makeFileSystemObjectSource(fileDescriptor: descriptor, eventMask: .write, queue: queue)
        source.setEventHandler { [weak self] in self?.folderChanged() }
        source.setCancelHandler { close(descriptor) }
        source.resume()
    }

    deinit { source.cancel() }

    private func folderChanged() {
        guard let present = Self.contents(of: folder) else { return }
        let renamed = arrivals.update(present, now: Date()).map { (place($0.from), place($0.to)) }
        if !renamed.isEmpty {
            Task { @MainActor [weak self] in
                for (old, new) in renamed { self?.onRename(old, new) }
            }
        }
        look()
    }

    private func look() {
        nextLook?.cancel()
        nextLook = nil
        let ready = arrivals.complete(now: Date(), look: { Self.look(at: place($0)) }, isOpen: { Self.isOpen(place($0)) })
            .map(place).filter(accepts)
        if !ready.isEmpty {
            Task { @MainActor [weak self] in
                for file in ready { self?.onNew(file) }
            }
        }
        guard let wait = arrivals.nextLook(now: Date()) else { return }
        let next = DispatchWorkItem { [weak self] in self?.look() }
        nextLook = next
        queue.asyncAfter(deadline: .now() + wait, execute: next)
    }

    private func place(_ name: String) -> URL { folder.appendingPathComponent(name) }

    /// The names in a folder, each with its file's number, which stays the same when the file is
    /// renamed. Nil when the folder can't be read.
    private static func contents(of folder: URL) -> [String: UInt64]? {
        guard let listing = opendir(folder.path) else { return nil }
        defer { closedir(listing) }
        var found: [String: UInt64] = [:]
        while let entry = readdir(listing) {
            let name = withUnsafePointer(to: &entry.pointee.d_name) {
                String(cString: UnsafeRawPointer($0).assumingMemoryBound(to: CChar.self))
            }
            if name != ".", name != ".." { found[name] = entry.pointee.d_ino }
        }
        return found
    }

    private static func look(at file: URL) -> Arrivals.Look? {
        var info = stat()
        guard stat(file.path, &info) == 0 else { return nil }
        let isFolder = info.st_mode & S_IFMT == S_IFDIR
        let modified = Double(info.st_mtimespec.tv_sec) + Double(info.st_mtimespec.tv_nsec) / 1e9
        return Arrivals.Look(
            size: isFolder ? contents(of: file)?.count ?? 0 : Int(info.st_size), modified: Date(timeIntervalSince1970: modified))
    }

    /// True while a program has the file open, such as the one still writing it. Takes about half a second.
    private static func isOpen(_ file: URL) -> Bool {
        var holders = [pid_t](repeating: 0, count: 8)
        return proc_listpidspath(
            UInt32(PROC_ALL_PIDS), 0, file.path, UInt32(PROC_LISTPIDSPATH_EXCLUDE_EVTONLY),
            &holders, Int32(holders.count * MemoryLayout<pid_t>.size)) > 0
    }

    /// True when the folder is there and macOS keeps Snapario out of it.
    static func isBlocked(_ folder: URL) -> Bool {
        if let listing = opendir(folder.path) {
            closedir(listing)
            return false
        }
        return errno == EPERM || errno == EACCES
    }

    /// True for a screenshot or screen recording made by macOS itself.
    static func isScreenCapture(_ url: URL) -> Bool {
        getxattr(url.path, "com.apple.metadata:kMDItemIsScreenCapture", nil, 0, 0, 0) > 0
    }
}

extension FolderWatcher {
    nonisolated static let downloads = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads")

    /// Puts what arrives in a folder on the shelf.
    convenience init?(folder: URL, into store: ShelfStore, as source: ShelfItem.Source,
                      accepts: @escaping @Sendable (URL) -> Bool = { _ in true }) {
        self.init(folder: folder, accepts: accepts,
                  onNew: { store.addFile($0, source: source) }, onRename: { store.fileRenamed(from: $0, to: $1) })
    }

    /// Watches where screenshots arrive, and puts each on the shelf.
    static func screenshots(into store: ShelfStore) -> [FolderWatcher] {
        let home = FileManager.default.homeDirectoryForCurrentUser
        // CleanShot's export folder, if it is set, otherwise the usual one.
        let cleanShot = UserDefaults(suiteName: "pl.maketheweb.cleanshotx")?.string(forKey: "exportPath")
        let screenshots = cleanShot.map { URL(fileURLWithPath: $0) } ?? home.appendingPathComponent("Screenshots")
        // Where macOS saves its own screenshots: the chosen folder, or the Desktop.
        let system = UserDefaults(suiteName: "com.apple.screencapture")?.string(forKey: "location")
            .map { URL(fileURLWithPath: ($0 as NSString).expandingTildeInPath) }
            ?? home.appendingPathComponent("Desktop")

        return [
            FolderWatcher(folder: screenshots, into: store, as: .screenshotFolder),
            system.standardizedFileURL == screenshots.standardizedFileURL ? nil
                : FolderWatcher(folder: system, into: store, as: .screenshotFolder, accepts: FolderWatcher.isScreenCapture),
        ].compactMap { $0 }
    }
}
