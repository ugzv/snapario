import SnaparioCore
import SwiftUI

struct ShelfSettings: View {
    let store: ShelfStore
    let updateSources: () -> Void
    @AppStorage(Setting.clipboard) private var clipboard = true
    @AppStorage(Setting.downloads) private var downloads = true
    @AppStorage(Setting.screenshots) private var screenshots = true
    @AppStorage(Setting.nameImages) private var nameImages = true
    @AppStorage(Setting.opening) private var opening = ShelfOpening.all
    @AppStorage(Setting.shelfDelay) private var delay = ShelfTimeout.Delay.normal
    @AppStorage(Setting.keepDays) private var keepDays = 0
    @AppStorage(Setting.flight) private var flight = true
    @AppStorage(Setting.suggestTasks) private var suggest = true
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var hasPosition = ShelfPanel.hasSavedSpot

    var body: some View {
        Section {
            Toggle(isOn: $screenshots) {
                Text("Captures from other apps")
                Text("Include macOS screenshots and recordings, plus pictures and videos from your CleanShot or Screenshots folder.")
            }
            Toggle(isOn: $clipboard) {
                Text("Clipboard images")
                Text("Save a PNG when you copy just an image.")
            }
            Toggle(isOn: $downloads) {
                Text("Downloads")
                Text("Show new files from Downloads without moving them.")
            }
        } header: {
            Text("Add automatically")
        } footer: {
            Text("Turning a source off keeps existing items. Turning it back on adds only new items.")
        }
        .onChange(of: [screenshots, clipboard, downloads]) { updateSources() }

        Section {
            Picker("Remove from shelf", selection: $keepDays) {
                Text("Smart").tag(0)
                ForEach([7, 30, 90], id: \.self) { days in
                    Text("After \(days) days").tag(days)
                }
                Text("Never").tag(-1)
            }
            .tint(.secondary)
        } header: {
            Text("Automatic cleanup")
        } footer: {
            Text(cleanupNote)
        }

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
                    Text(hasPosition ? "Reset affects all displays." : "Drag the shelf to set its position on this display.")
                }
            }
        } header: {
            Text("Opening and hiding")
        } footer: {
            Text("Click the menu bar icon\(Shortcut.chosen(.toggleShelf).map { " or press \($0.label)" } ?? "") to open the shelf. It hides after five idle minutes, or six seconds after a copy, paste or drop.")
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasPosition = ShelfPanel.hasSavedSpot
        }

        Section {
            Toggle(isOn: $nameImages) {
                Text("Name pictures from what they show")
                Text(Namer.isReady
                     ? "When a window’s title says little, Apple Intelligence names the picture on this Mac."
                     : "Requires Apple Intelligence, which is currently unavailable.")
            }
            .onChange(of: nameImages) { if nameImages { store.nameUnnamed() } }
            Toggle(isOn: $suggest) {
                Text("Suggest related captures")
                Text(Namer.isReady
                     ? "Find matches by project, title and visible text on this Mac. You decide what to group."
                     : "Match recent captures by project. Text matching needs Apple Intelligence.")
            }
            .onChange(of: suggest) { _, enabled in
                if enabled { store.suggestTask() } else { store.dismissTask() }
            }
        } header: {
            Text("Names and sets")
        }
    }

    private var cleanupNote: String {
        if keepDays == -1 { return "Items stay on the shelf until you remove them." }
        let timing = keepDays == 0
            ? "Snapario deletes used originals a day after last use and moves unused ones to the Trash after a week."
            : "Time starts when an item arrives and resets on use. Snapario deletes used originals and moves unused ones to the Trash."
        return timing + " Pinned items and files in other folders stay put."
    }
}
