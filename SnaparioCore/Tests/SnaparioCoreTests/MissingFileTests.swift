import Foundation
import SnaparioCore
import Testing

/// Items on a USB drive left the shelf for good, notes and all, as soon as it was unplugged.
@Test func onlyAFileWhoseDriveIsThereIsGone() throws {
    let files = FileManager.default
    let folder = files.temporaryDirectory.appendingPathComponent("missing-\(UUID().uuidString)", isDirectory: true)
    try files.createDirectory(at: folder, withIntermediateDirectories: true)
    defer { try? files.removeItem(at: folder) }
    let kept = folder.appendingPathComponent("kept.png")
    try Data([1]).write(to: kept)
    #expect(!MissingFile.isGone(kept))
    #expect(MissingFile.isGone(folder.appendingPathComponent("deleted.png")))
    #expect(MissingFile.isGone(folder.appendingPathComponent("deleted folder/a/b.png")))

    let drive = URL(fileURLWithPath: "/Volumes/Not here \(UUID().uuidString)", isDirectory: true)
    #expect(!MissingFile.isGone(drive.appendingPathComponent("a.png")))
    #expect(!MissingFile.isGone(drive.appendingPathComponent("folder/a.png")))
    let link = folder.appendingPathComponent("Downloads")
    try files.createSymbolicLink(at: link, withDestinationURL: drive)
    #expect(!MissingFile.isGone(link.appendingPathComponent("a.png")))
    #expect(!MissingFile.isGone(link.appendingPathComponent("folder/a.png")))
}
