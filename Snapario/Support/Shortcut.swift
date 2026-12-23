import AppKit
import Carbon.HIToolbox
import os
import SnaparioCore

/// The menu's key, the system-wide registration and the label that bars and tooltips show all
/// come from a `Shortcut`. The system-wide ones are the person's choice, kept by `HotKeys`.
extension Shortcut {
    /// Local menu shortcuts, which do not change.
    static let preview = Shortcut(keyCode: kVK_Space, key: " ", modifiers: [])
    static let settings = Shortcut(keyCode: kVK_ANSI_Comma, key: ",", modifiers: .command)
    static let quit = Shortcut(keyCode: kVK_ANSI_Q, key: "q", modifiers: .command)

    /// The keys chosen for `action`, or nil when it was turned off.
    static func chosen(_ action: ShortcutAction) -> Shortcut? { HotKeys.shared.shortcut(for: action) }

    init(_ event: NSEvent) {
        self.init(keyCode: Int(event.keyCode), typing: event.characters(byApplyingModifiers: []) ?? "", flags: event.modifierFlags.rawValue)
    }

    var flags: NSEvent.ModifierFlags { NSEvent.ModifierFlags(rawValue: modifiers.rawValue) }

    fileprivate var carbonModifiers: Int {
        let carbon: [(Modifiers, Int)] = [(.control, controlKey), (.option, optionKey), (.shift, shiftKey), (.command, cmdKey)]
        return carbon.filter { modifiers.contains($0.0) }.reduce(0) { $0 | $1.1 }
    }
}

extension Shortcut? {
    /// " (⌘3)" for a tooltip, or nothing when the shortcut is off.
    var inBrackets: String { map { " (\($0.label))" } ?? "" }
}

extension ShortcutAction {
    /// What it does, as Settings lists it.
    var title: String {
        switch self {
        case .capture: "Capture an area or window"
        case .captureScreen: "Capture the whole screen"
        case .captureAgain: "Capture the last area or window again"
        case .captureToMark: "Capture and mark"
        case .captureLong: "Capture a scrolling page"
        case .record: "Select, start or stop recording"
        case .recordScreen: "Record the whole screen"
        case .toggleShelf: "Show or hide the shelf"
        case .addNotes: "Add notes to the latest picture"
        case .copyLatest: "Copy the newest unused set"
        }
    }
}

/// The system-wide shortcuts: what the person chose, registered with macOS. A change takes
/// effect at once. While new keys are being typed for one, none is registered, so the keys
/// reach Settings instead of starting a capture.
@Observable final class HotKeys {
    static let shared = HotKeys()

    /// The action new keys are being typed for, the modifiers held so far, and why the last
    /// keys were refused.
    private(set) var listening: ShortcutAction?
    private(set) var held: Shortcut.Modifiers = []
    private(set) var refusal: String?
    /// Actions whose keys another app holds.
    private(set) var unavailable: Set<ShortcutAction> = []
    /// Actions whose keys macOS also uses for its own screenshots.
    private(set) var takenByMacOS: Set<ShortcutAction> = []

    private var saved = UserDefaults.standard.dictionary(forKey: Setting.shortcuts) as? [String: String] ?? [:]
    @ObservationIgnored private var handlers: [ShortcutAction: () -> Void] = [:]
    @ObservationIgnored private var registered: [HotKey] = []
    @ObservationIgnored private var monitor: Any?
    @ObservationIgnored private var resignObserver: Any?

    func shortcut(for action: ShortcutAction) -> Shortcut? { action.shortcut(in: saved) }
    var hasChanges: Bool { !saved.isEmpty }

    /// Registers every chosen shortcut, each to run its handler.
    func start(_ handlers: [ShortcutAction: () -> Void]) {
        self.handlers = handlers
        register()
    }

    func set(_ shortcut: Shortcut?, for action: ShortcutAction) {
        save(action.saving(shortcut, in: saved))
    }

    func restoreStandard() { save([:]) }

    /// Looks again at macOS's own screenshot keys, which may have changed in System Settings.
    func refresh() { readMacOS() }

    private func save(_ choices: [String: String]) {
        saved = choices
        if saved.isEmpty { UserDefaults.standard.removeObject(forKey: Setting.shortcuts) }
        else { UserDefaults.standard.set(saved, forKey: Setting.shortcuts) }
        register()
    }

    private func register() {
        registered.forEach { $0.cancel() }
        registered = []
        readMacOS()
        guard listening == nil else { return }
        var failed: Set<ShortcutAction> = []
        for action in ShortcutAction.allCases {
            guard let handler = handlers[action], let shortcut = shortcut(for: action) else { continue }
            let hotKey = HotKey(shortcut, action: handler)
            if hotKey.failed { failed.insert(action) }
            registered.append(hotKey)
        }
        unavailable = failed
    }

    private func readMacOS() {
        let system = UserDefaults(suiteName: "com.apple.symbolichotkeys")?.dictionary(forKey: "AppleSymbolicHotKeys")
        let taken = Set(Shortcut.macOSScreenshots(in: system))
        takenByMacOS = Set(ShortcutAction.allCases.filter { shortcut(for: $0).map(taken.contains) == true })
    }

    // MARK: Typing new keys

    /// Takes the next keys typed in Snapario as `action`'s shortcut. Delete turns it off, and
    /// Escape, or leaving Snapario, keeps it as it was.
    func listen(for action: ShortcutAction) {
        stopListening()
        listening = action
        register()
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .flagsChanged]) { [weak self] event in
            self?.take(event)
            return nil
        }
        resignObserver = NotificationCenter.default.addObserver(forName: NSApplication.didResignActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.stopListening() }
        }
    }

    func stopListening() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        if let resignObserver { NotificationCenter.default.removeObserver(resignObserver) }
        (monitor, resignObserver) = (nil, nil)
        guard listening != nil else { return }
        (listening, held, refusal) = (nil, [], nil)
        register()
    }

    private func take(_ event: NSEvent) {
        guard let action = listening else { return }
        // A modifier on its own has no key, and asking it for one throws.
        guard event.type == .keyDown else {
            held = Shortcut.Modifiers(flags: event.modifierFlags.rawValue)
            return
        }
        let pressed = Shortcut(event)
        switch (Int(event.keyCode), pressed.modifiers.isEmpty) {
        case (kVK_Escape, true):
            stopListening()
        case (kVK_Delete, true), (kVK_ForwardDelete, true):
            set(nil, for: action)
            stopListening()
        default:
            if !pressed.worksEverywhere {
                refusal = "Hold ⌘, ⌃ or ⌥ with the key."
            } else if let other = action.other(using: pressed, in: saved) {
                refusal = "\(pressed.label) is set for “\(other.title)”."
            } else {
                set(pressed, for: action)
                stopListening()
            }
        }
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
    /// True when another app holds these keys.
    private(set) var failed = false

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
            failed = true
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
