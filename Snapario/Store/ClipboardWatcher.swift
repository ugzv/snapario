import AppKit
import SnaparioCore

/// Watches the clipboard for copied images, such as screenshots sent straight to the clipboard,
/// and saves each one as a PNG so it can be dragged as a file.
final class ClipboardWatcher {
    private let store: ShelfStore
    private var lastChange = NSPasteboard.shelf.changeCount
    private var timer: Timer?

    /// Password managers mark secrets with these types. Never read such a clipboard.
    private static let privateTypes = [
        NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType"),
        NSPasteboard.PasteboardType("org.nspasteboard.TransientType"),
    ]

    init(store: ShelfStore) {
        self.store = store
        // The clipboard has no change notification, so comparing a counter is the cheapest watch.
        timer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.check() }
        }
        timer?.tolerance = 0.2
    }

    isolated deinit { timer?.invalidate() }

    private func check() {
        let pasteboard = NSPasteboard.shelf
        guard pasteboard.changeCount != lastChange else { return }
        lastChange = pasteboard.changeCount

        let types = pasteboard.types ?? []
        // Only a bare image counts. Copied files are already files, and an image that comes
        // with text is a copy from a document or spreadsheet, not a capture.
        guard !types.contains(.fileURL), !types.contains(.string),
              !Self.privateTypes.contains(where: types.contains),
              let data = pasteboard.data(forType: .png) ?? pasteboard.data(forType: .tiff),
              let bitmap = NSBitmapImageRep(data: data),
              let png = bitmap.representation(using: .png, properties: [:])
        else { return }

        let now = Date()
        let url = ShelfDisk.newCapture(named: nil, at: now)
        guard (try? png.write(to: url, options: .atomic)) != nil else { return }
        var item = ShelfItem(
            url: url, kind: .image, source: .clipboard, createdAt: now,
            pixelWidth: bitmap.pixelsWide, pixelHeight: bitmap.pixelsHigh, ownsFile: true)
        item.stampFrontApp()
        store.add(item)
    }
}
