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
    static let size = CGSize(width: 540, height: 724)
    /// False when it opens later, because a capture found no screen access.
    let welcome: Bool
    let finish: (_ capture: Bool) -> Void
    @State private var allowed = ScreenAccess.allowed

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
                Section { ScreenAccessRow() }
                Section {
                    ShortcutRow(action: .capture, title: "Take a screenshot")
                    ShortcutRow(action: .record, title: "Record a video")
                    ShortcutRow(action: .toggleShelf, title: "Show the shelf")
                } header: {
                    Text("Shortcuts")
                } footer: {
                    Text("Click one to type other keys. Settings has the rest.")
                }
                Section {
                    LoginToggle()
                } footer: {
                    Text("Your macOS screenshots and downloads come onto the shelf too, so macOS may ask to let Snapario see your Desktop and Downloads.")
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
