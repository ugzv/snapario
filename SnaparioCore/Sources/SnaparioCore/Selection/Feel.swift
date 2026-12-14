import CoreGraphics
import Foundation

/// When the trackpad gives a tap while something is picked. A tap says "this is it", so it is
/// rare: once for each thing, and never for a guess.
public struct Feel: Sendable {
    private var felt: [CGRect] = []
    private var last = -TimeInterval.infinity

    public init() {}

    /// Whether to tap now that the selection has come to `rect`. A step asked for with the wheel
    /// or a key taps each time.
    public mutating func taps(on rect: CGRect, at time: TimeInterval, stepped: Bool = false) -> Bool {
        let known = felt.contains { $0.isClose(to: rect, within: 4) }
        if !known { felt.append(rect) }
        guard stepped || !known, time - last >= (stepped ? 0.08 : 0.25) else { return false }
        last = time
        return true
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
