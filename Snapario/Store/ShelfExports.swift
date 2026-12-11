import Foundation
import SnaparioCore

/// The dressed-up pictures handed out in place of items' own files: hidden parts covered,
/// notes and the context strip drawn on. They are made in the background, ahead of a drag.
final class ShelfExports {
    /// Whether captures get a strip saying where they came from, and whether large ones are
    /// shrunk, as the switches in the menu say.
    static var options: Annotator.Options {
        Annotator.Options(context: UserDefaults.standard.on(Setting.contextStrip), shrink: UserDefaults.standard.on(Setting.shrinkCaptures))
    }

    /// How long a replaced picture stays on disk, in seconds.
    private static let grace = 120.0

    private var ready: [UUID: URL] = [:]
    /// The newest remake under way for each item. While one runs, the picture on file is out
    /// of date; a remake that is no longer the newest throws its picture away.
    private var remaking: [UUID: UUID] = [:]

    /// True when the item is due a finished picture and none is made or on the way.
    func lacks(_ item: ShelfItem) -> Bool {
        ready[item.id] == nil && remaking[item.id] == nil && Annotator.hasAdditions(item, Self.options)
    }

    func isRemaking(_ id: UUID) -> Bool { remaking[id] != nil }

    /// The file to hand out for this item, which is made now when it is missing or out of
    /// date: a short wait beats handing out a picture without the notes just written on it.
    func file(for item: ShelfItem) -> URL? {
        guard item.awaitingCheck != true else { return nil }
        if let done = ready[item.id], remaking[item.id] == nil { return done }
        let made = Annotator.hasAdditions(item, Self.options)
            ? Annotator.export(item, Self.options, into: ShelfDisk.newExportFolder(for: item.id))
            : nil
        if let made { ready[item.id] = made }
        return item.handout(finished: made)
    }

    /// Makes the item's picture anew. `done` gets it, or nil when none was made, unless a
    /// newer remake or `forget` overtook this one.
    func remake(_ item: ShelfItem, done: @escaping (URL?) -> Void) {
        let id = item.id
        let options = Self.options
        let folder = ShelfDisk.newExportFolder(for: id)
        let run = UUID()
        remaking[id] = run
        Task {
            let made = await Task.detached(priority: .userInitiated) {
                Annotator.export(item, options, into: folder)
            }.value
            guard remaking[id] == run else {
                try? FileManager.default.removeItem(at: folder)
                return
            }
            remaking[id] = nil
            let old = ready[id]
            ready[id] = made
            if let old, old != made { Self.discard(old) }
            done(made)
        }
    }

    /// Call when the item leaves the shelf.
    func forget(_ id: UUID) {
        remaking[id] = nil
        ready.removeValue(forKey: id).map(Self.discard)
    }

    /// Throws away every picture made, as they are all out of date, and returns the items
    /// whose pictures were still being made, which are to be made again.
    func forgetAll() -> [UUID] {
        ready.values.forEach(Self.discard)
        ready = [:]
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
