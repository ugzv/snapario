import Foundation
import Testing
@testable import SnaparioCore

/// Prevents one unreadable entry emptying the whole shelf, or a partly read list being taken
/// for a whole one and written over.
@Test("A saved list keeps what can be read and says when something could not", arguments: [
    (#"[{"x":0,"y":0,"note":"a","id":"6F1B1C1E-0000-0000-0000-000000000001"}]"#, 1, true),
    (#"[{"x":0,"y":0,"note":"a","id":"6F1B1C1E-0000-0000-0000-000000000001"},{"kind":"from a later version"}]"#, 1, false),
    (#"[]"#, 0, true),
    (#"[{"x":0,"y""#, 0, false),
])
func salvage(json: String, kept: Int, complete: Bool) {
    let read = [Marker].salvaged(from: Data(json.utf8))
    #expect(read.kept.count == kept)
    #expect(read.complete == complete)
}

/// Prevents a shelf that could not be opened being taken for an empty one and written over.
@Test func aListThatCannotBeOpenedIsMovedAsideBeforeASave() throws {
    let files = FileManager.default
    let folder = files.temporaryDirectory.appendingPathComponent("saved-\(UUID().uuidString)", isDirectory: true)
    try files.createDirectory(at: folder, withIntermediateDirectories: true)
    defer {
        try? files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
        try? files.removeItem(at: folder)
    }
    var file = SavedFile(folder.appendingPathComponent("items.json"))
    func isComplete() -> Bool {
        let list: (kept: [Marker], complete: Bool) = file.list()
        return list.complete
    }
    func save(_ data: Data) -> Bool { file.write(data) }
    #expect(isComplete() && !file.isUnreadable, "one that is not there is empty")
    let old = Data("[]".utf8), new = Data("[ ]".utf8)
    #expect(save(old))

    try files.setAttributes([.posixPermissions: 0], ofItemAtPath: file.url.path)
    #expect(!isComplete() && file.isUnreadable)
    // While it cannot be moved either, nothing is written.
    try files.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.path)
    #expect(!save(new))
    try files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
    #expect(save(new))
    #expect(try Data(contentsOf: file.url) == new)
    let aside = try #require(try files.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)
        .first { $0.lastPathComponent.hasPrefix("items (unreadable ") })
    try files.setAttributes([.posixPermissions: 0o600], ofItemAtPath: aside.path)
    #expect(try Data(contentsOf: aside) == old)
}
