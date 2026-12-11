import Foundation

public enum Grouper {
    /// Items further apart than this start a new set.
    public static let maxGap: TimeInterval = 120
    /// A clipboard copy and a saved file of the same capture arrive within this window.
    public static let duplicateWindow: TimeInterval = 5
    /// Used items are cleared after this long.
    public static let usedLifetime: TimeInterval = 24 * 60 * 60

    /// A set stays in the shelf's main list this long after its newest item arrived.
    public static let currentWindow: TimeInterval = 20 * 60

    /// A used set stays in the main list this long after its last use, in case it is wanted
    /// again right away, such as for a second drop.
    public static let reuseWindow: TimeInterval = 120

    /// True while a set belongs in the main list: recent, and either not used yet or used
    /// only moments ago. Older sets, and sets used a while back, fold away so the shelf
    /// stays short.
    public static func isCurrent(_ set: ShelfSet, now: Date) -> Bool {
        guard now.timeIntervalSince(set.newest) <= currentWindow else { return false }
        guard set.isUsed, let lastUse = set.items.compactMap(\.usedAt).max() else { return true }
        return now.timeIntervalSince(lastUse) <= reuseWindow
    }

    /// Groups items into sets, oldest first.
    ///
    /// An item joins the previous set when it is the same type of thing (capture or file),
    /// arrived within `maxGap` of the set's newest item, and nothing in that set was used or
    /// marked up before it arrived. A set you already dragged out, or put notes on, stays
    /// closed, so the next capture shows as a new set at the top.
    public static func sets(from items: [ShelfItem]) -> [ShelfSet] {
        var result: [ShelfSet] = []
        for item in items.sorted(by: { $0.createdAt < $1.createdAt }) {
            if let last = result.last, joins(item, last) {
                result[result.count - 1].items.append(item)
            } else {
                result.append(ShelfSet(items: [item]))
            }
        }
        return result
    }

    private static func joins(_ item: ShelfItem, _ set: ShelfSet) -> Bool {
        guard item.source.isCapture == set.isCapture else { return false }
        guard item.createdAt.timeIntervalSince(set.newest) <= maxGap else { return false }
        let closedBeforeArrival = set.items.contains { earlier in
            [earlier.usedAt, earlier.markedUpAt].contains { $0.map { $0 <= item.createdAt } ?? false }
        }
        return !closedBeforeArrival
    }

    /// True when `a` and `b` are the same capture: one from the clipboard, one saved to a
    /// folder, same pixel size, moments apart.
    public static func isSameCapture(_ a: ShelfItem, _ b: ShelfItem) -> Bool {
        let sources: Set<ShelfItem.Source> = [a.source, b.source]
        guard sources == [.clipboard, .screenshotFolder] else { return false }
        guard let aw = a.pixelWidth, let ah = a.pixelHeight, aw == b.pixelWidth, ah == b.pixelHeight
        else { return false }
        return abs(a.createdAt.timeIntervalSince(b.createdAt)) <= duplicateWindow
    }

    /// Items that were never used are cleared this long after they arrived, so the shelf
    /// does not fill up with captures nobody came back for.
    public static let unusedLifetime: TimeInterval = 7 * 24 * 60 * 60

    /// True when an item is old enough to clear: a day after its use, or a week after it
    /// arrived when it was never used.
    public static func isExpired(_ item: ShelfItem, now: Date) -> Bool {
        guard let usedAt = item.usedAt else { return now.timeIntervalSince(item.createdAt) > unusedLifetime }
        return now.timeIntervalSince(usedAt) > usedLifetime
    }
}

/// Items that arrived together and are dragged as one.
public struct ShelfSet: Identifiable, Hashable, Sendable {
    public var items: [ShelfItem]

    /// The first item's id, so a set keeps its identity as it grows.
    public var id: UUID { items[0].id }
    public var isCapture: Bool { items[0].source.isCapture }
    public var newest: Date { items[items.count - 1].createdAt }
    /// A set is used once every item in it has been used.
    public var isUsed: Bool { items.allSatisfy { $0.usedAt != nil } }
}
