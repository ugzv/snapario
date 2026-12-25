import Foundation

/// Only controls automatic presentation. Quiet arrivals still belong on the shelf.
public enum ShelfOpening: String, Sendable {
    case all, captures, snapario, manual

    public func shows(_ source: ShelfItem.Source) -> Bool {
        switch self {
        case .all: true
        case .captures: source.isCapture
        case .snapario: source == .snapario
        case .manual: false
        }
    }
}

public enum Grouper {
    /// Items further apart than this start a new set.
    public static let maxGap: TimeInterval = 120
    /// A clipboard copy and a saved file of the same capture arrive within this window.
    public static let duplicateWindow: TimeInterval = 5
    /// Used items are cleared after this long.
    public static let usedLifetime: TimeInterval = 24 * 60 * 60

    /// A set counts as fresh this long after its newest item arrived.
    public static let currentWindow: TimeInterval = 20 * 60

    /// A used set still counts as fresh this long after its last use, in case it is wanted again
    /// right away, such as for a second drop.
    public static let reuseWindow: TimeInterval = 120

    /// True while a set is fresh: recent, and either not used yet or used only moments ago.
    /// Never changes how a set looks or where it stands in the list.
    public static func isCurrent(_ set: ShelfSet, now: Date) -> Bool {
        if set.isPinned { return true }
        guard now.timeIntervalSince(set.newest) <= currentWindow else { return false }
        guard set.isUsed, let lastUse = set.items.compactMap(\.usedAt).max() else { return true }
        return now.timeIntervalSince(lastUse) <= reuseWindow
    }

    /// Fast captures can span apps. Three within this interval, or a switch of source,
    /// make the run a set of its own even if older shots came from the same app.
    static let burstWindow: TimeInterval = 10

    /// Groups items into sets, oldest first. A drag or edit closes a set to later arrivals.
    public static func sets(from items: [ShelfItem]) -> [ShelfSet] {
        let ordered = items.sorted { $0.createdAt < $1.createdAt }
        guard ordered.contains(where: { $0.setID != nil }) else { return automatic(ordered) }
        var groups: [UUID: [ShelfItem]] = [:]
        var result: [ShelfSet] = []
        var start = 0
        for (i, item) in ordered.enumerated() {
            guard let id = item.setID else { continue }
            result += automatic(Array(ordered[start..<i]))
            groups[id, default: []].append(item)
            start = i + 1
        }
        result += automatic(Array(ordered[start...]))
        result += groups.values.map { ShelfSet(items: $0) }
        return result.sorted { $0.newest < $1.newest }
    }

    private static func automatic(_ ordered: [ShelfItem]) -> [ShelfSet] {
        var result: [ShelfSet] = []
        var start = 0, run = 0
        var burst = false
        func closingTime(_ time: Date, _ item: ShelfItem) -> Date {
            min(time, item.usedAt ?? .distantFuture, item.markedUpAt ?? .distantFuture)
        }
        var closes = Date.distantFuture
        for i in ordered.indices.dropFirst() {
            let item = ordered[i], previous = ordered[i - 1]
            let gap = item.createdAt.timeIntervalSince(previous.createdAt)
            closes = closingTime(closes, previous)

            if item.source.isCapture != previous.source.isCapture || gap > maxGap || closes <= item.createdAt
                || (previous.pinned == true) != (item.pinned == true) {
                run = i
                burst = false
            } else if !item.source.isCapture {
                continue
            } else if gap > burstWindow {
                run = i
                let split = burst || !related(previous, item)
                burst = false
                if !split { continue }
            } else {
                let three = i - run >= 2 && item.createdAt.timeIntervalSince(ordered[i - 2].createdAt) <= burstWindow
                burst = burst || three || differentSources(previous, item)
                // A burst can become clear on its second or third shot. Split at
                // the pause before it, keeping every shot since then together.
                if !burst || run == start { continue }
            }
            result.append(ShelfSet(items: Array(ordered[start..<run])))
            start = run
            // A use or edit on the old set must not close the new one.
            closes = ordered[start..<i].reduce(Date.distantFuture, closingTime)
        }
        if start < ordered.count { result.append(ShelfSet(items: Array(ordered[start...]))) }
        return result
    }

    private static func related(_ a: ShelfItem, _ b: ShelfItem) -> Bool {
        if let one = a.project, let two = b.project { return one == two }
        return !differentSources(a, b)
    }

    /// Offer to combine nearby finished runs without changing them under the pointer.
    public static func suggestsMerge(_ earlier: [ShelfItem], with later: [ShelfItem]) -> Bool {
        guard let a = earlier.last, let b = later.first, a.createdAt < b.createdAt,
              b.createdAt.timeIntervalSince(a.createdAt) <= currentWindow,
              (earlier + later).allSatisfy({ $0.source.isCapture && $0.usedAt == nil && $0.markedUpAt == nil }),
              a.sourceApp != nil || a.sourceHost != nil || a.project != nil else { return false }
        return related(a, b)
    }

    /// Suggestions may cross interruptions, but cannot take apart a fixed set
    /// or use a private picture as evidence about another screenshot.
    public static func taskCandidates(_ sets: [ShelfSet], now: Date) -> [ShelfSet] {
        func eligible(_ set: ShelfSet) -> Bool {
            !set.items.isEmpty && now.timeIntervalSince(set.newest) <= currentWindow
                && set.items.allSatisfy {
                    $0.source.isCapture && $0.kind == .image && !$0.keepsWordsIn && $0.pinned != true
                        && $0.setID == nil && $0.usedAt == nil && $0.markedUpAt == nil
                }
        }
        guard let latest = sets.last, eligible(latest), let shot = latest.items.last else { return [] }
        let earlier = sets.dropLast().filter { group in
            guard eligible(group), let previous = group.items.last, differentSources(previous, shot) else { return false }
            return Set((group.items + latest.items).compactMap(\.project)).count <= 1
        }
        return earlier.isEmpty ? [] : Array(earlier.suffix(4)) + [latest]
    }

