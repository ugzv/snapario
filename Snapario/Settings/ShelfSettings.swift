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
    @State private var downloadsBlocked = false

    var body: some View {
        Section {
            Toggle(isOn: $screenshots) {
                Text("Screenshots and videos from other apps")
                Text("Taken with macOS or CleanShot.")
            }
            Toggle("Images you copy", isOn: $clipboard)
            Toggle(isOn: $downloads) {
                Text("Downloads")
                Text("The files stay in your Downloads folder.")
            }
            if downloads && downloadsBlocked {
                LabeledContent {
                    Button("Allow…") {
                        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_FilesAndFolders") {
                            NSWorkspace.shared.open(url)
                        }
                    }
                    .buttonStyle(.borderedProminent)
                } label: {
                    Text("macOS is blocking your Downloads folder")
                    Text("Turn it on for Snapario in System Settings.")
                }
            }
        } header: {
            Text("Also put on the shelf")
        }
        .onChange(of: [screenshots, clipboard, downloads]) { updateSources() }
        .task(id: downloads) { await checkDownloads() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            Task { await checkDownloads() }
        }

        Section {
            Picker("Clear old ones", selection: $keepDays) {
                Text("Automatically").tag(0)
                ForEach([7, 30, 90], id: \.self) { days in
                    Text("After \(days) days").tag(days)
                }
                Text("Never").tag(-1)
            }
            .tint(.secondary)
        } header: {
            Text("Cleaning up")
        } footer: {
            Text(cleanupNote)
        }

        Section {
            Picker("Open the shelf", selection: $opening) {
                Text("For anything new").tag(ShelfOpening.all)
                Text("For screenshots and copied images").tag(ShelfOpening.captures)
                Text("For Snapario’s screenshots").tag(ShelfOpening.snapario)
                Text("Only when I ask").tag(ShelfOpening.manual)
            }
            .tint(.secondary)
            if opening != .manual {
                Picker("Hide it after", selection: $delay) {
                    ForEach(ShelfTimeout.Delay.allCases, id: \.self) { choice in
                        Text(Duration.seconds(choice.rawValue).formatted(.units(allowed: [.minutes, .seconds], width: .wide))).tag(choice)
                    }
                }
                .tint(.secondary)
                Toggle(isOn: $flight) {
                    Text("Fly new screenshots to the shelf")
                    if reduceMotion { Text("Paused while Reduce Motion is on.") }
                }
                .disabled(reduceMotion)
                if hasPosition {
                    LabeledContent("You moved the shelf") {
                        Button("Move It Back") { ShelfPanel.forgetSpot() }
                    }
                }
            }
        } header: {
            Text("Opening")
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasPosition = ShelfPanel.hasSavedSpot
        }

        Section {
            Toggle(isOn: $nameImages) {
                Text("Name screenshots by what they show")
                Text(Namer.isReady ? "Apple Intelligence does it on your Mac." : "Needs Apple Intelligence, which is off or not on this Mac.")
            }
            .onChange(of: nameImages) { if nameImages { store.nameUnnamed() } }
            Toggle(isOn: $suggest) {
                Text("Suggest what belongs together")
                Text("You decide what gets grouped.")
            }
            .onChange(of: suggest) { _, enabled in
                if enabled { store.suggestTask() } else { store.dismissTask() }
            }
        } header: {
            Text("Names and groups")
        }
    }

    /// Off the main thread, since macOS may first ask the person. Starts the watch once it is allowed.
    private func checkDownloads() async {
        guard downloads else { return }
        let blocked = await Task.detached { FolderWatcher.isBlocked(FolderWatcher.downloads) }.value
        if downloadsBlocked && !blocked { updateSources() }
        downloadsBlocked = blocked
    }

    private var cleanupNote: String {
        if keepDays == -1 { return "Everything stays until you remove it." }
        let timing = keepDays == 0
            ? "Used screenshots are deleted after a day. Unused ones go to the Trash after a week."
            : "Counted from the last use. Used screenshots are deleted, unused ones go to the Trash."
        return timing + " Pinned ones and files in your own folders stay."
    }
}
