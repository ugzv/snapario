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
                Text(allowed ? "Required for screenshots and video." : "Turn on Snapario, then quit and reopen it.")
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            allowed = CGPreflightScreenCaptureAccess()
        }

        Section("Websites") {
            Toggle(isOn: $siteIcons) {
                Text("Download website icons")
                Text("Snapario may contact sites you capture. Turn this off to use only icons already on your Mac.")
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
            Text("Privacy rules")
        } footer: {
            Text("Right-click a Snapario screenshot and choose “Always Hide on…” to add a rule. Snapario hides what it finds in matching screenshots. Check before sharing. Agents can’t access matching recordings through the shelf.")
        }
        .alert("Remove this privacy rule?", isPresented: Binding(
            get: { pendingRemoval != nil }, set: { if !$0 { pendingRemoval = nil } }
        ), presenting: pendingRemoval) { rule in
            Button("Cancel", role: .cancel) {}
            Button("Remove Rule", role: .destructive) {
                store.setRule(rule.levels, on: false, for: rule.source, named: rule.name)
            }
        } message: { rule in
            Text("Snapario will stop checking new screenshots from \(rule.name) against this rule. Connected agents may gain access to existing recordings.")
        }
    }
}
