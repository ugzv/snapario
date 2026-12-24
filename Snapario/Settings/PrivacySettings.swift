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
                Text("Right-click a screenshot and choose “Always Hide on…”. Snapario then covers private details in every new one from there.")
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
                        .accessibilityLabel("Stop hiding on \(rule.name)")
                }
            }
        } header: {
            Text("Always hide on")
        } footer: {
            if !store.hideRules.isEmpty { Text("It can miss something, so take a look before you share. Videos can’t be covered, so agents don’t get them.") }
        }
        .alert("Stop hiding automatically?", isPresented: Binding(
            get: { pendingRemoval != nil }, set: { if !$0 { pendingRemoval = nil } }
        ), presenting: pendingRemoval) { rule in
            Button("Cancel", role: .cancel) {}
            Button("Stop Hiding", role: .destructive) {
                store.setRule(rule.levels, on: false, for: rule.source, named: rule.name)
            }
        } message: { rule in
            Text("New screenshots from \(rule.name) will show everything. Agents you connected can see videos from there.")
        }

        Section("What goes online") {
            Toggle(isOn: $siteIcons) {
                Text("Get website icons")
                Text("From the sites you take screenshots of.")
            }
            .onChange(of: siteIcons) { if !siteIcons { Favicons.shared.stopDownloads() } }
            Toggle(isOn: $counted) {
                Text("Count this Mac")
                Text("Once a day, snapario.com hears Snapario’s version, your macOS version and chip, and roughly how long you’ve had it. No ID, nothing about you or your screenshots. [See for yourself](https://snapario.com/privacy#count)")
            }
        }
    }
}
