import Foundation
import SnaparioCore

/// Finding and covering private details, by hand or by the rule for a site or app.
extension ShelfStore {
    /// Hides what is private in a picture at one level, or shows it again when it is hidden.
    /// The boxes stay on file either way, so going back and forth is instant. With `onlyFound`
    /// covers drawn by hand are left as they are.
    func togglePrivateDetails(in id: UUID, _ level: PrivacyLevel = .details, onlyFound: Bool = false) {
        guard let item = item(id), item.kind == .image else { return }
        switch item.privacyStep(level, onlyFound: onlyFound) {
        case .show:
            update(id) {
                let areas = $0.hidden ?? []
                $0.hidden = areas.switching(areas.at(level, onlyFound: onlyFound), off: true)
                // Asking to see it all again lets its words out too.
                $0.guarded = nil
                $0.stampMarkup()
            }
            show(toast: level == .people ? "Names revealed." : "Private details revealed.")
        case .search:
            searchForPrivate(id, level, thenHide: true)
        case .hide, .nothing:
            hidePrivateDetails(in: id, level, onlyFound: onlyFound)
        }
    }

    /// Covers all that is on file at this level.
    private func hidePrivateDetails(in id: UUID, _ level: PrivacyLevel, onlyFound: Bool) {
        let areas = (item(id)?.hidden ?? []).at(level, onlyFound: onlyFound)
        guard !areas.isEmpty else {
            return show(toast: level == .people ? "No other names found." : "No private details detected.")
        }
        update(id) {
            $0.hidden = $0.hidden?.switching(areas, off: false)
            $0.stampMarkup()
        }
        show(toast: areas.count == 1 ? "1 area hidden." : "\(areas.count) areas hidden.")
    }

    /// Finds what is private in a picture and keeps the boxes, switched off. Done as each
    /// picture arrives, so hiding them later takes no time. Other people's names are looked for
    /// only when asked: that search goes over the whole picture for faces, which takes a few
    /// seconds.
    func searchForPrivate(_ id: UUID, _ level: PrivacyLevel = .details, thenHide: Bool = false) {
        guard let item = item(id), item.kind == .image, !item.searched.contains(level) else { return }
        if level == .people { show(toast: "Looking for names…") }
        Task {
            let found = await Self.find(level, in: item.url, priority: thenHide ? .userInitiated : .utility)
            guard let found, let current = self.item(id) else {
                if thenHide { show(toast: "Couldn’t check the picture. Nothing new was hidden.") }
                return
            }
            let known = current.hidden ?? []
            let fresh = known.new(in: found)
            // New finds join the state the picture is in: covered when its level already is.
            let hiding = current.privacyStep(level) == .show
            record(id) {
                $0.searched.insert(level)
                if !fresh.isEmpty { $0.hidden = known + fresh.switching(fresh, off: !hiding) }
            }
            if thenHide {
                hidePrivateDetails(in: id, level, onlyFound: true)
            } else if hiding, !fresh.isEmpty {
                refreshExport(id)
            }
        }
    }

    private static func find(_ levels: PrivacyLevel, in url: URL, priority: TaskPriority) async -> [HiddenArea]? {
        await Task.detached(priority: priority) { await PrivateDetails.find(levels, in: url) }.value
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
            let found = await Self.find(levels, in: item.url, priority: .userInitiated)
            guard let current = self.item(id) else { return }
            // Not checked is not clean: it stays held, and is checked again at the next launch.
            guard let found else {
                show(toast: "Privacy check failed. Quit and reopen Snapario to retry.")
                return
            }
            let known = current.hidden ?? []
            let areas = known + known.new(in: found)
            // Through `update`, so a picture still being drawn from before the check is
            // overtaken and never reaches the clipboard.
            update(id) {
                $0.hidden = areas.isEmpty ? nil : areas
                $0.searched.formUnion(levels)
                $0.guarded = true
                $0.awaitingCheck = nil
            }
            if copy { copyFinishedPicture(of: id, saying: "Screenshot checked and copied.") }
        }
    }
}
