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
    let onVanish: () -> Void
    let onCollect: (Bool) -> Void
    let onSave: () -> Void
    let onCancel: () -> Void

    var body: some View {
        BarGlass {} content: {
            if state.batch.collecting {
                let count = state.batch.picks.items.count
                Text("Click or drag to add. Click again to remove.")
                    .font(.callout.weight(.medium)).foregroundStyle(.white).padding(.horizontal, 12)
                Choice("Undo", icon: .undo, key: "⌫", on: false) { state.batch.picks.undo() }
                    .disabled(count == 0)
                if count == 0 {
                    Choice("Back", icon: .back, key: "", on: false) { onCollect(false) }
                } else {
                    Choice("Save \(count)", icon: .check, key: "↩", on: false, main: true, action: onSave)
                }
            } else {
                Choice("Screenshot", icon: .camera, key: Shortcut.chosen(.capture)?.label ?? "", on: !state.recording) { onKind(false) }
                Choice("Video", icon: .video, key: Shortcut.chosen(.record)?.label ?? "", on: state.recording, tint: .red) { onKind(true) }
                BarSeparator()
                Choice("Window", icon: .window, key: "hold Space", on: state.windowMode) { onWindowMode(!state.windowMode) }
                Choice("Screen", icon: .screen, key: Shortcut.chosen(state.recording ? .recordScreen : .captureScreen)?.label ?? "", on: false, action: onScreen)
                    // A whole screen has no page to follow.
                    .disabled(state.scrollChosen)
                    .opacity(state.scrollChosen ? 0.35 : 1)
                if state.recording {
                    BarSteps(first: state.windowMode ? "Click a window" : "Click or drag an area", then: "Then press ↩ to start", width: 276)
                } else {
                    Choice("Long Page", icon: .page, key: "S", on: state.scrollChosen, tint: Brand.orange, action: onScroll)
                }
                if !state.recording {
                    // A page is followed live, so it goes with none of these.
                    Group {
                        Choice("Several", icon: .several, key: "⇧ click", on: false) { onCollect(true) }
                        Choice("Mark", icon: .mark, key: "⌥ click", on: state.marksNext && !state.vanishNext, tint: Brand.orange, action: onMark)
                        Choice(MarkupModel.Tool.hide.title, icon: MarkupModel.Tool.hide.icon, key: state.vanishing.hidden.isEmpty ? "V" : "V, ⌫ undo",
                               on: state.vanishNext, tint: Brand.orange, action: onVanish)
                    }
                    .disabled(state.scrollChosen)
                    .opacity(state.scrollChosen ? 0.35 : 1)
                }
            }
            BarSeparator()
            Choice("Cancel", icon: .cancel, key: "esc", on: false, action: onCancel)
        }
    }
}

/// What the bar offers once the pick is made and is being marked: the tools of the editor, with
/// the line that belongs to the one in use above them.
struct MarkingBar: View {
    let state: SelectionState
    let onTool: (MarkupModel.Tool) -> Void
    let onHighlight: () -> Void
    let onColor: (Int?) -> Void
    let onNumbers: () -> Void
    let onErase: () -> Void
    let onUndo: () -> Void
    let onDone: () -> Void
    let onCancel: () -> Void

    var body: some View {
        let marking = state.marking, tool = marking?.tool ?? .arrow, bare = marking?.isBare != false
        // The tool Tab goes to next. It goes through the highlight too, which is no tool of its own.
        let next = marking.map { $0.hiding ? $0.style : $0.shape.next() }
        BarGlass {
            line(tool).frame(height: 24)
        } content: {
            ForEach(MarkupModel.Tool.shared, id: \.self) { each in
                let tabs = switch next {
                case .arrow: each == .arrow
                case .pencil: each == .pencil
                case .outline, .highlight: each == .mark
                case nil: false
                }
                Choice(each.title, icon: each.icon, key: each == .hide ? "V" : tabs ? "tab" : "", on: each == tool, tint: Brand.orange, name: each == .mark ? "Box" : nil) { onTool(each) }
            }
            BarSeparator()
            Choice("Undo", icon: .undo, key: "⌫", on: false, action: onUndo)
                .disabled(bare)
                .opacity(bare ? 0.35 : 1)
            Choice("Copy", icon: .check, key: "⌘↩", on: false, main: true, action: onDone)
            // The picture goes with it, so it says so.
            Choice("Discard", icon: .trash, key: "esc", on: false, action: onCancel)
        }
    }

