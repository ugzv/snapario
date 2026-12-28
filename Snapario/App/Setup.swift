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
        Windows.shared.show(title: "Set Up Snapario", showsTitle: false, size: SetupView.size(welcome: welcome), id: Windows.setupID, onClose: { [weak self] in
            UserDefaults.standard.set("done", forKey: Setting.setup)
            if welcome { UsageCount.shared.setUp() }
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

/// The first window on a new Mac: what Snapario needs before a first screenshot, and no more. The
/// rest is offered when it is of use, or found in Settings. Each choice applies at once.
struct SetupView: View {
    /// Tall enough for all of it under the title bar, so nothing has to scroll.
    static func size(welcome: Bool = true, misplaced: Bool = AppPlace.isMisplaced) -> CGSize {
        CGSize(width: 540, height: (welcome ? 624 : 356) + (misplaced ? 58 : 0))
    }
    /// False when it opens later, because a capture found no screen access.
    let welcome: Bool
    /// True when Snapario runs from the disk image or Downloads.
    var misplaced = AppPlace.isMisplaced
    @State var allowed = ScreenAccess.allowed
    let finish: (_ capture: Bool) -> Void
    private let keys = HotKeys.shared

    var body: some View {
        VStack(spacing: 0) {
            VStack(spacing: 6) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 76, height: 76)
                    .shadow(color: Brand.orange.opacity(0.28), radius: 14, y: 6)
                    .padding(.bottom, 4)
                Text(welcome ? "Welcome to Snapario" : "Snapario can’t see the screen")
                    // Rounded, like the name in the logo.
                    .font(.system(.title, design: .rounded, weight: .bold))
                if welcome {
                    // The mark is drawn sitting on the line, as a letter would.
                    Text("Your screenshots wait on a shelf, ready to drop anywhere.\nIt’s up in the menu bar: \(Text(Brand.glyph).foregroundStyle(.primary).baselineOffset(-3))")
                        .foregroundStyle(.secondary)
                        .multilineTextAlignment(.center)
                        .lineSpacing(2)
                }
            }
            .padding(.top, 34)
            Form {
                // First, since the rest is asked again of the moved copy.
                if misplaced { Section { MoveRow() } }
                Section { ScreenAccessRow(allowed: allowed) }
                if welcome {
                    Section {
                        ShortcutRow(action: .capture, title: "Take a screenshot")
                        ShortcutRow(action: .record, title: "Record a video")
                    } footer: {
                        let tabs = [ShortcutAction.capture, .record].contains { keys.shortcut(for: $0)?.switchesTabs == true }
                        Text(tabs ? "These keys no longer switch browser tabs. Click to change them." : "Click keys to change them.")
                    }
                    Section {
                        LoginToggle()
                    } footer: {
                        VStack(alignment: .leading, spacing: 5) {
                            Text("Allow Desktop and Downloads if asked, and new files there join the shelf.")
                            Text("Snapario counts how many Macs use it, with no ID. Opt out in Settings → Privacy.")
                        }
                        .padding(.top, 6)
                    }
                }
            }
            .formStyle(.grouped)
            // One surface from the welcome to the buttons.
            .scrollContentBackground(.hidden)
            .scrollBounceBehavior(.basedOnSize)
            HStack {
                Spacer()
                Button(welcome || allowed ? "Done" : "Not Now") { finish(false) }
                if welcome || allowed {
                    Button("Take a Screenshot") { finish(true) }
                        .buttonStyle(.borderedProminent)
                        .keyboardShortcut(.defaultAction)
                        .disabled(!allowed)
                }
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
