import SnaparioCore
import SwiftUI

/// What only some people need: projects, coding agents and what Snapario has learned.
struct AdvancedSettings: View {
    let store: ShelfStore
    @AppStorage(Setting.shrinkCaptures) private var shrink = true
    @AppStorage(Setting.learnPicks) private var learn = true
    @State private var folders = ProjectFolders.roots
    @State private var choosing = false
    @State private var copied = false
    @State private var hasCorrections = SelectionLearning.hasCorrections
    @State private var confirmForget = false

    var body: some View {
        Section("Projects") {
            LabeledContent {
                if !ProjectFolders.chosen.isEmpty {
                    Button("Find Automatically") { use([]) }
                }
                Button("Choose…") { choosing = true }
            } label: {
                Text("Projects folder")
                Text(folders.isEmpty
                     ? "None found. Choose the folder that holds your projects to sort captures by them."
                     : folders.map { ($0.path as NSString).abbreviatingWithTildeInPath }.formatted(.list(type: .and)))
            }
            .fileImporter(isPresented: $choosing, allowedContentTypes: [.folder], allowsMultipleSelection: true) { result in
                if case .success(let picked) = result { use(picked) }
            }
            DisclosureGroup(store.sites.isEmpty ? "Assign websites to projects" : "Website assignments (\(store.sites.count))") {
                Text("Right-click a website capture and choose a project. Reopen the Project menu and select “Always for…” to remember it.")
                    .foregroundStyle(.secondary)
                ForEach(store.sites.keys.sorted(), id: \.self) { host in
                    LabeledContent(host) {
                        Text(store.sites[host] ?? "")
                        Button("Stop Assigning") { store.alwaysPlace(site: host, in: nil) }
                            .accessibilityLabel("Stop assigning \(host) to a project")
                    }
                }
            }
        }

        Section {
            LabeledContent {
                Button(copied ? "Copied" : "Copy Command") {
                    NSPasteboard.general.clearContents()
                    copied = NSPasteboard.general.setString(Self.connect, forType: .string)
                }
                .task(id: copied) {
                    guard copied, (try? await Task.sleep(for: .seconds(2))) != nil else { return }
                    copied = false
                }
            } label: {
                Text("Connect Claude Code")
                Text("Run the command once in a terminal. Agents can then ask for what is on your shelf.")
            }
            Toggle(isOn: $shrink) {
                Text("Shrink large screenshots")
                Text("Limit the longer side to \(Annotator.maxLongSide) pixels, or the width to \(Annotator.maxTallWidth) for a long page.")
            }
        } header: {
            Text("Coding agents")
        } footer: {
            Text("Agent copies include notes and keep private areas covered. They omit backgrounds, watermarks and the info strip.")
        }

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
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasCorrections = SelectionLearning.hasCorrections
        }
    }

    /// The path is quoted, as the app can be in a folder with a space in its name.
    private static var connect: String {
        let path = Bundle.main.executablePath ?? "/Applications/Snapario.app/Contents/MacOS/Snapario"
        return "claude mcp add --scope user snapario -- '\(path.replacing("'", with: "'\\''"))' mcp"
    }

    private func use(_ picked: [URL]) {
        ProjectFolders.chosen = picked
        folders = ProjectFolders.roots
    }
}
