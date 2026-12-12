import ServiceManagement
import SwiftUI

struct GeneralSettings: View {
    let store: ShelfStore
    @AppStorage(Setting.suggestTasks) private var suggest = true
    @AppStorage(Setting.learnPicks) private var learn = true
    @State private var login = SMAppService.mainApp.status
    @State private var loginError: String?
    @State private var hasPosition = ShelfPanel.hasSavedSpot
    @State private var hasCorrections = SelectionLearning.hasCorrections
    @State private var confirmForget = false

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

        Section("Shelf") {
            Toggle(isOn: $suggest) {
                Text("Suggest related captures")
                Text(Namer.isReady
                     ? "Match projects, titles and visible text on this Mac. You choose what to group."
                     : "Match recent captures by project. Text matching needs Apple Intelligence.")
            }
            .onChange(of: suggest) { _, enabled in
                if enabled { store.suggestTask() } else { store.dismissTask() }
            }
            LabeledContent {
                Button("Reset Position") {
                    ShelfPanel.forgetSpot()
                    hasPosition = false
                }
                .disabled(!hasPosition)
            } label: {
                Text("Shelf position")
                Text(hasPosition ? "Return to automatic placement on all displays next time the shelf opens." : "Automatic. Drag the shelf to remember a new position.")
            }
        }

        Section("Smart selection") {
            Toggle(isOn: $learn) {
                Text("Learn from my selections")
                Text("Scroll or use the arrow keys to adjust a selection. Make the same correction twice and Snapario remembers it for similar layouts in that app or site.")
            }
            LabeledContent {
                Button("Forget…") { confirmForget = true }
                    .disabled(!hasCorrections)
                    .alert("Forget all selection corrections?", isPresented: $confirmForget) {
                        Button("Cancel", role: .cancel) {}
                        Button("Forget", role: .destructive) {
                            SelectionLearning.reset()
                            hasCorrections = false
                        }
                    } message: {
                        Text("This clears learned selections for every app and site on this Mac. Your captures stay on the shelf.")
                    }
            } label: {
                Text("Saved corrections")
                Text(hasCorrections ? "Stored only on this Mac. Turning off learning keeps them." : "No corrections saved on this Mac.")
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)) { _ in
            hasPosition = ShelfPanel.hasSavedSpot
            hasCorrections = SelectionLearning.hasCorrections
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
