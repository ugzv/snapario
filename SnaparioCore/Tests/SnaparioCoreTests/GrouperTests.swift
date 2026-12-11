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

private let gap = Grouper.maxGap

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
]

@Test("Grouping splits and joins sets at the right places", arguments: groupingCases)
func grouping(name: String, items: [ShelfItem], expected: [Int]) {
    #expect(Grouper.sets(from: items).map(\.items.count) == expected, "\(name)")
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
    #expect(Grouper.isSameCapture(a, b) == expected, "\(name)")
}

/// Prevents: old sets crowding the main list, fresh sets being folded away, or a set
/// vanishing the moment it is dropped when it may be wanted for a second drop.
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
