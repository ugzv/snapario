import Foundation

/// A key and the modifier keys held with it.
public struct Shortcut: Hashable, Codable, Sendable {
    public let keyCode: Int
    /// The key as a menu writes it: a lower-case letter, a digit, or a function key's character.
    public let key: String
    public let modifiers: Modifiers

    /// The same bits as AppKit's `NSEvent.ModifierFlags`, so either converts to the other.
    public struct Modifiers: OptionSet, Hashable, Codable, Sendable {
        public let rawValue: UInt
        public init(rawValue: UInt) { self.rawValue = rawValue }
        /// The four modifiers in a key event's flags, without caps lock, fn and the like.
        public init(flags: UInt) { self.init(rawValue: flags & (Self.shift.rawValue | Self.control.rawValue | Self.option.rawValue | Self.command.rawValue)) }
        public static let shift = Modifiers(rawValue: 1 << 17)
        public static let control = Modifiers(rawValue: 1 << 18)
        public static let option = Modifiers(rawValue: 1 << 19)
        public static let command = Modifiers(rawValue: 1 << 20)

        /// As macOS writes them, in its order: "⌃⌥⇧⌘".
        public var label: String {
            [(Self.control, "⌃"), (.option, "⌥"), (.shift, "⇧"), (.command, "⌘")]
                .filter { contains($0.0) }.map(\.1).joined()
        }
    }

    public init(keyCode: Int, key: String, modifiers: Modifiers) {
        self.keyCode = keyCode
        self.key = key
        self.modifiers = modifiers
    }

    /// The shortcut a key press makes. `typing` is what the key types with no modifier held,
    /// and `flags` may carry other bits, such as caps lock, which are left out.
    public init(keyCode: Int, typing: String, flags: UInt) {
        self.init(keyCode: keyCode, key: Self.named[keyCode]?.key ?? typing.lowercased(),
                  modifiers: Modifiers(flags: flags))
    }

    /// As macOS writes it, such as "⇧⌘3" or "⌥F5".
    public var label: String { modifiers.label + (Self.named[keyCode]?.label ?? key.uppercased()) }

    /// True when it can start something in every app without getting in the way of typing:
    /// ⌘, ⌃ or ⌥ is held, or it is a function key.
    public var worksEverywhere: Bool {
        !modifiers.isDisjoint(with: [.command, .control, .option]) || Self.functionKeys.contains(keyCode)
    }

    /// True for ⌘ and a digit from 1 to 9, which picks a tab in browsers and many other apps.
    public var switchesTabs: Bool { modifiers == .command && key.count == 1 && ("1"..."9").contains(key) }

    // A shortcut is its key and modifiers. The written key follows the keyboard layout.
    public static func == (a: Shortcut, b: Shortcut) -> Bool { a.keyCode == b.keyCode && a.modifiers == b.modifiers }
    public func hash(into hasher: inout Hasher) {
        hasher.combine(keyCode)
        hasher.combine(modifiers)
    }

    /// Keys that type nothing, or nothing a label can show: what a menu needs and what a label says.
    private static let named: [Int: (key: String, label: String)] = {
        var keys: [Int: (key: String, label: String)] = [
            49: (" ", "Space"), 36: ("\r", "↩"), 48: ("\t", "⇥"), 51: ("\u{8}", "⌫"), 117: ("\u{F728}", "⌦"),
            123: ("\u{F702}", "←"), 124: ("\u{F703}", "→"), 125: ("\u{F701}", "↓"), 126: ("\u{F700}", "↑"),
            115: ("\u{F729}", "↖"), 119: ("\u{F72B}", "↘"), 116: ("\u{F72C}", "⇞"), 121: ("\u{F72D}", "⇟"),
        ]
        for (index, code) in functionKeyCodes.enumerated() {
            keys[code] = (String(UnicodeScalar(0xF704 + index)!), "F\(index + 1)")
        }
        return keys
    }()

    /// F1 to F20, in order.
    private static let functionKeyCodes = [122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90]
    private static let functionKeys = Set(functionKeyCodes)
}

