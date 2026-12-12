import Foundation
import SnaparioCore

/// Finding and covering private details, by hand or by the rule for a site or app.
extension ShelfStore {
    /// Hides the private details in a picture, or shows them again when they are hidden.
    /// The boxes stay on file either way, so going back and forth is instant. With `people`
    /// it does the same for the other level: other people's names.
    func togglePrivateDetails(in id: UUID, people: Bool = false) {
        guard let item = item(id), item.kind == .image else { return }
        switch people ? item.peopleStep : item.privacyStep {
        case .show:
            update(id) {
                $0.hidden = $0.hidden?.all(off: true, people: people)
                // Asking to see it all again lets its words out too.
                $0.guarded = nil
                $0.stampMarkup()
            }
            show(toast: people ? "Showing names again." : "Showing everything again.")
        case .hide:
            update(id) {
                $0.hidden = $0.hidden?.all(off: false, people: people)
                $0.stampMarkup()
            }
            let count = (item.hidden ?? []).level(people: people).count
            let noun = people ? "name" : "private detail"
            show(toast: count == 1 ? "1 \(noun) hidden." : "\(count) \(noun)s hidden.")
        case .search:
            searchForPrivate(id, people: people, thenHide: true)
        case .nothing:
            show(toast: people ? "No other names found." : "Nothing private found.")
        }
    }

    /// Finds the private details in a picture and keeps their boxes, switched off. Done as
    /// each picture arrives, so hiding them later takes no time. Other people's names are
    /// looked for only when asked: that search goes over the whole picture for faces, which
    /// takes a few seconds.
    func searchForPrivate(_ id: UUID, people: Bool = false, thenHide: Bool = false) {
        guard let item = item(id), item.kind == .image,
              (people ? item.searchedForPeople : item.searchedForPrivate) != true
        else { return }
        if people { show(toast: "Looking for names…") }
        Task {
            let url = item.url
            let found = people
                ? await PrivateDetails.findPeople(in: url)
                : await Task.detached(priority: thenHide ? .userInitiated : .utility) { PrivateDetails.find(in: url) }.value
            guard let found, let current = self.item(id) else {
                if thenHide { show(toast: "Could not read this picture, so nothing was hidden.") }
                return
            }
            let known = current.hidden ?? []
            let fresh = known.new(in: found)
            // New finds join the state the picture is in: covered when its level already is.
            let hiding = (people ? current.peopleStep : current.privacyStep) == .show
            record(id) {
                if people { $0.searchedForPeople = true } else { $0.searchedForPrivate = true }
                if !fresh.isEmpty { $0.hidden = known + fresh.all(off: !hiding) }
            }
            if hiding, !fresh.isEmpty { refreshExport(id) }
            if thenHide { togglePrivateDetails(in: id, people: people) }
        }
    }

    /// Decides what a held capture needs, hides it, and only then copies it.
    func release(_ id: UUID, copy: Bool = true) {
        guard let item = item(id), item.awaitingCheck == true else { return }
        let levels = hideRules.levels(app: item.sourceBundleID, site: item.sourceHost, isBrowser: Browser.isOne(item.sourceBundleID))
        guard !levels.isEmpty else {
            // No rule after all: copied as any capture is, then searched as any is.
            update(id) { $0.awaitingCheck = nil }
            if let current = self.item(id) {
                if copy { putOnClipboard(current, file: current.url) }
                searchForPrivate(id)
            }
            return
        }
        Task {
            let url = item.url
            var found: [HiddenArea] = []
            var read = true
            if levels.contains(.details) {
                let details = await Task.detached(priority: .userInitiated) { PrivateDetails.find(in: url) }.value
                if let details { found += details } else { read = false }
            }
            if levels.contains(.people) {
                if let people = await PrivateDetails.findPeople(in: url) { found += people } else { read = false }
            }
            guard let current = self.item(id) else { return }
            // Not checked is not clean: it stays held, and is checked again at the next launch.
            guard read else {
                show(toast: "Could not check this picture, so it was not copied.")
                return
            }
            let known = current.hidden ?? []
            let fresh = known.new(in: found)
            // Through `update`, so a picture still being drawn from before the check is
            // overtaken and never reaches the clipboard.
            update(id) {
                $0.hidden = (known + fresh).isEmpty ? nil : known + fresh.all(off: false)
                if levels.contains(.details) { $0.searchedForPrivate = true }
                if levels.contains(.people) { $0.searchedForPeople = true }
                $0.guarded = true
                $0.awaitingCheck = nil
            }
            if copy { copyFinishedPicture(of: id, saying: "Hidden and copied. Paste it with ⌘V.") }
        }
    }
}
