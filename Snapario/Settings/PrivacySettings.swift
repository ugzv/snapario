import SnaparioCore
import SwiftUI

struct PrivacySettings: View {
    let store: ShelfStore
    @AppStorage(Setting.siteIcons) private var siteIcons = true
    @State private var allowed = CGPreflightScreenCaptureAccess()
    @State private var pendingRemoval: HideRule?

    var body: some View {
        Section("Mac permissions") {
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
                Text(allowed ? "Snapario can take screenshots and record video." : "Allow Snapario to capture your screen, then quit and reopen the app.")
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            allowed = CGPreflightScreenCaptureAccess()
        }

        Section("Websites") {
            Toggle(isOn: $siteIcons) {
                Text("Download website icons")
                Text("Snapario contacts websites you capture to get their icons. Turning this off keeps icons already saved on your Mac.")
            }
            .onChange(of: siteIcons) { if !siteIcons { Favicons.shared.stopDownloads() } }
        }

        Section {
            if store.hideRules.isEmpty {
                Label("No apps or sites selected", systemImage: "eye.slash")
                    .foregroundStyle(.secondary)
            }
            ForEach(store.hideRules.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }) { rule in
                HStack(spacing: 12) {
                    switch rule.source {
                    case .site: Image(systemName: "globe")
                    case .app: Image(systemName: "app")
                    }
                    VStack(alignment: .leading, spacing: 3) {
                        Text(rule.name).textSelection(.enabled)
                        Text([rule.levels.contains(.details) ? "Private details" : nil,
                              rule.levels.contains(.people) ? "Other people’s names" : nil]
                            .compactMap { $0 }.joined(separator: " · "))
                            .font(.callout).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button("Remove…") { pendingRemoval = rule }
                        .accessibilityLabel("Remove rule for \(rule.name)")
                }
            }
        } header: {
            Text("Hidden Automatically")
        } footer: {
            Text("Right-click a screenshot on the shelf and choose “Always Hide on…” to add a rule. Snapario checks matching screenshots before sharing and withholds matching videos from agents.")
        }
        .alert("Remove this privacy rule?", isPresented: Binding(
            get: { pendingRemoval != nil }, set: { if !$0 { pendingRemoval = nil } }
        ), presenting: pendingRemoval) { rule in
            Button("Cancel", role: .cancel) {}
            Button("Remove Rule", role: .destructive) {
                store.setRule(rule.levels, on: false, for: rule.source, named: rule.name)
            }
        } message: { rule in
            Text("Snapario will stop automatically hiding information in new screenshots from \(rule.name). Recordings from this source may also become available to agents.")
        }
    }
}
