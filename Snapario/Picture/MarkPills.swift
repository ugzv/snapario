import SnaparioCore
import SwiftUI

// The choices of the marking tools, the same while capturing and in the editor.

/// Shows what color marks get. A click brings out the colors, which take the place of the hint.
struct ColorPill: View {
    let ink: Int?
    /// The color that stands out from the picture.
    let clearest: NSColor
    let onOpen: () -> Void

    var body: some View {
        Button(action: onOpen) {
            HStack(spacing: 5) {
                Circle().fill(Color(nsColor: ink.map(NoteLayout.color) ?? clearest))
                    .overlay { Circle().strokeBorder(.white, lineWidth: 1) }
                    .frame(width: 11, height: 11)
                Text("Color")
            }
        }
        .buttonStyle(.pill)
        .help("Choose the color of the marks")
        .checkpoint("Color")
    }
}

/// The colors to mark with. Auto is the one that stands out from the picture.
struct ColorRow: View {
    let ink: Int?
    let clearest: NSColor
    let onColor: (Int?) -> Void

    private static let names = ["Red", "Blue", "Purple", "Green", "Pink"]

    var body: some View {
        HStack(spacing: 8) {
            swatch(clearest, name: "Auto", letter: "A", on: ink == nil) { onColor(nil) }
            ForEach(Array(zip(Marker.palette, Self.names)), id: \.0) { color, name in
                swatch(NoteLayout.color(color), name: name, on: ink == color) { onColor(color) }
            }
        }
    }

    private func swatch(_ color: NSColor, name: String, letter: String = "", on: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Circle().fill(Color(nsColor: color))
                .overlay { Text(letter).font(.system(size: 10, weight: .bold)).foregroundStyle(.white) }
                .frame(width: 16, height: 16)
                .padding(3)
                .overlay { Circle().strokeBorder(.primary, lineWidth: on ? 1.5 : 0) }
                .contentShape(.circle)
        }
        .buttonStyle(.plain)
        .help(name)
        .accessibilityLabel(name)
        .accessibilityAddTraits(on ? .isSelected : [])
        .checkpoint("Color \(name)")
    }
}

struct HighlightPill: View {
    let on: Bool
    let action: () -> Void

    var body: some View {
        Button("Highlight", systemImage: "highlighter", action: action)
            .buttonStyle(.pill(tinted: on))
            .help(on ? "Draw a box around things" : "Color things in, like a marker pen")
            .checkpoint("Highlight")
    }
}

struct NumbersPill: View {
    let on: Bool
    let action: () -> Void

    var body: some View {
        Button("Numbers", systemImage: "number", action: action)
            .buttonStyle(.pill(tinted: on))
            .help(on ? "Leave out the numbers" : "Number the marks")
            .checkpoint("Numbers")
    }
}

/// Covers what is hidden so it shows, in place of leaving no trace of it.
struct CoverPill: View {
    let on: Bool
    let action: () -> Void

    var body: some View {
        Button("Just Cover", systemImage: "square.grid.3x3.fill", action: action)
            .buttonStyle(.pill(tinted: on))
            .help(on ? "Leave no trace, as if it was never there" : "Show that something was hidden")
            .checkpoint("Just Cover")
    }
}

/// The pencil's line under way. Held still at its end, a rough line or circle becomes a clean
/// one; going on from there takes that back.
final class PencilLine {
    private var points: [CGPoint] = []
    private var tidied: [CGPoint]?
    private var holding: Task<Void, Never>?
    /// The line as it would be left now.
    var line: [CGPoint] { tidied ?? points }
    /// Whether it went far enough to be a line and not a click.
    var isLine: Bool { let box = Pencil.bounds(of: line); return max(box.width, box.height) >= MarkupModel.shortestDrag }

    func begin(at point: CGPoint) {
        stop()
        (points, tidied) = ([point], nil)
    }

    func stop() { holding?.cancel() }

    /// `onTidy` is called when holding still made it clean.
    func move(to point: CGPoint, in picture: CGRect, tidying: Bool, onTidy: @escaping () -> Void) {
        guard let last = points.last else { return }
        let point = CGPoint(x: min(max(point.x, picture.minX), picture.maxX), y: min(max(point.y, picture.minY), picture.maxY))
        let moved = hypot(point.x - last.x, point.y - last.y)
        if tidied != nil {
            guard moved > 12 else { return }
            tidied = nil
        }
        guard moved >= 1.5 else { return }
        points.append(point)
        stop()
        guard tidying else { return }
        holding = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(380))
            guard !Task.isCancelled, let self, let clean = Pencil.tidied(points) else { return }
            tidied = clean
            onTidy()
        }
    }
}
