import CoreGraphics
import Foundation

/// How a capture flies to the shelf. Every flight lifts, flies and is set down in the same
/// time; what changes is the one moment on the way that shows what Snapario found, and how
/// heavy the capture feels.
public enum Flight {
    /// The one thing shown on the way. Never two: when several fit, the first in this order.
    public enum Beat: Equatable, Sendable {
        /// Private details are marked where they are.
        case privateDetails
        /// The subject of a photo steps off it.
        case subject
        /// A highlighter runs along the lines that were read.
        case reading
        /// Light runs round the edge in the picture's colours.
        case ring
    }

    /// How the size of a capture makes it move: a button hops, a window glides.
    public enum Weight: Sendable {
        case light, normal, heavy
    }

    /// How much of the show a capture gets, by how many came just before it.
    public enum Calm: Sendable {
        /// The beat, the arc and the landing.
        case full
        /// No beat and a low arc.
        case short
        /// Straight into the cell.
        case slide
    }

    /// At least this many lines make a capture something read, not a thing with a label.
    public static let fewestLines = 2

    public static func beat(privateDetails: Int, subject: Bool, lines: Int) -> Beat {
        if privateDetails > 0 { return .privateDetails }
        if subject { return .subject }
        if lines >= fewestLines { return .reading }
        return .ring
    }

    /// Up to this many square points, a capture is a small thing: a button, an icon, a word.
    static let lightArea: CGFloat = 160 * 160
    /// From this share of the screen, it is a window or the screen itself.
    static let heavyShare: CGFloat = 0.4

    public static func weight(of size: CGSize, on screen: CGSize) -> Weight {
        let area = size.width * size.height
        if area <= lightArea { return .light }
        if area >= screen.width * screen.height * heavyShare { return .heavy }
        return .normal
    }

    /// No flight takes longer than this from lift-off to its cell, so a capture never feels
    /// slower than it did before beats.
    public static let longestGlide = 0.65

    /// Seconds from lift-off to the cell. Longer the farther it goes, or a flight across a
    /// wide screen reads as a jump.
    public static func glide(distance: CGFloat, weight: Weight, calm: Calm) -> Double {
        let far = Double(distance)
        let seconds: Double = switch (calm, weight) {
        case (.slide, _): 0.26 + far / 20_000
        case (.short, _): 0.34 + far / 14_000
        case (.full, .light): 0.32 + far / 12_000
        case (.full, .normal): 0.42 + far / 10_000
        case (.full, .heavy): 0.52 + far / 9_000
        }
        return min(seconds, calm == .full ? longestGlide : 0.45)
    }

    /// How far over the straight line it arcs on the way down into the cell.
    public static func rise(distance: CGFloat, weight: Weight, calm: Calm) -> CGFloat {
        let full = min(150, distance * 0.3)
        return switch (calm, weight) {
        case (.slide, _): 0
        case (.short, _): full * 0.35
        case (.full, .light): full * 0.8
        case (.full, .normal): full
        case (.full, .heavy): full * 0.6
        }
    }
}

/// Counts captures that come one after another, so the first of a run gets the whole flight
/// and those after it get less.
public struct FlightPace: Sendable {
    /// Captures this close together are one run. After a longer pause the show is back.
    public static let runGap: TimeInterval = 20

    private var last: Date?
    private var run = 0

    public init() {}

    public mutating func next(at now: Date = .now) -> Flight.Calm {
        if let last, now.timeIntervalSince(last) < Self.runGap, now >= last { run += 1 } else { run = 1 }
        last = now
        return switch run {
        case 1: .full
        case 2: .short
        default: .slide
        }
    }
}

extension SmartSelect {
    /// The lines of writing in `area`, in reading order: top to bottom, and left to right on
    /// one row. Counted from the area's top left. A paragraph gives its lines, and a line is
    /// given once, not with each of its words.
    public static func lines(in area: CGRect, of boxes: [ScreenBox]) -> [CGRect] {
        let written = boxes.filter { $0.isWriting == true && area.insetBy(dx: -2, dy: -2).contains($0.rect) }.map(\.rect)
        // A paragraph holds lines a good deal lower than itself; a line only its own words.
        let notParagraphs = written.filter { box in
            !written.contains { $0 != box && box.contains($0) && $0.height < box.height * 0.7 }
        }
        var lines: [CGRect] = []
        for box in notParagraphs.sorted(by: { $0.width > $1.width }) where !lines.contains(where: { $0.contains(box) }) {
            lines.append(box)
        }
        // Rows first, each from the left.
        var rows: [[CGRect]] = []
        for line in lines.sorted(by: { $0.minY < $1.minY }) {
            if let last = rows.indices.last, rows[last].contains(where: { abs($0.midY - line.midY) < min($0.height, line.height) / 2 }) {
                rows[last].append(line)
            } else {
                rows.append([line])
            }
        }
        return rows.flatMap { $0.sorted { $0.minX < $1.minX } }.map { $0.offsetBy(dx: -area.minX, dy: -area.minY) }
    }

    /// How much of `area` its largest photo takes, from 0 to 1.
    public static func photoShare(in area: CGRect, of boxes: [ScreenBox]) -> CGFloat {
        guard area.width > 0, area.height > 0 else { return 0 }
        let largest = boxes.filter { $0.kind == .picture }.map { box in
            let shared = box.rect.intersection(area)
            return shared.isNull ? 0 : shared.width * shared.height
        }.max() ?? 0
        return largest / (area.width * area.height)
    }
}
