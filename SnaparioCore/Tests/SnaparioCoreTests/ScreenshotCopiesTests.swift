import Foundation
import Testing
import SnaparioCore

final class ScreenshotCopiesTests {
    private let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    private var folder: URL { root.appendingPathComponent("Screenshots") }
    private var copies: ScreenshotCopies { ScreenshotCopies(directory: root) }
    private let now = Date(timeIntervalSince1970: 1_800_000_000)
    private var old: Date { now.addingTimeInterval(-100 * 86400) }

    init() throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    deinit { try? FileManager.default.removeItem(at: root) }

    private func write(_ name: String) throws -> URL {
        let file = folder.appendingPathComponent(name)
        try Data("original".utf8).write(to: file)
        return file
    }

    // Reopen the saved list on each run. Fake trash leaves files in place to catch repeat attempts.
    private func purge(_ days: Int, succeeds: Bool = true) -> [String] {
        var attempts: [String] = []
        copies.purge(in: folder, after: days, now: now) {
            attempts.append($0.path)
            return succeeds
        }
        return attempts
    }

    @Test(arguments: [1, 7, 30, 90])
    func onlyCopiesStrictlyOlderThanTheCutoffExpire(days: Int) throws {
        let cutoff = now.addingTimeInterval(-Double(days) * 86400)
        let expired = try write("expired.png")
        let list = copies
        list.record(expired, at: cutoff.addingTimeInterval(-1))
        list.record(try write("boundary.png"), at: cutoff)
        list.record(try write("recent.png"), at: now)
        #expect(purge(days) == [expired.path])
        #expect(purge(days).isEmpty)
    }

    @Test func cleanupLeavesUntrackedMovedChangedAndNonPNGFilesAlone() throws {
        let list = copies
        _ = try write("untracked.png")
        list.record(try write("other.jpg"), at: old)
        let directory = folder.appendingPathComponent("directory.png")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        list.record(directory, at: old)
        let outside = root.appendingPathComponent("outside.png")
        try Data("original".utf8).write(to: outside)
        list.record(outside, at: old)
        let link = folder.appendingPathComponent("link.png")
        try FileManager.default.createSymbolicLink(at: link, withDestinationURL: outside)
        list.record(link, at: old)
        let moved = try write("moved.png")
        list.record(moved, at: old)
        try FileManager.default.moveItem(at: moved, to: folder.appendingPathComponent("renamed.png"))
        let edited = try write("edited.png")
        list.record(edited, at: old)
        try Data("modified".utf8).write(to: edited)
        let replaced = try write("replaced.png")
        list.record(replaced, at: old)
        try Data("new file".utf8).write(to: replaced, options: .atomic)
        let original = try write("original.png")
        list.record(original, at: old)
        #expect(purge(1) == [original.path])
    }

    @Test func disabledOrInvalidPeriodsKeepCopiesAndFailedTrashRetries() throws {
        let file = try write("copy.png")
        copies.record(file, at: old)
        for days in [0, -1, 2] { #expect(purge(days).isEmpty) }
        #expect(purge(7, succeeds: false) == [file.path])
        #expect(purge(7) == [file.path])
    }

    @Test func forgettingClearsTrackingWithoutRemovingFiles() throws {
        let file = try write("copy.png")
        let list = copies
        list.record(file, at: old)
        let pending = try write("pending.png")
        let save = try #require(list.prepare(pending, at: old))
        list.forget()
        save(pending)
        #expect(purge(1).isEmpty)
        #expect(try Data(contentsOf: file) == Data("original".utf8))
    }
}
