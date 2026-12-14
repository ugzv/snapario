import Foundation
import Testing
@testable import SnaparioCore

private let projects = [
    Project(name: "snapario", folder: "/Users/ana/Dev/snapario", repositories: ["github.com/ugzv/snapario"]),
    Project(name: "brightpad", folder: "/Users/ana/Dev/brightpad", repositories: ["github.com/acme/brightpad.com-v2"]),
    Project(name: "park.auto", folder: "/Users/ana/Dev/park.auto"),
    Project(name: "ana.dev"),
    Project(name: "my.ana.dev"),
    // Two folders cloned from one repository, and a name that is an everyday word.
    Project(name: "loop-growth", repositories: ["github.com/ugzv/game"]),
    Project(name: "loop", folder: "/Users/ana/Dev/loop", repositories: ["github.com/ugzv/game"], distinctive: false),
    // In another projects folder, and one the person made up.
    Project(name: "harbour", folder: "/Users/ana/Work/clients/harbour"),
    Project(name: "Lisbon trip"),
]

private struct Capture: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var page: String?
    var site: String?
    var title: String?
    var sites: [String: String] = [:]
    var expected: String?
}

/// Prevents a capture being filed under the wrong project, where it would be missed.
@Test("A page, a site or a title names its project, or nothing does", arguments: [
    Capture(testDescription: "a pull request", page: "https://github.com/ugzv/snapario/pull/7", site: "github.com", expected: "snapario"),
    Capture(testDescription: "a repository with a longer name", page: "https://github.com/ugzv/snapario-extra", site: "github.com"),
    Capture(testDescription: "someone else's repository", page: "https://github.com/other/thing", site: "github.com"),
    Capture(testDescription: "one repository, two folders", page: "https://github.com/ugzv/game", site: "github.com", expected: "loop"),
    Capture(testDescription: "a site named for its folder", site: "park.auto", expected: "park.auto"),
    Capture(testDescription: "a subdomain", site: "app.brightpad.com", expected: "brightpad"),
    Capture(testDescription: "the whole name before the domain", site: "my.ana.dev", expected: "my.ana.dev"),
    Capture(testDescription: "a hosted preview", site: "brightpad.vercel.app", expected: "brightpad"),
    Capture(testDescription: "an everyday word is not a site's", site: "loop.so"),
    Capture(testDescription: "a site the person gave", site: "Docs.Example", sites: ["docs.example": "snapario"], expected: "snapario"),
    Capture(testDescription: "a given project that is gone", site: "docs.example", sites: ["docs.example": "gone"]),
    Capture(testDescription: "a local page says nothing by its address", site: "localhost", sites: ["localhost": "snapario"]),
    Capture(testDescription: "an editor's title", title: "AppDelegate.swift — snapario", expected: "snapario"),
    Capture(testDescription: "an everyday word as an app's folder", title: "main.py — loop", expected: "loop"),
    Capture(testDescription: "an everyday word in a page's title", site: "example.org", title: "Loop - Help"),
    Capture(testDescription: "a title naming two projects", title: "snapario — brightpad"),
    Capture(testDescription: "a title that only mentions one", title: "Why snapario is great"),
    Capture(testDescription: "a terminal's title with a path", title: "ana@mac: ~/Dev/loop/api", expected: "loop"),
    Capture(testDescription: "a path in a page's title", site: "example.org", title: "cd ~/Dev/loop"),
    Capture(testDescription: "a site given to a made-up project", site: "stays.example", sites: ["stays.example": "Lisbon trip"], expected: "Lisbon trip"),
])
private func projectByClues(_ capture: Capture) {
    let found = projects.project(page: capture.page.flatMap(URL.init), site: capture.site, title: capture.title, sites: capture.sites)
    #expect(found == capture.expected)
}

/// Prevents a screen that lists several projects being filed under one of them.
@Test("A picture's text names a project only when one clearly leads", arguments: [
    ("~/Dev/snapario % swift test", "snapario", ProjectEvidence.text),
    ("cd /Users/ana/dev/Snapario", "snapario", .text),
    ("Snapario build. snapario, snapario and brightpad", "snapario", .text),
    ("Welcome to brightpad", "brightpad", .mention),
    ("snapario snapario snapario brightpad brightpad", nil, nil),
    ("~/Dev/snapario ~/Dev/brightpad ~/Dev/park.auto", nil, nil),
    ("for loop in the loop", nil, nil),
    ("~/Dev/loop/main.py", "loop", .text),
    ("~/work/clients/harbour $ make", "harbour", .text),
    ("~/Other/loop/main.py", nil, nil),
    ("Pricing, Docs and a Sign in button", nil, nil),
] as [(String, String?, ProjectEvidence?)])
func projectByText(text: String, expected: String?, from: ProjectEvidence?) {
    let found = projects.project(in: text)
    #expect(found?.name == expected)
    #expect(found?.from == from)
}

