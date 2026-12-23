import SnaparioCore
import SwiftUI

struct CaptureSettings: View {
    @AppStorage(Setting.screenshotFolder) private var folder: String?
    @AppStorage(Setting.copyDays) private var copyDays = 0
    @State private var choosing = false
    @AppStorage(Setting.markFirst) private var markFirst = false
    @AppStorage(Setting.snapEdges) private var snap = true
    @AppStorage(Setting.magnifier) private var magnifier = true
    @AppStorage(Setting.keepScrolling) private var keepScrolling = true
    @AppStorage(Setting.haptics) private var haptics = true
    @AppStorage(Setting.showCursor) private var cursor = true
    @AppStorage(Setting.recordingLimit) private var limit = Recorder.Limit.twoMinutes
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var destination: URL {
        folder.map { URL(fileURLWithPath: $0, isDirectory: true) } ?? ShelfDisk.captures
    }

    private func useFolder(_ path: String?) {
        guard path != folder else { return }
        copyDays = 0
        ShelfDisk.copies.forget()
        folder = path
    }

    private var folderNote: String {
        if folder == nil { return "The shelf keeps the originals. Choose a folder to also save a PNG of each new screenshot." }
        if copyDays == 0 { return "Shelf cleanup leaves saved PNGs alone. A time limit applies only to new copies." }
        return "Only new, unchanged copies go to the Trash. This also applies to pinned screenshots. Choose Never to cancel."
    }

    var body: some View {
        Section {
            LabeledContent {
                Button("Show in Finder", systemImage: "folder") {
                    NSWorkspace.shared.activateFileViewerSelecting([destination])
                }
                .labelStyle(.iconOnly)
                .help("Show in Finder")
                if folder != nil {
                    Button("Stop Saving Copies") { useFolder(nil) }
                }
                Button("Choose Folder…") { choosing = true }
            } label: {
                Text("Save to")
                Text(folder == nil ? "Snapario › Captures" : destination.lastPathComponent)
                    .lineLimit(1).truncationMode(.middle)
                    .help(destination.path)
                    .accessibilityLabel(Text(destination.path))
            }
            .fileImporter(isPresented: $choosing, allowedContentTypes: [.folder]) { result in
                if case .success(let picked) = result { useFolder(picked.path) }
            }
            if folder != nil {
                Picker("Move copies to Trash", selection: $copyDays) {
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
            Text(folderNote)
        }

        Section("Selecting") {
            Picker(selection: $markFirst) {
                Text("Take the picture").tag(false)
                Text("Mark it first").tag(true)
            } label: {
                Text("After selecting")
                Text(markFirst ? "The marking tools open on every picture. Press ↩ to copy it, or hold ⌥ to skip them." : "Hold ⌥ to mark one before it is copied.")
            }
            .tint(.secondary)
            Toggle(isOn: $snap) {
                Text("Snap to edges")
                Text("The orange corner marks equal margins. Hold ⌘ to drag freely.")
            }
            Toggle(isOn: $magnifier) {
                Text("Show a magnifier")
                Text("See the corner up close while dragging a screenshot.")
            }
            Toggle(isOn: $keepScrolling) {
                Text("Scroll on for a longer picture")
                Text("Scroll right after a screenshot and it grows with the page. Press ↩ when it has it all.")
            }
            AutoScrollRow()
            Toggle(isOn: $haptics) {
                Text("Trackpad feedback")
                Text(reduceMotion ? "Paused while Reduce Motion is on." : "Feel a tap when something is found or taken, lands on the shelf, or is dropped into an app.")
            }
            .disabled(reduceMotion)
        }

        Section {
            Toggle("Include the pointer in videos", isOn: $cursor)
            Picker("Stop and save after", selection: $limit) {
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

/// Switches on scrolling pages by itself, which macOS has to allow. Off until someone wants it.
struct AutoScrollRow: View {
    @AppStorage(Setting.autoScroll) private var on = AutoScroll.isAllowed
    @State private var allowed = AutoScroll.isAllowed

    var body: some View {
        Toggle(isOn: $on) {
            Text("Scroll pages for me")
            Text("Captures a whole page without you scrolling: press \(Shortcut.chosen(.captureLong)?.label ?? "Scroll in the capture bar") and click it.")
        }
        .onChange(of: on) { if on, !allowed { AutoScroll.askForAccess() } }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in allowed = AutoScroll.isAllowed }
        if on, !allowed {
            LabeledContent {
                Button("Allow…", action: AutoScroll.askForAccess)
            } label: {
                Text("Waiting for your OK")
                Text("Turn on Snapario under Accessibility in System Settings.")
            }
        }
    }
}
