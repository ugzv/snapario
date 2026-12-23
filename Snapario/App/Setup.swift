import SnaparioCore
import SwiftUI

extension AppDelegate {
    /// False on a first launch, and on one macOS restarted to apply screen access during
    /// setup. A Mac that already let Snapario see the screen was set up before this window
    /// existed, and is marked so here.
    func checkSetUp() -> Bool {
        let defaults = UserDefaults.standard
        if defaults.string(forKey: Setting.setup) == nil, ScreenAccess.allowed { defaults.set("done", forKey: Setting.setup) }
        return defaults.string(forKey: Setting.setup) == "done"
    }

    /// Opens the setup window: on a first launch, and when a capture needs screen access
    /// Snapario doesn't have. Closing it finishes setup and starts watching folders, so macOS
    /// asks about them only after this window has said why.
    func showSetup() {
        let defaults = UserDefaults.standard
        let welcome = defaults.string(forKey: Setting.setup) != "done"
        if welcome { defaults.set("open", forKey: Setting.setup) }
        Windows.shared.show(title: "Set Up Snapario", showsTitle: false, size: SetupView.size, id: Windows.setupID, onClose: { [weak self] in
            UserDefaults.standard.set("done", forKey: Setting.setup)
            // The window said so.
            if welcome { UsageCount.shared.answered() }
            self?.updateSources()
        }) { window in
            SetupView(welcome: welcome) { [weak self] capture in
                window.close()
                if capture { self?.capture?.begin() } else { self?.showShelf() }
            }
        }
    }

    /// Shows the shelf, which leaves on its own if nothing on it gets used.
    func showShelf() {
        panel?.show()
        timeout?.hide(after: ShelfTimeout.unused)
    }
}

/// The first window on a new Mac: what Snapario needs, the keys that start it, and whether it
/// opens at login. Each choice applies at once.
struct SetupView: View {
    /// Tall enough for all of it under the title bar, so nothing has to scroll.
    static let size = CGSize(width: 540, height: 784)
    /// False when it opens later, because a capture found no screen access.
    let welcome: Bool
    /// True when Snapario runs from the disk image or Downloads.
    var misplaced = AppPlace.isMisplaced
    let finish: (_ capture: Bool) -> Void
    @State private var allowed = ScreenAccess.allowed
    private let keys = HotKeys.shared

    var body: some View {
        VStack(spacing: 0) {
            VStack(spacing: 6) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 76, height: 76)
                    .shadow(color: Brand.orange.opacity(0.28), radius: 14, y: 6)
                    .padding(.bottom, 4)
                Text(welcome ? "Welcome to Snapario" : "Snapario can’t see the screen yet")
                    // Rounded, like the name in the logo.
                    .font(.system(.title, design: .rounded, weight: .bold))
                // The mark is drawn sitting on the line, as a letter would.
                Text("Screenshots wait on a shelf, ready to drop anywhere.\nIt lives in the menu bar: \(Text(Brand.glyph).foregroundStyle(.primary).baselineOffset(-3))")
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.center)
                    .lineSpacing(2)
            }
            .padding(.top, 34)
            Form {
                // First, since the rest is asked again of the moved copy.
                if misplaced { Section { MoveRow() } }
                Section { ScreenAccessRow() }
                Section {
                    ShortcutRow(action: .capture, title: "Take a screenshot", mentionsTabs: false)
                    ShortcutRow(action: .record, title: "Record a video", mentionsTabs: false)
                    ShortcutRow(action: .toggleShelf, title: "Show the shelf", mentionsTabs: false)
                } header: {
                    Text("Shortcuts")
                } footer: {
                    // Said once here, not on each row.
                    let tabs = [ShortcutAction.capture, .record, .toggleShelf].contains { keys.shortcut(for: $0)?.switchesTabs == true }
                    Text("Click one to type other keys." + (tabs ? " While Snapario has them, they won’t switch browser tabs." : ""))
                }
                Section {
                    AutoScrollRow()
                    LoginToggle()
                } footer: {
                    Text("Your Mac’s screenshots and downloads join the shelf too, so macOS may ask about your Desktop and Downloads.\n\nSnapario counts how many Macs it runs on, without an ID. To leave yours out, go to Settings → Privacy.")
                }
            }
            .formStyle(.grouped)
            // One surface from the welcome to the buttons.
            .scrollContentBackground(.hidden)
            .scrollBounceBehavior(.basedOnSize)
            HStack {
                Spacer()
                Button("Done") { finish(false) }
                Button("Take a Screenshot") { finish(true) }
                    .buttonStyle(.borderedProminent)
                    .keyboardShortcut(.defaultAction)
                    .disabled(!allowed)
            }
            .controlSize(.large)
            .padding(.horizontal, 20)
            .padding(.bottom, 20)
        }
        .toggleStyle(.switch)
        .tint(Brand.orange)
        // A little of the icon's warmth behind the welcome.
        .background(alignment: .top) {
            EllipticalGradient(colors: [Brand.orange.opacity(0.14), Brand.orange.opacity(0)], center: .top, endRadiusFraction: 1)
                .frame(height: 300)
                // From the window's very top, behind the title bar too.
                .ignoresSafeArea()
        }
        .background(Color(nsColor: .textBackgroundColor))
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            allowed = ScreenAccess.allowed
            HotKeys.shared.refresh()
        }
    }
}

/// Where the app runs from, and the move into Applications.
enum AppPlace {
    static var isMisplaced: Bool {
        #if DEBUG
        false
        #else
        AppMove.isMisplaced(Bundle.main.bundleURL)
        #endif
    }

    /// Copies Snapario into Applications, or the person's own when they can't write there, and
    /// opens that copy once this one has quit, so the shortcuts are free for it.
    static func move() throws {
        let app = Bundle.main.bundleURL
        let moved: URL
        do {
            moved = try AppMove.install(app, into: URL(fileURLWithPath: "/Applications"))
        } catch CocoaError.fileWriteNoPermission {
            moved = try AppMove.install(app, into: FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications"))
        }
        let relaunch = Process()
        relaunch.executableURL = URL(fileURLWithPath: "/bin/sh")
        relaunch.arguments = ["-c", "while /bin/kill -0 \(ProcessInfo.processInfo.processIdentifier) 2>/dev/null; do /bin/sleep 0.2; done; /usr/bin/open \"$0\"", moved.path]
        try relaunch.run()
        NSApp.terminate(nil)
    }
}

/// Shown while Snapario runs from the disk image or Downloads.
struct MoveRow: View {
    @State private var failure: String?

    var body: some View {
        LabeledContent {
            Button("Move to Applications") {
                do { try AppPlace.move() } catch { failure = error.localizedDescription }
            }
            .buttonStyle(.borderedProminent)
        } label: {
            Text("Not in Applications yet")
            Text(failure ?? "There it can open at login and update itself.")
                .foregroundStyle(failure == nil ? Color.secondary : Color.red)
        }
    }
}
