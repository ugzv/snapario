import AppKit
import Carbon.HIToolbox
import os

/// Every shortcut Snapario has, in one place: the system-wide registration, the menu's key
/// and the label that bars and tooltips show all come from here.
struct Shortcut {
    let keyCode: Int
    /// The key as a menu writes it: a lower-case letter or a digit.
    let key: String
    let modifiers: NSEvent.ModifierFlags

    // 3 makes a picture and 4 a video; Shift takes the whole screen.
    static let capture = Shortcut(keyCode: kVK_ANSI_3, key: "3", modifiers: .command)
    static let captureScreen = Shortcut(keyCode: kVK_ANSI_3, key: "3", modifiers: [.command, .shift])
    static let captureAgain = Shortcut(keyCode: kVK_ANSI_3, key: "3", modifiers: [.command, .option])
    static let record = Shortcut(keyCode: kVK_ANSI_4, key: "4", modifiers: .command)
    static let recordScreen = Shortcut(keyCode: kVK_ANSI_4, key: "4", modifiers: [.command, .shift])
    static let addNotes = Shortcut(keyCode: kVK_ANSI_A, key: "a", modifiers: [.control, .option])
    static let toggleShelf = Shortcut(keyCode: kVK_ANSI_S, key: "s", modifiers: [.control, .option])
    static let copyLatest = Shortcut(keyCode: kVK_ANSI_C, key: "c", modifiers: [.control, .option])
    static let preview = Shortcut(keyCode: kVK_Space, key: " ", modifiers: [])
    /// Local menu shortcuts.
    static let settings = Shortcut(keyCode: kVK_ANSI_Comma, key: ",", modifiers: .command)
    static let quit = Shortcut(keyCode: kVK_ANSI_Q, key: "q", modifiers: .command)

    /// As macOS writes it, such as "⇧⌘3".
    var label: String {
        let symbols: [(NSEvent.ModifierFlags, String)] = [(.control, "⌃"), (.option, "⌥"), (.shift, "⇧"), (.command, "⌘")]
        return symbols.filter { modifiers.contains($0.0) }.map(\.1).joined() + key.uppercased()
    }

    fileprivate var carbonModifiers: Int {
        let carbon: [(NSEvent.ModifierFlags, Int)] = [(.control, controlKey), (.option, optionKey), (.shift, shiftKey), (.command, cmdKey)]
        return carbon.filter { modifiers.contains($0.0) }.reduce(0) { $0 | $1.1 }
    }
}

/// A system-wide keyboard shortcut. Carbon is still the only way to get one without asking
/// for Accessibility access.
final class HotKey {
    private static var actions: [UInt32: () -> Void] = [:]
    private static var handlerInstalled = false
    private static var nextID: UInt32 = 0
    private let id: UInt32
    private var ref: EventHotKeyRef?
    private(set) var unavailableShortcut: String?

    init(_ shortcut: Shortcut, action: @escaping () -> Void) {
        Self.nextID &+= 1
        id = Self.nextID
        Self.actions[id] = action
        if !Self.handlerInstalled {
            var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
            InstallEventHandler(GetApplicationEventTarget(), hotKeyPressed, 1, &spec, nil, nil)
            Self.handlerInstalled = true
        }
        let hotKeyID = EventHotKeyID(signature: 0x534D_4258 /* "SMBX" */, id: id)
        let status = RegisterEventHotKey(UInt32(shortcut.keyCode), UInt32(shortcut.carbonModifiers), hotKeyID, GetApplicationEventTarget(), 0, &ref)
        if status != noErr {
            unavailableShortcut = shortcut.label
            Logger.snapario("hotkey").error("Shortcut with key code \(shortcut.keyCode) could not be registered: \(status)")
        }
    }

    func cancel() {
        if let ref { UnregisterEventHotKey(ref) }
        ref = nil
        Self.actions[id] = nil
    }

    fileprivate static func fire(_ id: UInt32) { actions[id]?() }
}

private nonisolated func hotKeyPressed(_: EventHandlerCallRef?, event: EventRef?, _: UnsafeMutableRawPointer?) -> OSStatus {
    var hotKeyID = EventHotKeyID()
    let status = GetEventParameter(
        event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
        MemoryLayout<EventHotKeyID>.size, nil, &hotKeyID)
    guard status == noErr else { return status }
    let id = hotKeyID.id
    MainActor.assumeIsolated { HotKey.fire(id) }
    return noErr
}
