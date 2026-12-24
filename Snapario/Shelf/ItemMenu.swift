import AppKit
import SnaparioCore

/// The right-click menu of one item or a whole set: the way to do things without dragging.
enum ItemMenu {
    /// What can be done with these items: one picture, or a whole set.
    static func of(_ items: [ShelfItem], store: ShelfStore) -> NSMenu {
        let menu = NSMenu()
        let one = items.count == 1 ? store.item(items[0].id) : nil
        menu.addItem(actionItem(items.count > 1 ? "Copy All \(items.count)" : "Copy", symbol: "doc.on.doc") {
            store.copy(items)
        })
        // First what is done to a picture before it is sent, as on the picture itself.
        if let one, one.kind == .image {
            menu.addItem(actionItem("Edit", symbol: "square.and.pencil") { MarkerEditor.open(one, store: store) })
            for level in PrivacyLevel.each {
                let privacy = PrivacyToggle(level, hiding: one.privacyStep(level) == .show)
                menu.addItem(actionItem(privacy.title, symbol: privacy.symbol) { store.togglePrivateDetails(in: one.id, level) })
            }
            if one.source == .snapario, let origin = HideRule.source(of: one) {
                menu.addItem(hideAlways(on: origin.source, named: origin.name, from: one, store: store))
            }
        }
        if !items.isEmpty, items.allSatisfy(\.isReadyPicture) {
            menu.addItem(actionItem("Next Background", symbol: "paintpalette") { store.nextBackground(items.map(\.id)) })
            menu.addItem(actionItem("Choose Background…", symbol: "photo.artframe") { SetLooks.open(items, store: store) })
        }
        if PictureBoard.available(items) {
            if items.count == 2 {
                menu.addItem(actionItem("Compare…", symbol: "rectangle.split.2x1") {
                    PictureBoardView.open(items, store: store, compare: true)
                })
            }
            menu.addItem(actionItem("Combine…", symbol: "square.grid.2x2") {
                PictureBoardView.open(items, store: store, compare: false)
            })
        }
        if let one, one.kind == .video {
            menu.addItem(actionItem("Copy as Pictures", symbol: "photo.stack") { store.copyKeyFrames(of: one.id) })
        }
        if let one, one.capturedArea != nil {
            menu.addItem(actionItem("Take Again", symbol: "arrow.clockwise") { store.onCaptureAgain?(one) })
        }

        if let one, store.items.count > 1, !store.selected.contains(one.id) {
            menu.addItem(actionItem("Select", symbol: "checkmark.circle") { store.toggleSelection(one.id) })
        }

        // Then where it belongs on the shelf.
        menu.addItem(.separator())
        let set = items.first.flatMap { first in store.sets.first { $0.items.contains { $0.id == first.id } } }
        if let set {
            menu.addItem(actionItem(set.isPinned ? "Unpin" : "Pin", symbol: set.isPinned ? "pin.slash" : "pin") {
                store.pin(set)
            })
        }
        if let group = set, items.allSatisfy({ $0.source.isCapture }) {
            if group.items.first?.setID != nil {
                menu.addItem(actionItem("Ungroup", symbol: "rectangle.split.2x1") {
                    store.group(group.items, together: false)
                })
            }
            if let earlier = store.sets.last(where: { Grouper.suggestsMerge($0.items, with: group.items) }) {
                let name = earlier.items.last?.sourceHost ?? earlier.items.last?.sourceApp ?? "the ones before"
                menu.addItem(actionItem("Group with \(name) (\(earlier.items.count))", symbol: "square.stack.3d.up") {
                    store.group(earlier.items + group.items, together: true)
                })
            }
        }
        if let project = projectChoice(for: items.compactMap { store.item($0.id) }, store: store) { menu.addItem(project) }

        // Last what few ask for.
        menu.addItem(.separator())
        if let one {
            if one.isReadyPicture {
                menu.addItem(actionItem("Look Closer", symbol: "eye", shortcut: .preview) { store.onPreview?(one) })
            }
            menu.addItem(actionItem(one.kind == .image ? "Open Original" : "Open", symbol: "arrow.up.forward.app", subtitle: one.keepsWordsIn ? "Shows what you’ve hidden" : nil) {
                NSWorkspace.shared.open(one.url)
            })
        }
        menu.addItem(actionItem("Show in Finder", symbol: "folder", subtitle: items.contains(where: \.keepsWordsIn) ? "Shows what you’ve hidden" : nil) {
            NSWorkspace.shared.activateFileViewerSelecting(items.map(\.url))
        })
        menu.addItem(actionItem("Copy Notes and Source", symbol: "text.quote") {
            store.copyDetails(of: items.map { store.item($0.id) ?? $0 })
        })
        if let one, one.isReadyPicture {
            menu.addItem(actionItem("Copy for Coding Agent", symbol: "terminal") { store.copyForAgent(one.id) })
        }
        menu.addItem(.separator())
        menu.addItem(actionItem("Remove from Shelf", symbol: "xmark") {
            store.clear(items.map(\.id))
        })
        return menu
    }

