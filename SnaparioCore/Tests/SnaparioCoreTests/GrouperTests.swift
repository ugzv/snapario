import Foundation
import Testing
@testable import SnaparioCore

private let start = Date(timeIntervalSince1970: 1_000_000)

private func item(
    at offset: TimeInterval, _ source: ShelfItem.Source = .clipboard,
    usedAt: TimeInterval? = nil, size: Int? = nil, markedUpAt: TimeInterval? = nil
) -> ShelfItem {
    var item = ShelfItem(
        url: URL(fileURLWithPath: "/tmp/\(offset)-\(source.rawValue).png"), kind: .image,
        source: source, createdAt: start.addingTimeInterval(offset),
        pixelWidth: size, pixelHeight: size,
        usedAt: usedAt.map { start.addingTimeInterval($0) })
    item.markedUpAt = markedUpAt.map { start.addingTimeInterval($0) }
    return item
}

private let gap = Grouper.maxGap, burst = Grouper.burstWindow

private func shot(_ time: TimeInterval, _ app: String = "Dia", site: String? = nil, bundle: String? = nil) -> ShelfItem {
    var shot = item(at: time, .snapario)
    shot.sourceApp = app
    shot.sourceHost = site
    shot.sourceBundleID = bundle
    return shot
}

private let groupingCases: [(String, [ShelfItem], [Int])] = [
    // Prevents: screenshots taken in one burst landing in separate sets.
    ("burst stays together", [item(at: 0), item(at: gap), item(at: gap * 2)], [3]),
    // Prevents: unrelated captures merging into one set.
    ("long pause splits", [item(at: 0), item(at: gap + 1)], [1, 1]),
    // Prevents: a download landing inside a set of screenshots.
    ("captures and files stay apart", [item(at: 0), item(at: 1, .downloads), item(at: 2)], [1, 1, 1]),
    // Prevents: a clipboard copy and a saved screenshot of one burst splitting.
    ("capture sources mix", [item(at: 0), item(at: 1, .screenshotFolder), item(at: 2, .snapario)], [3]),
    // Prevents: a new screenshot joining a set that was already dragged out.
    ("used set stays closed", [item(at: 0, usedAt: 5), item(at: 10)], [1, 1]),
    // Prevents: dragging one item out of a growing set from splitting items that were already in it.
    ("use after arrival keeps the set", [item(at: 0, usedAt: 20), item(at: 10)], [2]),
    // Prevents: a new screenshot landing beside, and after, a picture that already got notes.
    ("marked-up set stays closed", [item(at: 0, markedUpAt: 5), item(at: 10)], [1, 1]),
    ("notes after arrival keep the set", [item(at: 0, markedUpAt: 20), item(at: 10)], [2]),
    // Prevents: arrival order, not time, deciding the sets.
    ("unsorted input", [item(at: gap + 50), item(at: 0), item(at: 10)], [2, 1]),
    ("three quick shots leave older shots behind", [shot(0), shot(45), shot(45 + burst / 2), shot(45 + burst)], [1, 3]),
    ("the window measures all three shots", [shot(0), shot(45), shot(45 + burst / 2), shot(46 + burst)], [4]),
    ("an older edit cannot close the new burst",
     [item(at: 0, markedUpAt: 56), item(at: 45), item(at: 50), item(at: 55), item(at: 60)], [1, 4]),
    ("a fourth quick shot stays in the burst", [shot(0), shot(45), shot(50), shot(55), shot(62)], [1, 4]),
    ("a pause ends a burst", [shot(0), shot(4), shot(9), shot(36)], [3, 1]),
    ("a steady series from one app stays together", [shot(0), shot(24), shot(52)], [3]),
    ("same bundle despite a name change", [shot(0, "A", bundle: "app.a"), shot(40, "B", bundle: "app.a")], [2]),
    ("different apps after a pause", [shot(0), shot(25, "Preview")], [1, 1]),
    ("different sites after a pause", [shot(0, site: "reddit.com"), shot(25, site: "example.com")], [1, 1]),
    ("same site across browsers", [shot(0, site: "Example.com"), shot(30, "Safari", site: "example.com")], [2]),
    ("a fast app switch takes only the recent pair", [shot(0), shot(25), shot(31, "Preview")], [1, 2]),
    ("mixed burst stays together across sites and apps",
     [shot(0, site: "reddit.com"), shot(4, site: "example.com"), shot(8, "Preview"), shot(40, "Preview")], [3, 1]),
    ("a used shot cannot join a burst", [item(at: 0, usedAt: 2), item(at: 3), item(at: 6)], [1, 2]),
    ("downloads keep their own timing", [item(at: 0, .downloads), item(at: 5, .downloads), item(at: 8, .downloads), item(at: 50, .downloads)], [4]),
]

