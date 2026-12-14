import ServiceManagement
import SwiftUI

struct GeneralSettings: View {
    let store: ShelfStore
    let updateSources: () -> Void
    @AppStorage(Setting.clipboard) private var clipboard = true
    @AppStorage(Setting.downloads) private var downloads = true
    @AppStorage(Setting.screenshots) private var screenshots = true
    @AppStorage(Setting.nameImages) private var nameImages = true
    @State private var login = SMAppService.mainApp.status
    @State private var loginError: String?
    @State private var updates = Updater.isAutomatic

    var body: some View {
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

        Section {
            Toggle(isOn: $screenshots) {
                Text("Captures from other apps")
                Text("Include macOS screenshots and recordings, plus pictures and videos from your CleanShot or Screenshots folder.")
            }
            Toggle(isOn: $clipboard) {
                Text("Clipboard images")
                Text("Save a PNG when you copy just an image.")
            }
            Toggle(isOn: $downloads) {
                Text("Downloads")
                Text("Show new files from Downloads without moving them.")
            }
        } header: {
            Text("Add to the shelf automatically")
        } footer: {
            Text("Turning a source off keeps existing items. Turning it back on adds only new items.")
        }
        .onChange(of: [screenshots, clipboard, downloads]) { updateSources() }

        Section("Image titles") {
            Toggle(isOn: $nameImages) {
                Text("Name pictures from visible text")
                Text(Namer.isReady
                     ? "Apple Intelligence names untitled pictures on this Mac."
                     : "Requires Apple Intelligence, which is currently unavailable.")
            }
            .onChange(of: nameImages) { if nameImages { store.nameUnnamed() } }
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