    /// Which project these are from, and the way to say otherwise.
    private static func projectChoice(for items: [ShelfItem], store: ShelfStore) -> NSMenuItem? {
        guard !items.isEmpty else { return nil }
        let all = store.projectNames.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        let ids = items.map(\.id)
        // The project every one of them is in, or nil when they differ or are in none.
        let common = Set(items.map(\.project)).count == 1 ? items[0].project : nil
        let none = items.allSatisfy { $0.project == nil }

        func choice(_ name: String) -> NSMenuItem {
            actionItem(name, isOn: name == common) { store.move(ids, to: name) }
        }
        func submenu(_ title: String, _ entries: [NSMenuItem]) -> NSMenuItem {
            let parent = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            parent.submenu = NSMenu()
            parent.submenu?.items = entries
            return parent
        }

        // Those already on the shelf are the likely ones, so they come first.
        let near = store.items.projectCounts.map(\.name)
        let others = all.filter { !near.contains($0) }.map(choice)
        var entries = near.isEmpty ? others : near.map(choice) + (others.isEmpty ? [] : [submenu("Other", others)])
        let sites = Set(items.map { $0.sourceHost?.lowercased() })
        let site = sites.count == 1 ? (sites.first ?? nil).flatMap { Project.isLocal($0) ? nil : $0 } : nil
        entries += [
            .separator(),
            actionItem("New Project…") { newProject(for: ids, site: site, store: store) },
            actionItem("No Project", isOn: none) { store.move(ids, to: nil) },
        ]
        if let common, let site {
            let given = store.sites[site] == common
            entries += [.separator(), actionItem("Always for \(site)", isOn: given) {
                store.alwaysPlace(site: site, in: given ? nil : common)
            }]
        }

        let parent = submenu("Project", entries)
        parent.show(symbol: "folder")
        parent.subtitle = common
        return parent
    }

    /// Asks for a name and puts the items under it, with no folder needed. One that is already
    /// a project's is that project.
    private static func newProject(for ids: [UUID], site: String?, store: ShelfStore) {
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 230, height: 24))
        field.placeholderString = "Name"
        let alert = NSAlert()
        alert.messageText = "New Project"
        alert.accessoryView = field
        alert.addButton(withTitle: "Create")
        alert.addButton(withTitle: "Cancel")
        if let site {
            alert.showsSuppressionButton = true
            alert.suppressionButton?.title = "Always for \(site)"
        }
        alert.window.initialFirstResponder = field
        let answer = Windows.shared.ask(alert)
        let typed = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard answer == .alertFirstButtonReturn, !typed.isEmpty else { return }
        let name = store.projectNames.first { $0.caseInsensitiveCompare(typed) == .orderedSame } ?? typed
        store.move(ids, to: name)
        if let site, alert.suppressionButton?.state == .on { store.alwaysPlace(site: site, in: name) }
    }

    /// The choice to hide, in every capture from where this one came, as it is taken.
    private static func hideAlways(on source: HideRule.Source, named name: String, from item: ShelfItem, store: ShelfStore) -> NSMenuItem {
        let on = store.hideRules.first { $0.source == source }?.levels ?? []
        let parent = NSMenuItem(title: "Always Hide on \(name)", action: nil, keyEquivalent: "")
        parent.show(symbol: "eye.slash.circle")
        parent.submenu = NSMenu()
        for level in PrivacyLevel.each {
            parent.submenu?.addItem(actionItem(level.title, isOn: on.contains(level)) {
                store.setRule(level, on: !on.contains(level), for: source, named: name, applyingTo: item.id)
            })
        }
        return parent
    }
}

/// The button for one level of hiding, wherever it shows. One button works both ways: it
/// always offers the opposite of what the picture shows.
struct PrivacyToggle {
    let title: String
    let symbol: String

    init(_ level: PrivacyLevel = .details, hiding: Bool) {
        title = "\(hiding ? "Show" : "Hide") \(level.title)"
        symbol = level == .people ? (hiding ? "person" : "person.slash") : (hiding ? "eye" : "eye.slash")
    }
}

extension PrivacyLevel {
    var title: String { self == .people ? "Other People’s Names" : "Private Details" }
}
