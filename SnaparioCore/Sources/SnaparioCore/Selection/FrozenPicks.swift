import CoreGraphics

/// Several things picked from one frozen screen, to be captured together. All rectangles are in the frozen display's local, top-left coordinate space.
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
