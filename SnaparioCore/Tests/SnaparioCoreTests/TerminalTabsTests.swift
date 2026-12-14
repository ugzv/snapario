import Foundation
import Testing
@testable import SnaparioCore

private func tab(_ folder: String?, input: Double, output: Double? = nil, hears: Bool = true) -> TerminalTab {
    TerminalTab(folder: folder, lastInput: Date(timeIntervalSince1970: -input), lastOutput: Date(timeIntervalSince1970: -(output ?? input)), hearsFocus: hears)
}

/// Prevents a capture of one tab being filed under the project of another. Times are in
/// seconds before the capture.
@Test("Only a tab that cannot be in front is ruled out", arguments: [
    ("the last one used, though others print", [tab("a", input: 1), tab("b", input: 40, output: 0)], ["a"]),
    ("a switch just now reaches both", [tab("a", input: 1), tab("b", input: 1.3)], ["a", "b"]),
    ("a server that printed since", [tab("a", input: 1), tab("b", input: 4000, output: 5, hears: false)], ["a", "b"]),
    ("a shell used a minute ago", [tab("a", input: 1), tab("b", input: 60, hears: false)], ["a", "b"]),
    ("a shell left alone for an hour", [tab("a", input: 1, hears: false), tab("b", input: 3600, hears: false)], ["a"]),
    ("another machine counts as a tab", [tab("a", input: 60), tab(nil, input: 1)], [nil]),
    ("no tabs", [], []),
] as [(String, [TerminalTab], [String?])])
func tabsThatMayBeInFront(_: String, tabs: [TerminalTab], expected: [String?]) {
    #expect(tabs.maybeInFront.map(\.folder) == expected)
}
