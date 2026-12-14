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
    @State var page = Page.general

    enum Page: String, CaseIterable {
        case general = "General"
        case capture = "Capture"
        case shelf = "Shelf"
        case sharing = "Sharing"
        case privacy = "Privacy"
        case shortcuts = "Shortcuts"
        case advanced = "Advanced"

        var symbol: String {
            switch self {
            case .general: "gearshape"
            case .capture: "viewfinder"
            case .shelf: "tray.full"
            case .sharing: "square.and.arrow.up"
            case .privacy: "hand.raised"
            case .shortcuts: "keyboard"
            case .advanced: "slider.horizontal.3"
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
                .padding(.leading, 18)
                .padding(.top, 16)
                .padding(.bottom, 6)
                VStack(spacing: 2) {
                    ForEach(Page.allCases, id: \.self) { item in
                        if item == .advanced { Divider().padding(.horizontal, 8).padding(.vertical, 6) }
                        SidebarRow(title: item.rawValue, symbol: item.symbol, selected: page == item) { page = item }
                    }
                }
                .padding(.horizontal, 10)
                Spacer(minLength: 0)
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
                    case .general: GeneralSettings()
                    case .capture: CaptureSettings()
                    case .shelf: ShelfSettings(store: store, updateSources: updateSources)
                    case .sharing: SharingSettings(store: store)
                    case .privacy: PrivacySettings(store: store)
                    case .shortcuts: ShortcutGuide(unavailable: unavailable)
                    case .advanced: AdvancedSettings(store: store)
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

/// A sidebar entry. The page you are on gets an orange mark, so orange means "here".
private struct SidebarRow: View {
    let title: String
    let symbol: String
    let selected: Bool
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 10) {
                Image(systemName: symbol)
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(selected ? Color.white : Color.secondary)
                    .frame(width: 24, height: 24)
                    .background(selected ? Brand.orange : Color.primary.opacity(0.07), in: .rect(cornerRadius: 7))
                Text(title).fontWeight(selected ? .semibold : .regular)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 5)
            .background(selected ? Color.primary.opacity(0.08) : hovering ? Color.primary.opacity(0.04) : Color.clear,
                        in: .rect(cornerRadius: 9))
            .contentShape(.rect(cornerRadius: 9))
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

private struct ShortcutGuide: View {
    let unavailable: Set<String>

    var body: some View {
        if !unavailable.isEmpty {
            Label("For unavailable shortcuts, check other apps and System Settings → Keyboard → Keyboard Shortcuts. Then reopen Snapario.", systemImage: "exclamationmark.triangle")
        }
        Section("Screenshots") {
            row("Capture an area or window", .capture)
            row("Capture the whole screen", .captureScreen)
            row("Capture the last area or window again", .captureAgain)
        }
        Section("Video") {
            row("Select, start or stop recording", .record)
            row("Record the whole screen", .recordScreen)
        }
        Section("Shelf") {
            row("Show or hide the shelf", .toggleShelf)
            row("Add notes to the latest picture", .addNotes)
            row("Copy the newest unused set", .copyLatest)
        }
        Section("While selecting") {
            LabeledContent("Pick a window", value: "Hold Space")
            LabeledContent("Expand or shrink the selection", value: "Scroll or ↑ ↓")
            LabeledContent("Drag without snapping", value: "Hold ⌘")
            LabeledContent("Move an area while dragging", value: "Hold Space")
            LabeledContent("Select multiple areas", value: "⇧ Click")
            LabeledContent("Mark an item in its window", value: "⌥ Click")
        }
        Section("On the shelf") {
            LabeledContent("Quick Preview", value: "Point and press Space")
            LabeledContent("Edit a picture", value: "Double-click")
            LabeledContent("Select multiple items", value: "⌘ Click")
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
