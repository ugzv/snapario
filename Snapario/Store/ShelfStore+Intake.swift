import AppKit
import SnaparioCore
import UniformTypeIdentifiers

/// Making items out of what arrives: captures, recordings, files and drops.
extension ShelfStore {
    /// Saves a capture taken with Snapario's own shortcut, puts it on the clipboard, and adds
    /// it to the shelf. Returns the new item's id, or nil if the file could not be written.
    ///
    /// `window` is what the picture shows, as far as is known. With `hold` it is not copied
    /// until it has been checked. Marks drawn while capturing do not close the set, since more
    /// captures for the same message may follow.
    func addCapture(_ capture: Capture, window: CapturedWindow?, hold: Bool, screenshotFolder: URL? = nil) -> UUID? {
        let (image, scale, area, marks) = (capture.image, capture.scale, capture.area, capture.marks)
        let title = ShelfItem.captureTitle(window: window?.title, tab: nil, app: window?.appName)
        guard var item = ShelfDisk.keep(
            capture.longer?.png ?? image.png(scale: scale), named: title.flatMap(Naming.fileName),
            width: image.width, height: image.height) else { return nil }
        item.sourceApp = window?.appName
        item.sourceBundleID = window?.bundleID
        item.title = title
        item.capturedArea = Area(area)
        item.capturedWindow = capture.windowID
        item.frame = StyleLibrary.shared.frame(for: capture)
        item.markers = marks.isEmpty ? nil : marks
        item.numbering = capture.numbering
        item.hidden = capture.hidden.isEmpty ? nil : capture.hidden
        item.setID = capture.batch

        if capture.batch != nil {
            // A batch goes to the shelf together. Do not overwrite the clipboard
            // once per item, including when a deferred privacy check finishes.
            if hold { item.awaitingCheck = true }
        } else if hold {
            // Nothing is copied until it has been checked, and what was copied before must
            // not be pasted in its place.
            item.awaitingCheck = true
            NSPasteboard.shelf.clearContents()
        } else if !marks.isEmpty || !capture.hidden.isEmpty {
            // Only the finished picture will do, so the clipboard waits empty until it is drawn.
            NSPasteboard.shelf.clearContents()
            awaitingClipboard[item.id] = marks.isEmpty ? "Copied with \(capture.hidden.count == 1 ? "1 part" : "\(capture.hidden.count) parts") hidden." : marks.count == 1 ? "Copied with 1 mark." : "Copied with \(marks.count) marks."
        } else {
            // The plain picture goes on the clipboard at once, so a paste never waits. It is
            // swapped for the dressed-up one as soon as that is made (see `exportMade`).
            putOnClipboard(item, file: item.url)
        }

        unread.insert(item.id)
        awaitingFolder[item.id] = screenshotFolder
        add(item)
        return item.id
    }

    /// Adds a recording to the shelf and copies its file. Returns the new item's id.
    @discardableResult
    func addRecording(_ recording: Recording) -> UUID {
        var item = ShelfItem(
            url: recording.file, kind: .video, source: .snapario, createdAt: Date(),
            sourceApp: recording.window?.appName, pixelWidth: Int(recording.size.width), pixelHeight: Int(recording.size.height),
            ownsFile: true)
        item.sourceBundleID = recording.window?.bundleID
        item.title = ShelfItem.captureTitle(window: recording.window?.title, tab: nil, app: recording.window?.appName)
        item.duration = recording.seconds
        // A recording cannot be covered, so one a rule applies to is not copied by itself.
        if !hideRules.mightCover(app: item.sourceBundleID, isBrowser: Browser.isOne(item.sourceBundleID)) {
            item.url = ShelfDisk.rename(recording.file, to: item.title.flatMap(Naming.fileName))
            NSPasteboard.shelf.clearContents()
            NSPasteboard.shelf.writeObjects([item.url as NSURL])
            show(toast: "Video saved and copied.")
        } else {
            show(toast: "Video saved, not copied. You always hide private details there.")
        }
        unread.insert(item.id)
        add(item)
        return item.id
    }

    /// Says that a recording came to nothing.
    func reportLostRecording() {
        show(toast: "Couldn’t save the video.")
    }

    /// Brings back recordings in the captures folder that the list has no record of, from a
    /// save that was cut off. Only recordings: a picture is on the list the moment it is
    /// taken, and brought back without its record it would have nothing hidden.
    func recoverRecordings() {
        let known = Set(items.map(\.url.lastPathComponent))
        let files = (try? FileManager.default.contentsOfDirectory(
            at: ShelfDisk.captures, includingPropertiesForKeys: [.creationDateKey], options: .skipsHiddenFiles)) ?? []
        for file in files where file.pathExtension == "mp4" && !known.contains(file.lastPathComponent) {
            Task {
                // A file that was never finished cannot be measured, and stays where it is.
                guard let found = await RecordingSession.measure(file) else { return }
                let made = (try? file.resourceValues(forKeys: [.creationDateKey]))?.creationDate ?? Date()
                var item = ShelfItem(
                    url: file, kind: .video, source: .snapario, createdAt: made,
                    pixelWidth: Int(found.size.width), pixelHeight: Int(found.size.height), ownsFile: true)
                item.duration = found.seconds
                add(item)
            }
        }
    }

    /// Adds a file from a watched folder or a drop.
    func addFile(_ url: URL, source: ShelfItem.Source) {
        if source != .dropped, recentCopies.contains(url.standardizedFileURL.path) { return }
        let type = (try? url.resourceValues(forKeys: [.contentTypeKey]))?.contentType
        let kind: ShelfItem.Kind =
            type?.conforms(to: .image) == true ? .image
            : type?.conforms(to: .movie) == true ? .video : .file
        if source == .screenshotFolder && kind == .file { return }
        // A file deleted and downloaded again takes the place of the one that may still be listed.
        if source != .dropped, let old = items.first(where: { $0.url == url && !$0.ownsFile && $0.pinned != true }) { remove([old.id]) }
        var item = ShelfItem(url: url, kind: kind, source: source, createdAt: Date())
        if source.isCapture {
            item.stampFrontApp()
        } else {
            item.sourceHost = Self.downloadHost(of: url)
        }
        if kind == .image, let size = Upright.pixelSize(at: url) {
            item.pixelWidth = size.width
            item.pixelHeight = size.height
        }
        add(item)
    }

    /// Keeps an item with its file when that got another name in its folder.
    func fileRenamed(from old: URL, to new: URL) {
        for item in items where !item.ownsFile && item.url.standardizedFileURL == old.standardizedFileURL {
            update(item.id) { $0.url = new }
        }
    }

    /// Reads the address macOS records on a downloaded file.
    private static func downloadHost(of url: URL) -> String? {
        let key = "com.apple.metadata:kMDItemWhereFroms"
        let size = getxattr(url.path, key, nil, 0, 0, 0)
        guard size > 0 else { return nil }
        var data = Data(count: size)
        let read = data.withUnsafeMutableBytes { getxattr(url.path, key, $0.baseAddress, size, 0, 0) }
        guard read == size,
              let sources = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String]
        else { return nil }
        return sources.lazy.compactMap { URL(string: $0)?.siteName }.first
    }
}

extension ShelfItem {
    /// Records the app in front, which for a capture is the app that was captured.
    mutating func stampFrontApp() {
        let app = NSWorkspace.shared.frontmostApplication
        sourceApp = app?.localizedName
        sourceBundleID = app?.bundleIdentifier
    }
}
