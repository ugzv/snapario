import SwiftUI

extension AppDelegate {
    func showSettings(_ page: SettingsView.Page = .general) {
        Windows.shared.show(title: "Settings", size: CGSize(width: 764, height: 664), id: Windows.settingsID) { _ in
            SettingsView(store: store, updateSources: { [weak self] in self?.updateSources() }, page: page)
        }
    }
}

struct SettingsView: View {
    let store: ShelfStore
    let updateSources: () -> Void
    @State var page = Page.general

    enum Page: String, CaseIterable {
        case general = "General"
        case capture = "Capture"
        case shelf = "Shelf"
        case style = "Style"
        case privacy = "Privacy"
        case shortcuts = "Shortcuts"
        case developers = "Developers"

        var symbol: String {
            switch self {
            case .general: "gearshape"
            case .capture: "viewfinder"
            case .shelf: "tray.full"
            case .style: "paintpalette"
            case .privacy: "hand.raised"
            case .shortcuts: "keyboard"
            case .developers: "chevron.left.forwardslash.chevron.right"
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
                        if item == .developers { Divider().padding(.horizontal, 8).padding(.vertical, 6) }
                        SidebarRow(title: item.rawValue, symbol: item.symbol, selected: page == item) { page = item }
                    }
                }
                .padding(.horizontal, 10)
                Spacer(minLength: 0)
            }
            .frame(width: 180)
            .background(.regularMaterial)
            // Its edge runs the window's whole height, title bar included.
            .overlay(alignment: .trailing) { Divider().ignoresSafeArea() }
            VStack(alignment: .leading, spacing: 0) {
                Text(page.rawValue)
                    .font(.title2.bold())
                    .accessibilityAddTraits(.isHeader)
                    .padding(.horizontal, 30)
                    .padding(.top, 14)
                Form {
                    switch page {
                    case .general: GeneralSettings()
                    case .capture: CaptureSettings(store: store)
                    case .shelf: ShelfSettings(store: store, updateSources: updateSources)
                    case .style: StyleSettings(store: store)
                    case .privacy: PrivacySettings(store: store)
                    case .shortcuts: ShortcutSettings()
                    case .developers: DeveloperSettings(store: store)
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
            .animation(.easeOut(duration: 0.12), value: hovering)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}
