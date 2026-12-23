import SnaparioCore
import SwiftUI

struct PrivacySettings: View {
    let store: ShelfStore
    @AppStorage(Setting.siteIcons) private var siteIcons = true
    @AppStorage(UsageCount.isOnKey) private var counted = true
    @State private var pendingRemoval: HideRule?

    var body: some View {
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

        Section("Websites") {
            Toggle(isOn: $siteIcons) {
                Text("Download website icons")
                Text("Snapario may contact sites you capture. Turn this off to use only icons already on your Mac.")
            }
            .onChange(of: siteIcons) { if !siteIcons { Favicons.shared.stopDownloads() } }
        }

        Section("Usage") {
            Toggle(isOn: $counted) {
                Text("Count this Mac")
                Text("Once a day Snapario tells snapario.com its version, your macOS version and chip, and roughly how long you’ve had it. No ID, and nothing about you or your captures. [What is counted](https://snapario.com/privacy#count)")
            }
        }
    }
}
