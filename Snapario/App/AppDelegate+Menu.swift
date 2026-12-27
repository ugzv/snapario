import AppKit
import SnaparioCore

/// The menu of the menu bar icon and of the shelf's own button.
extension AppDelegate {
    /// The menu, in groups that say what each thing makes or acts on. It is built anew for
    /// each opening, so it shows what can be done now.
    func menu() -> NSMenu {
        let menu = NSMenu()
        // Items with nothing to act on are greyed by hand.
        menu.autoenablesItems = false
        let sets = store.sets

        let used = store.items.filter { $0.usedAt != nil && $0.pinned != true }
        let video = videoItems()

        menu.items = [
            .sectionHeader(title: "Screenshot"),
            actionItem("Area or Window", symbol: "rectangle.dashed", shortcut: .chosen(.capture)) { [weak self] in self?.capture?.begin() },
            actionItem("Whole Screen", symbol: "inset.filled.rectangle", shortcut: .chosen(.captureScreen)) { [weak self] in self?.capture?.captureScreen() },
            actionItem("Long Page", symbol: "arrow.down.document", shortcut: .chosen(.captureLong)) { [weak self] in self?.capture?.beginLong() },
            actionItem("Take and Mark", symbol: "pencil.and.outline", shortcut: .chosen(.captureToMark)) { [weak self] in self?.capture?.begin(marking: true) },
            actionItem("Same Area Again", symbol: "arrow.clockwise", shortcut: .chosen(.captureAgain), enabled: capture?.canRepeat == true) { [weak self] in self?.capture?.repeatLast() },
            .sectionHeader(title: "Video"),
        ] + video + [
            .sectionHeader(title: "Shelf"),
            actionItem(panel?.isShown == true ? "Hide Shelf" : "Show Shelf", symbol: "tray.full", shortcut: .chosen(.toggleShelf)) { [weak self] in self?.toggleShelf() },
            actionItem("Edit Latest", symbol: "square.and.pencil", shortcut: .chosen(.addNotes), enabled: store.items.contains { $0.kind == .image }) { [weak self] in self?.annotateLatest() },
            actionItem("Copy Latest", symbol: "doc.on.doc", shortcut: .chosen(.copyLatest), enabled: !sets.isEmpty) { [weak self] in self?.copyLatestSet() },
            actionItem("Clear Used", symbol: "checkmark.circle", enabled: !used.isEmpty) { [weak self] in self?.clear { $0.clearUsed() } },
            actionItem("Clear Shelf", symbol: "trash", subtitle: store.items.contains { $0.pinned == true } ? "Pinned ones too" : nil, enabled: !store.items.isEmpty) { [weak self] in self?.clear { $0.clearAll() } },
            .separator(),
            actionItem("Settings…", symbol: "gearshape", shortcut: .settings) { [weak self] in self?.showSettings() },
            actionItem("What’s New", symbol: "sparkles") { Updater.openNotes() },
        ] + (Updater.isOn ? [updateItem()] : []) + [
            actionItem("Quit Snapario", symbol: "power", shortcut: .quit) { NSApp.terminate(nil) },
        ]
        return menu
    }

    /// The shelf comes up to say what went, and to undo it.
    private func clear(_ those: (ShelfStore) -> Void) {
        those(store)
        guard panel?.isShown != true else { return }
        toggleShelf()
        timeout?.hide(after: ShelfTimeout.afterClearing)
    }

    /// Sparkle ignores a check while it looks by itself or has a version waiting, so the item
    /// says which it is.
    private func updateItem() -> NSMenuItem {
        if let version = Updater.state.ready {
            return actionItem("Restart to Update", symbol: "arrow.down.circle.fill", tint: NSColor(Brand.orange), subtitle: "Version \(version) is ready") { Updater.restart() }
        }
        guard Updater.state.canCheck else { return actionItem("Checking for Updates…", symbol: "arrow.down.circle", enabled: false) {} }
        return actionItem("Check for Updates…", symbol: "arrow.down.circle") { Updater.check() }
    }

    /// What can be done about video right now: pick a place, start, or stop.
    private func videoItems() -> [NSMenuItem] {
        let toggle: () -> Void = { [weak self] in self?.capture?.toggleRecording() }
        let discard: () -> Void = { [weak self] in self?.capture?.session?.cancel() }
        switch capture?.session?.phase {
        case nil:
            return [
                actionItem("Area or Window", symbol: "rectangle.dashed.badge.record", shortcut: .chosen(.record), tint: .systemRed, handler: toggle),
                actionItem("Whole Screen", symbol: "inset.filled.rectangle.badge.record", shortcut: .chosen(.recordScreen), tint: .systemRed) { [weak self] in self?.capture?.toggleRecording(wholeScreen: true) },
            ]
        case .ready:
            return [
                actionItem("Start Recording", symbol: "record.circle", shortcut: .chosen(.record), tint: .systemRed, handler: toggle),
                actionItem("Cancel", symbol: "xmark", handler: discard),
            ]
        case .recording:
            return [
                actionItem("Stop & Save", symbol: "stop.fill", shortcut: .chosen(.record), tint: .systemRed, handler: toggle),
                actionItem("Discard Recording", symbol: "trash", handler: discard),
            ]
        case .saving:
            return [actionItem("Saving…", symbol: "ellipsis", enabled: false) {}]
        }
    }
}
