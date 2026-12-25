import Foundation

public enum MissingFile {
    /// True for a file that was deleted or moved. With its USB drive or network share away it may
    /// be back later. A share can take long to answer, so do not ask on the main thread.
    public static func isGone(_ url: URL) -> Bool {
        let files = FileManager.default
        guard !files.fileExists(atPath: url.path) else { return false }
        var folder = url.deletingLastPathComponent()
        while !files.fileExists(atPath: folder.path) {
            // A folder that is there as a link only, such as Downloads kept on another drive.
            if (try? files.attributesOfItem(atPath: folder.path)) != nil { return false }
            let parent = folder.deletingLastPathComponent()
            if parent.path == "/Volumes" || parent.path == folder.path { return false }
            folder = parent
        }
        // Once more, in case the drive came back in between.
        return !files.fileExists(atPath: url.path)
    }
}
