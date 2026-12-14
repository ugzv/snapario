import Foundation

/// A project: a folder in a projects folder, with the repositories cloned into it, or only a
/// name the person made up.
public struct Project: Hashable, Sendable {
    public var name: String
    /// Where its folder is. Nil for one that is only a name.
    public var folder: String?
    /// Where its repositories were cloned from, each as "github.com/owner/repo" in lower case.
    public var repositories: [String]
    /// False when the name is an everyday word, which on its own then says nothing.
    public var distinctive: Bool

    public init(name: String, folder: String? = nil, repositories: [String] = [], distinctive: Bool = true) {
        self.name = name
        self.folder = folder
        self.repositories = repositories
        self.distinctive = distinctive
    }

    /// A git remote's address as `repositories` holds it, or nil for one with no host, such
    /// as a folder on this Mac.
    public static func repository(fromRemote remote: String) -> String? {
        var text = remote.trimmingCharacters(in: .whitespaces)
        if let scheme = text.range(of: "://") {
            text = String(text[scheme.upperBound...])
        } else if text.contains("@"), let colon = text.firstIndex(of: ":") {
            // The short form, "git@host:owner/repo".
            text.replaceSubrange(colon...colon, with: "/")
        } else {
            return nil
        }
        if let user = text.firstIndex(of: "@") { text = String(text[text.index(after: user)...]) }
        var parts = text.split(separator: "/").map(String.init)
        guard parts.count >= 3 else { return nil }
        parts[0] = String(parts[0].prefix { $0 != ":" })
        if parts[parts.count - 1].hasSuffix(".git") { parts[parts.count - 1].removeLast(4) }
        return parts.joined(separator: "/").lowercased()
    }

    /// True for a page served by this Mac, which says nothing by its address alone: the same
    /// port is one project today and another tomorrow.
    public static func isLocal(_ host: String?) -> Bool {
        guard let host = host?.lowercased() else { return false }
        return ["localhost", "127.0.0.1", "0.0.0.0", "::1"].contains(host) || host.hasSuffix(".localhost")
    }
}

/// What an item's project rests on.
public enum ProjectEvidence: String, Codable, Sendable {
    /// Looked for, and nothing said.
    case nothing
    /// Chosen by the person, which nothing then changes by itself.
    case hand
    /// The folder that what was captured worked in: the server of a local page, the tab of a
    /// terminal, the session of an agent.
    case server
    /// The page's address, the site or the window title.
    case address
    /// The text in the picture, by a path or more than once.
    case text
    /// One passing mention in the picture, which speaks for this capture only.
    case mention
    /// Other captures of the same local port.
    case nearby
}

/// Which project a capture is from. A project named wrongly hides the capture where it is
/// looked for, so each rule answers only when it is sure, and nil is a fine answer.
public extension [Project] {
    /// By what is known about a capture without reading its picture, from the surest clue
    /// down: the repository its page shows, a site the person has given to a project, a site
    /// named after one, and a window title that names one. `sites` is keyed by lower-case host.
    func project(page: URL?, site: String?, title: String?, sites: [String: String]) -> String? {
        if let page, let found = project(showing: page) { return found }
        if let site, !Project.isLocal(site) {
            if let chosen = sites[site.lowercased()], contains(where: { $0.name == chosen }) { return chosen }
            if let found = project(named: site) { return found }
        }
        return title.flatMap { project(titled: $0, onSite: site != nil) }
    }

    /// The project whose repository a page is inside of: its front page, a pull request, a file.
    private func project(showing page: URL) -> String? {
        guard let host = page.siteName else { return nil }
        let address = (host + page.path).lowercased() + "/"
        return shortest(filter { $0.repositories.contains { address.hasPrefix($0 + "/") } })
    }

    /// The project a site is named after: "park.auto" by its whole name, "app.brightpad.com"
    /// or "brightpad.vercel.app" by the name in it.
    private func project(named host: String) -> String? {
        func letters(_ text: String) -> String { text.lowercased().filter { $0.isLetter || $0.isNumber } }
        let labels = host.lowercased().split(separator: ".").map(String.init)
        guard labels.count >= 2 else { return nil }
        let shared = ["vercel.app", "netlify.app", "pages.dev", "workers.dev", "fly.dev", "onrender.com", "github.io"]
        let hosted = labels.count > 2 && shared.contains(labels.suffix(2).joined(separator: "."))
        // Whole names first, so my.ana.dev is not taken for ana.dev.
        for whole in hosted ? [] : [host, labels.suffix(2).joined(separator: ".")] {
            if let found = shortest(filter { letters($0.name) == letters(whole) }) { return found }
        }
        let alone = letters(hosted ? labels[0] : labels[labels.count - 2])
        return shortest(filter { $0.distinctive && letters($0.name) == alone })
    }

