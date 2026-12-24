import AppKit
import SnaparioCore
import SwiftUI

/// The choices while picking what to capture: a picture or a video, of an area, a window or
/// the whole screen. Each button shows the key that does the same, and the one in force is
/// filled. The one that finishes the job is orange.
struct SelectionBar: View {
    let state: SelectionState
    let onKind: (_ recording: Bool) -> Void
    let onWindowMode: (Bool) -> Void
    let onScreen: () -> Void
    let onScroll: () -> Void
    let onMark: () -> Void
    let onCollect: (Bool) -> Void
    let onSave: () -> Void
    let onCancel: () -> Void

    var body: some View {
        BarGlass {
            if state.batch.collecting {
                let count = state.batch.picks.items.count
                Text("Click or drag to add. Click again to remove.")
                    .font(.callout.weight(.medium)).foregroundStyle(.white).padding(.horizontal, 12)
                Choice("Undo", symbol: "arrow.uturn.backward", key: "⌫", on: false) { state.batch.picks.undo() }
                    .disabled(count == 0)
                if count == 0 {
                    Choice("Back", symbol: "chevron.backward", key: "", on: false) { onCollect(false) }
                } else {
                    Choice("Save \(count)", symbol: "checkmark", key: "↩", on: false, main: true, action: onSave)
                }
            } else {
                Choice("Screenshot", symbol: "camera", key: Shortcut.chosen(.capture)?.label ?? "", on: !state.recording) { onKind(false) }
                Choice("Video", symbol: "video", key: Shortcut.chosen(.record)?.label ?? "", on: state.recording, tint: .red) { onKind(true) }
                BarSeparator()
                Choice("Area", symbol: "rectangle.dashed", key: "click or drag", on: !state.windowMode) { onWindowMode(false) }
                Choice("Window", symbol: "macwindow", key: "hold Space", on: state.windowMode) { onWindowMode(true) }
                Choice("Screen", symbol: "inset.filled.rectangle", key: Shortcut.chosen(state.recording ? .recordScreen : .captureScreen)?.label ?? "", on: false, action: onScreen)
                    // A whole screen has no page to follow.
                    .disabled(state.scrollChosen)
                    .opacity(state.scrollChosen ? 0.35 : 1)
                if state.recording {
                    BarSteps(first: state.windowMode ? "Click a window" : "Click or drag an area", then: "Then press ↩ to start", width: 206)
                } else {
                    Choice("Long Page", symbol: "arrow.down.to.line", key: "S", on: state.scrollChosen, tint: Brand.orange, action: onScroll)
                }
                // In the place of the two buttons it does not go with, so nothing moves.
                if state.scrollChosen {
                    BarSteps(first: state.windowMode ? "Click a window" : "Click or drag", then: AutoScroll.isReady ? "Then it scrolls" : "Then scroll down", width: 136)
                } else if !state.recording {
                    Choice("Several", symbol: "square.stack", key: "⇧ click", on: false) { onCollect(true) }
                    Choice("Mark", symbol: "pencil.and.outline", key: "⌥", on: state.marksNext, action: onMark)
                }
            }
            BarSeparator()
            Choice("Cancel", symbol: "xmark", key: "esc", on: false, action: onCancel)
        } below: {}
    }
}

/// What the bar offers once the pick is made and is being marked.
struct MarkingBar: View {
    let state: SelectionState
    let onStyle: (Marker.Style) -> Void
    let onColor: (Int?) -> Void
    let onNumbers: () -> Void
    let onUndo: () -> Void
    let onDone: () -> Void
    let onCancel: () -> Void

    var body: some View {
        let shape = state.marking?.shape ?? .arrow, numbers = state.marking?.numbers == true
        let clearest = state.marking?.clearest ?? Annotator.markerColor, ink = state.marking?.ink
        let choosing = state.marking?.choosingColor == true
        BarGlass {
            ForEach(Marker.Style.allCases, id: \.self) { style in
                Choice(style.title, symbol: style.icon, key: style == shape.next() ? "tab" : "", on: style == shape, tint: Brand.orange) {
                    onStyle(style)
                }
            }
            Choice("Color", symbol: "circle.fill", key: ink.map(Self.name) ?? "auto", on: choosing, tint: Color(nsColor: ink.map(NoteLayout.color) ?? clearest), ringed: true) {
                state.marking?.choosingColor.toggle()
            }
            BarSeparator()
            Choice("Numbers", symbol: "number", key: numbers ? "on" : "off", on: numbers, tint: Brand.orange, action: onNumbers)
            Choice("Undo", symbol: "arrow.uturn.backward", key: "⌫", on: false, action: onUndo)
                .disabled(state.marking?.marks.isEmpty != false)
                .opacity(state.marking?.marks.isEmpty != false ? 0.35 : 1)
            Choice("Copy", symbol: "checkmark", key: "⌘↩", on: false, main: true, action: onDone)
            // The picture goes with it, so it says so.
            Choice("Discard", symbol: "trash", key: "esc", on: false, action: onCancel)
        } below: {
            // The colours take the place of the hint, so the bar keeps its size.
            ZStack {
                if choosing {
                    HStack(spacing: 8) {
                        Swatch(color: clearest, name: "Auto", letter: "A", on: ink == nil) { onColor(nil) }
                        ForEach(Marker.palette, id: \.self) { color in
                            Swatch(color: NoteLayout.color(color), name: Self.name(of: color).capitalized, on: ink == color) { onColor(color) }
                        }
                    }
                } else {
                    Text(hint(shape)).font(.caption).foregroundStyle(.white.opacity(0.7))
                }
            }
            .frame(height: 24)
        }
    }

