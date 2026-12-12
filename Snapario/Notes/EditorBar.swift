import SnaparioCore
import SwiftUI

/// Actions on the whole picture stay separate from the tools used on the canvas.
struct EditorActions: View {
    let model: MarkupModel
    let zoom: PictureZoom
    let close: () -> Void

    var body: some View {
        let item = model.store.item(model.item.id)
        let pending = item?.awaitingCheck == true
        HStack(spacing: 6) {
            Button("Undo", systemImage: "arrow.uturn.backward", action: model.undo)
                .labelStyle(.iconOnly)
                .disabled(!model.canUndo)
                .help("Undo the last change (⌘Z)")
            Menu {
                let blocked = item?.keepsWordsIn != false || !model.hidden.covered.isEmpty
                Button("Copy Text", systemImage: "text.viewfinder", action: model.copyText)
                    .disabled(blocked)
                    .help(blocked ? "Protected pictures can’t be copied as text" : "Copy text from the picture")
                Divider()
                Button(model.hidden.covered.isEmpty ? "Remove All Marks" : "Remove All Marks and Reveal Hidden Areas",
                       systemImage: "trash", role: .destructive, action: model.clear)
                    .disabled(model.markers.isEmpty && model.hidden.covered.isEmpty)
            } label: {
                Image(systemName: "ellipsis")
            }
            .menuStyle(.button)
            .menuIndicator(.hidden)
            .buttonStyle(.quiet)
            .fixedSize()
            .help("More actions")
            if !model.markers.isEmpty { numbers }
            Spacer(minLength: 4)
            if zoom.scale > 1 {
                Button("\(Int((zoom.scale * 100).rounded()))%") { zoom.zoom(to: 1, animated: true) }
                    .monospacedDigit()
                    .help("Fit the whole picture (⌘0)")
            }
            Button("Style & Export", systemImage: "paintpalette") {
                model.editing = nil
                model.save()
                model.styling = true
            }
            .checkpoint("style")
            .help("Preview the shared copy or save a PNG or JPEG")
            .disabled(pending)
            Button(model.changed && !pending ? "Copy & Close" : "Done", action: close)
                .keyboardShortcut(.return, modifiers: .command)
                .buttonStyle(.brand)
        }
        .buttonStyle(.quiet)
        .disabled(model.processing)
    }
}

extension EditorActions {
    /// Numbers link a mark to what is said about it elsewhere, so a lone mark needs none.
    /// Automatic follows that; the picture can also ask for them always or never.
    fileprivate var numbers: some View {
        Menu {
            Picker("Numbers", selection: Binding(get: { model.numbering ?? .auto }, set: { model.setNumbering($0 == .auto ? nil : $0) })) {
                Text("Automatic (2 or more marks)").tag(Numbering.auto)
                Text("Always").tag(Numbering.always)
                Text("Never").tag(Numbering.never)
            }
            .pickerStyle(.inline)
        } label: {
            MenuLabel(title: model.showsNumbers ? "Numbers" : "No Numbers", symbol: "number.circle")
        }
        .menuStyle(.button).menuIndicator(.hidden).buttonStyle(.quiet)
        .fixedSize()
        .help("Choose whether marks are numbered")
    }
}

struct EditorBar: View {
    let model: MarkupModel
    @State private var hovering: MarkupModel.Tool?

    var body: some View {
        VStack(spacing: 10) {
            status
            HStack(spacing: 2) {
                if model.tool == .crop {
                    Button("Cancel", action: model.endCrop)
                        .keyboardShortcut(.cancelAction)
                        .buttonStyle(.quiet)
                    Button("Save Cropped Copy", action: model.saveCrop)
                        .checkpoint("saveCrop")
                        .disabled(model.crop == nil)
                        .buttonStyle(.brand)
                } else {
                    tool(.note)
                    tool(.mark(.arrow))
                    tool(.mark(.outline))
                    tool(.mark(.highlight))
                    separator
                    tool(.hide)
                    tool(.blur)
                    privacy
                    separator
                    tool(.crop)
                        .checkpoint("crop")
                        .disabled(model.store.item(model.item.id)?.awaitingCheck == true)
                }
            }
            .padding(4)
            .background(.regularMaterial, in: .rect(cornerRadius: 16))
            .overlay { RoundedRectangle(cornerRadius: 16).strokeBorder(.primary.opacity(0.08)) }
            .shadow(color: .black.opacity(0.08), radius: 5, y: 2)
        }
        .frame(maxWidth: 660)
        .padding(.horizontal, 12)
        .disabled(model.processing)
    }

    private var separator: some View {
        Divider().frame(height: 24).padding(.horizontal, 4)
    }

