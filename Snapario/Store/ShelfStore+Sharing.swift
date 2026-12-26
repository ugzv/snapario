import AppKit
import SnaparioCore

/// Handing items to other apps: by drag, by the clipboard, and as text.
extension ShelfStore {
    /// The file to give another app for this item: the dressed-up picture when there is one.
    /// Nil when something on it is hidden and the covered picture could not be made.
    func fileURL(for item: ShelfItem) -> URL? {
        exports.file(for: self.item(item.id) ?? item)
    }

    /// Puts the files on the clipboard, the non-drag way to use a set.
    func copy(_ picked: [ShelfItem]) {
        let files = picked.compactMap { item in fileURL(for: item).map { (id: item.id, url: $0) } }
        guard !files.isEmpty else { return show(toast: "Not ready yet. Try again in a moment.") }
        if files.count < picked.count { show(toast: "Copied \(files.count) of \(picked.count). The rest aren’t ready yet.") }
        selected.removeAll { id in picked.contains { $0.id == id } }
        if picked.count == 1, let item = item(files[0].id), 
           files[0].url.pathExtension.lowercased() == "png" || exports.hasExport(item.id) {
            // Says so on the picture itself, and goes in as a picture where files are not taken.
            putOnClipboard(item, file: files[0].url)
        } else {
            NSPasteboard.shelf.clearContents()
            NSPasteboard.shelf.writeObjects(files.map { $0.url as NSURL })
        }
        markUsed(files.map(\.id))
        if picked.count > 1, files.count == picked.count { show(toast: "\(files.count) copied.") }
    }

    /// What will go out for this item, small, to show in the hand during a drag. Nil when
    /// that is the file as it is, which its thumbnail already shows.
    func face(of item: ShelfItem) -> CGImage? {
        exports.face(of: item.id)
    }

    /// Call after items were dropped into another app, `app` by its bundle identifier. Marks
    /// them used, and when they carry notes, puts the notes on the clipboard so one paste adds
    /// them next to the pictures.
    func didDragOut(_ picked: [ShelfItem], into app: String? = nil) {
        let current = picked.compactMap { item($0.id) }
        if current.contains(where: { ($0.markers ?? []).contains { !$0.note.isEmpty } }) {
            NSPasteboard.shelf.clearContents()
            NSPasteboard.shelf.setString(Self.details(for: current), forType: .string)
            show(toast: "Press ⌘V to add your notes as text.")
        }
        markUsed(picked.map(\.id), in: app)
    }

    func copyDetails(of picked: [ShelfItem]) {
        NSPasteboard.shelf.clearContents()
        NSPasteboard.shelf.setString(Self.details(for: picked), forType: .string)
        show(toast: "Notes and source copied.")
    }

    /// The same information as text, for pasting next to the pictures: what each one shows,
    /// where it came from, and the notes on it. With `file`, each entry also names the file
    /// to read, for an agent that fetches the shelf itself.
    static func details(
        for picked: [ShelfItem], frames: ((ShelfItem) -> [KeyFrames.Frame])? = nil, parts: ((URL) -> [URL])? = nil, file: ((ShelfItem) -> URL?)? = nil
    ) -> String {
        picked.enumerated().map { index, item in
            var lines = ["\(index + 1). " + item.outgoingTitle]
            if let file {
                let made = file(item)
                lines.append("   File: " + (made?.path ?? "unavailable for sharing"))
                let parts = made.flatMap { parts?($0) } ?? []
                if !parts.isEmpty { lines.append("   A long page, too tall to read in one look. From the top, in parts:") }
                for (number, part) in parts.enumerated() { lines.append("   Part \(number + 1) of \(parts.count): \(part.path)") }
            }
            // For the agent, which may be working in that very folder.
            if file != nil, let project = item.project, !item.keepsWordsIn,
               project.lowercased() != item.sourceHost?.lowercased() { lines.append("   Project: \(project)") }
            for frame in frames?(item) ?? [] {
                lines.append("   Frame at \(frame.seconds.formatted(.number.precision(.fractionLength(1)))) s: \(frame.file.path)")
            }
            for (number, marker) in (item.markers ?? []).enumerated() where !marker.note.trimmingCharacters(in: .whitespaces).isEmpty {
                lines.append("   \(item.showsNumbers ? "(\(number + 1))" : "-") \(marker.note)")
            }
            return lines.joined(separator: "\n")
        }.joined(separator: "\n")
    }

    /// Puts the moments of a recording on the clipboard as pictures.
    func copyKeyFrames(of id: UUID) {
        guard let item = item(id), item.kind == .video else { return }
        show(toast: "Picking the best moments…")
        Task {
            let folder = ShelfDisk.newExportFolder(for: id)
            let frames = await KeyFrames.write(of: item.url, into: folder)
            guard !frames.isEmpty else { return show(toast: "Couldn’t get pictures from this video.") }
            let pasteboard = NSPasteboard.shelf
            pasteboard.clearContents()
            pasteboard.writeObjects(frames.map { $0.file as NSURL })
            markUsed([id])
            show(toast: frames.count == 1 ? "1 picture copied." : "\(frames.count) pictures copied.")
        }
    }

    // MARK: The dressed-up pictures

    /// Makes the dressed-up pictures these items still lack, ahead of a drag. Each one is a
    /// full-size picture drawn and written out, so only pictures about to be used get one:
    /// the sets in the main list, and a row once the pointer is on it.
    func prepareExports(for picked: [ShelfItem]) {
        for item in picked where exports.lacks(item) {
            refreshExport(item.id)
        }
    }

