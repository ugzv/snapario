import SnaparioCore
import SwiftUI

struct ShelfSettings: View {
    let store: ShelfStore
    @AppStorage(Setting.opening) private var opening = ShelfOpening.all
    @AppStorage(Setting.shelfDelay) private var delay = ShelfTimeout.Delay.normal
    @AppStorage(Setting.flight) private var flight = true
    @AppStorage(Setting.suggestTasks) private var suggest = true
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var hasPosition = ShelfPanel.hasSavedSpot

    var body: some View {
        Section {
            Picker("Open the shelf", selection: $opening) {
                Text("For all new items").tag(ShelfOpening.all)
                Text("For Snapario captures only").tag(ShelfOpening.snapario)
                Text("Manually").tag(ShelfOpening.manual)
            }
            .tint(.secondary)
            if opening != .manual {
                Picker("Hide if unused after", selection: $delay) {
                    ForEach(ShelfTimeout.Delay.allCases, id: \.self) { choice in
                        Text(Duration.seconds(choice.rawValue).formatted(.units(allowed: [.minutes, .seconds], width: .wide))).tag(choice)
                    }
                }
                .tint(.secondary)
                Toggle(isOn: $flight) {
                    Text("Animate captures into the shelf")
                    if reduceMotion { Text("Paused while Reduce Motion is on.") }
                }
                .disabled(reduceMotion)
                LabeledContent {
                    if hasPosition {
                        Button("Reset Position") { ShelfPanel.forgetSpot() }
                    }
                } label: {
                    Text("Shelf position")
                    Text(hasPosition ? "Reset saved positions on all displays." : "Drag the shelf to remember a position on this display.")
                }
            }
        } header: {
            Text("Visibility")
        } footer: {
            Text("Click the menu bar icon or press \(Shortcut.toggleShelf.label) to open the shelf for five minutes. It hides six seconds after use.")
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasPosition = ShelfPanel.hasSavedSpot
        }

        Section("Organization") {
            Toggle(isOn: $suggest) {
                Text("Suggest related captures")
                Text(Namer.isReady
                     ? "Match projects, titles and visible text on this Mac. You choose what to group."
                     : "Match recent captures by project. Text matching needs Apple Intelligence.")
            }
            .onChange(of: suggest) { _, enabled in
                if enabled { store.suggestTask() } else { store.dismissTask() }
            }
            DisclosureGroup(store.sites.isEmpty ? "Assign websites to projects" : "Website project rules (\(store.sites.count))") {
                Text("Right-click a screenshot, choose Project and select “Always for…” to assign future captures from that site.")
                    .foregroundStyle(.secondary)
                ForEach(store.sites.keys.sorted(), id: \.self) { host in
                    LabeledContent(host) {
                        Text(store.sites[host] ?? "")
                        Button("Stop Assigning") { store.alwaysPlace(site: host, in: nil) }
                            .accessibilityLabel("Stop assigning \(host) to a project")
                    }
                }
            }
            DisclosureGroup("How automatic cleanup works") {
                Text("Snapario deletes its own captures a day after use and moves unused ones to the Trash after a week. Pin a set to keep it. Files in other folders stay where they are.")
                    .foregroundStyle(.secondary)
            }
        }
    }
}
