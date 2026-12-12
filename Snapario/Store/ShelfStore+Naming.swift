import Foundation
import SnaparioCore

/// A name for each picture once it is on the shelf, made on this Mac.
extension ShelfStore {
    /// Asks the on-device model what an image shows. Does nothing while the model is not ready,
    /// so `nameUnnamed` tries again later.
    func name(_ item: ShelfItem) {
        guard UserDefaults.standard.on(Setting.nameImages), item.kind == .image, item.title == nil, !naming.contains(item.id) else { return }
        naming.insert(item.id)
        Task {
            let title = await Namer.name(for: item.url, app: item.sourceApp)
            naming.remove(item.id)
            guard UserDefaults.standard.on(Setting.nameImages), let title, let current = self.item(item.id), current.title == nil else { return }
            let renamed = rename(current, to: title)
            update(item.id) {
                $0.title = title
                $0.url = renamed ?? $0.url
            }
        }
    }

    func nameUnnamed() {
        guard UserDefaults.standard.on(Setting.nameImages), Namer.isReady else { return }
        for item in items { name(item) }
    }

    /// Gives a clipboard capture a file name that says what it is, since the name shows
    /// wherever the file is dropped, and returns where the file is now. Files in the user's
    /// own folders are never renamed.
    private func rename(_ item: ShelfItem, to title: String) -> URL? {
        // A Snapario capture is left alone: its path is on the clipboard.
        guard item.ownsFile, item.source != .snapario, item.usedAt == nil, dragging.isEmpty else { return nil }
        let target = ShelfDisk.unused(in: item.url.deletingLastPathComponent(), name: title, ext: item.url.pathExtension)
        return (try? FileManager.default.moveItem(at: item.url, to: target)) != nil ? target : nil
    }
}
