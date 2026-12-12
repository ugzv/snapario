import AppKit
import ImageIO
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
    func addCapture(_ capture: Capture, window: CapturedWindow?, hold: Bool) -> UUID? {
        let (image, scale, area, marks) = (capture.image, capture.scale, capture.area, capture.marks)
        let bitmap = NSBitmapImageRep(cgImage: image)
        // Point size below pixel size marks the file as Retina, so it opens at true size.
        bitmap.size = NSSize(width: CGFloat(image.width) / scale, height: CGFloat(image.height) / scale)
        let now = Date()
        let title = window?.title.flatMap(Namer.fileSafe)
        let url = ShelfDisk.newCapture(named: title, at: now)
        guard let png = bitmap.representation(using: .png, properties: [:]),
              (try? png.write(to: url, options: .atomic)) != nil
        else { return nil }

        var item = ShelfItem(
            url: url, kind: .image, source: .snapario, createdAt: now,
            sourceApp: window?.appName, pixelWidth: image.width, pixelHeight: image.height, ownsFile: true)
        item.sourceBundleID = window?.bundleID
        item.title = title
        item.capturedArea = Area(x: area.minX, y: area.minY, width: area.width, height: area.height)
        item.capturedWindow = capture.windowID
        item.markers = marks.isEmpty ? nil : marks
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
        } else if !marks.isEmpty {
            // Only the marked picture will do, so the clipboard waits empty until it is drawn.
            NSPasteboard.shelf.clearContents()
            awaitingClipboard[item.id] = marks.count == 1 ? "Copied with 1 mark." : "Copied with \(marks.count) marks."
        } else {
            // The plain picture goes on the clipboard at once, so a paste never waits. It is
            // swapped for the dressed-up one as soon as that is made (see `exportMade`).
            putOnClipboard(item, file: url)
        }

        unread.insert(item.id)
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
        item.title = recording.window?.title.flatMap(Namer.fileSafe)
        item.duration = recording.seconds
        // A recording cannot be covered, so one a rule applies to is not copied by itself.
        if !hideRules.mightCover(app: item.sourceBundleID, isBrowser: Browser.isOne(item.sourceBundleID)) {
            NSPasteboard.shelf.clearContents()
            NSPasteboard.shelf.writeObjects([recording.file as NSURL])
            show(toast: "Video saved and copied.")
        } else {
            show(toast: "Video saved. It cannot be covered, so it was not copied.")
        }
        unread.insert(item.id)
        add(item)
        return item.id
    }

    /// Says that a recording came to nothing.
    func reportLostRecording() {
        show(toast: "Nothing was recorded.")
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
        let type = (try? url.resourceValues(forKeys: [.contentTypeKey]))?.contentType
        let kind: ShelfItem.Kind =
            type?.conforms(to: .image) == true ? .image
            : type?.conforms(to: .movie) == true ? .video : .file
        if source == .screenshotFolder && kind == .file { return }
        var item = ShelfItem(url: url, kind: kind, source: source, createdAt: Date())
        if source.isCapture {
            item.stampFrontApp()
        } else {
            item.sourceHost = Self.downloadHost(of: url)
        }
        if kind == .image, let size = Self.pixelSize(of: url) {
            item.pixelWidth = size.width
            item.pixelHeight = size.height
        }
        add(item)
    }

    /// The picture's size the way it is shown: a photo stored on its side counts upright.
    private static func pixelSize(of url: URL) -> (width: Int, height: Int)? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let width = props[kCGImagePropertyPixelWidth] as? Int,
              let height = props[kCGImagePropertyPixelHeight] as? Int
        else { return nil }
        // Orientations 5 to 8 are the quarter turns.
        let onItsSide = (props[kCGImagePropertyOrientation] as? Int).map { $0 >= 5 } ?? false
        return onItsSide ? (height, width) : (width, height)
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
