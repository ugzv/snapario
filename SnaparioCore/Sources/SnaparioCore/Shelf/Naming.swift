import Foundation

/// What a capture is called, and the file name it goes out under.
///
/// A window's title is the first guess, without the parts that only say how the app is
/// doing: an unread count, a spinner, the window's size or whose account it is. What is left
/// can still say little, such as the app's own name. Only then is the picture worth a model's
/// look.
public enum Naming {
    /// The longest file name made from a title, without its extension.
    public static let maxLength = 60

    /// The names the Mac's user goes by, which tell nothing about what a window shows.
    public static let account = [NSUserName(), NSFullUserName()]

    /// A window or page title without what only says the app's state: marks in front such
    /// as "✳" or "(15)", and parts that are just the app's name, an account, a login shell, an
    /// unread count or the window's size. The app's name when nothing else is left.
    public static func cleaned(_ title: String?, app: String?, account: [String] = account) -> String? {
        guard let title else { return nil }
        var text = title.split(whereSeparator: \.isWhitespace).joined(separator: " ")
        var before = ""
        while text != before {
            before = text
            text = String(text.drop { $0 == " " || isMark($0) })
            if let count = text.prefixMatch(of: /[(\[]\d+\+?[)\]] */) { text.removeSubrange(count.range) }
        }
        let noise = Set(([app] + account).compactMap { $0?.lowercased() }.filter { !$0.isEmpty })
        var kept = ""
        var start = text.startIndex
        for separator in text.ranges(of: #/ [\-–—|·•\/] /#) + [text.endIndex..<text.endIndex] {
            let part = text[start..<separator.lowerBound]
            if !noise.contains(part.lowercased()) && !isState(part) {
                if !kept.isEmpty, start > text.startIndex { kept += text[text.index(start, offsetBy: -3)..<start] }
                kept += part
            }
            start = separator.upperBound
        }
        return kept.isEmpty ? app.flatMap { $0.isEmpty ? nil : $0 } : kept
    }

    /// True when a window's titles, read moments apart, are of one page. The same page may count
    /// something in its title or add a word to it; another page has another one.
    public static func isSamePage(_ before: String?, _ after: String?) -> Bool {
        func words(_ title: String?) -> String {
            " " + (title ?? "").lowercased().split { !$0.isLetter }.joined(separator: " ") + " "
        }
        let before = words(before), after = words(after), none = words(nil)
        return before == after || before != none && after != none && (before.contains(after) || after.contains(before))
    }

    /// True when a title gives no more than the app does: none, the app's name alone, or one
    /// cut short.
    public static func saysLittle(_ title: String?, app: String?) -> Bool {
        guard let title = title?.trimmingCharacters(in: .whitespaces), !title.isEmpty else { return true }
        if let app, title.caseInsensitiveCompare(app) == .orderedSame { return true }
        return title.hasSuffix("…") || title.hasSuffix("...")
    }

    /// A title as a file name that a Mac, a PC and a chat all take: one line, none of the
    /// marks a disk refuses, at most `maxLength` characters, cut between words.
    public static func fileName(_ title: String) -> String? {
        var text = title.split(whereSeparator: \.isWhitespace).joined(separator: " ")
        // A separator stays one: "Pricing | Find.auto", "Home / X", "Snapario: the shelf".
        text = text.replacing(#/ [|\/] |: /#, with: " - ")
        text = text.components(separatedBy: reserved).joined(separator: " ")
            .split(separator: " ").joined(separator: " ")
        // A title cut short ends in part of a word, which goes too.
        for cut in ["…", "..."] where text.hasSuffix(cut) {
            text.removeLast(cut.count)
            if let space = text.lastIndex(of: " ") { text = String(text[..<space]) }
        }
        text = text.trimmingCharacters(in: edges)
        if text.count > maxLength {
            let start = text.prefix(maxLength)
            let space = start.lastIndex(of: " ").flatMap { start.distance(from: start.startIndex, to: $0) > maxLength / 2 ? $0 : nil }
            text = String(start[..<(space ?? start.endIndex)]).trimmingCharacters(in: edges)
        }
        return text.isEmpty ? nil : text
    }

    /// `name`, or with the time it was taken when that is `isTaken`: "name 10.54". A bare number
    /// reads as part of the title, so it comes last, for two in one minute: "name 10.54 2".
    public static func unused(_ name: String, at date: Date, isTaken: (String) -> Bool) -> String {
        guard isTaken(name) else { return name }
        var timed = name
        if name.firstMatch(of: /\d\d\.\d\d( \d+)?$/) == nil {
            let time = Calendar.current.dateComponents([.hour, .minute], from: date)
            timed += String(format: " %02d.%02d", time.hour ?? 0, time.minute ?? 0)
        }
        var candidate = timed
        var number = 2
        while isTaken(candidate) {
            candidate = "\(timed) \(number)"
            number += 1
        }
        return candidate
    }

    /// True for `name` and for what `unused` makes of it.
    public static func isMade(_ stem: String, from name: String) -> Bool {
        stem.hasPrefix(name) && stem.dropFirst(name.count).wholeMatch(of: /( \d\d\.\d\d)?( \d+)?/) != nil
    }

    private static let reserved = CharacterSet(charactersIn: "/\\:*?\"<>|").union(.controlCharacters).union(.newlines)
    private static let edges = CharacterSet(charactersIn: " .-·–—")

    /// A spinner, a bullet or an emoji, which apps put in front of a title to show state.
    private static func isMark(_ character: Character) -> Bool {
        guard let first = character.unicodeScalars.first else { return false }
        return first.properties.generalCategory == .otherSymbol || "·•‧∙⋅*".contains(character)
    }

    /// A part of a title that is the app's state, in a fixed form: "7 unread messages",
    /// a login shell such as "-zsh", or a terminal's size such as "80×24".
    private static func isState(_ part: Substring) -> Bool {
        part.wholeMatch(of: /(?i)\d+\+? unread( messages?| notifications?)?/) != nil
            || part.wholeMatch(of: /-[a-z]+/) != nil
            || part.wholeMatch(of: /\d+ ?[×x] ?\d+/) != nil
    }
}
