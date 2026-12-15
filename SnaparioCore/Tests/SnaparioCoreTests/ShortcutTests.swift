import Foundation
import Testing
@testable import SnaparioCore

private let command3 = ShortcutAction.capture.standard

struct ShortcutTests {
    // Prevents: a function key or arrow showing as an unreadable private character in menus and Settings.
    @Test func labelsNameKeysThatTypeNothing() {
        #expect(Shortcut(keyCode: 96, typing: "\u{F708}", flags: Shortcut.Modifiers.option.rawValue).label == "⌥F5")
        #expect(Shortcut(keyCode: 49, typing: " ", flags: Shortcut.Modifiers.control.rawValue).label == "⌃Space")
        #expect(ShortcutAction.captureScreen.standard.label == "⇧⌘3")
    }

    // Prevents: caps lock or the fn key making a shortcut that never matches again.
    @Test func keyPressKeepsOnlyTheFourModifiers() {
        let capsLockAndFn: UInt = 1 << 16 | 1 << 23
        let pressed = Shortcut(keyCode: 20, typing: "3", flags: Shortcut.Modifiers.command.rawValue | capsLockAndFn)
        #expect(pressed.modifiers == .command)
        #expect(pressed == command3)
    }

    // Prevents: a plain letter taken system-wide, so that typing it anywhere starts a capture.
    @Test func onlyModifiedKeysAndFunctionKeysWorkEverywhere() {
        #expect(command3.worksEverywhere)
        #expect(!Shortcut(keyCode: 0, typing: "a", flags: 0).worksEverywhere)
        #expect(!Shortcut(keyCode: 0, typing: "a", flags: Shortcut.Modifiers.shift.rawValue).worksEverywhere)
        #expect(Shortcut(keyCode: 96, typing: "", flags: 0).worksEverywhere)
    }

    @Test func commandAndADigitSwitchTabs() {
        #expect(command3.switchesTabs)
        #expect(!ShortcutAction.captureAgain.standard.switchesTabs)
        #expect(!Shortcut(keyCode: 29, typing: "0", flags: Shortcut.Modifiers.command.rawValue).switchesTabs)
    }

    // Prevents: a chosen shortcut, or one turned off, coming back as the standard keys after a restart.
    @Test func savedChoicesRoundTrip() {
        let f5 = Shortcut(keyCode: 96, typing: "\u{F708}", flags: 0)
        var saved = ShortcutAction.capture.saving(f5, in: [:])
        saved = ShortcutAction.record.saving(nil, in: saved)
        #expect(ShortcutAction.capture.shortcut(in: saved) == f5)
        #expect(ShortcutAction.capture.shortcut(in: saved)?.label == "F5")
        #expect(ShortcutAction.record.shortcut(in: saved) == nil)
        #expect(ShortcutAction.toggleShelf.shortcut(in: saved) == ShortcutAction.toggleShelf.standard)
        // Going back to the standard keys leaves no entry, so the standard can change later.
        #expect(ShortcutAction.capture.saving(command3, in: saved)["capture"] == nil)
    }

    // Prevents: an entry that cannot be read leaving the action with no shortcut at all.
    @Test func unreadableEntryFallsBackToStandard() {
        #expect(ShortcutAction.capture.shortcut(in: ["capture": "{broken"]) == command3)
    }

    // Prevents: two actions registered on the same keys, so one of them never runs.
    @Test func findsTheOtherActionUsingTheKeys() {
        #expect(ShortcutAction.record.other(using: command3, in: [:]) == .capture)
        #expect(ShortcutAction.capture.other(using: command3, in: [:]) == nil)
        let freed = ShortcutAction.capture.saving(nil, in: [:])
        #expect(ShortcutAction.record.other(using: command3, in: freed) == nil)
    }

    // Prevents: a clash with macOS's own screenshot keys going unnoticed on a Mac that never changed them.
    @Test func readsMacOSScreenshotKeys() {
        let shiftCommand3 = ShortcutAction.captureScreen.standard
        let shiftCommand4 = ShortcutAction.recordScreen.standard
        #expect(Shortcut.macOSScreenshots(in: nil).contains(shiftCommand3))
        #expect(Shortcut.macOSScreenshots(in: nil).contains(shiftCommand4))
        // As `defaults export com.apple.symbolichotkeys` shows them.
        let changed: [String: Any] = [
            "28": ["enabled": false, "value": ["parameters": [51, 20, 1_179_648], "type": "standard"]],
            "30": ["enabled": true, "value": ["parameters": [65535, 96, 524_288], "type": "standard"]],
        ]
        let taken = Shortcut.macOSScreenshots(in: changed)
        #expect(!taken.contains(shiftCommand3))
        #expect(!taken.contains(shiftCommand4))
        #expect(taken.contains(Shortcut(keyCode: 96, typing: "", flags: Shortcut.Modifiers.option.rawValue)))
    }
}
