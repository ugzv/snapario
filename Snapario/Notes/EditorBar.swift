import SnaparioCore
import SwiftUI

/// The editor's controls, floating under the picture like the shelf floats over the desktop.
struct EditorBar: View {
    let model: MarkupModel
    let zoom: PictureZoom
    let close: () -> Void

    var body: some View {
        HStack(spacing: 12) {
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
        .padding(8)
        .frame(maxWidth: 640)
        .glassEffect(.regular, in: .capsule)
        .padding(.horizontal, 24)
        .animation(.snappy(duration: 0.2), value: status)
    }

    /// What has been done so far, or how to start.
    private var status: String {
        if let toast = model.store.toast { return toast }
        let covered = model.hidden.covered.count
        if model.markers.isEmpty && covered == 0 { return "Click to add a note. Drag to hide a part." }
        var parts: [String] = []
        if !model.markers.isEmpty { parts.append(model.markers.count == 1 ? "1 note" : "\(model.markers.count) notes") }
        if covered > 0 { parts.append("\(covered) hidden") }
        return parts.joined(separator: " · ")
    }
}
