import Foundation

/// Only explicitly corrected and accepted picks count. The caller supplies an
/// opaque app/site identifier. No text, screen coordinates or pictures are saved.
public struct PickHistory: Codable, Sendable {
    public static let lifetime: TimeInterval = 30 * 24 * 60 * 60
    private struct Entry: Codable, Sendable {
        var offset: Int
        var confirmed: Bool
        var date: Date
    }
    private var entries: [String: Entry] = [:]
    public init() {}
    public var isEmpty: Bool { entries.isEmpty }

    public func hasSource(startingWith prefix: String) -> Bool {
        entries.keys.contains { $0.hasPrefix(prefix) }
    }

    public struct Choice: Equatable, Sendable {
        fileprivate let shape: String
        fileprivate let offset: Int

        /// The last candidate is the window. It always needs an explicit choice.
        public init?(_ levels: [ScreenBox], selected: Int) {
            guard levels.count > 2, selected >= 0, selected < levels.count - 1 else { return nil }
            let base = SmartSelect.likely(levels)
            guard base < levels.count - 1 else { return nil }
            offset = selected - base
            let shapes = levels.dropLast().map { box in
                let h = box.rect.height
                let size = h <= 26 ? "line" : h <= 68 ? "row" : h <= 230 ? "block" : "panel"
                let aspect = box.rect.width > h * 3 ? "wide" : box.rect.width < h ? "tall" : "square"
                return "\(box.kind).\(size).\(aspect)"
            }
            shape = "\(base)/" + shapes.joined(separator: "/")
        }
    }

    public mutating func learn(_ choice: Choice, source: String, now: Date = Date()) {
        entries = entries.filter { now.timeIntervalSince($0.value.date) < Self.lifetime }
        let key = source + "/" + choice.shape
        guard choice.offset != 0 else { entries[key] = nil; return }
        let confirmed = entries[key]?.offset == choice.offset
        entries[key] = Entry(offset: choice.offset, confirmed: confirmed, date: now)
        if entries.count > 200, let oldest = entries.min(by: { $0.value.date < $1.value.date }) {
            entries[oldest.key] = nil
        }
    }

    public func preferred(_ levels: [ScreenBox], source: String, now: Date = Date()) -> Int? {
        guard !entries.isEmpty, levels.count > 2 else { return nil }
        let base = SmartSelect.likely(levels)
        guard let shape = Choice(levels, selected: base)?.shape, let entry = entries[source + "/" + shape],
              entry.confirmed, now.timeIntervalSince(entry.date) < Self.lifetime,
              (-base..<(levels.count - 1 - base)).contains(entry.offset) else { return nil }
        return base + entry.offset
    }
}

/// All rectangles are in the frozen display's local, top-left coordinate space.
public struct FrozenPicks {
    public enum Source: Equatable {
        case window(UInt32)
        case element(UInt32)

        public var id: UInt32 {
            switch self { case .window(let id), .element(let id): id }
        }
    }

    public struct Pick: Equatable {
        public let source: Source?
        public let screen: UInt32
        public let rect: CGRect
        public let radius: CGFloat?
        public let frame: CaptureFrame?
        public let correction: PickHistory.Choice?
    }
    public private(set) var items: [Pick] = []
    public init() {}

    public mutating func toggle(screen: UInt32, rect: CGRect, radius: CGFloat? = nil, frame: CaptureFrame? = nil, source: Source? = nil, correction: PickHistory.Choice? = nil) {
        guard !rect.isEmpty, !rect.isInfinite else { return }
        if let index = items.firstIndex(where: { $0.screen == screen && $0.rect == rect }) {
            items.remove(at: index)
        } else {
            items.append(Pick(source: source, screen: screen, rect: rect, radius: radius, frame: frame, correction: correction))
        }
    }

    public mutating func undo() { _ = items.popLast() }
}
