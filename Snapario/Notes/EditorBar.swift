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
                    .help(blocked ? "Text copying is off for protected pictures" : "Copy text from the picture")
                Divider()
                Button(model.hidden.covered.isEmpty ? "Remove All Marks" : "Remove Marks and Reveal All Hidden Areas",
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
            .help("Preview the shared picture, change the background or save a PNG or JPEG")
            .disabled(pending)
            Button(model.changed && !pending ? "Copy & Close" : "Done", action: close)
                .keyboardShortcut(.return, modifiers: .command)
                .buttonStyle(.brand)
        }
        .buttonStyle(.quiet)
        .disabled(model.processing)
    }
}

struct EditorBar: View {
    let model: MarkupModel
    @State private var hovering: MarkupModel.Tool?

    var body: some View {
        VStack(spacing: 8) {
            Text(status)
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .contentTransition(.opacity)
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
                    tool("Note", "pin", .note)
                    ForEach([Marker.Style.arrow, .outline, .highlight], id: \.self) { style in
                        tool(style.title, style.icon, .mark(style))
                    }
                    separator
                    tool("Hide", "rectangle.fill", .hide)
                    tool("Blur", "drop.halffull", .blur)
                    privacy
                    separator
                    tool("Crop", "crop", .crop)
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

    private func tool(_ title: String, _ symbol: String, _ tool: MarkupModel.Tool) -> some View {
        let selected = model.tool == tool
        return Button {
            hovering = nil
            model.tool = tool
        } label: {
            icon(title, symbol)
                .foregroundStyle(selected ? Brand.orange : Color.primary)
                .background(selected ? Brand.orange.opacity(0.13) : Color.primary.opacity(hovering == tool ? 0.06 : 0),
                            in: .rect(cornerRadius: 12))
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

    private var status: String {
        if let hovering, hovering != model.tool { return hovering.hint }
        if model.processing { return "Working…" }
        if model.editing != nil { return "Type a note. Press Return to finish." }
        if let toast = model.store.toast { return toast }
        if model.tool == .note && model.markers.isEmpty { return "Click the picture to add a numbered note." }
        return model.tool.hint
    }
}

private extension MarkupModel.Tool {
    var hint: String {
        switch self {
        case .note: "Click to add a note. Click a number to edit it or drag it to move the mark."
        case .mark(.arrow): "Click where the arrow should point, or drag from tail to tip."
        case .mark(.outline): "Click an orange outline to keep it, or drag to draw your own."
        case .mark(.highlight): "Click an orange preview to highlight it, or drag across an area."
        case .hide: "Drag to hide an area. Click a hidden area to reveal it."
        case .blur: "Drag to blur an area. Click a blurred area to reveal it."
        case .crop: "Drag over the part to keep. The original stays on the shelf."
        }
    }
}