@Test("Grouping splits and joins sets at the right places", arguments: groupingCases)
func grouping(name: String, items: [ShelfItem], expected: [Int]) {
    let result = Grouper.sets(from: items)
    #expect(result.map(\.items.count) == expected, "\(name)")
    #expect(result.flatMap(\.items).map(\.id) == items.sorted { $0.createdAt < $1.createdAt }.map(\.id))
}

@Test("Duplicate detection only matches one capture seen twice", arguments: [
    // Prevents: CleanShot's copy plus saved file showing as two items.
    ("clipboard and file match", item(at: 0, size: 800), item(at: 2, .screenshotFolder, size: 800), true),
    // Prevents: two different screenshots in a quick burst collapsing into one.
    ("different size", item(at: 0, size: 800), item(at: 2, .screenshotFolder, size: 600), false),
    ("two clipboard copies", item(at: 0, size: 800), item(at: 2, size: 800), false),
    ("too far apart", item(at: 0, size: 800), item(at: Grouper.duplicateWindow + 1, .screenshotFolder, size: 800), false),
    ("unknown size", item(at: 0), item(at: 2, .screenshotFolder), false),
])
func duplicates(name: String, a: ShelfItem, b: ShelfItem, expected: Bool) {
    #expect(Grouper.mayBeSameCapture(a, b) == expected, "\(name)")
}

/// Prevents: the menu bar counting old or used sets as waiting, and "Clear Used" appearing
/// the moment a set is dropped, when it may be wanted for a second drop.
@Test func setIsCurrentWhileFreshAndUnusedOrJustUsed() {
    let fresh = ShelfSet(items: [item(at: 0)])
    let used = ShelfSet(items: [item(at: 0, usedAt: 1)])
    let usedTwice = ShelfSet(items: [item(at: 0, usedAt: 1), item(at: 2, usedAt: 100)])
    let halfUsed = ShelfSet(items: [item(at: 0, usedAt: 1), item(at: 2)])
    #expect(Grouper.isCurrent(fresh, now: start.addingTimeInterval(Grouper.currentWindow)))
    #expect(!Grouper.isCurrent(fresh, now: start.addingTimeInterval(Grouper.currentWindow + 1)))
    #expect(Grouper.isCurrent(used, now: start.addingTimeInterval(1 + Grouper.reuseWindow)))
    #expect(!Grouper.isCurrent(used, now: start.addingTimeInterval(2 + Grouper.reuseWindow)))
    // The clock runs from the latest use, so using a set again keeps it at hand longer.
    #expect(Grouper.isCurrent(usedTwice, now: start.addingTimeInterval(100 + Grouper.reuseWindow)))
    #expect(Grouper.isCurrent(halfUsed, now: start.addingTimeInterval(500)))
}

