import SnaparioCore
import SwiftUI

/// What only developers need: projects and coding agents.
struct DeveloperSettings: View {
    let store: ShelfStore
    @AppStorage(Setting.shrinkCaptures) private var shrink = true
    @State private var folders = ProjectFolders.roots
    @State private var choosing = false
    @State private var copied = false

    var body: some View {
        Section {
            LabeledContent {
                if !ProjectFolders.chosen.isEmpty {
                    Button("Find Automatically") { use([]) }
                }
                Button("Choose Folder…") { choosing = true }
            } label: {
                Text("Projects folder")
                Text(folders.isEmpty
                     ? "Sorts screenshots by project. Choose the folder that holds yours."
                     : folders.map { ($0.path as NSString).abbreviatingWithTildeInPath }.formatted(.list(type: .and)))
            }
            .fileImporter(isPresented: $choosing, allowedContentTypes: [.folder], allowsMultipleSelection: true) { result in
                if case .success(let picked) = result { use(picked) }
            }
            DisclosureGroup(store.sites.isEmpty ? "Websites in projects" : "Websites in projects (\(store.sites.count))") {
                Text("To add one, right-click a screenshot of it and choose Project, then “Always for…”.")
                    .foregroundStyle(.secondary)
                ForEach(store.sites.keys.sorted(), id: \.self) { host in
                    LabeledContent(host) {
                        Text(store.sites[host] ?? "")
                        Button("Remove") { store.alwaysPlace(site: host, in: nil) }
                            .accessibilityLabel("Remove \(host) from its project")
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
                Text("Run this once in a terminal. Claude can then look at your shelf.")
            }
            Toggle(isOn: $shrink) {
                Text("Shrink large screenshots")
                Text("Agents read them faster. Yours stay full size.")
            }
        } header: {
            Text("Coding agents")
        } footer: {
            Text("Agents see your notes, never what you’ve hidden.")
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
