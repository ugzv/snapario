import Foundation

/// One entry of a saved list, empty when it cannot be read.
private struct Entry<Value: Decodable>: Decodable {
    let value: Value?
    init(from decoder: Decoder) { value = try? Value(from: decoder) }
}

public extension Array where Element: Decodable {
    /// A saved list, read entry by entry, so one that cannot be read does not take the rest
    /// with it. `complete` is false when anything was left behind, which the next save would
    /// write over.
    static func salvaged(from data: Data) -> (kept: [Element], complete: Bool) {
        guard let entries = try? JSONDecoder().decode([Entry<Element>].self, from: data) else { return ([], false) }
        let kept = entries.compactMap(\.value)
        return (kept, kept.count == entries.count)
    }
}

/// A file a list is kept in. It tells one that is not there from one that cannot be read, so
/// that a save never writes over something nobody has seen.
public struct SavedFile: Sendable {
    public let url: URL
    /// True when the file was there at the last read and could not be opened.
    public private(set) var isUnreadable = false

    public init(_ url: URL) { self.url = url }

    /// The bytes, or nil when there are none or they cannot be read.
    public mutating func read() -> Data? {
        do {
            let data = try Data(contentsOf: url)
            isUnreadable = false
            return data
        } catch {
            isUnreadable = (error as? CocoaError)?.code != .fileReadNoSuchFile
            return nil
        }
    }

    /// The list in it. `complete` is false when something in it could not be read.
    public mutating func list<Element: Decodable>() -> (kept: [Element], complete: Bool) {
        guard let data = read() else { return ([], !isUnreadable) }
        return [Element].salvaged(from: data)
    }

    /// Saves the bytes. A file that could not be read is moved aside first, and nothing is
    /// written while it cannot be moved. False when the bytes were not saved.
    @discardableResult
    public mutating func write(_ data: Data) -> Bool {
        if isUnreadable {
            let files = FileManager.default
            guard (try? files.moveItem(at: url, to: aside)) != nil || !files.fileExists(atPath: url.path) else { return false }
            isUnreadable = false
        }
        return (try? data.write(to: url, options: .atomic)) != nil
    }

    /// Where a list that could not be read is kept, beside the one in use.
    public var aside: URL {
        URL(fileURLWithPath: url.deletingPathExtension().path + " (" + ShelfItem.timeName("unreadable", at: Date()) + ").json")
    }
}
