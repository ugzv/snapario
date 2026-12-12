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
        HStack(spacing: 8) {
            Button("Undo", systemImage: "arrow.uturn.backward", action: model.undo)
                .disabled(!model.canUndo)
                .help("Undo the last change (⌘Z)")
            Menu("Clear") {
                Button(model.hidden.covered.isEmpty ? "Remove All Notes" : "Remove Notes and Reveal All Hidden Areas",
                       action: model.clear)
            }
            .fixedSize()
            .disabled(model.markers.isEmpty && model.hidden.covered.isEmpty)
            Spacer(minLength: 4)
            if zoom.scale > 1 {
                Button("\(Int((zoom.scale * 100).rounded()))%") { zoom.zoom(to: 1, animated: true) }
                    .monospacedDigit()
                    .help("Fit the whole picture (⌘0)")
            }
            Button("Style & Export", systemImage: "photo.artframe") {
                model.editing = nil
                model.save()
                model.styling = true
            }
            .checkpoint("style")
            .help("Preview the shared picture, change the background or save a PNG or JPEG")
            .disabled(pending)
            Button(model.changed && !pending ? "Copy & Close" : "Done", action: close)
                .keyboardShortcut(.return, modifiers: .command)
                .buttonStyle(.borderedProminent)
        }
        .buttonStyle(.bordered)
        .tint(Brand.orange)
        .disabled(model.processing)
    }
}

struct EditorBar: View {
    let model: MarkupModel

    var body: some View {
        VStack(spacing: 8) {
            Text(model.store.toast ?? (model.processing ? "Working…" : hint))
                .font(.callout)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
                .contentTransition(.opacity)
            HStack(spacing: 2) {
                if model.tool == .crop {
                    Button("Cancel") { model.tool = .hide; model.crop = nil }
                        .keyboardShortcut(.cancelAction)
                    Button("Save Cropped Copy", action: model.saveCrop)
                        .checkpoint("saveCrop")
                        .disabled(model.crop == nil)
                        .buttonStyle(.borderedProminent)
                } else {
                    tool("Note/Hide", "pin", .hide)
                    ForEach(Marker.Style.allCases, id: \.self) { style in
                        tool(style.title, style.icon, .mark, style: style)
                    }
                    tool("Blur", "drop.halffull", .blur)
                    tool("Crop", "crop", .crop)
                        .checkpoint("crop")
                        .disabled(model.store.item(model.item.id)?.awaitingCheck == true)
                    Divider().frame(height: 32).padding(.horizontal, 3)
                    privacy
                    copyText
                }
            }
            .padding(6)
            .background(.regularMaterial, in: .rect(cornerRadius: 18))
            .overlay { RoundedRectangle(cornerRadius: 18).strokeBorder(.primary.opacity(0.1)) }
            .shadow(color: .black.opacity(0.08), radius: 5, y: 2)
        }
        .frame(maxWidth: 660)
        .padding(.horizontal, 12)
        .disabled(model.processing)
        .tint(Brand.orange)
    }

    private func tool(_ title: String, _ symbol: String, _ tool: MarkupModel.Tool,
                      style: Marker.Style? = nil) -> some View {
        let selected = model.tool == tool && (style == nil || model.style == style)
        return Button {
            model.tool = tool
            if let style {
                model.style = style
                if let i = model.markers.firstIndex(where: { $0.id == model.editing && $0.width != nil }) {
                    model.markers[i].style = style
                    model.save()
                }
            } else {
                model.editing = nil
            }
        } label: {
            icon(title, symbol)
                .foregroundStyle(Color.primary)
                .background(Brand.orange.opacity(selected ? 0.18 : 0), in: .rect(cornerRadius: 12))
                .overlay {
                    if selected { RoundedRectangle(cornerRadius: 12).strokeBorder(Brand.orange, lineWidth: 1.5) }
                }
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private func icon(_ title: String, _ symbol: String) -> some View {
        VStack(spacing: 4) {
            Image(systemName: symbol)
                .symbolRenderingMode(.monochrome)
                .font(.system(size: 16, weight: .medium)).frame(height: 19)
            Text(title).font(.caption.weight(.medium)).lineLimit(1)
        }
        .frame(maxWidth: .infinity, minHeight: 48)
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
            icon("Privacy", count > 0 ? "eye.slash.fill" : "eye.slash")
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

    private var copyText: some View {
        let blocked = model.store.item(model.item.id)?.keepsWordsIn != false || !model.hidden.covered.isEmpty
        return Button(action: model.copyText) { icon("Copy Text", "text.viewfinder") }
            .buttonStyle(.plain)
            .disabled(blocked)
            .help(blocked ? "Text copying is off for protected pictures" : "Copy text from the picture")
    }

    private var hint: String {
        if model.editing != nil { return "Type a note. Press Return to finish or Backspace on an empty note to remove it." }
        switch model.tool {
        case .hide:
            return model.hidden.covered.isEmpty
                ? "Click to add a note. Drag to hide an area."
                : "Click to add a note. Drag to hide an area. Click a hidden area to reveal it."
        case .mark: return "Click an element or drag around it. Hold ⌘ to draw freely."
        case .blur: return "Drag to blur an area. Click a blurred area to reveal it."
        case .crop: return "Drag over the part to keep. The original stays on the shelf."
        }
    }
}
