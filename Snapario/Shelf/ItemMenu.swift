import AppKit
import SnaparioCore

/// The right-click menu of one item or a whole set: the way to do things without dragging.
enum ItemMenu {
    /// What can be done with these items: one picture, or a whole set.
    static func of(_ items: [ShelfItem], store: ShelfStore) -> NSMenu {
        let menu = NSMenu()
        menu.addItem(actionItem(items.count > 1 ? "Copy \(items.count) Items" : "Copy", symbol: "doc.on.doc") {
            store.copy(items)
        })
        if !items.isEmpty, items.allSatisfy({ $0.kind == .image && $0.awaitingCheck != true }) {
            menu.addItem(actionItem("Next Background", symbol: "sparkles") { store.nextBackground(items.map(\.id)) })
            menu.addItem(actionItem("Choose Background…", symbol: "photo.artframe") { SetLooks.open(items, store: store) })
        }
        if PictureBoard.available(items) {
            if items.count == 2 {
                menu.addItem(actionItem("Compare Pictures…", symbol: "rectangle.split.2x1") {
                    PictureBoardView.open(items, store: store, compare: true)
                })
            }
            menu.addItem(actionItem("Combine Pictures…", symbol: "square.grid.2x2") {
                PictureBoardView.open(items, store: store, compare: false)
            })
        }
        menu.addItem(actionItem("Copy Details", symbol: "text.quote") {
            store.copyDetails(of: items.map { store.item($0.id) ?? $0 })
        })
        let set = items.first.flatMap { first in store.sets.first { $0.items.contains { $0.id == first.id } } }
        if let set {
            menu.addItem(actionItem(set.isPinned ? "Unpin Set" : "Pin Set", symbol: set.isPinned ? "pin.slash" : "pin") {
                store.pin(set)
            })
        }
        if let group = set, items.allSatisfy({ $0.source.isCapture }) {
            if group.items.first?.setID != nil {
                menu.addItem(actionItem("Group Automatically", symbol: "rectangle.split.2x1") {
                    store.group(group.items, together: false)
                })
            }
            if let earlier = store.sets.last(where: { Grouper.suggestsMerge($0.items, with: group.items) }) {
                let name = earlier.items.last?.sourceHost ?? earlier.items.last?.sourceApp ?? "earlier set"
                menu.addItem(actionItem("Merge with \(name) (\(earlier.items.count))", symbol: "square.stack.3d.up") {
                    store.group(earlier.items + group.items, together: true)
                })
            }
        }
        if let project = projectChoice(for: items.compactMap { store.item($0.id) }, store: store) { menu.addItem(project) }
        if items.count == 1, let item = store.item(items[0].id) {
            menu.addItem(.separator())
            if item.kind == .image {
                if item.awaitingCheck != true {
                    menu.addItem(actionItem("Quick Preview", symbol: "eye", shortcut: .preview) { store.onPreview?(item) })
                    menu.addItem(actionItem("Copy for Agent", symbol: "terminal") { store.copyForAgent(item.id) })
                }
                menu.addItem(actionItem("Edit Picture…", symbol: "square.and.pencil") {
                    MarkerEditor.open(item, store: store)
                })
                for people in [false, true] {
                    let privacy = PrivacyToggle(people: people, hiding: (people ? item.peopleStep : item.privacyStep) == .show)
                    menu.addItem(actionItem(privacy.title, symbol: privacy.symbol) {
                        store.togglePrivateDetails(in: item.id, people: people)
                    })
                }
            }
            if item.kind == .video {
                menu.addItem(actionItem("Copy Key Frames", symbol: "photo.stack") {
                    store.copyKeyFrames(of: item.id)
                })
            }
            if item.capturedArea != nil {
                menu.addItem(actionItem("Capture Again", symbol: "arrow.clockwise") {
                    store.onCaptureAgain?(item)
                })
            }
            if item.source == .snapario, item.kind == .image, let origin = HideRule.source(of: item) {
                menu.addItem(hideAlways(on: origin.source, named: origin.name, from: item, store: store))
            }
            menu.addItem(actionItem(item.kind == .image ? "Open Original" : "Open", symbol: "arrow.up.forward.app", subtitle: item.keepsWordsIn ? "Opens without privacy covers" : nil) {
                NSWorkspace.shared.open(item.url)
            })
        }
        menu.addItem(actionItem("Show in Finder", symbol: "folder", subtitle: items.contains(where: \.keepsWordsIn) ? "Shows original files without privacy covers" : nil) {
            NSWorkspace.shared.activateFileViewerSelecting(items.map(\.url))
        })
        menu.addItem(.separator())
        menu.addItem(actionItem("Remove from Shelf", symbol: "xmark", subtitle: items.removalSummary) {
            store.remove(items.map(\.id))
        })
        return menu
    }

    /// Which project these are from, and the way to say otherwise.
    private static func projectChoice(for items: [ShelfItem], store: ShelfStore) -> NSMenuItem? {
        guard !items.isEmpty else { return nil }
        let all = store.projects.map(\.name).sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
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
        let name = store.projects.map(\.name).first { $0.caseInsensitiveCompare(typed) == .orderedSame } ?? typed
        store.move(ids, to: name)
        if let site, alert.suppressionButton?.state == .on { store.alwaysPlace(site: site, in: name) }
    }

    /// The choice to hide, in every capture from where this one came, as it is taken.
    private static func hideAlways(on source: HideRule.Source, named name: String, from item: ShelfItem, store: ShelfStore) -> NSMenuItem {
        let on = store.hideRules.first { $0.source == source }?.levels ?? []
        let parent = NSMenuItem(title: "Always Hide on \(name)", action: nil, keyEquivalent: "")
        parent.show(symbol: "eye.slash.circle")
        parent.submenu = NSMenu()
        for (title, level) in [("Private Details", HideRule.Levels.details), ("Other People’s Names", .people)] {
            parent.submenu?.addItem(actionItem(title, isOn: on.contains(level)) {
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

    /// With `people`, the second level: other people's names.
    init(people: Bool = false, hiding: Bool) {
        title = "\(hiding ? "Show" : "Hide") \(people ? "Other People’s Names" : "Private Details")"
        symbol = people ? (hiding ? "person" : "person.slash") : (hiding ? "eye" : "eye.slash")
    }
}

extension [ShelfItem] {
    /// Only files Snapario owns go to the Trash.
    var removalSummary: String? {
        let count = self.count(where: \.ownsFile)
        guard count > 0 else { return nil }
        return count == 1 ? "Moves 1 file to the Trash" : "Moves \(count) files to the Trash"
    }
}