/// Prevents: items being cleared too early, or never leaving the shelf.
@Test func expiryWaitsForTheRightLifetime() {
    let later = start.addingTimeInterval(Grouper.usedLifetime + 10)
    #expect(!Grouper.isExpired(item(at: 0), now: later))
    #expect(!Grouper.isExpired(item(at: 0), now: start.addingTimeInterval(Grouper.unusedLifetime)))
    #expect(Grouper.isExpired(item(at: 0), now: start.addingTimeInterval(Grouper.unusedLifetime + 1)))
    #expect(!Grouper.isExpired(item(at: 0, usedAt: 100), now: later))
    #expect(Grouper.isExpired(item(at: 0, usedAt: 5), now: later))
}

@Test(arguments: [7, 30, 90])
func fixedRetentionCountsFromCreationOrLastUseAndSparesPins(_ days: Int) {
    let deadline = start + TimeInterval(days * 86_400)
    for var capture in [item(at: 0), item(at: -100, usedAt: 0)] {
        #expect(!Grouper.isExpired(capture, now: deadline, keepDays: days))
        #expect(Grouper.isExpired(capture, now: deadline + 1, keepDays: days))
        capture.pinned = true
        #expect(!Grouper.isExpired(capture, now: deadline + 1, keepDays: days))
    }
}

@Test func disablingExpiryKeepsOldUsedAndUnusedCaptures() {
    let later = start + 365 * 86_400
    #expect(!Grouper.isExpired(item(at: 0), now: later, keepDays: -1))
    #expect(!Grouper.isExpired(item(at: 0, usedAt: 5), now: later, keepDays: -1))
}

@Test(arguments: [0, -2, 14])
func smartAndUnknownSettingsKeepSeparateLifetimes(_ days: Int) {
    let later = start + Grouper.usedLifetime + 1
    #expect(Grouper.isExpired(item(at: 0, usedAt: 0), now: later, keepDays: days))
    #expect(!Grouper.isExpired(item(at: 0), now: later, keepDays: days))
    #expect(Grouper.isExpired(item(at: 0), now: start + Grouper.unusedLifetime + 1, keepDays: days))
}

@Test func relatedAppsStayTogetherButDistinctProjectsSplitAfterAPause() {
    var a = shot(0), b = shot(35, "Xcode"), c = shot(68, "Xcode")
    a.project = "North"
    b.project = a.project
    c.project = "South"
    #expect(Grouper.sets(from: [a, b, c]).map(\.items) == [[a, b], [c]])
    #expect(!Grouper.suggestsMerge([a], with: [c]))
    let again = shot(Grouper.maxGap + 20)
    #expect(Grouper.suggestsMerge([a], with: [again]))
    #expect(!Grouper.suggestsMerge([a], with: [item(at: 35, .downloads)]))
}

@Test func manualGroupsDoNotAbsorbOtherCapturesOrChangeTheNewestSet() {
    var a = shot(0), b = shot(50), c = shot(100)
    a.setID = UUID()
    c.setID = a.setID
    #expect(Grouper.sets(from: [a,b,c]).map(\.items) == [[b],[a,c]])
    b.setID = UUID()
    #expect(Grouper.sets(from: [b,c,a]).map(\.items) == [[b],[a,c]])
}

@Test func beforeAndAfterNeedsTheSameSourceAndFrame() {
    var a = shot(0), b = shot(35)
    a.capturedArea = Area(CGRect(x: 120, y: 120, width: 250, height: 100))
    b.capturedArea = a.capturedArea
    #expect(Grouper.sameFrame(a,b))
    b.sourceApp = "Preview"
    #expect(!Grouper.sameFrame(a,b))
    b.sourceApp = a.sourceApp
    b.capturedArea?.x += 40
    #expect(!Grouper.sameFrame(a,b))
}

@Test func pinKeepsUsedCapturesAndStopsNewShotsJoiningThem() {
    var pinned = shot(0)
    pinned.pinned = true
    #expect(Grouper.sets(from: [pinned, shot(1)]).count == 2)
    pinned.usedAt = start
    let later = start.addingTimeInterval(Grouper.unusedLifetime * 2)
    #expect(!Grouper.isExpired(pinned, now: later))
    #expect(Grouper.isCurrent(ShelfSet(items: [pinned]), now: later))
}

