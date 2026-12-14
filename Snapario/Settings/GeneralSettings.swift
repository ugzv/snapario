import ServiceManagement
import SwiftUI

struct GeneralSettings: View {
    @State private var allowed = CGPreflightScreenCaptureAccess()
    @State private var login = SMAppService.mainApp.status
    @State private var loginError: String?
    @State private var updates = Updater.isAutomatic

    var body: some View {
        Section("Access") {
            LabeledContent {
                if allowed {
                    Label("Allowed", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                } else {
                    Button("Open System Settings…") {
                        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
                            NSWorkspace.shared.open(url)
                        }
                    }
                }
            } label: {
                Text("Screen recording")
                Text(allowed ? "Required for screenshots and video." : "Turn on Snapario, then quit and reopen it.")
            }
        }

        Section("Startup") {
            Toggle("Open Snapario at login", isOn: Binding(get: { login == .enabled }, set: setLogin))
                .disabled(login == .requiresApproval)
            if login == .requiresApproval || loginError != nil {
                LabeledContent {
                    Button("Login Items…") { SMAppService.openSystemSettingsLoginItems() }
                } label: {
                    Text(login == .requiresApproval ? "Allow Snapario in Login Items to open it at login." : loginError ?? "")
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            login = SMAppService.mainApp.status
            loginError = nil
            allowed = CGPreflightScreenCaptureAccess()
        }

        if Updater.isOn {
            Section("Updates") {
                Toggle(isOn: $updates) {
                    Text("Update automatically")
                    Text("Looks for a new version once a day and installs it when you lock your Mac or quit Snapario.")
                }
                .onChange(of: updates) { Updater.isAutomatic = updates }
                LabeledContent {
                    Button("Check Now") { Updater.check() }
                } label: {
                    Text("Check for updates")
                    if let last = Updater.lastCheck { Text("Last checked \(last.formatted(.relative(presentation: .named))).") }
                }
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
