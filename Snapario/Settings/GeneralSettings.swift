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

    var body: some View {
        Section("Startup") {
            Toggle(isOn: Binding(get: { login == .enabled }, set: setLogin)) {
                Text("Open at login")
                Text("Keep Snapario in the menu bar when you sign in to your Mac.")
            }
            .disabled(login == .requiresApproval)
            if login == .requiresApproval || loginError != nil {
                LabeledContent {
                    Button("Login Items…") { SMAppService.openSystemSettingsLoginItems() }
                } label: {
                    Text(login == .requiresApproval ? "Allow Snapario in System Settings to finish setup." : loginError ?? "")
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            login = SMAppService.mainApp.status
            loginError = nil
        }

        Section {
            Toggle(isOn: $screenshots) {
                Text("Captures from other apps")
                Text("Watch the macOS screenshot location and your CleanShot or Screenshots folder for new pictures and videos.")
            }
            Toggle(isOn: $clipboard) {
                Text("Images copied to the clipboard")
                Text("Save a PNG when you copy an image on its own.")
            }
            Toggle(isOn: $downloads) {
                Text("Downloads")
                Text("Show new files from Downloads without moving them.")
            }
        } header: {
            Text("Add to the shelf automatically")
        } footer: {
            Text("Snapario captures and files you drop on the shelf are always added. Turning off a source leaves existing items alone.")
        }
        .onChange(of: [screenshots, clipboard, downloads]) { updateSources() }

        Section("Image titles") {
            Toggle(isOn: $nameImages) {
                Text("Name untitled pictures")
                Text(Namer.isReady
                     ? "Use Apple Intelligence on this Mac to name pictures from their visible text."
                     : "Naming will start when Apple Intelligence is available on this Mac.")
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