@Test func visualStackKeepsDistinctOrAnnotatedShotsAndTheNewestCopy() {
    var first = item(at: 0, size: 400)
    let second = item(at: 1, size: 400), third = item(at: 2, size: 400)
    let samples: [UUID: [UInt8]] = [first.id: [10, 30, 210], second.id: [11, 30, 210], third.id: [88, 42, 155]]
    #expect(Grouper.stacked([first, second, third], samples: samples) == [first.id])
    first.markers = [Marker(x: 0.3, y: 0.5)]
    #expect(Grouper.stacked([first, second, third], samples: samples).isEmpty)
    #expect(Grouper.stacked([second, third], samples: [:]).isEmpty)
}

@Test func taskSuggestionsCanBridgeInterruptionsWithoutCrossingProjectBoundaries() {
    var a = shot(0), b = shot(gap + 1, "Terminal"), c = shot(gap * 2 + 2, "Cursor")
    a.project = "Shop"
    b.project = "Mail"
    c.project = "Shop"
    let sets = Grouper.sets(from: [a, b, c])
    let candidates = Grouper.taskCandidates(sets, now: c.createdAt)
    #expect(candidates.map(\.id) == [a.id, c.id])
    #expect(Grouper.taskCandidates(sets, now: c.createdAt + Grouper.currentWindow + 1).isEmpty)
    c.project = nil
    #expect(Grouper.taskProposal(Grouper.sets(from: [a, b, c]), earlierIndices: [0, 1]) == nil)
    #expect(Grouper.taskProposal(sets, earlierIndices: [2, -1]) == nil)
}

/// The search for private details often ends while the model thinks, and notes that on the
/// picture. The offer was dropped for it.
@Test func aTaskSuggestionOutlivesWhatIsNotedWhileTheModelThinks() {
    var a = shot(0)
    let c = shot(200, "Xcode")
    let asked = Grouper.taskCandidates(Grouper.sets(from: [a, c]), now: c.createdAt)
    func answer(_ items: [ShelfItem]) -> [UUID]? {
        let now = Grouper.taskCandidates(Grouper.sets(from: items), now: c.createdAt)
        return Grouper.taskProposal(asked, now: now, earlierIndices: [0])?.map(\.id)
    }
    a.searched.insert(.details)
    #expect(answer([a, c]) == [a.id, c.id])
    #expect(answer([a, c, shot(400, "Safari")]) == nil)
    a.guarded = true
    #expect(answer([a, c]) == nil)
}

@Test func taskSuggestionsKeepProtectedUsedAndManuallyGroupedPicturesOutOfModelInput() {
    let now = start + gap * 2
    var item = shot(0)
    let fresh = shot(gap * 2, "Terminal")
    func eligible(_ a: ShelfItem) -> Bool {
        !Grouper.taskCandidates(Grouper.sets(from: [a, fresh]), now: now).isEmpty
    }
    #expect(eligible(item))
    item.guarded = true
    #expect(!eligible(item))
    item.guarded = nil
    item.pinned = true
    #expect(!eligible(item))
    item.pinned = nil
    item.setID = UUID()
    #expect(!eligible(item))
    item.setID = nil
    item.usedAt = start
    #expect(!eligible(item))
}

/// A quiet shelf must not pop up for imported items or suppress the captures the user chose.
@Test(arguments: [ShelfItem.Source.snapario, .clipboard, .screenshotFolder, .downloads, .dropped])
func shelfOpensOnlyForChosenSources(_ source: ShelfItem.Source) {
    #expect(ShelfOpening.all.shows(source))
    #expect(ShelfOpening.captures.shows(source) == (source != .downloads && source != .dropped))
    #expect(ShelfOpening.snapario.shows(source) == (source == .snapario))
    #expect(!ShelfOpening.manual.shows(source))
}
