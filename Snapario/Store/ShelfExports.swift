import AppKit
import SnaparioCore

/// The dressed-up pictures handed out in place of items' own files: hidden parts covered,
/// notes and the context strip drawn on. They are made in the background, ahead of a drag.
final class ShelfExports {
    static var options: Annotator.Options {
        Annotator.Options(context: UserDefaults.standard.on(Setting.contextStrip), shrink: false,
                          presentation: true, branding: UserDefaults.standard.on(Setting.branding),
                          blendStrip: UserDefaults.standard.on(Setting.blendStrip),
                          light: UserDefaults.standard.on(Setting.shareLight), assets: StyleLibrary.shared.folder,
                          favicons: Favicons.folder, projects: ProjectFolders.roots)
    }

    /// Only read the isolated wallpaper layer. A burst shares a single snapshot.
    private final class Desktop {
        let time = Date()
        let task: Task<CGImage?, Never>
        var image: CGImage?
        var saved: Task<UUID?, Never>?

        init(bounds: CGRect) {
            task = Task {
                let shooter = ScreenShooter()
                shooter.lookUp()
                return await shooter.wallpaper(behind: bounds)
            }
        }

        func save(_ image: CGImage) async -> UUID? {
            if let saved { return await saved.value }
            let folder = StyleLibrary.shared.folder
            let write = Task.detached { StyleLibrary.keep(image, in: folder) }
            saved = write
            return await write.value
        }
    }

    private static var desktops: [CGDirectDisplayID: Desktop] = [:]

    /// The screen whose wallpaper goes behind the item. Nil when it needs none, or has kept one.
    private static func display(for item: ShelfItem) -> NSScreen? {
        guard item.frame?.background == .desktop, item.desktopImage == nil, item.awaitingCheck != true else { return nil }
        #if DEBUG
        if SelfCheck.isOn || ProcessInfo.processInfo.environment["SNAPARIO_DATA"] != nil { return nil }
        #endif
        guard CGPreflightScreenCaptureAccess() else { return nil }
        guard let area = item.capturedArea else { return NSScreen.main }
        let middle = CGPoint(x: area.rect.midX, y: area.rect.midY)
        return NSScreen.screens.first { $0.frame.flippedOnMainScreen.contains(middle) }
    }

    static func presentation(for item: ShelfItem, remember: Bool = false) async -> Annotator.Options {
        var result = options
        guard let screen = display(for: item) else { return result }
        let id = screen.displayID
        let now = Date()
        let current: Desktop
        if let prior = desktops[id], now.timeIntervalSince(prior.time) < 60 {
            current = prior
        } else {
            current = Desktop(bounds: screen.frame.flippedOnMainScreen)
            desktops[id] = current
            // The last full-screen snapshot should also go away when captures stop.
            Task { [weak current] in
                try? await Task.sleep(for: .seconds(60))
                if desktops[id] === current { desktops[id] = nil }
            }
        }
        if let image = await current.task.value {
            current.image = image
            result.wallpaper = image
            if remember { result.desktopID = await current.save(image) }
        }
        return result
    }

    /// How long a replaced picture stays on disk, in seconds.
    private static let grace = 120.0

    // A group of large canvases should only need one full-size render at a time.
    private var lastExport: Task<Void, Never>?
    private var ready: [UUID: URL] = [:]
    /// Each finished picture, small, for the hand during a drag.
    private let faces: NSCache<NSUUID, CGImage> = {
        let cache = NSCache<NSUUID, CGImage>()
        cache.totalCostLimit = 12 * 1024 * 1024
        cache.countLimit = 48
        return cache
    }()
    /// Each item's plain file under the name it goes out by, when that is not the file's own.
    private var clones: [UUID: URL] = [:]
    /// The newest remake under way for each item. While one runs, the picture on file is out
    /// of date; a remake that is no longer the newest throws its picture away.
    private var remaking: [UUID: UUID] = [:]

    /// True when the item is due a finished picture and none is made or on the way.
    func lacks(_ item: ShelfItem) -> Bool {
        ready[item.id] == nil && remaking[item.id] == nil && Annotator.hasAdditions(item, Self.options)
    }

    func hasExport(_ id: UUID) -> Bool { ready[id] != nil || isRemaking(id) }

    func isRemaking(_ id: UUID) -> Bool { remaking[id] != nil }

