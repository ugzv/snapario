import Foundation
@testable import SnaparioCore
import Testing

/// Downloads came onto the shelf as soon as their name showed up: empty, half written, or twice.
struct ArrivalsTests {
    /// A made-up folder and clock.
    private struct Folder {
        var files: [String: (id: UInt64, size: Int)]
        var open: Set<String> = []
        var asked = 0
        var now = Date(timeIntervalSince1970: 0)
        var arrivals: Arrivals

        init(_ files: [String: (id: UInt64, size: Int)] = [:]) {
            self.files = files
            arrivals = Arrivals(present: files.mapValues(\.id))
        }

        mutating func change() -> [String] {
            arrivals.update(files.mapValues(\.id), now: now).map { "\($0.from) > \($0.to)" }
        }

        mutating func look(after seconds: TimeInterval = 0.3) -> [String] {
            now += seconds
            let (files, open) = (files, open)
            var asked = 0
            defer { self.asked += asked }
            return arrivals.complete(
                now: now, look: { files[$0].map { Arrivals.Look(size: $0.size, modified: .distantPast) } },
                isOpen: { asked += 1; return open.contains($0) })
        }
    }

    @Test(arguments: ["crdownload", "download", "opdownload", "part", "PARTIAL", "tmp"])
    func aBrowsersDownloadLandsOnceItGetsItsName(ending: String) {
        var folder = Folder(["old.pdf": (1, 5)])
        folder.files["a.pdf.\(ending)"] = (2, 50)
        #expect(folder.change() == [] && folder.look() == [] && folder.look() == [])
        #expect(folder.arrivals.nextLook(now: folder.now) == nil)
        folder.files = ["old.pdf": (1, 5), "a.pdf": (2, 90)]
        #expect(folder.change() == [])
        #expect(folder.look() == ["a.pdf"])
        #expect(folder.look() == [])
        #expect(folder.asked == 0)
    }

    @Test func firefoxsEmptyFileWaitsForTheWholeOne() {
        var folder = Folder()
        folder.files = ["a.pdf": (1, 0), "a.x1.pdf.part": (2, 50)]
        _ = folder.change()
        #expect(folder.look() == [] && folder.look() == [] && folder.look(after: 600) == [])
        folder.files = ["a.pdf": (2, 90)]
        #expect(folder.change() == [])
        #expect(folder.look() == ["a.pdf"])
    }

    @Test func aFileWrittenUnderItsOwnNameWaitsUntilItIsLetGo() {
        var folder = Folder()
        folder.files["a.zip"] = (1, 10)
        folder.open = ["a.zip"]
        _ = folder.change()
        #expect(folder.look() == [])
        folder.files["a.zip"]?.size = 20
        #expect(folder.look() == [])
        // It stands still, but someone is still writing it.
        #expect(folder.look() == [])
        folder.open = []
        #expect(folder.look() == ["a.zip"])
    }

    @Test func aFileSomeoneKeepsOpenLandsInTheEnd() {
        var folder = Folder()
        folder.files["a.mov"] = (1, 10)
        folder.open = ["a.mov"]
        _ = folder.change()
        #expect(folder.look() == [] && folder.look(after: 30) == [])
        #expect(folder.arrivals.nextLook(now: folder.now) != nil)
        #expect(folder.look(after: 31) == ["a.mov"])
    }

    @Test func anotherNameIsNoArrival() {
        var folder = Folder(["old.pdf": (1, 5)])
        folder.files = ["new.pdf": (1, 5)]
        #expect(folder.change() == ["old.pdf > new.pdf"])
        #expect(folder.look() == [] && folder.look() == [])
        folder.files["copy.pdf"] = (1, 5)
        // A second name for the same file, with the first still there.
        #expect(folder.change() == [])
        #expect(folder.look() == [] && folder.look() == ["copy.pdf"])
    }

    @Test func aSavedDocumentIsNoArrival() {
        var folder = Folder(["a.docx": (1, 5)])
        folder.files = ["a.docx": (2, 6), "~$a.docx": (3, 1)]
        #expect(folder.change() == [] && folder.look() == [] && folder.look() == [])
    }

    @Test func aFileDeletedAndDownloadedAgainLandsAgain() {
        var folder = Folder()
        for id: UInt64 in [1, 2] {
            folder.files = ["a.pdf": (id, 5)]
            _ = folder.change()
            #expect(folder.look() == [] && folder.look() == ["a.pdf"])
            folder.files = [:]
            #expect(folder.change() == [])
        }
    }
}
