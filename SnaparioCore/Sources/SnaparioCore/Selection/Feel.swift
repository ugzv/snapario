import CoreGraphics
import Foundation

/// When the trackpad gives a tap while something is picked. A tap says "this is it": once as a
/// thing is found, once for each change asked for, and once as it is taken.
public struct Feel: Sendable {
    public enum Moment: Sendable {
        /// The hand stopped on a thing, or a drag caught on it.
        case found
        /// The wheel or a key changed the selection.
        case stepped
        /// The button was let go on it.
        case taken
    }

    /// What was felt, and when the selection left it, if it did.
    private var felt: [(rect: CGRect, left: TimeInterval?)] = []
    private var last = -TimeInterval.infinity
    /// A thing left for less than this was only slipped off.
    private static let slip = 1.0

    public init() {}

    /// Whether to tap now that the selection is on `rect`. One refused for coming too soon
    /// after another can be asked for again.
    public mutating func taps(on rect: CGRect, at time: TimeInterval, for moment: Moment) -> Bool {
        let index = felt.firstIndex { $0.rect.isClose(to: rect, within: 4) }
        let known = index.map { felt[$0].left.map { time - $0 < Self.slip } ?? true } ?? false
        if known, let index { felt[index].left = nil }
        let since = time - last
        let taps = switch moment {
        // Shorter than the wait for a hand to stop, so stopping right after a step is felt.
        case .found: !known && since >= 0.13
        case .stepped: since >= 0.08
        // Finding it and taking it in one go is one thing to feel, not two.
        case .taken: since >= (known ? 0.4 : 0.08)
        }
        guard taps else { return false }
        if let index { felt[index].left = nil } else { felt.append((rect, nil)) }
        last = time
        return true
    }

    /// The selection has gone from `rect` to something else, or to nothing.
    public mutating func leaves(_ rect: CGRect, at time: TimeInterval) {
        guard let index = felt.firstIndex(where: { $0.rect.isClose(to: rect, within: 4) }) else { return }
        felt[index].left = time
    }

    /// A drag has begun or ended, so what was felt before can be felt again.
    public mutating func startAgain() { felt = [] }
}

extension SmartSelect {
    /// Whether what is picked was clearly seen: something with an edge, or writing that was read.
    public static func isSure(_ box: ScreenBox) -> Bool {
        box.kind == .surface || box.kind == .picture || box.room != nil
    }
}
