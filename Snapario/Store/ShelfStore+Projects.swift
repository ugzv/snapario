import Foundation
import SnaparioCore

/// Which project each item is from (see `Projects`), found on this Mac.
extension ShelfStore {
    /// Names that only the shelf or a site has.
    private func extraNames(besides folders: [String]) -> [String] {
        let taken = Set(folders.map { $0.lowercased() })
        return Set(items.compactMap(\.project) + sites.values).filter { !taken.contains($0.lowercased()) }.sorted()
    }

    var projectNames: [String] {
        let names = ProjectFolders.projects(in: ProjectFolders.roots).map(\.lastPathComponent)
        return names + extraNames(besides: names)
    }

    private func projects() async -> [Project] {
        var found = await ProjectFolders.scan(in: ProjectFolders.roots)
        found += extraNames(besides: found.map(\.name)).map { Project(name: $0) }
        for index in found.indices { found[index].distinctive = ProjectFolders.isDistinctive(found[index].name) }
        return found
    }

    /// Places a fresh capture or recording, once its page has been read. A local server is
    /// asked which folder it runs from, which only now is sure to be the one captured.
    /// `folders` are those the captured app may have been working in (see `WorkingFolders`).
    func placeCaptured(_ id: UUID, windowTitle: String?, folders: [String?]) async {
        defer {
            unread.remove(id)
            if unread.isEmpty { suggestTask() }
            // With its page read, the capture's title is as good as it gets without the model.
            if let item = item(id) { name(item) }
        }
        let projects = await projects()
        guard let item = item(id), item.projectFrom == nil else { return }
        var server: String?
        if let port = item.localPort {
            server = await LocalServer.folders(port: port).lazy
                .compactMap { ProjectFolders.project(at: $0, among: projects) }.first
        }
        let open = Set(folders.map { $0.flatMap { ProjectFolders.project(at: $0, among: projects) } })
        await place(id, among: projects, windowTitle: windowTitle, server: server, open: open)
        if let project = self.item(id)?.project { light(project) }
    }

    /// How long the project a capture joined stays lit.
    private static let lit: Duration = .milliseconds(1400)

    /// Lights the project's place on the shelf, so a capture is seen to go where it belongs.
    private func light(_ project: String) {
        joined = project
        Task {
            try? await Task.sleep(for: Self.lit)
            if joined == project { joined = nil }
        }
    }

    /// Places every item not placed yet, newest first, one at a time and out of the way.
    func placeItems() {
        guard placing == nil else { return }
        placing = Task {
            let projects = await projects()
            while !projects.isEmpty, let item = items.last(where: { $0.projectFrom == nil && !unread.contains($0.id) }) {
                await place(item.id, among: projects)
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

    /// The picture is read only when nothing else says where it is from. `open` holds the
    /// projects the captured app had open, with nil for a place that is in none.
    private func place(
        _ id: UUID, among projects: [Project], windowTitle: String? = nil, server: String? = nil, open: Set<String?> = []
    ) async {
        // With no projects there is nothing to look for, and reading a picture takes work.
        guard let item = item(id), !projects.isEmpty || open.contains(where: { $0 != nil }) else { return }
        var found: (name: String, from: ProjectEvidence)? = server.map { ($0, .server) }
        if found == nil {
            found = projects.project(
                page: item.pageURL.flatMap(URL.init), site: item.sourceHost, title: windowTitle ?? item.title, sites: sites
            ).map { ($0, .address) }
        }
        if found == nil, open.count == 1, let only = open.first ?? nil { found = (only, .server) }
        // Text cannot tell that a picture is of no project. With such a place open, the only
        // name in it may be that of a tab behind.
        if found == nil, item.kind == .image, !open.contains(nil) {
            let url = item.url
            let text = await Task.detached(priority: .utility) { PrivateDetails.text(in: url) }.value
            // Of several that were open, the picture can only be of one of them.
            let choices = open.isEmpty ? projects : open.compactMap { $0 }.map { name in
                projects.first { $0.name == name } ?? Project(name: name, distinctive: ProjectFolders.isDistinctive(name))
            }
            found = text.flatMap { choices.project(in: $0) }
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
    func redrawStrip(_ id: UUID) {
        if let item = item(id), !exports.lacks(item) { refreshExport(id) }
    }
}