    private static func name(of color: Int) -> String {
        let names = ["red", "blue", "purple", "green", "pink"]
        return Marker.palette.firstIndex(of: color).map { names[$0] } ?? "own"
    }

    private func hint(_ shape: Marker.Style) -> String {
        if state.marking?.editing != nil { return "Type a note, or carry on. Tab changes the shape." }
        // How to change a mark, once there is one.
        let first = state.marking?.marks.isEmpty != false
        return switch shape {
        case .arrow: first ? "Click where it should point, or drag there." : "Drag an end to move it."
        case .outline, .highlight: first ? "Click a thing, or drag around it." : "Drag an edge or a corner to change it."
        case .pencil: first ? "Draw, or click a thing to circle it." : "Hold still at the end to tidy a line or circle."
        }
    }
}

/// One colour to mark with.
private struct Swatch: View {
    let color: NSColor
    let name: String
    var letter = ""
    let on: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            Circle().fill(Color(nsColor: color))
                .overlay { Text(letter).font(.system(size: 10, weight: .bold)).foregroundStyle(.white) }
                .frame(width: 18, height: 18)
                .padding(3)
                .overlay { Circle().strokeBorder(.white, lineWidth: on ? 1.5 : 0) }
                .contentShape(.circle)
        }
        .buttonStyle(.plain)
        .help(name)
        .accessibilityLabel(name)
        .accessibilityAddTraits(on ? .isSelected : [])
        .checkpoint("Color \(name)")
    }
}

/// The dark glass both bars sit on, with room for a line under the buttons.
private struct BarGlass<Content: View, Below: View>: View {
    @ViewBuilder let content: Content
    @ViewBuilder let below: Below

    var body: some View {
        VStack(spacing: 5) {
            HStack(spacing: 4) { content }
            below
        }
            .padding(6)
            // Backed in black, so a highlighted window behind it does not colour the glass.
            .background(.black.opacity(0.55), in: .rect(cornerRadius: 20))
            .glassEffect(.regular, in: .rect(cornerRadius: 20))
            // Dark, to stand clear of whatever is being captured.
            .environment(\.colorScheme, .dark)
            .fontDesign(.rounded)
            // Clear room round the glass for its shadow.
            .padding(12)
    }
}

/// What to do now, and what comes after it.
private struct BarSteps: View {
    let first: String
    let then: String
    let width: CGFloat

    var body: some View {
        VStack(spacing: 4) {
            Text(first).font(.callout.weight(.semibold))
            Text(then).font(.caption).foregroundStyle(.secondary)
        }
        .foregroundStyle(.white)
        .frame(width: width)
    }
}

private struct BarSeparator: View {
    var body: some View {
        Rectangle()
            .fill(.white.opacity(0.18))
            .frame(width: 1, height: 36)
            .padding(.horizontal, 4)
    }
}

private struct Choice: View {
    let title: String
    let symbol: String
    let key: String
    let on: Bool
    var tint: Color?
    /// The button that finishes the job, in solid orange.
    var main = false
    /// A white ring round the symbol, to set a colour apart from the glass.
    var ringed = false
    let action: () -> Void

    @State private var hovering = false

    init(_ title: String, symbol: String, key: String, on: Bool, tint: Color? = nil, main: Bool = false, ringed: Bool = false, action: @escaping () -> Void) {
        self.title = title
        self.symbol = symbol
        self.key = key
        self.on = on
        self.tint = tint
        self.main = main
        self.ringed = ringed
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            VStack(spacing: 3) {
                Image(systemName: symbol)
                    .font(.system(size: 17, weight: .medium))
                    .foregroundStyle(on || ringed ? tint ?? .white : .white.opacity(main ? 1 : 0.85))
                    .overlay { if ringed { Circle().strokeBorder(.white, lineWidth: 1.5) } }
                    .frame(height: 20)
                Text(title)
                    .font(.caption.weight(on || main ? .semibold : .regular))
                // A line is kept for a key it may get, so the names stay level.
                Text(key.isEmpty ? " " : key)
                    .font(.system(size: 9, weight: .medium))
                    .foregroundStyle(.white.opacity(main ? 0.8 : 0.5))
            }
            .foregroundStyle(.white)
            .frame(width: 66, height: 54)
            .background(fill, in: .rect(cornerRadius: 14))
            .contentShape(.rect)
            .animation(.easeOut(duration: 0.12), value: hovering)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityLabel(title)
        .checkpoint(title)
    }

    private var fill: Color {
        if main { return Brand.orange.opacity(hovering ? 0.9 : 1) }
        return .white.opacity(on ? 0.2 : hovering ? 0.1 : 0)
    }
}

/// Holds a bar above the selection: it takes its own clicks, leaves the keys to the
/// selection, and shows the arrow where the rest of the screen shows the crosshair.
final class SelectionBarHost<Bar: View>: NSHostingView<Bar> {
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .arrow) }
}
