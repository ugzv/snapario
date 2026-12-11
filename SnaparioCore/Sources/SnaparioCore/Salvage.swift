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
