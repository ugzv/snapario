import Foundation

/// Puts the app in an Applications folder. Opened from the disk image or from Downloads, it
/// can't open at login or update itself, and the disk image stays in the way.
public enum AppMove {
    /// True when the app is outside an Applications folder: on a disk image, in Downloads, or
    /// in the hidden copy macOS runs from a download it hasn't moved.
    public static func isMisplaced(_ app: URL, home: URL = FileManager.default.homeDirectoryForCurrentUser) -> Bool {
        let path = app.standardizedFileURL.path
        let folders = ["/Applications/", home.standardizedFileURL.appendingPathComponent("Applications").path + "/"]
        return !folders.contains { path.hasPrefix($0) }
    }

    /// Copies the app into the folder and returns where it is now. A copy already there is
    /// replaced only once the new one is whole, so a failed copy leaves it as it was.
    @discardableResult
    public static func install(_ app: URL, into folder: URL) throws -> URL {
        let files = FileManager.default
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        let destination = folder.appendingPathComponent(app.lastPathComponent)
        let draft = folder.appendingPathComponent(".\(UUID().uuidString)-\(app.lastPathComponent)")
        try files.copyItem(at: app, to: draft)
        // It came from the internet and was opened once already: don't ask again.
        dropQuarantine(draft)
        do {
            if files.fileExists(atPath: destination.path) {
                _ = try files.replaceItemAt(destination, withItemAt: draft)
            } else {
                try files.moveItem(at: draft, to: destination)
            }
        } catch {
            try? files.removeItem(at: draft)
            throw error
        }
        return destination
    }

    private static func dropQuarantine(_ app: URL) {
        let name = "com.apple.quarantine"
        removexattr(app.path, name, XATTR_NOFOLLOW)
        let inside = FileManager.default.enumerator(at: app, includingPropertiesForKeys: nil)
        while let file = inside?.nextObject() as? URL { removexattr(file.path, name, XATTR_NOFOLLOW) }
    }
}
