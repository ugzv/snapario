import SnaparioCore
import SwiftUI

struct ShortcutSettings: View {
    private let keys = HotKeys.shared
    private var tabs: Bool { ShortcutAction.allCases.contains { keys.shortcut(for: $0)?.switchesTabs == true } }

    var body: some View {
        if !keys.takenByMacOS.isEmpty {
            Section {
                LabeledContent {
                    Button("Open Keyboard Settings…") { MacOSShortcuts.open() }
                } label: {
                    Text("macOS uses some of these keys")
                    Text("Turn those off there, in Keyboard Shortcuts → Screenshots.")
                }
            }
        }
        Section {
            ShortcutRow(action: .capture)
            ShortcutRow(action: .captureToMark)
            ShortcutRow(action: .captureLong)
            ShortcutRow(action: .captureScreen)
            ShortcutRow(action: .captureAgain)
        } header: {
            Text("Screenshots")
        } footer: {
            Text("Click keys to change them.\(tabs ? " While Snapario has ⌘ and a number, it won’t switch browser tabs." : "")")
        }
        Section("Video") {
            ShortcutRow(action: .record)
            ShortcutRow(action: .recordScreen)
        }
        Section {
            ShortcutRow(action: .toggleShelf)
            ShortcutRow(action: .addNotes)
            ShortcutRow(action: .copyLatest)
        } header: {
            Text("Shelf")
        } footer: {
            HStack {
                Spacer()
                Button("Reset Shortcuts") { keys.restoreStandard() }
                    .disabled(!keys.hasChanges)
            }
        }
        Section("While selecting") {
            LabeledContent("Whole window", value: "Hold Space")
            LabeledContent("Select more or less", value: "Scroll or ↑ ↓")
            LabeledContent("Several at once", value: "⇧ Click")
            LabeledContent("Mark it", value: "⌥ Click")
            LabeledContent("Long page", value: "S")
            LabeledContent("Move the area while dragging", value: "Hold Space")
            LabeledContent("Drag without snapping", value: "Hold ⌘")
        }
        Section("On the shelf") {
            LabeledContent("Look closer", value: "Point and press Space")
            LabeledContent("Edit", value: "Double-click")
            LabeledContent("Select several", value: "⌘ Click")
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in keys.refresh() }
    }
}

/// What a shortcut does, its keys, and a line on anything that stands in their way.
struct ShortcutRow: View {
    let action: ShortcutAction
    var title: String?
    private let keys = HotKeys.shared

    var body: some View {
        LabeledContent {
            ShortcutField(action: action)
        } label: {
            Text(title ?? action.title)
            if let note { Text(note) }
        }
    }

    private var note: String? {
        if keys.listening == action { return keys.refusal ?? "Delete turns it off. Esc keeps it." }
        if keys.unavailable.contains(action) { return "Another app uses these keys. Click to choose others." }
        if keys.takenByMacOS.contains(action) { return "macOS takes these keys for its own screenshots." }
        return nil
    }
}

/// The keys of one shortcut. A click makes it take the next keys typed.
private struct ShortcutField: View {
    let action: ShortcutAction
    private let keys = HotKeys.shared

    var body: some View {
        let listening = keys.listening == action
        let shortcut = keys.shortcut(for: action)
        Button {
            if listening { keys.stopListening() } else { keys.listen(for: action) }
        } label: {
            Text(listening ? (keys.held.isEmpty ? "Type keys" : keys.held.label) : shortcut?.label ?? "Off")
                .foregroundStyle(listening || shortcut == nil ? .secondary : .primary)
                .font(.body.weight(.medium))
                .frame(minWidth: 62)
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(.quaternary, in: .rect(cornerRadius: 5))
                .overlay {
                    if listening { RoundedRectangle(cornerRadius: 5).strokeBorder(Brand.orange, lineWidth: 1.5) }
                }
                .contentShape(.rect(cornerRadius: 5))
        }
        .buttonStyle(.plain)
        .help(listening ? "Type the new keys" : "Click to change")
        .accessibilityLabel(action.title)
        .accessibilityValue(shortcut?.label ?? "Off")
        .accessibilityHint("Click, then type the new keys")
        .onDisappear { if keys.listening == action { keys.stopListening() } }
    }
}

/// Where macOS keeps its own keyboard shortcuts.
enum MacOSShortcuts {
    static func open() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.Keyboard-Settings.extension") { NSWorkspace.shared.open(url) }
    }
}