    /// A tool is a mode, so the one in use is lit solid, like a switch that is on.
    private func tool(_ tool: MarkupModel.Tool) -> some View {
        let selected = model.tool == tool
        return Button {
            hovering = nil
            model.tool = tool
        } label: {
            icon(tool.title, tool.symbol)
                .foregroundStyle(selected ? Color.white : Color.primary)
                .background(selected ? Brand.orange : Color.primary.opacity(hovering == tool ? 0.07 : 0),
                            in: .rect(cornerRadius: 12))
                .shadow(color: Brand.orange.opacity(selected ? 0.35 : 0), radius: 4, y: 1)
        }
        .buttonStyle(.plain)
        .onHover { inside in hovering = inside ? tool : nil }
        .accessibilityHint(tool.hint)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private func icon(_ title: String, _ symbol: String, menu: Bool = false) -> some View {
        VStack(spacing: 4) {
            Image(systemName: symbol)
                .symbolRenderingMode(.monochrome)
                .font(.system(size: 16, weight: .medium)).frame(height: 19)
            HStack(spacing: 2) {
                Text(title).font(.caption.weight(.medium)).lineLimit(1)
                if menu { Image(systemName: "chevron.down").font(.system(size: 6, weight: .bold)).opacity(0.6) }
            }
        }
        .frame(minWidth: 58, maxWidth: 70, minHeight: 46)
        .contentShape(.rect)
    }

    private var privacy: some View {
        let count = model.hidden.covered.count
        return Menu {
            ForEach([false, true], id: \.self) { people in
                let hiding = !model.hidden.level(people: people).covered.isEmpty
                let action = PrivacyToggle(people: people, hiding: hiding)
                Button(action.title, systemImage: action.symbol) { model.toggleHiding(people: people) }
            }
        } label: {
            icon("Privacy", count > 0 ? "eye.slash.fill" : "eye.slash", menu: true)
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .foregroundStyle(.primary)
        .menuIndicator(.hidden)
        .overlay(alignment: .topTrailing) {
            if count > 0 {
                Text("\(count)").font(.caption2.bold()).monospacedDigit()
                    .padding(.horizontal, 4).frame(minWidth: 15, minHeight: 15)
                    .background(.quaternary, in: .capsule)
                    .allowsHitTesting(false)
            }
        }
        .help("Hide or show private details and names")
    }

    /// What the tool in use does, named after the tool, so the bar and the sentence agree. The
    /// tool under the pointer is explained in grey, the one in use in orange.
    private var status: some View {
        let shown = hovering ?? model.tool
        let lit = shown == model.tool
        return HStack(spacing: 8) {
            if let message {
                Text(message)
            } else {
                Image(systemName: shown.symbol)
                    .font(.system(size: 10, weight: .bold))
                    .foregroundStyle(lit ? Color.white : Color.secondary)
                    .frame(width: 20, height: 20)
                    .background(lit ? Brand.orange : Color.primary.opacity(0.1), in: .rect(cornerRadius: 6))
                Text(shown.title).fontWeight(.semibold).foregroundStyle(Color.primary)
                Text(hint(for: shown, lit: lit))
            }
        }
        .font(.callout)
        .foregroundStyle(.secondary)
        .multilineTextAlignment(.center)
        .contentTransition(.opacity)
        .animation(.easeOut(duration: 0.12), value: shown)
    }

    /// The tool's help, or, right after a mark is placed, that typing writes its note.
    private func hint(for tool: MarkupModel.Tool, lit: Bool) -> String {
        if lit, model.markForTyping != nil { return "Start typing to add a note to this mark." }
        if tool == .note, model.markers.isEmpty { return "Click the picture to add a note." }
        return tool.hint
    }

    /// A sentence that replaces the tool's own while something else is going on.
    private var message: String? {
        if model.processing { return model.tool == .crop ? "Saving cropped copy…" : "Reading text…" }
        if model.editing != nil { return "Press Return to finish the note." }
        return model.store.toast
    }
}

extension MarkupModel.Tool {
    var title: String {
        switch self {
        case .note: "Note"
        case .mark(let style): style.title
        case .hide: "Hide"
        case .blur: "Blur"
        case .crop: "Crop"
        }
    }

    var symbol: String {
        switch self {
        case .note: "pin"
        case .mark(let style): style.icon
        case .hide: "rectangle.fill"
        case .blur: "drop.halffull"
        case .crop: "crop"
        }
    }

    fileprivate var hint: String {
        switch self {
        case .note: "Click to add a note, or click an arrow or box to write about it."
        case .mark(.arrow): "Click to place the tip or drag from tail to tip."
        case .mark(.outline): "Click the orange outline or drag to draw your own."
        case .mark(.highlight): "Click the orange preview or drag to highlight an area."
        case .hide: "Drag to hide an area. Click a hidden area to reveal it."
        case .blur: "Drag to blur an area. Click a blurred area to reveal it."
        case .crop: "Drag to select what to keep. The original stays on the shelf."
        }
    }
}
