import SnaparioCore
import SwiftUI

struct CaptureSettings: View {
    let store: ShelfStore
    @AppStorage(Setting.shareLight) private var light = true
    @AppStorage(Setting.screenshotFolder) private var folder: String?
    @AppStorage(Setting.copyDays) private var copyDays = 0
    @State private var choosing = false
    @AppStorage(Setting.markFirst) private var markFirst = false
    @AppStorage(Setting.snapEdges) private var snap = true
    @AppStorage(Setting.magnifier) private var magnifier = true
    @AppStorage(Setting.keepScrolling) private var keepScrolling = true
    @AppStorage(Setting.haptics) private var haptics = true
    @AppStorage(Setting.learnPicks) private var learn = true
    @State private var hasLearned = SelectionLearning.hasCorrections
    @AppStorage(Setting.showCursor) private var cursor = true
    @AppStorage(Setting.recordingLimit) private var limit = Recorder.Limit.twoMinutes
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var destination: URL? { folder.map { URL(fileURLWithPath: $0, isDirectory: true) } }

    private func useFolder(_ path: String?) {
        guard path != folder else { return }
        copyDays = 0
        ShelfDisk.copies.forget()
        folder = path
    }

    var body: some View {
        Section {
            Toggle(isOn: $light) {
                Text("Share smaller files")
                Text("They look the same. Your original doesn’t change.")
            }
            .onChange(of: light) { store.refreshAllExports() }
            LabeledContent {
                if let destination {
                    Button("Show in Finder", systemImage: "folder") {
                        NSWorkspace.shared.activateFileViewerSelecting([destination])
                    }
                    .labelStyle(.iconOnly)
                    .help("Show in Finder")
                    Button("Stop") { useFolder(nil) }
                }
                Button(folder == nil ? "Choose Folder…" : "Change…") { choosing = true }
            } label: {
                Text("Save a copy to a folder")
                if let destination {
                    Text(destination.lastPathComponent)
                        .lineLimit(1).truncationMode(.middle)
                        .help(destination.path)
                        .accessibilityLabel(Text(destination.path))
                }
            }
            .fileImporter(isPresented: $choosing, allowedContentTypes: [.folder]) { result in
                if case .success(let picked) = result { useFolder(picked.path) }
            }
            if folder != nil {
                Picker("Delete the copy", selection: $copyDays) {
                    Text("Never").tag(0)
                    ForEach(ScreenshotCopies.periods, id: \.self) { days in
                        Text(days == 1 ? "After 1 day" : "After \(days) days").tag(days)
                    }
                }
                .tint(.secondary)
                .onChange(of: copyDays) { old, new in
                    if old == 0 || new == 0 { ShelfDisk.copies.forget() }
                }
            }
        } header: {
            Text("Screenshots")
        } footer: {
            if folder != nil, copyDays != 0 { Text("Goes for new copies, pinned ones too. They move to the Trash, unless you have changed them.") }
        }

        Section("Selecting") {
            Toggle(isOn: $markFirst) {
                Text("Mark every screenshot before it’s copied")
                Text(markFirst ? "Hold ⌥ to skip it for one." : "Or hold ⌥ to do it for one.")
            }
            Toggle(isOn: $snap) {
                Text("Snap to edges")
                Text("Hold ⌘ to drag freely.")
            }
            Toggle("Magnify the corner while dragging", isOn: $magnifier)
            Toggle(isOn: $keepScrolling) {
                Text("Keep scrolling for a longer screenshot")
                Text("Take one, then just scroll. Press ↩ when you have it all.")
            }
            AutoScrollRow()
            Toggle(isOn: $haptics) {
                Text("Feel a light tap on the trackpad")
                Text(reduceMotion ? "Paused while Reduce Motion is on." : "When something is found, taken or dropped.")
            }
            .disabled(reduceMotion)
            Toggle(isOn: $learn) {
                Text("Remember what I pick")
                Text("Scroll while pointing to pick more or less. After the same pick twice, it comes first.")
            }
            if hasLearned {
                LabeledContent("Picks it remembers") {
                    Button("Forget Them") { SelectionLearning.reset() }
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasLearned = SelectionLearning.hasCorrections
        }

        Section {
            Toggle("Show the pointer", isOn: $cursor)
            Picker("Stop after", selection: $limit) {
                ForEach(Recorder.Limit.allCases, id: \.self) { choice in
                    Text(Duration.seconds(choice.rawValue).formatted(.units(allowed: [.minutes, .seconds], width: .wide))).tag(choice)
                }
            }
            // Orange marks what is on; a menu's value stays in neutral ink.
            .tint(.secondary)
        } header: {
            Text("Video")
        } footer: {
            Text("Videos have no sound.")
        }
    }
}

/// Has Snapario scroll pages by itself. It is a switch only once macOS allows that, so it never
/// says on while nothing would scroll.
struct AutoScrollRow: View {
    @AppStorage(Setting.autoScroll) private var on = AutoScroll.isAllowed
    @State private var allowed = AutoScroll.isAllowed

    var body: some View {
        Group {
            if allowed {
                Toggle(isOn: $on) { label }
            } else {
                LabeledContent {
                    Button("Allow…") {
                        on = true
                        AutoScroll.askForAccess()
                    }
                } label: { label }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in allowed = AutoScroll.isAllowed }
        // Allowing it takes effect at once, with System Settings still in front.
        .task(id: on) {
            while on, !allowed, (try? await Task.sleep(for: .seconds(1))) != nil { allowed = AutoScroll.isAllowed }
        }
    }

    @ViewBuilder private var label: some View {
        Text("Scroll long pages for me")
        if on, !allowed {
            Text("Turn on Snapario under Accessibility in System Settings.")
        } else {
            Text("\(Shortcut.chosen(.captureLong).map { "Press \($0.label)" } ?? "Choose Long Page") and click a page to get all of it.")
        }
    }
}
