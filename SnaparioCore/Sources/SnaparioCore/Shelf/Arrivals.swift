import Foundation

/// Tells which files in a watched folder are new and complete. It never touches the disk: the
/// watcher tells it what is in the folder, and it answers what to put on the shelf.
public struct Arrivals {
    /// What can be seen of a file from outside.
    public struct Look: Equatable, Sendable {
        /// In bytes, or for a folder the number of things in it.
        var size: Int
        var modified: Date

        public init(size: Int, modified: Date) {
            (self.size, self.modified) = (size, modified)
        }
    }

    private struct Waiting {
        var id: UInt64
        /// It was written under another name and got this one when it was complete.
        var isRenamed: Bool
        var look: Look?
        var changed: Date
    }

    /// A file that stands still this long is taken as it is, even if a program keeps it open.
    static let patience: TimeInterval = 60

    /// Files that are not new: there from the start, or reported. Each name with its file's number.
    private var known: [String: UInt64]
    private var waiting: [String: Waiting] = [:]
    /// Files seen under the name of something unfinished.
    private var unfinished: Set<UInt64> = []

    /// `present` is what the folder holds now, by name, hidden files included.
    public init(present: [String: UInt64]) {
        known = present.filter { Self.isFinal($0.key) }
        unfinished = Set(present.filter { !Self.isFinal($0.key) }.values)
    }

    /// Browsers write a download under these extensions, then rename it when it is complete.
    private static let partialExtensions: Set = ["crdownload", "download", "opdownload", "part", "partial", "tmp"]

    /// False for a hidden file, a download under way, or a note Office keeps beside an open document.
    static func isFinal(_ name: String) -> Bool {
        !name.hasPrefix(".") && !name.hasPrefix("~$")
            && !partialExtensions.contains((name as NSString).pathExtension.lowercased())
    }

    /// Takes in what the folder holds now. Returns the known files that got another name: they
    /// are no arrivals.
    public mutating func update(_ present: [String: UInt64], now: Date) -> [(from: String, to: String)] {
        let left = Dictionary(known.filter { present[$0.key] == nil }.map { ($0.value, $0.key) }, uniquingKeysWith: { first, _ in first })
        unfinished = unfinished.union(present.filter { !Self.isFinal($0.key) }.values).intersection(present.values)
        var renamed: [(from: String, to: String)] = []
        waiting = waiting.filter { present[$0.key] != nil }
        known = known.filter { present[$0.key] != nil }
        for (name, id) in present.sorted(by: { $0.key < $1.key }) where Self.isFinal(name) {
            if known[name] != nil {
                // Saving a document often puts a new file in the old one's place.
                known[name] = id
            } else if let old = left[id] {
                known[name] = id
                renamed.append((old, name))
            } else if waiting[name]?.id != id {
                // Also when the whole download takes the place of the empty file Firefox starts with.
                waiting[name] = Waiting(id: id, isRenamed: unfinished.contains(id), changed: now)
            }
        }
        return renamed
    }

    /// Looks at the files that are waiting, and returns those that are complete. `isOpen` is only
    /// asked when it matters, since the answer takes long.
    public mutating func complete(now: Date, look: (String) -> Look?, isOpen: (String) -> Bool) -> [String] {
        var ready: [String] = []
        for (name, file) in waiting.sorted(by: { $0.key < $1.key }) {
            guard let seen = look(name) else { continue }
            if seen != file.look {
                waiting[name]?.look = seen
                waiting[name]?.changed = now
            }
            // An empty file is a place held for one that is still coming.
            guard seen.size > 0 else { continue }
            let still = seen == file.look
            guard file.isRenamed || still && (now.timeIntervalSince(file.changed) >= Self.patience || !isOpen(name)) else { continue }
            known[name] = file.id
            waiting[name] = nil
            ready.append(name)
        }
        return ready
    }

    /// How long until the next look, or nil when only a change in the folder can bring news.
    public func nextLook(now: Date) -> TimeInterval? {
        waiting.values.compactMap { file in
            let still = now.timeIntervalSince(file.changed)
            return still > Self.patience ? nil : min(max(still / 2, 0.3), 5)
        }.min()
    }
}
