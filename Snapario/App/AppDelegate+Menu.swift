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

        let video = videoItems()

        menu.items = [
            .sectionHeader(title: "Screenshot"),
            actionItem("Area or Window", symbol: "rectangle.dashed", shortcut: .capture, subtitle: "Hold Space to pick a window") { [weak self] in self?.capture?.begin() },
            actionItem("Whole Screen", symbol: "inset.filled.rectangle", shortcut: .captureScreen) { [weak self] in self?.capture?.captureScreen() },
            actionItem("Same Place Again", symbol: "arrow.clockwise", shortcut: .captureAgain, enabled: capture?.canRepeat == true) { [weak self] in self?.capture?.repeatLast() },
            .sectionHeader(title: "Video"),
        ] + video + [
            .sectionHeader(title: "Latest"),
            actionItem("Add Notes", symbol: "square.and.pencil", shortcut: .addNotes, enabled: store.items.contains { $0.kind == .image }) { [weak self] in self?.annotateLatest() },
            actionItem("Copy Newest Set", symbol: "doc.on.doc", shortcut: .copyLatest, enabled: sets.contains { !$0.isUsed }) { [weak self] in self?.copyLatestSet() },
            .sectionHeader(title: "Shelf"),
            actionItem(panel?.isShown == true ? "Hide Shelf" : "Show Shelf", symbol: "tray.full", shortcut: .toggleShelf) { [weak self] in self?.toggleShelf() },
            actionItem("Clear Used Items", symbol: "checkmark.circle", enabled: store.items.contains { $0.usedAt != nil }) { [store] in store.clearUsed() },
            actionItem("Clear Everything", symbol: "trash", enabled: !store.items.isEmpty) { [store] in store.clearAll() },
            .separator(),
            actionItem("Settings…", symbol: "gearshape", shortcut: .settings) { [weak self] in self?.showSettings() },
            actionItem("Quit Snapario", symbol: "power", shortcut: .quit) { NSApp.terminate(nil) },
        ]
        return menu
    }

    /// What can be done about video right now: pick a place, start, or stop.
    private func videoItems() -> [NSMenuItem] {
        let toggle: () -> Void = { [weak self] in self?.capture?.toggleRecording() }
        let discard: () -> Void = { [weak self] in self?.capture?.session?.cancel() }
        switch capture?.session?.phase {
        case nil:
            return [
                actionItem("Area or Window", symbol: "rectangle.dashed.badge.record", shortcut: .record, tint: .systemRed, subtitle: "Hold Space to pick a window", handler: toggle),
                actionItem("Whole Screen", symbol: "inset.filled.rectangle.badge.record", shortcut: .recordScreen, tint: .systemRed) { [weak self] in self?.capture?.toggleRecording(wholeScreen: true) },
            ]
        case .ready:
            return [
                actionItem("Start Recording", symbol: "record.circle", shortcut: .record, tint: .systemRed, handler: toggle),
                actionItem("Cancel", symbol: "xmark", handler: discard),
            ]
        case .recording:
            return [
                actionItem("Stop and Save", symbol: "stop.fill", shortcut: .record, tint: .systemRed, handler: toggle),
                actionItem("Discard Recording", symbol: "trash", handler: discard),
            ]
        case .saving:
            return [actionItem("Saving…", symbol: "ellipsis", enabled: false) {}]
        }
    }
}