/// Prevents a repository page going unmatched because of how the clone was made.
@Test("Every way of writing a remote reads the same", arguments: [
    ("git@github.com:ugzv/Snapario.git", "github.com/ugzv/snapario"),
    ("https://github.com/ugzv/snapario", "github.com/ugzv/snapario"),
    ("ssh://git@github.com:22/ugzv/snapario.git", "github.com/ugzv/snapario"),
    ("https://token@gitlab.example/group/sub/app.git", "gitlab.example/group/sub/app"),
    ("/Users/ana/mirror/snapario.git", nil),
] as [(String, String?)])
func remoteForms(remote: String, expected: String?) {
    #expect(Project.repository(fromRemote: remote) == expected)
}

/// Prevents a server in a subfolder or worktree going unmatched, or one outside matching.
@Test("A folder belongs to the project it lies in", arguments: [
    ("/Users/ana/Dev/park.auto/frontend", "park.auto"),
    ("/Users/ana/dev/snapario/.claude/worktrees/x", "snapario"),
    ("/Users/ana/Dev/snapario", "snapario"),
    ("/Users/ana/Dev/unknown", nil),
    ("/private/tmp/preview", nil),
    ("/Users/ana/Developer/snapario", nil),
    ("/Users/ana/Dev/snapario-extra", nil),
    ("/Users/ana/Work/clients/harbour/web", "harbour"),
] as [(String, String?)])
func projectOfFolder(path: String, expected: String?) {
    #expect(projects.project(containing: path) == expected)
}

/// Prevents the shelf's project buttons being out of order or counting wrongly.
@Test func projectsOnTheShelfAreNewestFirst() {
    func item(_ project: String?, at seconds: Double) -> ShelfItem {
        var item = ShelfItem(url: URL(fileURLWithPath: "/tmp/\(seconds).png"), kind: .image, source: .snapario, createdAt: Date(timeIntervalSince1970: seconds))
        item.project = project
        return item
    }
    let counts = [item("a", at: 1), item("b", at: 2), item(nil, at: 4), item("a", at: 3)].projectCounts
    #expect(counts.map(\.name) == ["a", "b"])
    #expect(counts.map(\.count) == [2, 1])
}

private struct Neighbour: Sendable {
    var minutes: Double = 10
    var page = "http://localhost:3000/"
    var project = "a"
    var from: ProjectEvidence? = .server
}

private struct Neighbourhood: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var page = "http://localhost:3000/x"
    var neighbours: [Neighbour]
    var expected: String?
}

/// Prevents a local page taking the project of another day's server or another port's, and
/// one passing mention being handed from capture to capture until it fills the shelf.
@Test("A local page takes after its neighbours only when they know and agree", arguments: [
    Neighbourhood(testDescription: "one that knows", neighbours: [Neighbour(page: "http://127.0.0.1:3000/")], expected: "a"),
    Neighbourhood(testDescription: "too long ago", neighbours: [Neighbour(minutes: 90)]),
    Neighbourhood(testDescription: "another port", neighbours: [Neighbour(page: "http://localhost:8787/")]),
    Neighbourhood(testDescription: "they disagree", neighbours: [Neighbour(), Neighbour(project: "b")]),
    Neighbourhood(testDescription: "one that only borrowed it", neighbours: [Neighbour(from: .nearby)]),
    Neighbourhood(testDescription: "one with no record of how it knows", neighbours: [Neighbour(from: nil)]),
    Neighbourhood(testDescription: "one passing mention", neighbours: [Neighbour(from: .mention)]),
    Neighbourhood(testDescription: "two that mention it", neighbours: [Neighbour(from: .mention), Neighbour(from: .mention)], expected: "a"),
    Neighbourhood(testDescription: "not a local page", page: "https://example.org/x", neighbours: [Neighbour(page: "https://example.org/")]),
])
private func projectFromNeighbours(_ example: Neighbourhood) {
    func item(_ page: String, minutes: Double) -> ShelfItem {
        var item = ShelfItem(url: URL(fileURLWithPath: "/tmp/\(UUID()).png"), kind: .image, source: .snapario, createdAt: Date(timeIntervalSince1970: minutes * 60))
        item.pageURL = page
        return item
    }
    let wanted = item(example.page, minutes: 0)
    let others = example.neighbours.map { neighbour in
        var other = item(neighbour.page, minutes: neighbour.minutes)
        (other.project, other.projectFrom) = (neighbour.project, neighbour.from)
        return other
    }
    #expect((others + [wanted]).projectNearby(wanted) == example.expected)
}
