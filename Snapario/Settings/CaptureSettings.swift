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

    var body: some View {
        Section {
            LabeledContent {
                if folder != nil {
                    Button("Stop Saving Copies") { folder = nil }
                }
                Button("Choose Folder…") { choosing = true }
            } label: {
                Text("Save to")
                if let folder {
                    Text((folder as NSString).lastPathComponent)
                        .lineLimit(1).truncationMode(.middle)
                        .help(folder)
                        .accessibilityLabel(Text(folder))
                } else {
                    Text("Shelf only")
                }
            }
            .fileImporter(isPresented: $choosing, allowedContentTypes: [.folder]) { result in
                if case .success(let picked) = result { folder = picked.path }
            }
        } header: {
            Text("Screenshots")
        } footer: {
            Text("Keep a PNG of each new screenshot. Later edits and clearing the shelf leave saved copies unchanged.")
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
