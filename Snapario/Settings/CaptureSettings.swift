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
                Text("Scroll or use ↑ and ↓ to adjust a selection. Make the same correction twice and Snapario remembers it on this Mac for similar layouts.")
            }
            if hasCorrections {
                LabeledContent("Saved corrections") {
                    Button("Forget…") { confirmForget = true }
                        .alert("Forget all selection corrections?", isPresented: $confirmForget) {
                            Button("Cancel", role: .cancel) {}
                            Button("Forget", role: .destructive) { SelectionLearning.reset() }
                        } message: {
                            Text("This clears learned selections for every app and site on this Mac. Your captures stay on the shelf.")
                        }
                }
            }
            Toggle(isOn: $haptics) {
                Text("Trackpad feedback")
                Text(reduceMotion ? "Paused while Reduce Motion is on." : "Feel a light tap when the selection settles on a target.")
            }
            .disabled(reduceMotion)
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasCorrections = SelectionLearning.hasCorrections
        }

        Section("While dragging") {
            Toggle(isOn: $snap) {
                Text("Snap to edges")
                Text("Follow the orange corner to match margins, or snap to nearby edges. Hold ⌘ to drag freely.")
            }
            Toggle("Show a magnifier for screenshots", isOn: $magnifier)
        }

        Section("Screen recording") {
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
