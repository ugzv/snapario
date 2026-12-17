import SwiftUI

struct CaptureSettings: View {
    @AppStorage(Setting.screenshotFolder) private var folder: String?
    @State private var choosing = false
    @AppStorage(Setting.snapEdges) private var snap = true
    @AppStorage(Setting.magnifier) private var magnifier = true
    @AppStorage(Setting.haptics) private var haptics = true
    @AppStorage(Setting.showCursor) private var cursor = true
    @AppStorage(Setting.recordingLimit) private var limit = Recorder.Limit.twoMinutes
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var destination: URL {
        folder.map { URL(fileURLWithPath: $0, isDirectory: true) } ?? ShelfDisk.captures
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
                    Button("Stop Saving Copies") { folder = nil }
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
                if case .success(let picked) = result { folder = picked.path }
            }
        } header: {
            Text("Screenshots")
        } footer: {
            Text(folder == nil
                 ? "The shelf keeps the originals. Choose a folder to also save a PNG of each new screenshot."
                 : "Shelf edits and cleanup leave saved PNGs unchanged.")
        }

        Section("Selecting") {
            Toggle(isOn: $snap) {
                Text("Snap to edges")
                Text("The orange corner marks equal margins. Hold ⌘ to drag freely.")
            }
            Toggle(isOn: $magnifier) {
                Text("Show a magnifier")
                Text("See the corner up close while dragging a screenshot.")
            }
            Toggle(isOn: $haptics) {
                Text("Trackpad feedback")
                Text(reduceMotion ? "Paused while Reduce Motion is on." : "Feel a light tap when something is found, changed or taken.")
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
