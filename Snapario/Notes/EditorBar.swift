import SnaparioCore
import SwiftUI

/// What is done with the whole picture, apart from the tools used on it.
struct EditorActions: View {
    let model: MarkupModel
    let zoom: PictureZoom
    weak var window: NSWindow?

    var body: some View {
        let item = model.store.item(model.item.id)
        let pending = item?.awaitingCheck == true
        HStack(spacing: 6) {
            Button("Undo", systemImage: "arrow.uturn.backward", action: model.undo)
                .labelStyle(.iconOnly)
                .disabled(!model.canUndo)
                .help("Undo (⌘Z)")
            Menu {
                let blocked = item?.keepsWordsIn != false || !model.hidden.covered.isEmpty
                Button("Copy Text", systemImage: "text.viewfinder", action: model.copyText)
                    .disabled(blocked)
                    .help(blocked ? "Not while something in it is hidden" : "Copy text from the picture")
                Divider()
                Button(model.hidden.covered.isEmpty ? "Remove All Marks" : "Remove All Marks and Show Hidden Areas",
                       systemImage: "trash", role: .destructive, action: model.clear)
                    .disabled(model.markers.isEmpty && model.hidden.covered.isEmpty)
            } label: {
                Image(systemName: "ellipsis")
            }
            .menuStyle(.button)
            .menuIndicator(.hidden)
            .buttonStyle(.quiet)
            .fixedSize()
            .help("More")
            Spacer(minLength: 4)
            if zoom.scale != zoom.home {
                Button("\(Int((zoom.scale / zoom.home * 100).rounded()))%") { zoom.zoom(to: zoom.home, animated: true) }
                    .monospacedDigit()
                    .help("Fit the whole picture (⌘0)")
            }
            Button("Save As…", systemImage: "square.and.arrow.down") { model.saveAs(from: window) }
                .labelStyle(.iconOnly)
                .disabled(pending)
                .help("Save as a file")
            Button(pending ? "Close" : "Copy & Close") {
                if !pending { model.copyOnClose() }
                window?.close()
            }
                .keyboardShortcut(.return, modifiers: .command)
                .buttonStyle(.brand)
        }
        .buttonStyle(.quiet)
        .disabled(model.processing || model.tool == .crop)
    }
}

/// The tools, with one line above them that belongs to the tool in use: what to do, and the
/// few choices it has.
struct EditorBar: View {
    let model: MarkupModel
    @State private var hovering: MarkupModel.Tool?
    @Environment(\.accessibilityReduceMotion) private var calm

    var body: some View {
        VStack(spacing: 12) {
            Group {
                if let message {
                    Text(message)
                } else if model.tool == .background {
                    LookRow(frame: Bindable(model).look, thumbnail: model.small)
                        .transition(.opacity.combined(with: .move(edge: .bottom)))
                } else {
                    HStack(spacing: 10) {
                        Text(hint).contentTransition(.opacity)
                        choices
                    }
                }
            }
            // The same with pills or without, so the picture above never shifts.
            .frame(minHeight: PillButtonStyle.height)
            .font(.callout)
            .foregroundStyle(.secondary)
            HStack(spacing: 2) {
                ForEach([MarkupModel.Tool.mark, .arrow, .hide, .crop], id: \.self) { tool($0) }
                Divider().frame(height: 26).padding(.horizontal, 5)
                tool(.background)
            }
            .padding(5)
            .glassEffect(.regular, in: .rect(cornerRadius: 18))
        }
        .padding(.horizontal, 16)
        .animation(calm ? nil : .snappy(duration: 0.25), value: model.tool)
        .disabled(model.processing)
    }