    /// The one project that is a part of a window title, as in "main.swift — snapario". An
    /// everyday word counts only in an app's title, never in a web page's. A terminal may
    /// give the folder's path instead.
    private func project(titled title: String, onSite: Bool) -> String? {
        let paths = Set(projects(atPathsIn: title).map(\.name))
        if !onSite, paths.count == 1 { return paths.first }
        let parts = Set(title.lowercased().split(separator: #/\s+[\-–—|·]\s+/#).map { $0.trimmingCharacters(in: .whitespaces) })
        let named = filter { (!onSite || $0.distinctive) && parts.contains($0.name.lowercased()) }
        return named.count == 1 ? named[0].name : nil
    }

    /// The project the text of a picture is clearly about. A path into its folder
    /// ("~/Dev/snapario") counts for more than the name alone, and one project must have at
    /// least twice what any other has: a list of everything being worked on is about none of
    /// it. The evidence is `.mention` when it says so only once.
    func project(in text: String) -> (name: String, from: ProjectEvidence)? {
        var score: [String: Int] = [:]
        for found in projects(atPathsIn: text) { score[found.name, default: 0] += 3 }
        let named = byName
        for word in text.split(whereSeparator: { !($0.isLetter || $0.isNumber || $0 == "." || $0 == "-" || $0 == "_") }) {
            if let found = named[Self.key(word)], found.distinctive { score[found.name, default: 0] += 1 }
        }
        let ranked = score.sorted { $0.value > $1.value }
        guard let first = ranked.first, first.value >= 2 * (ranked.dropFirst().first?.value ?? 0) else { return nil }
        return (first.key, first.value > 1 ? .text : .mention)
    }

    /// The project a folder belongs to: the one it is, or is somewhere inside of.
    func project(containing path: String) -> String? {
        let path = path.lowercased() + "/"
        return first { $0.folder.map { path.hasPrefix($0.lowercased() + "/") } == true }?.name
    }

    /// The project of each path in a text that leads into a project's folder, as a terminal
    /// writes it: from "~" or from the top.
    private func projects(atPathsIn text: String) -> [Project] {
        let parents = Set(compactMap(\.folder).map { folder in
            let parent = (folder as NSString).deletingLastPathComponent
            guard let home = parent.prefixMatch(of: #//Users/[^/]+/#) else { return NSRegularExpression.escapedPattern(for: parent) }
            return "(?:~|/Users/[^/\\s]+)" + NSRegularExpression.escapedPattern(for: String(parent[home.range.upperBound...]))
        })
        guard !parents.isEmpty, let path = try? NSRegularExpression(
            pattern: "(?:\(parents.sorted().joined(separator: "|")))/([A-Za-z0-9._\\-]+)", options: .caseInsensitive)
        else { return [] }
        let named = filter { $0.folder != nil }.byName
        return path.matches(in: text, range: NSRange(text.startIndex..., in: text)).compactMap { match in
            Range(match.range(at: 1), in: text).flatMap { named[Self.key(text[$0])] }
        }
    }

    /// Each project under its name as `key` writes it.
    private var byName: [String: Project] {
        Dictionary(map { ($0.name.lowercased(), $0) }, uniquingKeysWith: { first, _ in first })
    }

    /// A word from a text as a name to look up, without the stops and dashes around it.
    private static func key(_ word: Substring) -> String {
        word.trimmingCharacters(in: CharacterSet(charactersIn: ".-_")).lowercased()
    }

    /// Two folders can hold clones of one repository; the plainer name is the project.
    private func shortest(_ matches: [Project]) -> String? {
        matches.map(\.name).min { ($0.count, $0) < ($1.count, $1) }
    }
}

public extension ShelfItem {
    /// The port of the server on this Mac that the captured page came from.
    var localPort: Int? {
        guard let page = pageURL.flatMap(URL.init), Project.isLocal(page.host()) else { return nil }
        return page.port
    }
}

public extension [ShelfItem] {
    /// For a local page that nothing else names: the project of the other captures of the
    /// same port within the hour, when they all agree. A server does not become another
    /// project's in a few minutes, though by tomorrow it may.
    ///
    /// Only what a capture says for itself counts, so a project is never handed on from one
    /// borrower to the next, and one passing mention is not enough to speak for others.
    func projectNearby(_ item: ShelfItem) -> String? {
        guard let port = item.localPort else { return nil }
        let near = filter {
            $0.id != item.id && $0.localPort == port && $0.project != nil && ($0.projectFrom ?? .nearby) != .nearby
                && abs($0.createdAt.timeIntervalSince(item.createdAt)) <= 3600
        }
        let projects = Set(near.compactMap(\.project))
        guard projects.count == 1, near.count > 1 || near[0].projectFrom != .mention else { return nil }
        return projects.first
    }

    /// The projects on the shelf, the one with the newest item first, each with how many
    /// items it has.
    var projectCounts: [(name: String, count: Int)] {
        let placed = sorted { $0.createdAt > $1.createdAt }.compactMap(\.project)
        let counts = placed.reduce(into: [:]) { $0[$1, default: 0] += 1 }
        var seen: Set<String> = []
        return placed.filter { seen.insert($0).inserted }.map { ($0, counts[$0] ?? 0) }
    }
}
