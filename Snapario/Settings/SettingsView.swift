import SwiftUI

extension AppDelegate {
    func showSettings() {
        Windows.shared.show(title: "Settings", size: CGSize(width: 764, height: 664), id: Windows.settingsID) { _ in
            SettingsView(store: store, unavailable: Set(hotKeys.compactMap(\.unavailableShortcut))) { [weak self] in
                self?.updateSources()
            }
        }
    }
}

struct SettingsView: View {
    let store: ShelfStore
    let unavailable: Set<String>
    let updateSources: () -> Void
    @State private var page = Page.general

    private enum Page: String, CaseIterable {
        case general = "General"
        case capture = "Capture"
        case shelf = "Shelf"
        case sharing = "Sharing"
        case privacy = "Privacy"
        case shortcuts = "Shortcuts"

        var icon: (symbol: String, color: Color) {
            switch self {
            case .general: ("gearshape.fill", .gray)
            case .capture: ("viewfinder", .purple)
            case .shelf: ("tray.full.fill", .teal)
            case .sharing: ("square.and.arrow.up.fill", Brand.orange)
            case .privacy: ("hand.raised.fill", .blue)
            case .shortcuts: ("keyboard.fill", .indigo)
            }
        }
    }

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 8) {
                    Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 42, height: 42)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Snapario").font(.headline)
                        if let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String {
                            Text("Version \(version)").font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }
                .padding(.leading, 14)
                .padding(.top, 14)
                List(Page.allCases, id: \.self, selection: $page) { item in
                    HStack(spacing: 9) {
                        Image(systemName: item.icon.symbol)
                            .font(.system(size: 13, weight: .medium))
                            .foregroundStyle(.white)
                            .frame(width: 25, height: 25)
                            .background(item.icon.color.gradient, in: .rect(cornerRadius: 6))
                        Text(item.rawValue)
                    }
                    .padding(.vertical, 3)
                }
                .listStyle(.sidebar)
                .tint(Brand.orange)
                .scrollContentBackground(.hidden)
            }
            .frame(width: 180)
            .background(.regularMaterial)
            Divider()
            VStack(alignment: .leading, spacing: 0) {
                Text(page.rawValue)
                    .font(.title2.bold())
                    .accessibilityAddTraits(.isHeader)
                    .padding(.horizontal, 30)
                    .padding(.top, 14)
                Form {
                    switch page {
                    case .general: GeneralSettings(store: store, updateSources: updateSources)
                    case .capture: CaptureSettings()
                    case .shelf: ShelfSettings(store: store)
                    case .sharing: SharingSettings(store: store)
                    case .privacy: PrivacySettings(store: store)
                    case .shortcuts: ShortcutGuide(unavailable: unavailable)
                    }
                }
                .formStyle(.grouped)
                .toggleStyle(.switch)
                .tint(Brand.orange)
                .id(page)
            }
            .background(Color(nsColor: .textBackgroundColor))
        }
        .frame(minWidth: 690, minHeight: 450)
    }
}

private struct ShortcutGuide: View {
    let unavailable: Set<String>

    var body: some View {
        if !unavailable.isEmpty {
            Label("Some shortcuts are unavailable. Check for conflicts in other apps and System Settings → Keyboard, then reopen Snapario.", systemImage: "exclamationmark.triangle")
        }
        Section("Screenshots") {
            row("Capture an area or window", .capture)
            row("Capture the whole screen", .captureScreen)
            row("Capture the same place again", .captureAgain)
        }
        Section("Video") {
            row("Record an area or window, or stop recording", .record)
            row("Record the whole screen", .recordScreen)
        }
        Section("Shelf") {
            row("Show or hide the shelf", .toggleShelf)
            row("Add notes to the latest picture", .addNotes)
            row("Copy the newest unused set", .copyLatest)
        }
        Section("While selecting") {
            LabeledContent("Pick a window", value: "Hold Space")
            LabeledContent("Choose a larger or smaller element", value: "Scroll or ↑ ↓")
            LabeledContent("Drag without snapping", value: "Hold ⌘")
            LabeledContent("Move an area while dragging", value: "Hold Space")
            LabeledContent("Pick several areas", value: "⇧ Click")
            LabeledContent("Mark a window", value: "⌥ Click")
        }
        Section("On the shelf") {
            LabeledContent("Preview or edit a picture", value: "Hover and press Space")
            LabeledContent("Select pictures to compare or combine", value: "⌘ Click")
        }
    }

    private func row(_ action: String, _ shortcut: Shortcut) -> some View {
        LabeledContent(action) {
            if unavailable.contains(shortcut.label) {
                Text("Unavailable").foregroundStyle(.secondary)
            }
            Text(shortcut.label)
                .foregroundStyle(.primary)
                .font(.body.weight(.medium))
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(.quaternary, in: .rect(cornerRadius: 5))
        }
    }
}