    /// A tool is a mode, so the one in use is lit solid, like a switch that is on.
    private func tool(_ tool: MarkupModel.Tool) -> some View {
        let selected = model.tool == tool
        let count = tool == .hide ? model.hidden.covered.count : 0
        return Button {
            hovering = nil
            model.tool = tool
        } label: {
            VStack(spacing: 4) {
                Group {
                    // The background on screen right now stands for the choice of one.
                    if tool == .background, model.look.background != .clean {
                        LookSwatch(frame: model.look, thumbnail: model.small)
                            .frame(width: 26, height: 18)
                            .clipShape(.rect(cornerRadius: 5))
                            .overlay { RoundedRectangle(cornerRadius: 5).strokeBorder(.white.opacity(selected ? 0.9 : 0.35)) }
                    } else {
                        Image(systemName: tool.symbol).font(.system(size: 16, weight: .medium))
                    }
                }
                .frame(height: 19)
                Text(tool.title).font(.caption.weight(.medium)).lineLimit(1)
            }
            .foregroundStyle(selected ? Color.white : Color.primary)
            .frame(width: tool == .background ? 82 : 62, height: 46)
            .background(selected ? Brand.orange : Color.primary.opacity(hovering == tool ? 0.08 : 0), in: .rect(cornerRadius: 13))
            .contentShape(.rect)
            .animation(.easeOut(duration: 0.12), value: hovering)
            .overlay(alignment: .topTrailing) {
                if count > 0 {
                    Text("\(count)").font(.caption2.bold()).monospacedDigit()
                        .foregroundStyle(selected ? Color.white : Color.primary)
                        .padding(.horizontal, 4).frame(minWidth: 15, minHeight: 15)
                        .background(selected ? AnyShapeStyle(.white.opacity(0.25)) : AnyShapeStyle(.quaternary), in: .capsule)
                        .padding(3)
                }
            }
        }
        .buttonStyle(.plain)
        .onHover { inside in hovering = inside ? tool : nil }
        .help(tool.help)
        .accessibilityAddTraits(selected ? .isSelected : [])
        // Only Crop is clicked by the check, and the shelf has a "hide" of its own.
        .checkpoint(tool == .crop ? "crop" : "editor \(tool.title)")
        .disabled(tool == .crop || tool == .background ? model.store.item(model.item.id)?.awaitingCheck == true : false)
    }

    @ViewBuilder private var choices: some View {
        switch model.tool {
        case .mark, .arrow:
            let open = model.markers.first { $0.id == model.editing }
            if open.map({ $0.width != nil }) ?? (model.tool == .mark) {
                Button("Highlight", systemImage: "highlighter", action: model.toggleHighlight)
                    .buttonStyle(.pill(tinted: model.highlights))
                    .help(model.highlights ? "Draw a box around things" : "Color things in, like a marker pen")
            }
            if !model.markers.isEmpty {
                Button("Numbers", systemImage: "number", action: model.toggleNumbers)
                    .buttonStyle(.pill(tinted: model.showsNumbers))
                    .help(model.showsNumbers ? "Leave out the numbers" : "Number the marks")
            }
            if let open {
                Button("Remove", systemImage: "trash") { model.remove(open) }
                    .buttonStyle(.pill)
                    .help("Remove this mark and its note")
            }
        case .hide:
            ForEach(PrivacyLevel.each, id: \.self) { level in
                let count = model.hidden.at(level, onlyFound: true).covered.count
                Button { model.toggleHiding(level) } label: {
                    Label((level == .people ? "Names" : "Private Details") + (count > 0 ? " · \(count)" : ""),
                          systemImage: level == .people ? "person" : "lock")
                }
                .buttonStyle(.pill(tinted: count > 0))
                .help(PrivacyToggle(level, hiding: count > 0).title)
            }
        case .crop:
            Button("Cancel", action: model.endCrop).buttonStyle(.pill)
            Button("Crop", action: model.saveCrop)
                .checkpoint("saveCrop")
                .disabled(model.crop == nil)
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.pill(lit: model.crop != nil))
        case .background:
            EmptyView()
        }
    }

    private var hint: String {
        if model.editing != nil { return "Type a note, or click the next thing." }
        return switch model.tool {
        case .mark: "Click or drag over anything, and type what you want to say."
        case .arrow: "Click where it should point, and type what you want to say."
        case .hide: "Click or drag over anything to hide it."
        case .crop: model.crop == nil ? "Click or drag over the part to keep." : "The original stays on the shelf."
        case .background: ""
        }
    }

    /// A sentence that replaces the tool's own while something else is going on.
    private var message: String? {
        if model.processing { return model.tool == .crop ? "Cropping…" : "Reading text…" }
        return model.tool == .background ? nil : model.store.toast
    }
}

private extension MarkupModel.Tool {
    var title: String {
        switch self {
        case .mark: "Mark"
        case .arrow: "Arrow"
        case .hide: "Hide"
        case .crop: "Crop"
        case .background: "Background"
        }
    }

    var symbol: String {
        switch self {
        case .mark: "pencil.and.outline"
        case .arrow: "arrow.up.right"
        case .hide: "eye.slash"
        case .crop: "crop"
        case .background: "photo.artframe"
        }
    }

    var help: String {
        switch self {
        case .mark: "Point something out and write a note"
        case .arrow: "Point an arrow at something"
        case .hide: "Hide private details, or anything else"
        case .crop: "Keep a part as a new picture"
        case .background: "Change what the picture sits on"
        }
    }
}