    func prepareCurrentExports() {
        let now = Date()
        prepareExports(for: sets.filter { Grouper.isCurrent($0, now: now) }.flatMap(\.items))
    }

    /// Call after an export option changed: every dressed-up picture is now out of date.
    func refreshAllExports() {
        exports.forgetAll().forEach(refreshExport)
        prepareCurrentExports()
    }

    /// Remakes an item's dressed-up picture after its markers or context changed.
    func refreshExport(_ id: UUID) {
        guard let item = item(id), item.kind == .image else { return }
        exports.remake(item) { made, desktop in
            if let desktop, item.desktopImage == nil { self.record(id) { $0.desktopImage = desktop } }
            self.exportMade(made, of: id)
            if self.restyling == id, made != nil, let face = self.exports.face(of: id) { self.restyled = (id, face) }
        }
    }

    /// The clipboard should hold the picture as it is now: with its notes and context. It is
    /// replaced when the user just noted this picture, or while it still holds this same
    /// capture and nothing else was copied since.
    private func exportMade(_ made: URL?, of id: UUID) {
        let stillOurs = clipboard.item == id && clipboard.holds
        let message = awaitingClipboard.removeValue(forKey: id)
        let asked = message != nil
        guard let current = item(id), current.awaitingCheck != true else { return }
        let file = Annotator.hasAdditions(current, ShelfExports.options) ? made : exports.plain(current)
        if let folder = awaitingFolder.removeValue(forKey: id) {
            // The copy to keep is the exact one.
            Task { await saveScreenshot(file.map(Annotator.exact), in: folder) }
        }
        if stillOurs && clipboard.forAgent && !asked {
            copyForAgent(id, refreshing: true)
            return
        }
        if let file, asked || stillOurs {
            putOnClipboard(current, file: file)
            if let message { show(toast: message) }
        } else if made == nil, stillOurs, current.keepsWordsIn {
            // What is on the clipboard still shows what was just hidden.
            NSPasteboard.shelf.clearContents()
            show(toast: "Couldn’t hide private details, so the clipboard was cleared.")
        } else if made == nil, asked {
            show(toast: "Couldn’t copy the edited picture.")
        }
    }

    private func saveScreenshot(_ file: URL?, in folder: URL) async {
        let defaults = UserDefaults.standard
        let track = ScreenshotCopies.periods.contains(defaults.integer(forKey: Setting.copyDays))
            && defaults.string(forKey: Setting.screenshotFolder) == folder.path
        let saved = await ShelfDisk.saveCopy(file, in: folder, tracking: track ? ShelfDisk.copies : nil, beforeMove: ignoreCopy)
        if !saved { show(toast: "On the shelf, but not in your folder. Check it in Settings → Capture.") }
    }

    /// The folder watcher may report our own file after the save returns.
    private func ignoreCopy(_ path: String) {
        recentCopies.insert(path)
        Task {
            try? await Task.sleep(for: .seconds(10))
            recentCopies.remove(path)
        }
    }

    // MARK: The clipboard

    /// Puts the finished picture on the clipboard, since marking a picture up is nearly
    /// always followed by sending it. Waits for the picture when it is still being made.
    func copyFinishedPicture(of id: UUID, saying message: String = "Picture copied.") {
        guard let item = item(id), item.awaitingCheck != true else { return }
        if !Annotator.hasAdditions(item, ShelfExports.options) {
            if let file = exports.plain(item) { putOnClipboard(item, file: file) }
            return
        }
        awaitingClipboard[id] = message
        if !exports.isRemaking(id) { refreshExport(id) }
    }

    /// For chat clients that accept a paste instead of an MCP request. A later
    /// export refresh must not accidentally add the presentation layers back.
    func copyForAgent(_ id: UUID, refreshing: Bool = false) {
        guard let item = item(id), item.isReadyPicture else { return }
        let board = NSPasteboard.shelf
        // Retire the previous capture before rendering. Its in-flight refresh
        // would otherwise win the race with this explicit clipboard request.
        if !refreshing { awaitingClipboard[id] = nil }
        if !refreshing || item.keepsWordsIn { board.clearContents() }
        let revision = board.changeCount
        let folder = ShelfDisk.newExportFolder(for: id)
        Task {
            let file = await Task.detached(priority: .userInitiated) {
                Annotator.export(item, .agent, into: folder)
            }.value
            guard revision == board.changeCount, let current = self.item(id), current.url == item.url,
                  current.awaitingCheck != true, current.covered == item.covered, current.keepsWordsIn == item.keepsWordsIn,
                  current.markers == item.markers, let file else {
                try? FileManager.default.removeItem(at: folder)
                if !refreshing { show(toast: "Couldn’t copy the picture. Try again.") }
                return
            }
            putOnClipboard(item, file: file, forAgent: true)
            if !refreshing { show(toast: "Copied for your agent.") }
        }
    }

    /// Puts an item on the clipboard. A paste of it counts as a use, like a drag.
    func putOnClipboard(_ item: ShelfItem, file: URL, forAgent: Bool = false) {
        let id = item.id
        // The shelf never comes to the front, so the app in front is the one that pasted.
        let pasted: () -> Void = { [weak self] in
            self?.copied = nil
            self?.markUsed([id], in: NSWorkspace.shared.frontmostApplication?.bundleIdentifier)
        }
        clipboard.put(file, of: id, forAgent: forAgent, onPaste: pasted)
        copied = id
    }

    /// Call before quitting: the system then asks for what is on the clipboard, which is
    /// no paste.
    func stopWatchingPaste() {
        clipboard.stopWatching()
    }
}