    @ViewBuilder private func line(_ tool: MarkupModel.Tool) -> some View {
        let clearest = state.marking?.clearest ?? Annotator.markerColor, ink = state.marking?.ink
        // The colors take the place of the hint, so the bar keeps its size.
        if state.marking?.choosingColor == true {
            ColorRow(ink: ink, clearest: clearest) { color in
                onColor(color)
                state.marking?.choosingColor = false
            }
        } else {
            HStack(spacing: 10) {
                Text(hint(tool)).font(.callout).foregroundStyle(.white.opacity(0.75)).lineLimit(1)
                if tool == .hide {
                    CoverPill(on: state.marking?.erases == false, action: onErase)
                } else {
                    if tool == .mark { HighlightPill(on: state.marking?.shape == .highlight, action: onHighlight) }
                    ColorPill(ink: ink, clearest: clearest) { state.marking?.choosingColor = true }
                    if state.marking?.marks.isEmpty == false { NumbersPill(on: state.marking?.numbers == true, action: onNumbers) }
                }
            }
        }
    }

    private func hint(_ tool: MarkupModel.Tool) -> String {
        if state.marking?.editing != nil { return "Type a note, or carry on." }
        // How to change a mark, once there is one.
        let first = state.marking?.marks.isEmpty != false
        return switch tool {
        case .arrow: first ? "Click where it should point, or drag there." : "Drag an end to move it."
        case .pencil: first ? "Draw, or click a thing to circle it." : "Hold still at the end to tidy it."
        case .hide: state.marking?.hidden.isEmpty != false ? MarkupModel.Tool.vanishHint(erases: state.marking?.erases == true) : "Click it again to bring it back."
        default: first ? "Click a thing, or drag around it." : "Drag an edge or a corner to change it."
        }
    }
}

/// The dark glass every bar sits on, with room for a line above the buttons.
struct BarGlass<Content: View, Above: View>: View {
    @ViewBuilder let above: Above
    @ViewBuilder let content: Content

    var body: some View {
        VStack(spacing: 5) {
            above
            HStack(spacing: 4) { content }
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

struct Choice: View {
    let title: String
    let icon: Icon
    /// Empty for one that has no key now, which keeps its line. Nil for one that never has: it is centred.
    let key: String?
    let on: Bool
    var tint: Color?
    /// The button that finishes the job, in solid orange, or in its tint.
    var main = false
    /// Under way: a spinner in place of the icon, and no longer something to press, so without a box.
    let busy: Bool
    /// Has a faint box at rest, for a bar whose buttons are not a row of choices.
    let boxed: Bool
    let width: CGFloat
    /// What the check knows it by, when that is not its title.
    var name: String?
    let action: () -> Void

    @State private var hovering = false

    init(_ title: String, icon: Icon, key: String?, on: Bool, tint: Color? = nil, main: Bool = false, busy: Bool = false, boxed: Bool = false, width: CGFloat = 66, name: String? = nil, action: @escaping () -> Void) {
        self.title = title
        self.icon = icon
        self.key = key
        self.on = on
        self.tint = tint
        self.main = main
        self.busy = busy
        self.boxed = boxed
        self.width = width
        self.name = name
        self.action = action
    }

    var body: some View {
        Button(action: action) {
            VStack(spacing: 3) {
                Group {
                    if busy {
                        ProgressView().controlSize(.small).brightness(0.6)
                    } else {
                        icon.view(size: 21)
                            .foregroundStyle(on ? tint ?? .white : .white.opacity(main ? 1 : 0.85))
                    }
                }
                .frame(height: 20)
                Text(title)
                    .font(.caption.weight(on || main ? .semibold : .regular))
                // A line is kept for a key it may get, so the names stay level.
                if let key {
                    Text(key.isEmpty ? " " : key)
                        .font(.system(size: 9, weight: .medium))
                        .foregroundStyle(.white.opacity(main ? 0.8 : 0.5))
                }
            }
            .foregroundStyle(.white)
            .frame(width: width, height: 54)
            .background(fill, in: .rect(cornerRadius: 14))
            .contentShape(.rect)
            .animation(.easeOut(duration: 0.12), value: hovering)
        }
        .buttonStyle(.plain)
        .allowsHitTesting(!busy)
        .onHover { hovering = $0 }
        .accessibilityLabel(title)
        .checkpoint(name ?? title)
    }

    private var fill: Color {
        if busy { return .clear }
        if main { return (tint ?? Brand.orange).opacity(hovering ? 0.9 : 1) }
        return .white.opacity((on ? 0.2 : hovering ? 0.1 : 0) + (boxed ? 0.1 : 0))
    }
}

/// Holds a bar above the selection: it takes its own clicks, leaves the keys to the
/// selection, and shows the arrow where the rest of the screen shows the crosshair.
final class SelectionBarHost<Bar: View>: NSHostingView<Bar> {
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .arrow) }
}
