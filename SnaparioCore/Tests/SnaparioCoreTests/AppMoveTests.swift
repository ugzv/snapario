import Foundation
import Testing
@testable import SnaparioCore

/// Guards the move into Applications: what counts as misplaced, and that an older copy is
/// replaced without leaving a half copy behind.
struct AppMoveTests {
    let home = URL(fileURLWithPath: "/Users/someone")

    @Test func applicationsFoldersAreHome() {
        #expect(!AppMove.isMisplaced(URL(fileURLWithPath: "/Applications/Snapario.app"), home: home))
        #expect(!AppMove.isMisplaced(URL(fileURLWithPath: "/Applications/Utilities/Snapario.app"), home: home))
        #expect(!AppMove.isMisplaced(URL(fileURLWithPath: "/Users/someone/Applications/Snapario.app"), home: home))
    }

    @Test func diskImageDownloadsAndTranslocationAreMisplaced() {
        #expect(AppMove.isMisplaced(URL(fileURLWithPath: "/Volumes/Snapario/Snapario.app"), home: home))
        #expect(AppMove.isMisplaced(URL(fileURLWithPath: "/Users/someone/Downloads/Snapario.app"), home: home))
        #expect(AppMove.isMisplaced(URL(fileURLWithPath: "/private/var/folders/x/AppTranslocation/ABC/d/Snapario.app"), home: home))
        // A folder whose name only starts like Applications.
        #expect(AppMove.isMisplaced(URL(fileURLWithPath: "/Applications Old/Snapario.app"), home: home))
    }

    @Test func installReplacesAnOlderCopy() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let app = try makeApp(in: root.appendingPathComponent("Downloads"), version: "new")
        let folder = root.appendingPathComponent("Applications")
        _ = try makeApp(in: folder, version: "old")

        let moved = try AppMove.install(app, into: folder)

        #expect(moved == folder.appendingPathComponent("Snapario.app"))
        #expect(try String(contentsOf: moved.appendingPathComponent("Contents/version"), encoding: .utf8) == "new")
        // Only the app: no draft copy left beside it.
        #expect(try FileManager.default.contentsOfDirectory(atPath: folder.path) == ["Snapario.app"])
    }

    @Test func installDropsQuarantine() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let app = try makeApp(in: root.appendingPathComponent("Downloads"), version: "new")
        let file = app.appendingPathComponent("Contents/version").path
        #expect(setxattr(file, "com.apple.quarantine", "0081;0;x;", 9, 0, 0) == 0)

        let moved = try AppMove.install(app, into: root.appendingPathComponent("Applications"))

        #expect(getxattr(moved.appendingPathComponent("Contents/version").path, "com.apple.quarantine", nil, 0, 0, 0) == -1)
    }

    private func makeApp(in folder: URL, version: String) throws -> URL {
        let app = folder.appendingPathComponent("Snapario.app")
        try FileManager.default.createDirectory(at: app.appendingPathComponent("Contents"), withIntermediateDirectories: true)
        try version.write(to: app.appendingPathComponent("Contents/version"), atomically: true, encoding: .utf8)
        return app
    }
}