/// What a system-wide shortcut starts. Each has standard keys, which the person may change.
public enum ShortcutAction: String, CaseIterable, Sendable {
    case capture, captureScreen, captureAgain, captureToMark, captureLong, record, recordScreen, toggleShelf, addNotes, copyLatest

    /// 3 makes a picture and 4 a video; Shift takes the whole screen and Control marks it.
    public var standard: Shortcut {
        switch self {
        case .capture: Shortcut(keyCode: 20, key: "3", modifiers: .command)
        case .captureScreen: Shortcut(keyCode: 20, key: "3", modifiers: [.command, .shift])
        case .captureAgain: Shortcut(keyCode: 20, key: "3", modifiers: [.command, .option])
        case .captureToMark: Shortcut(keyCode: 20, key: "3", modifiers: [.control, .command])
        case .captureLong: Shortcut(keyCode: 20, key: "3", modifiers: [.control, .option])
        case .record: Shortcut(keyCode: 21, key: "4", modifiers: .command)
        case .recordScreen: Shortcut(keyCode: 21, key: "4", modifiers: [.command, .shift])
        case .toggleShelf: Shortcut(keyCode: 1, key: "s", modifiers: [.control, .option])
        case .addNotes: Shortcut(keyCode: 0, key: "a", modifiers: [.control, .option])
        case .copyLatest: Shortcut(keyCode: 8, key: "c", modifiers: [.control, .option])
        }
    }

    /// Its keys in what was saved: the person's choice, none when they turned it off, or the
    /// standard keys when they never changed it or the entry cannot be read.
    public func shortcut(in saved: [String: String]) -> Shortcut? {
        guard let entry = saved[rawValue] else { return standard }
        if entry.isEmpty { return nil }
        return (try? JSONDecoder().decode(Shortcut.self, from: Data(entry.utf8))) ?? standard
    }

    /// `saved` with this action's keys set to `shortcut`, or turned off for nil. Standard keys
    /// are not written, so a later change to the standard reaches everyone who kept it.
    public func saving(_ shortcut: Shortcut?, in saved: [String: String]) -> [String: String] {
        var saved = saved
        if shortcut == standard {
            saved[rawValue] = nil
        } else if let shortcut, let data = try? JSONEncoder().encode(shortcut) {
            saved[rawValue] = String(decoding: data, as: UTF8.self)
        } else {
            saved[rawValue] = ""
        }
        return saved
    }

    /// The other action that already uses `shortcut`, if any.
    public func other(using shortcut: Shortcut, in saved: [String: String]) -> ShortcutAction? {
        Self.allCases.first { $0 != self && $0.shortcut(in: saved) == shortcut }
    }
}

extension Shortcut {
    /// The keys macOS keeps for its own screenshots and screen recording, read from its saved
    /// shortcuts: the `AppleSymbolicHotKeys` of `com.apple.symbolichotkeys`. One with no entry
    /// there is on, with its standard keys.
    public static func macOSScreenshots(in symbolicHotKeys: [String: Any]?) -> [Shortcut] {
        let standard: [(id: String, keyCode: Int, modifiers: Modifiers)] = [
            ("28", 20, [.shift, .command]), ("29", 20, [.control, .shift, .command]),
            ("30", 21, [.shift, .command]), ("31", 21, [.control, .shift, .command]),
            ("184", 23, [.shift, .command]),
        ]
        return standard.compactMap { id, keyCode, modifiers in
            guard let entry = symbolicHotKeys?[id] as? [String: Any] else {
                return Shortcut(keyCode: keyCode, key: "", modifiers: modifiers)
            }
            guard entry["enabled"] as? Bool == true,
                  let parameters = (entry["value"] as? [String: Any])?["parameters"] as? [Int], parameters.count == 3,
                  parameters[1] != 0xFFFF
            else { return nil }
            return Shortcut(keyCode: parameters[1], key: "", modifiers: Modifiers(flags: UInt(parameters[2])))
        }
    }
}
