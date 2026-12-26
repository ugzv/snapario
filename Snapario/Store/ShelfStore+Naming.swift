import Foundation
import SnaparioCore

/// A name for each capture once it is on the shelf, made on this Mac.
///
/// A capture is first called after its page or window (see `Naming`). The on-device model is
/// asked only when that says little, such as the app's own name. The name goes out with the
/// file through `fileName`; the file on disk keeps its own, since a paste may point at it.
extension ShelfStore {
    /// Asks the on-device model what a picture shows when its title says little. A fresh
    /// capture waits until its page has been read, since that may name it well. Does nothing
    /// while the model is not ready, so `nameUnnamed` tries again later.
    func name(_ item: ShelfItem) {
        guard UserDefaults.standard.on(Setting.nameImages), Namer.isReady, item.kind == .image, item.source.isCapture,
              item.titleSaysLittle, !unread.contains(item.id), !naming.contains(item.id), !namingFailed.contains(item.id)
        else { return }
        naming.insert(item.id)
        let previous = lastNaming
        lastNaming = Task {
            await previous?.value
            defer { naming.remove(item.id) }
            guard let current = self.item(item.id), current.titleSaysLittle else { return }
            guard let title = await Namer.name(current) else {
                if Namer.isReady { namingFailed.insert(item.id) }
                return
            }
            guard UserDefaults.standard.on(Setting.nameImages), self.item(item.id)?.titleSaysLittle == true else { return }
            record(item.id) { $0.title = title }
            // The strip shows the title, so a picture already made is made again.
            redrawStrip(item.id)
        }
    }

    func nameUnnamed() {
        guard UserDefaults.standard.on(Setting.nameImages), Namer.isReady else { return }
        for item in items.reversed() { name(item) }
    }

    /// The name the item goes out under when its title is better than its file's: the title
    /// made safe for a file, with its time when another item goes out under it already.
    func fileName(for item: ShelfItem) -> String? {
        guard !item.titleSaysLittle, let wanted = item.title.flatMap(Naming.fileName) else { return nil }
        if let kept = item.fileName, Naming.isMade(kept, from: wanted) { return kept }
        let own = item.url.deletingPathExtension().lastPathComponent
        if Naming.isMade(own, from: wanted) { return nil }
        let taken = Set(items.lazy.filter { $0.id != item.id }.map { $0.fileStem.lowercased() })
        return Naming.unused(wanted, at: item.createdAt) { taken.contains($0.lowercased()) }
    }
}
