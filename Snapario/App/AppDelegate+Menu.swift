import AppKit
import ServiceManagement
import SnaparioCore

/// The menu of the menu bar icon and of the shelf's own button.
extension AppDelegate {
    /// The menu, in groups that say what each thing makes or acts on. It is built anew for
    /// each opening, so it shows what can be done now and how the switches stand.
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
            settingsItem(),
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

    func settingsItem() -> NSMenuItem {
        let settings = NSMenuItem(title: "Settings", action: nil, keyEquivalent: "")
        settings.show(symbol: "gearshape")
        let menu = NSMenu()
        menu.autoenablesItems = false
        let rules = store.hideRules.sorted { $0.name < $1.name }.map { rule in
            let levels = [rule.levels.contains(.details) ? "private details" : nil, rule.levels.contains(.people) ? "names" : nil]
            return actionItem(rule.name, symbol: "eye.slash", isOn: true, subtitle: "Hides " + levels.compactMap { $0 }.joined(separator: " and ")) { [store] in
                store.setRule(rule.levels, on: false, for: rule.source, named: rule.name)
            }
        }
        menu.items = [
            .sectionHeader(title: "Captures"),
            switchItem("Suggest Related Captures", Setting.suggestTasks, symbol: "square.stack", subtitle: "Match tasks across apps on this Mac") { [store] in store.dismissTask() },
            switchItem("Learn Smart Selection", Setting.learnPicks, symbol: "scope", subtitle: "Use repeated corrections on this Mac"),
            actionItem("Forget Selection Corrections", symbol: "arrow.counterclockwise") { SelectionLearning.reset() },
            switchItem("Wallpaper Behind Windows", Setting.frameWindowCaptures, symbol: "photo.on.rectangle"),
            // These two change pictures on their way out, so flipping one remakes them.
            switchItem("Info Strip Under Captures", Setting.contextStrip, symbol: "text.below.photo", subtitle: "Title, page and project, for whoever you paste to") { [store] in store.refreshAllExports() },
            switchItem("Shrink Large Pictures for Agents", Setting.shrinkCaptures, symbol: "arrow.down.right.and.arrow.up.left") { [store] in store.refreshAllExports() },
        ] + (rules.isEmpty ? [] : [.sectionHeader(title: "Hidden Automatically")] + rules) + [
            .sectionHeader(title: "App"),
            actionItem("Open at Login", symbol: "arrow.up.forward.app", isOn: SMAppService.mainApp.status == .enabled) {
                // A failure leaves the switch as it was, which the next opening shows.
                if SMAppService.mainApp.status == .enabled { try? SMAppService.mainApp.unregister() } else { try? SMAppService.mainApp.register() }
            },
            actionItem("Reset Shelf Position", symbol: "arrow.uturn.backward") { ShelfPanel.forgetSpot() },
        ]
        settings.submenu = menu
        return settings
    }

    /// A switch for one saved setting.
    private func switchItem(_ title: String, _ setting: String, symbol: String, subtitle: String? = nil, changed: @escaping () -> Void = {}) -> NSMenuItem {
        let isOn = UserDefaults.standard.on(setting)
        return actionItem(title, symbol: symbol, isOn: isOn, subtitle: subtitle) {
            UserDefaults.standard.set(!isOn, forKey: setting)
            changed()
        }
    }
}