    /// Reject stale or inconsistent choices. Keep chronological order even if
    /// the suggested indices arrived in another order.
    public static func taskProposal(_ candidates: [ShelfSet], earlierIndices: [Int]) -> [ShelfItem]? {
        let indices = Set(earlierIndices)
        guard !indices.isEmpty, indices.allSatisfy({ candidates.dropLast().indices.contains($0) }),
              let latest = candidates.last else { return nil }
        let chosen = candidates.dropLast().enumerated().filter { indices.contains($0.offset) }.map(\.element) + [latest]
        let items = chosen.flatMap(\.items)
        guard Set(items.compactMap(\.project)).count <= 1,
              taskCandidates(chosen, now: latest.newest) == chosen else { return nil }
        return items
    }

    /// The same, for an answer that took time. The sets asked about must still be the ones there are
    /// `now`, and all may still be compared. What else was noted on them meanwhile does not matter.
    public static func taskProposal(_ asked: [ShelfSet], now: [ShelfSet], earlierIndices: [Int]) -> [ShelfItem]? {
        guard asked.map({ $0.items.map(\.id) }) == now.map({ $0.items.map(\.id) }) else { return nil }
        return taskProposal(now, earlierIndices: earlierIndices)
    }

    /// Two takes of the same view. An app name or matching dimensions alone isn't enough.
    public static func sameFrame(_ a: ShelfItem, _ b: ShelfItem) -> Bool {
        guard a.kind == .image, b.kind == .image, a.source.isCapture, b.source.isCapture,
              !differentSources(a, b), related(a, b) else { return false }
        if let window = a.capturedWindow { return window == b.capturedWindow }
        guard b.capturedWindow == nil, let left = a.capturedArea, let right = b.capturedArea else { return false }
        return left == right
    }

    private static func differentSources(_ a: ShelfItem, _ b: ShelfItem) -> Bool {
        if let one = a.sourceHost, let two = b.sourceHost { return one.lowercased() != two.lowercased() }
        if let one = a.sourceBundleID, let two = b.sourceBundleID { return one != two }
        return a.sourceApp != b.sourceApp
    }

    /// Hide only redundant thumbnails, never files. Compare each neighbour with
    /// the visible one so gradual changes cannot disappear into the stack.
    public static func stacked(_ items: [ShelfItem], samples: [UUID: [UInt8]]) -> Set<UUID> {
        var kept: ShelfItem?
        var folded = Set<UUID>()
        for item in items.reversed() {
            guard item.canStack, let other = kept, other.canStack, !differentSources(item, other),
                  item.pixelWidth == other.pixelWidth, item.pixelHeight == other.pixelHeight,
                  let a = samples[item.id], let b = samples[other.id], !a.isEmpty, a.count == b.count else {
                kept = item
                continue
            }
            var difference = 0
            for (p, q) in zip(a, b) { difference += abs(Int(p) - Int(q)) }
            if difference <= a.count * 2 { folded.insert(item.id) }
            else { kept = item }
        }
        return folded
    }

    /// True when `a` and `b` may be the same capture: one from the clipboard, one saved to a
    /// folder, same pixel size, moments apart. Two screenshots of the whole screen fit that too,
    /// so compare them with `CGImage.looksSame` before either is let go.
    public static func mayBeSameCapture(_ a: ShelfItem, _ b: ShelfItem) -> Bool {
        let sources: Set<ShelfItem.Source> = [a.source, b.source]
        guard sources == [.clipboard, .screenshotFolder] else { return false }
        guard let aw = a.pixelWidth, let ah = a.pixelHeight, aw == b.pixelWidth, ah == b.pixelHeight
        else { return false }
        return abs(a.createdAt.timeIntervalSince(b.createdAt)) <= duplicateWindow
    }

    /// Items that were never used are cleared this long after they arrived, so the shelf
    /// does not fill up with captures nobody came back for.
    public static let unusedLifetime: TimeInterval = 7 * 24 * 60 * 60

    /// Smart cleanup uses separate lifetimes. A fixed period restarts on each use.
    public static func isExpired(_ item: ShelfItem, now: Date, keepDays: Int = 0) -> Bool {
        if item.pinned == true || keepDays == -1 { return false }
        let lifetime: TimeInterval = switch keepDays {
        case 7, 30, 90: TimeInterval(keepDays) * 86_400
        default: item.usedAt == nil ? unusedLifetime : usedLifetime
        }
        return now.timeIntervalSince(item.usedAt ?? item.createdAt) > lifetime
    }
}

/// Items that arrived together and are dragged as one.
public struct ShelfSet: Identifiable, Hashable, Sendable {
    public var items: [ShelfItem]

    /// The first item's id, so a set keeps its identity as it grows.
    public var id: UUID { items[0].id }
    public var isCapture: Bool { items[0].source.isCapture }
    public var isPinned: Bool { items.contains { $0.pinned == true } }
    public var newest: Date { items[items.count - 1].createdAt }
    /// A set is used once every item in it has been used.
    public var isUsed: Bool { items.allSatisfy { $0.usedAt != nil } }
}

public extension ShelfItem {
    var canStack: Bool {
        source.isCapture && kind == .image && !keepsWordsIn && (markers ?? []).isEmpty
            && pixelWidth != nil && pixelHeight != nil
    }
}
