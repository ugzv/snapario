import Foundation

/// One open tab of a terminal, or of an app with terminals in it.
public struct TerminalTab: Sendable {
    /// The folder the program in it works in. Nil when the tab shows another machine.
    public var folder: String?
    /// When it last took a key or was told that it came to the front or left it.
    public var lastInput: Date
    /// When something was last printed in it.
    public var lastOutput: Date
    /// True for a program that fills its tab, such as an editor or an agent. Terminals tell
    /// those when their tab comes to the front. A shell or a running server is not told, so
    /// it can be in front with nothing to show for it.
    public var hearsFocus: Bool

    public init(folder: String?, lastInput: Date, lastOutput: Date, hearsFocus: Bool) {
        self.folder = folder
        self.lastInput = lastInput
        self.lastOutput = lastOutput
        self.hearsFocus = hearsFocus
    }
}

public extension [TerminalTab] {
    /// The tabs that may be the one in front. A terminal does not say which it is, but the
    /// one in front is the last to have taken input, apart from two doubts. Switching tabs
    /// reaches the old one and the new one in either order, up to a third of a second apart.
    /// And a tab that does not hear of it may have been switched to since, which is only
    /// likely while it is in use.
    var maybeInFront: [TerminalTab] {
        guard let latest = self.max(by: { $0.lastInput < $1.lastInput }) else { return [] }
        return filter { tab in
            let quiet = latest.lastInput.timeIntervalSince(Swift.max(tab.lastInput, tab.lastOutput))
            return latest.lastInput.timeIntervalSince(tab.lastInput) < 0.5 || (!tab.hearsFocus && quiet < 600)
        }
    }
}
