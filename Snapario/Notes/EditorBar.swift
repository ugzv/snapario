import SnaparioCore
import SwiftUI

/// The editor's controls, floating under the picture like the shelf floats over the desktop.
struct EditorBar: View {
    let model: MarkupModel
    let zoom: PictureZoom
    let close: () -> Void

    var body: some View {
        HStack(spacing: 8) {
            if model.tool == .crop {
                Button("Cancel") { model.tool = .hide; model.crop = nil }
                Text(model.store.toast ?? "Drag over the part to keep.").font(.callout).lineLimit(1)
                Spacer(minLength: 0)
                Button("Save Crop", action: model.saveCrop)
                    .checkpoint("saveCrop")
                    .disabled(model.crop == nil)
                    .buttonStyle(.glassProminent)
            } else {
                tools
            }
        }
        .disabled(model.processing)
        .tint(Brand.orange)
        .padding(8)
        .frame(maxWidth: 880)
        .glassEffect(.regular, in: .capsule)
        .padding(.horizontal, 24)
        .animation(.snappy(duration: 0.2), value: status)
    }

    @ViewBuilder private var tools: some View {
        Menu {
            Button("Point and Hide", systemImage: "pin") { model.tool = .hide }
            ForEach(Marker.Style.allCases, id: \.self) { style in
                Button(style.title, systemImage: style.icon) {
                    model.tool = .mark
                    model.style = style
                    if let i = model.markers.firstIndex(where: { $0.id == model.editing && $0.width != nil }) {
                        model.markers[i].style = style
                        model.save()
                    }
                }
            }
        } label: {
            Image(systemName: model.tool == .mark ? model.style.icon : "pencil.and.outline")
                .foregroundStyle(model.tool == .mark ? Brand.orange : Color.primary)
        }
        .fixedSize()
        .help("Snap an outline, arrow or highlight to an element")
        Button("Style", systemImage: "photo.artframe") {
            model.editing = nil
            model.save()
            model.styling = true
        }
        .checkpoint("style")
        .buttonStyle(.glass)
        .fixedSize()
        .help("Preview backgrounds, adjust the footer or save a PNG or JPEG")
        .disabled(model.store.item(model.item.id)?.awaitingCheck == true)
        Button("Crop", systemImage: "crop") {
            model.editing = nil
            model.tool = .crop
        }
        .checkpoint("crop")
        .help("Save a cropped copy")
        .labelStyle(.iconOnly)
        .buttonStyle(.glass)
        Toggle(isOn: Binding(get: { model.tool == .blur }, set: { model.tool = $0 ? .blur : .hide })) {
            Label("Blur", systemImage: "drop.halffull")
        }
        .toggleStyle(.button)
        .labelStyle(.iconOnly)
        .help("Drag to blur")
        Button("Copy Text", systemImage: "text.viewfinder", action: model.copyText)
            .labelStyle(.iconOnly)
            .buttonStyle(.glass)
            .help("Copy text from the picture")
            .disabled(model.store.item(model.item.id)?.keepsWordsIn != false || !model.hidden.covered.isEmpty)
        let details = PrivacyToggle(hiding: !model.hidden.level(people: false).covered.isEmpty)
        Button {
            model.toggleHiding()
        } label: {
            Label(details.title, systemImage: details.symbol)
                .contentTransition(.symbolEffect(.replace))
        }
        .buttonStyle(.glass)
        // The second level: other people's names, found by the on-device model when asked.
        let hidingPeople = !model.hidden.level(people: true).covered.isEmpty
        let people = PrivacyToggle(people: true, hiding: hidingPeople)
        Button(people.title, systemImage: people.symbol) {
            model.toggleHiding(people: true)
        }
        .labelStyle(.iconOnly)
        .contentTransition(.symbolEffect(.replace))
        .buttonStyle(.glass)
        .help(hidingPeople ? "Show other people's names again" : "Replace other people's names with Person 1, Person 2…")
        Text(status)
            .font(.callout)
            .foregroundStyle(.secondary)
            .lineLimit(1)
            .contentTransition(.opacity)
        Spacer(minLength: 12)
        if zoom.scale > 1 {
            Button("\(Int((zoom.scale * 100).rounded()))%") { zoom.zoom(to: 1, animated: true) }
                .buttonStyle(.glass)
                .monospacedDigit()
                .help("Show the whole picture again (⌘0)")
        }
        if model.canUndo {
            Button("Undo", systemImage: "arrow.uturn.backward", action: model.undo)
                .labelStyle(.iconOnly)
                .buttonStyle(.glass)
                .help("Undo the last change (⌘Z)")
        }
        if !model.markers.isEmpty || !model.hidden.covered.isEmpty {
            Button("Clear", action: model.clear)
                .buttonStyle(.glass)
        }
        Button("Done", action: close)
            .keyboardShortcut(.return, modifiers: .command)
            .buttonStyle(.glassProminent)
    }

    /// What has been done so far, or how to start.
    private var status: String {
        if let toast = model.store.toast { return toast }
        if model.processing { return "Working…" }
        if model.tool == .mark { return "Click a target or drag. Hold ⌘ for a free box." }
        if model.tool == .blur { return "Drag to blur. Click to add a note." }
        let covered = model.hidden.covered.count
        if model.markers.isEmpty && covered == 0 { return "Click to add a note. Drag to hide a part." }
        var parts: [String] = []
        if !model.markers.isEmpty { parts.append(model.markers.count == 1 ? "1 note" : "\(model.markers.count) notes") }
        if covered > 0 { parts.append("\(covered) hidden") }
        return parts.joined(separator: " · ")
    }
}
