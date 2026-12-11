import Foundation

/// Reports files that appear in one folder. It sleeps until the system says the folder changed.
final class FolderWatcher {
    private let folder: URL
    private let accepts: (URL) -> Bool
    private let onNew: (URL) -> Void
    private var known: Set<String>
    private var source: DispatchSourceFileSystemObject?

    /// Browsers write a download under these extensions, then rename it when it is complete.
    private static let partialExtensions: Set<String> = ["crdownload", "download", "part", "partial", "tmp"]

    /// Returns nil when the folder is missing or macOS denied access to it.
    init?(folder: URL, accepts: @escaping (URL) -> Bool = { _ in true }, onNew: @escaping (URL) -> Void) {
        let descriptor = open(folder.path, O_EVTONLY)
        guard descriptor >= 0 else { return nil }
        self.folder = folder
        self.accepts = accepts
        self.onNew = onNew
        known = Self.names(in: folder)

        let source = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: descriptor, eventMask: .write, queue: .main)
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated { self?.scan() }
        }
        source.setCancelHandler { close(descriptor) }
        source.resume()
        self.source = source
    }

    deinit { source?.cancel() }

    private func scan() {
        let current = Self.names(in: folder)
        let added = current.subtracting(known)
        known = current
        for name in added.sorted() {
            let url = folder.appendingPathComponent(name)
            if Self.partialExtensions.contains(url.pathExtension.lowercased()) { continue }
            if accepts(url) { onNew(url) }
        }
    }

    private static func names(in folder: URL) -> Set<String> {
        let all = (try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []
        return Set(all.filter { !$0.hasPrefix(".") })
    }

    /// True for a screenshot or screen recording made by macOS itself.
    static func isScreenCapture(_ url: URL) -> Bool {
        getxattr(url.path, "com.apple.metadata:kMDItemIsScreenCapture", nil, 0, 0, 0) > 0
    }
}

extension FolderWatcher {
    /// Watches where screenshots and downloads arrive, and puts each on the shelf.
    static func inbox(into store: ShelfStore) -> [FolderWatcher] {
        let home = FileManager.default.homeDirectoryForCurrentUser
        // CleanShot's export folder, if it is set, otherwise the usual one.
        let cleanShot = UserDefaults(suiteName: "pl.maketheweb.cleanshotx")?.string(forKey: "exportPath")
        let screenshots = cleanShot.map { URL(fileURLWithPath: $0) } ?? home.appendingPathComponent("Screenshots")
        // Where macOS saves its own screenshots: the chosen folder, or the Desktop.
        let system = UserDefaults(suiteName: "com.apple.screencapture")?.string(forKey: "location")
            .map { URL(fileURLWithPath: ($0 as NSString).expandingTildeInPath) }
            ?? home.appendingPathComponent("Desktop")

        return [
            FolderWatcher(folder: screenshots) { store.addFile($0, source: .screenshotFolder) },
            system.standardizedFileURL == screenshots.standardizedFileURL ? nil
                : FolderWatcher(folder: system, accepts: FolderWatcher.isScreenCapture) {
                    store.addFile($0, source: .screenshotFolder)
                },
            FolderWatcher(folder: home.appendingPathComponent("Downloads")) { store.addFile($0, source: .downloads) },
        ].compactMap { $0 }
    }
}
