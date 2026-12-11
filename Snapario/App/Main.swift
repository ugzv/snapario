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

/// Snapario shows itself through the menu bar icon and the shelf, which the delegate sets up.
/// The one scene is there for the standard main menu: while the notes window is open, that
/// menu is what makes copy, paste and close work.
struct SnaparioApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var app

    var body: some Scene {
        Settings { EmptyView() }
            // There is no settings window to open: the settings are in the icon's menu.
            .commands { CommandGroup(replacing: .appSettings) {} }
    }
}
