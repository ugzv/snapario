import Foundation
import SnaparioCore

/// Which project each item is from (see `Projects`), found on this Mac.
extension ShelfStore {
    /// Places a fresh capture or recording, once its page has been read. A local server is
    /// asked which folder it runs from, which only now is sure to be the one captured.
    func placeCaptured(_ id: UUID, windowTitle: String?) async {
        defer {
            unread.remove(id)
            if unread.isEmpty { suggestTask() }
        }
        let projects = ProjectFolders.all()
        guard let item = item(id), item.projectFrom == nil else { return }
        var server: String?
        if let port = item.localPort {
            server = await LocalServer.folders(port: port).lazy
                .compactMap { projects.project(containing: $0, root: ProjectFolders.root.path) }.first
        }
        await place(id, among: projects, windowTitle: windowTitle, server: server)
    }

    /// Places every item not placed yet, newest first, one at a time and out of the way.
    func placeItems() {
        guard placing == nil else { return }
        placing = Task {
            let projects = ProjectFolders.all()
            // With no projects folder there is nothing to place anything in.
            while !projects.isEmpty, let item = items.last(where: { $0.projectFrom == nil && !unread.contains($0.id) }) {
                await place(item.id, among: projects, windowTitle: nil, server: nil)
            }
            // With the others placed, a local page that nothing names can take after them.
            for item in items where item.projectFrom == .nothing {
                if let found = items.projectNearby(item) {
                    record(item.id) { ($0.project, $0.projectFrom) = (found, .nearby) }
                    redrawStrip(item.id)
                }
            }
            placing = nil
        }
    }

    /// The picture is read only when nothing else says where it is from.
    private func place(_ id: UUID, among projects: [Project], windowTitle: String?, server: String?) async {
        guard let item = item(id), !projects.isEmpty else { return }
        var found: (name: String, from: ProjectEvidence)? = server.map { ($0, .server) }
        if found == nil {
            found = projects.project(
                page: item.pageURL.flatMap(URL.init), site: item.sourceHost, title: windowTitle ?? item.title, sites: sites
            ).map { ($0, .address) }
        }
        if found == nil, item.kind == .image {
            let url = item.url
            let text = await Task.detached(priority: .utility) { PrivateDetails.text(in: url) }.value
            found = text.flatMap { projects.project(in: $0, root: ProjectFolders.root.lastPathComponent) }
        }
        if found == nil { found = items.projectNearby(item).map { ($0, .nearby) } }
        record(id) {
            // It may have been placed, by hand or otherwise, while the picture was being read.
            guard $0.projectFrom == nil else { return }
            $0.project = found?.name
            $0.projectFrom = found?.from ?? .nothing
        }
        if found != nil { redrawStrip(id) }
    }

    /// Puts items in a project by hand, or in none. The choice is kept.
    func move(_ ids: [UUID], to project: String?) {
        for id in ids {
            record(id) { ($0.project, $0.projectFrom) = (project, .hand) }
            redrawStrip(id)
        }
    }

    /// The strip under a picture names its project, so one already drawn is drawn again.
    private func redrawStrip(_ id: UUID) {
        if let item = item(id), !exports.lacks(item) { refreshExport(id) }
    }
}
