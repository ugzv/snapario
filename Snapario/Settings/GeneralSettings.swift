import ServiceManagement
import SwiftUI

struct GeneralSettings: View {
    @State private var updates = Updater.isAutomatic

    var body: some View {
        Section("Access") { ScreenAccessRow() }
        Section("Startup") { LoginToggle() }

        if Updater.isOn {
            Section("Updates") {
                Toggle(isOn: $updates) {
                    Text("Update automatically")
                    Text("Looks for a new version once a day and installs it when you lock your Mac or quit Snapario.")
                }
                .onChange(of: updates) { Updater.isAutomatic = updates }
                if let version = Updater.state.ready {
                    LabeledContent {
                        Button("Restart Now") { Updater.restart() }
                    } label: {
                        Text("Version \(version) is ready")
                        Text("It goes in when you lock your Mac or quit Snapario.")
                    }
                } else {
                    LabeledContent {
                        Button(Updater.state.canCheck ? "Check Now" : "Checking…") { Updater.check() }
                            .disabled(!Updater.state.canCheck)
                    } label: {
                        Text("Check for updates")
                        if let last = Updater.lastCheck { Text("Last checked \(last.formatted(.relative(presentation: .named))).") }
                    }
                }
            }
        }
    }
}

/// macOS's permission to see the screen, which screenshots and video need.
enum ScreenAccess {
    static var allowed: Bool { CGPreflightScreenCaptureAccess() }

    /// Puts Snapario on the list in System Settings and opens it there. Opening the list
    /// alone would not show Snapario until it had asked. The first time, macOS also asks
    /// with a prompt of its own.
    static func ask() {
        CGRequestScreenCaptureAccess()
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
            NSWorkspace.shared.open(url)
        }
    }
}

/// Whether Snapario may see the screen, and the way to allow it. macOS applies the change
/// once Snapario reopens, which it offers to do.
struct ScreenAccessRow: View {
    @State private var allowed = ScreenAccess.allowed

    var body: some View {
        LabeledContent {
            if allowed {
                Label("Allowed", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
            } else {
                Button("Allow…", action: ScreenAccess.ask)
            }
        } label: {
            Text("Screen recording")
            Text(allowed ? "Required for screenshots and video." : "Turn on Snapario in System Settings, then let macOS reopen it.")
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            allowed = ScreenAccess.allowed
        }
    }
}

struct LoginToggle: View {
    @State private var login = SMAppService.mainApp.status
    @State private var loginError: String?

    var body: some View {
        Toggle(isOn: Binding(get: { login == .enabled }, set: setLogin)) {
            Text("Open Snapario at login")
            Text("So your shortcuts work after you restart your Mac.")
        }
        .disabled(login == .requiresApproval)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            login = SMAppService.mainApp.status
            loginError = nil
        }
        if login == .requiresApproval || loginError != nil {
            LabeledContent {
                Button("Login Items…") { SMAppService.openSystemSettingsLoginItems() }
            } label: {
                Text(login == .requiresApproval ? "Allow Snapario in Login Items to open it at login." : loginError ?? "")
            }
        }
    }

    private func setLogin(_ enabled: Bool) {
        loginError = nil
        do {
            if enabled { try SMAppService.mainApp.register() }
            else { try SMAppService.mainApp.unregister() }
        } catch {
            loginError = error.localizedDescription
        }
        login = SMAppService.mainApp.status
    }
}
