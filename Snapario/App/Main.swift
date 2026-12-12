import SwiftUI

/// Started as `Snapario mcp`, the program serves the shelf to an agent instead of opening
/// the app.
@main
enum Main {
    static func main() {
        if CommandLine.arguments.dropFirst().first == "mcp" {
            AgentServer.run()
        } else {
            SnaparioApp.main()
        }
    }
}

/// AppKit manages the windows. The scene provides the standard Mac menu commands.
struct SnaparioApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var app

    var body: some Scene {
        Settings { EmptyView() }
            .commands {
                CommandGroup(replacing: .appSettings) {
                    Button("Settings…") { app.showSettings() }
                        .keyboardShortcut(",", modifiers: .command)
                }
            }
    }
}
