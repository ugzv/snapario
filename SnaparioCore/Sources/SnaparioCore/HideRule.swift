import Foundation

/// A site or app whose captures are hidden as soon as they are taken.
public struct HideRule: Codable, Hashable, Sendable, Identifiable {
    public enum Source: Codable, Hashable, Sendable {
        /// An app, by its bundle identifier.
        case app(String)
        /// A site, by its host without "www.".
        case site(String)
    }

    public var source: Source
    /// What the shelf calls it, such as "Slack" or "mail.google.com".
    public var name: String
    /// What is hidden: private details, other people's names, or both.
    public var levels: Levels

    public var id: Source { source }

    public struct Levels: OptionSet, Codable, Hashable, Sendable {
        public let rawValue: Int
        public init(rawValue: Int) { self.rawValue = rawValue }
        public static let details = Levels(rawValue: 1)
        public static let people = Levels(rawValue: 2)
    }

    public init(source: Source, name: String, levels: Levels) {
        self.source = source
        self.name = name
        self.levels = levels
    }

    /// The source a rule made from this item would name: the site when the item shows one,
    /// or else its app. Nil when neither is known.
    public static func source(of item: ShelfItem) -> (source: Source, name: String)? {
        if let host = item.sourceHost { return (.site(host.lowercased()), host) }
        if let app = item.sourceBundleID { return (.app(app), item.sourceApp ?? app) }
        return nil
    }
}

public extension [HideRule] {
    /// What to hide in a capture from this app showing this site, or empty for nothing.
    ///
    /// A browser whose site could not be read may be showing any of the chosen sites, so
    /// it gets what they all ask for: hiding too much is one click to undo, and a picture
    /// already sent is not.
    func levels(app: String?, site: String?, isBrowser: Bool) -> HideRule.Levels {
        reduce(into: HideRule.Levels()) { levels, rule in
            switch rule.source {
            case .app(let id) where id == app: levels.formUnion(rule.levels)
            // Only a browser shows a site, which keeps this in step with `mightCover`.
            case .site(let host) where isBrowser && site.map({ $0.lowercased() == host.lowercased() }) ?? true:
                levels.formUnion(rule.levels)
            default: break
            }
        }
    }

    /// True when a capture from this app could fall under a rule, as far as is known before
    /// the site it shows has been read. Such a capture waits before it is copied.
    func mightCover(app: String?, isBrowser: Bool) -> Bool {
        contains { rule in
            switch rule.source {
            case .app(let id): id == app
            case .site: isBrowser
            }
        }
    }

    /// True for a recording from a source set to be hidden. Video cannot be covered, so
    /// such a recording is not given to an agent.
    func withholds(_ item: ShelfItem, isBrowser: Bool) -> Bool {
        item.kind == .video && !levels(app: item.sourceBundleID, site: item.sourceHost, isBrowser: isBrowser).isEmpty
    }

    /// The rules with one level of a source switched on or off. A rule left with nothing to
    /// hide is dropped.
    func setting(_ level: HideRule.Levels, on: Bool, for source: HideRule.Source, named name: String) -> [HideRule] {
        var rule = first { $0.source == source } ?? HideRule(source: source, name: name, levels: [])
        if on { rule.levels.insert(level) } else { rule.levels.remove(level) }
        return filter { $0.source != source } + (rule.levels.isEmpty ? [] : [rule])
    }
}
