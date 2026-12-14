import AVKit
import AppKit
import SnaparioCore
import SwiftUI

/// The large look at one item, opened with Space while it is pointed at or from its menu.
final class ShelfPreview {
    private unowned let shelf: ShelfPanel
    private var panel: NSPanel?
    /// Space, taken only while the pointer is over a picture. The shelf must leave keyboard focus
    /// with the destination app during an ordinary drag.
    private var key: HotKey?
    private var timeout: Task<Void, Never>?
    private var pointed: UUID?

    init(shelf: ShelfPanel) { self.shelf = shelf }

    var isOpen: Bool { panel?.isVisible == true }

    func point(at item: ShelfItem?) {
        let id = item?.isReadyPicture == true ? item?.id : nil
        guard pointed != id else { return }
        stopPointing()
        guard let id, shelf.isShown, NSApp.keyWindow == nil, !isOpen else { return }
        pointed = id
        // A parked pointer must not keep taking spaces from another app.
        timeout = Task { [weak self] in
            try? await Task.sleep(for: .seconds(3))
            if !Task.isCancelled { self?.stopPointing() }
        }
        key = HotKey(.preview) { [weak self] in
            guard let self else { return }
            stopPointing()
            guard shelf.isShown, let row = shelf.hoveredRow, row.window === shelf, let store = row.store,
                  let item = store.item(id), row.pointedItemID == id else { return }
            show(item, store: store)
        }
    }

    func stopPointing() {
        timeout?.cancel()
        timeout = nil
        key?.cancel()
        key = nil
        pointed = nil
    }

    func show(_ item: ShelfItem, store: ShelfStore) {
        stopPointing()
        guard item.kind != .file, item.awaitingCheck != true else { return }
        close()
        let visible = (shelf.screen ?? ShelfPanel.pointerScreen).visibleFrame
        var size = CGSize(width: min(visible.width * 0.84, 1200), height: min(visible.height * 0.86, 900))
        if item.kind == .video, let pixels = item.trueSize(scale: 1) {
            size = AVMakeRect(aspectRatio: pixels, insideRect: CGRect(origin: .zero, size: size)).size
            size.width = max(size.width, 320)
            size.height = max(size.height, 180)
        }
        let panel = PreviewPanel(contentRect: CGRect(origin: .zero, size: size),
                                 styleMask: [.titled, .closable, .resizable, .nonactivatingPanel], backing: .buffered, defer: true)
        panel.title = item.outgoingTitle
        panel.level = .floating
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        if item.kind == .video {
            let view = AVPlayerView()
            view.player = AVPlayer(url: item.url)
            panel.contentView = view
            view.player?.play()
        } else {
            panel.minSize = CGSize(width: 550, height: 330)
            panel.contentView = NSHostingView(rootView: MarkerEditor(item: item, store: store, window: panel, preview: true))
        }
        panel.setContentSize(size)
        panel.setFrameOrigin(NSPoint(x: visible.midX - size.width / 2, y: visible.midY - size.height / 2))
        self.panel = panel
        panel.makeKeyAndOrderFront(nil)
    }

    func close() {
        panel?.close()
        panel = nil
    }
}

private final class PreviewPanel: NSPanel {
    override func close() {
        if let view = contentView as? AVPlayerView {
            view.player?.pause()
            view.player = nil
        }
        super.close()
    }

    override func cancelOperation(_ sender: Any?) { close() }
}