    /// The file to hand out for this item, which is made now when it is missing or out of
    /// date: a short wait beats handing out a picture without the notes just written on it.
    func file(for item: ShelfItem) -> URL? {
        guard item.awaitingCheck != true else { return nil }
        if let done = ready[item.id], remaking[item.id] == nil { return done }
        var options = Self.options
        if let screen = Self.display(for: item) { options.wallpaper = Self.desktops[screen.displayID]?.image }
        guard Annotator.hasAdditions(item, options) else { return plain(item) }
        let made = Annotator.export(item, options, into: ShelfDisk.newExportFolder(for: item.id))
        if let made {
            ready[item.id] = made
            ShelfDisk.pack(Annotator.exact(made))
        }
        faces.removeObject(forKey: item.id as NSUUID)
        return made
    }

    /// The finished picture, small. Made with the picture, or now when a drag came first.
    func face(of id: UUID) -> CGImage? {
        if let face = faces.object(forKey: id as NSUUID) { return face }
        guard let file = ready[id], remaking[id] == nil, let face = Self.small(file) else { return nil }
        faces.setObject(face, forKey: id as NSUUID, cost: face.bytesPerRow * face.height)
        return face
    }

    /// As many pixels as a picture held in the hand shows.
    private nonisolated static func small(_ file: URL) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(file as CFURL, nil) else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceThumbnailMaxPixelSize: 480,
        ] as CFDictionary)
    }

    /// A file with nothing added goes out as it is. One of Snapario's own that was named after
    /// it was written goes out under that name, as a clone in a fresh folder: it takes no room,
    /// and the original stays where an earlier paste may point.
    func plain(_ item: ShelfItem) -> URL? {
        guard let original = item.handout(finished: nil) else { return nil }
        let name = item.outgoingName
        guard item.ownsFile, name != original.deletingPathExtension().lastPathComponent else { return original }
        if let clone = clones[item.id], clone.deletingPathExtension().lastPathComponent == name { return clone }
        let folder = ShelfDisk.newExportFolder(for: item.id)
        let clone = folder.appendingPathComponent(name).appendingPathExtension(original.pathExtension)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try FileManager.default.copyItem(at: original, to: clone)
        } catch {
            return original
        }
        clones.updateValue(clone, forKey: item.id).map(Self.discard)
        return clone
    }

    /// Makes the item's picture anew. `done` gets it, or nil when none was made, unless a
    /// newer remake or `forget` overtook this one.
    func remake(_ item: ShelfItem, done: @escaping (URL?, UUID?) -> Void) {
        let id = item.id
        let folder = ShelfDisk.newExportFolder(for: id)
        let run = UUID()
        remaking[id] = run
        let previous = lastExport
        lastExport = Task {
            await previous?.value
            guard remaking[id] == run else { return }
            let options = await Self.presentation(for: item, remember: true)
            guard remaking[id] == run else { return }
            let (made, face) = await Task.detached(priority: .userInitiated) {
                let made = Annotator.export(item, options, into: folder)
                return (made, made.flatMap(Self.small))
            }.value
            guard remaking[id] == run else {
                try? FileManager.default.removeItem(at: folder)
                return
            }
            remaking[id] = nil
            let old = ready[id]
            ready[id] = made
            if let face { faces.setObject(face, forKey: id as NSUUID, cost: face.bytesPerRow * face.height) }
            else { faces.removeObject(forKey: id as NSUUID) }
            if let old, old != made { Self.discard(old) }
            done(made, options.desktopID)
            if let made { ShelfDisk.pack(Annotator.exact(made)) }
        }
    }

    /// Call when the item leaves the shelf.
    func forget(_ id: UUID) {
        remaking[id] = nil
        faces.removeObject(forKey: id as NSUUID)
        ready.removeValue(forKey: id).map(Self.discard)
        clones.removeValue(forKey: id).map(Self.discard)
    }

    /// Throws away every picture made, as they are all out of date, and returns the items
    /// whose pictures were still being made, which are to be made again.
    func forgetAll() -> [UUID] {
        ready.values.forEach(Self.discard)
        ready = [:]
        faces.removeAllObjects()
        return Array(remaking.keys)
    }

    /// Removes a picture that has been replaced, but not at once: it may have been pasted or
    /// dropped a moment ago, and the app that took it may only read the file now. A fresh
    /// capture is remade within its first second or two, as its page address arrives, so a
    /// quick paste would otherwise point at a file that is already gone.
    private static func discard(_ file: URL) {
        Task {
            try? await Task.sleep(for: .seconds(grace))
            try? FileManager.default.removeItem(at: file.deletingLastPathComponent())
        }
    }
}
