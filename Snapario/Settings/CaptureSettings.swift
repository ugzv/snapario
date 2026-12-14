import SwiftUI

struct CaptureSettings: View {
    @AppStorage(Setting.learnPicks) private var learn = true
    @AppStorage(Setting.snapEdges) private var snap = true
    @AppStorage(Setting.magnifier) private var magnifier = true
    @AppStorage(Setting.haptics) private var haptics = true
    @AppStorage(Setting.showCursor) private var cursor = true
    @AppStorage(Setting.recordingLimit) private var limit = Recorder.Limit.twoMinutes
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var hasCorrections = SelectionLearning.hasCorrections
    @State private var confirmForget = false

    var body: some View {
        Section("Smart selection") {
            Toggle(isOn: $learn) {
                Text("Learn from my selections")
                Text("Scroll or press ↑ or ↓ to change the selection. Make the same adjustment twice and Snapario can remember it for similar layouts.")
            }
            if hasCorrections {
                LabeledContent("Saved corrections") {
                    Button("Forget…") { confirmForget = true }
                        .alert("Forget all saved corrections?", isPresented: $confirmForget) {
                            Button("Cancel", role: .cancel) {}
                            Button("Forget", role: .destructive) { SelectionLearning.reset() }
                        } message: {
                            Text("This clears corrections for all apps and sites on this Mac. Your screenshots stay on the shelf.")
                        }
                }
            }
            Toggle(isOn: $haptics) {
                Text("Trackpad feedback")
                Text(reduceMotion ? "Paused while Reduce Motion is on." : "Feel one tap when the selection lands on something.")
            }
            .disabled(reduceMotion)
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasCorrections = SelectionLearning.hasCorrections
        }

        Section("While dragging") {
            Toggle(isOn: $snap) {
                Text("Snap to edges")
                Text("The orange corner marks equal margins. Hold ⌘ to drag freely.")
            }
            Toggle("Show a magnifier for screenshots", isOn: $magnifier)
        }

        Section("Screen recording (no audio)") {
            Toggle("Include the pointer in videos", isOn: $cursor)
            Picker("Stop and save after", selection: $limit) {
                ForEach(Recorder.Limit.allCases, id: \.self) { choice in
                    Text(Duration.seconds(choice.rawValue).formatted(.units(allowed: [.minutes, .seconds], width: .wide))).tag(choice)
                }
            }
            // Orange marks what is on; a menu's value stays in neutral ink.
            .tint(.secondary)
        }
    }
}
