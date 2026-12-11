import Foundation

/// Finds the parts of a line of text that should not leave the Mac: email addresses, phone
/// numbers, card and bank account numbers, public network addresses, and keys, tokens or
/// passwords.
///
/// These all have a fixed shape, so patterns find them. The user's own name is found too,
/// since it is known. Other people's names and street addresses have no shape to go by, and
/// are left to the user.
public enum PrivateText {
    public enum Kind: Sendable {
        case email, phone, card, account, ip, key, name
    }

    public struct Match: Sendable {
        public var range: Range<String.Index>
        public var kind: Kind
    }

    /// A run of letters and digits this long, with both in it, is taken for a key or token.
    public static let secretLength = 32

    /// Starts that mark a key, whatever its length.
    private static let keyStarts = ["sk-", "pk_", "rk_", "ghp_", "gho_", "ghs_", "github_pat_", "glpat-", "xoxa-", "xoxb-", "xoxp-", "xoxs-", "AKIA", "AIza", "eyJ"]

    /// The forms one person's name takes on screen.
    public struct OwnNames: Sendable {
        /// Forms that are the person whatever their case or accents: the full name either
        /// way round, the name run together as in a handle, and the account name.
        var forms: [String] = []
        /// A first name or surname alone. These must match exactly, capital and all, since
        /// a short name is easily part of an ordinary word.
        var parts: [String] = []

        /// Nobody's name: nothing is found.
        public init() {}
    }

    /// Works out the forms from a full name ("Ana Novak") and an account name ("ananovak").
    public static func ownNames(fullName: String, userName: String) -> OwnNames {
        let parts = fullName.split(separator: " ").map(String.init)
        var names = OwnNames()
        if userName.count >= 3 { names.forms.append(userName) }
        guard let first = parts.first, let last = parts.last, parts.count > 1 else { return names }
        names.forms.append(fullName)
        for separator in ["", " ", ".", "_", "-", ", "] {
            names.forms += [first + separator + last, last + separator + first]
        }
        names.parts = [first, last].filter { $0.count >= 3 }
        return names
    }

    /// Where `name` stands as a whole word in `text`, not as part of a longer one.
    private static func wholeWords(_ name: String, in text: String, options: String.CompareOptions) -> [Range<String.Index>] {
        var found: [Range<String.Index>] = []
        var from = text.startIndex
        while let range = text.range(of: name, options: options, range: from..<text.endIndex) {
            let before = range.lowerBound > text.startIndex ? text[text.index(before: range.lowerBound)] : " "
            let after = range.upperBound < text.endIndex ? text[range.upperBound] : " "
            if !(before.isLetter || before.isNumber || after.isLetter || after.isNumber) {
                // A handle's "@" goes with it, so the stand-in can be a handle too.
                found.append((before == "@" ? text.index(before: range.lowerBound) : range.lowerBound)..<range.upperBound)
            }
            from = range.upperBound
        }
        return found
    }

    /// `own` is the user's own name, to be found along with the fixed shapes.
    public static func matches(in text: String, own: OwnNames = OwnNames()) -> [Match] {
        var found: [Match] = []
        func add(_ ranges: [Range<String.Index>], _ kind: Kind) {
            found += ranges.map { Match(range: $0, kind: kind) }
        }

        add(text.ranges(of: /[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}/), .email)

        // After emails, so an address with the name in it is still hidden as an address.
        add(own.forms.flatMap { wholeWords($0, in: text, options: [.caseInsensitive, .diacriticInsensitive]) }, .name)
        add(own.parts.flatMap { wholeWords($0, in: text, options: []) }, .name)

        let knownKey = /\b(?:sk-|pk_|rk_|ghp_|gho_|ghs_|github_pat_|glpat-|xox[abps]-|AKIA|AIza|eyJ)[A-Za-z0-9_\-\.]{8,}/
        add(text.ranges(of: knownKey), .key)

        // Any other long run that mixes letters and digits.
        add(text.ranges(of: /[A-Za-z0-9_\-]{32,}/).filter { range in
            let run = text[range]
            return run.count >= secretLength && run.contains(where: \.isLetter) && run.contains(where: \.isNumber)
        }, .key)

        // What follows a label such as "password:" or "API_KEY=". A value made of letters
        // alone is taken for ordinary words ("Token: expired") and left.
        let labelled = /\b(?:password|passwd|pwd|secret|token|api[_\-]?key)["']?\s*[:=]\s*["']?([^\s"',;]{4,})/.ignoresCase()
        add(text.matches(of: labelled).map { $0.output.1.startIndex..<$0.output.1.endIndex }.filter { range in
            text[range].contains { !$0.isLetter }
        }, .key)

        // Card numbers: 13 to 19 digits, alone or in groups. Most long numbers are order or
        // tracking numbers, so the digits must pass the card checksum, or be written the way
        // a card is, in four groups of four: one misread digit must not let a card through.
        add(text.ranges(of: /\b\d(?:[ \-]?\d){12,18}\b/).filter { range in
            passesCardChecksum(text[range]) || text[range].wholeMatch(of: /\d{4}(?:[ \-]\d{4}){3}/) != nil
        }, .card)

        // Network addresses that point at one machine on the internet. Addresses of this Mac
        // and of home or office networks say nothing about anyone, and are common in pictures
        // of work in progress.
        add(text.ranges(of: /\b(?:\d{1,3}\.){3}\d{1,3}\b/).filter { isPublicAddress(text[$0]) }, .ip)

        add(text.ranges(of: /\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b/), .account)

        if let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.phoneNumber.rawValue) {
            add(detector.matches(in: text, range: NSRange(text.startIndex..., in: text)).compactMap { Range($0.range, in: text) }, .phone)
        }

        // Join matches that overlap, so each private part is covered once. The earlier,
        // more specific pattern names the kind.
        var joined: [Match] = []
        for (_, match) in found.enumerated().sorted(by: { ($0.element.range.lowerBound, $0.offset) < ($1.element.range.lowerBound, $1.offset) }) {
            if let last = joined.last, match.range.lowerBound <= last.range.upperBound {
                joined[joined.count - 1].range = last.range.lowerBound..<max(last.range.upperBound, match.range.upperBound)
            } else {
                joined.append(match)
            }
        }
        return joined
    }

    // MARK: Other people

    /// Where the given people stand in a line, each mention with the number of its person.
    /// A person is the list of what they go by, such as a name and a handle. People are
    /// numbered in the order given, from 1; two lists that share a name are one person.
    /// Names shorter than three letters are not looked for.
    public static func mentions(of people: [[String]], in text: String) -> [(range: Range<String.Index>, person: Int)] {
        // Every name once, with its person's number.
        var numbered: [(name: String, person: Int)] = []
        var count = 0
        for names in people {
            let names = names.map { $0.hasPrefix("@") ? String($0.dropFirst()) : $0 }.filter { $0.count >= 3 }
            func known(_ name: String) -> Int? {
                numbered.first { $0.name.caseInsensitiveCompare(name) == .orderedSame }?.person
            }
            guard !names.isEmpty else { continue }
            let person = names.compactMap(known).first ?? {
                count += 1
                return count
            }()
            numbered += names.filter { known($0) == nil }.map { ($0, person) }
        }
        var found: [(range: Range<String.Index>, person: Int)] = []
        // Longer names first, so "Eelco" does not take a piece out of "Eelco Wiersma".
        for (name, person) in numbered.sorted(by: { $0.name.count > $1.name.count }) {
            for range in wholeWords(name, in: text, options: [.caseInsensitive, .diacriticInsensitive])
            where !found.contains(where: { $0.range.overlaps(range) }) {
                found.append((range, person))
            }
        }
        return found.sorted { $0.range.lowerBound < $1.range.lowerBound }
    }

    /// The name and handles a line gives, when the line reads as a name line: it opens with
    /// one to three capitalised words, and after them comes nothing, a handle, or something
    /// that is not a word, such as a time. For the line found beside a profile photo, which
    /// is a name far more often than not, but may also be what the person said or did.
    public static func leadingNames(in line: String) -> [String] {
        let words = line.split(separator: " ")
        let name = words.prefix(3).prefix { word in
            word.count > 1 && word.first?.isUppercase == true && word.allSatisfy { $0.isLetter || ".-'".contains($0) }
        }
        let next = words.dropFirst(name.count).first
        // A single stray letter is how a badge beside the name tends to be read.
        let endsThere = next.map { $0.count == 1 || $0.first?.isLetter != true } ?? true
        return (name.isEmpty || !endsThere ? [] : [name.joined(separator: " ")])
            + words.filter { $0.hasPrefix("@") && $0.count > 3 }.map(String.init)
    }

    /// What is shown in place of another person's name: the same for every mention of them.
    public static func standIn(forPerson number: Int, original: String) -> String {
        original.hasPrefix("@") ? "@person\(number)" : "Person \(number)"
    }

    /// The checksum every payment card number carries (Luhn): from the right, every second
    /// digit is doubled, and the digits of it all must add up to a multiple of ten.
    static func passesCardChecksum(_ number: Substring) -> Bool {
        let digits = number.compactMap(\.wholeNumberValue)
        let sum = digits.reversed().enumerated().reduce(0) { sum, digit in
            let doubled = digit.element * 2
            return sum + (digit.offset % 2 == 0 ? digit.element : doubled > 9 ? doubled - 9 : doubled)
        }
        return sum % 10 == 0
    }

    /// True for four numbers that form an address out on the internet: not this Mac, not a
    /// home or office network.
    static func isPublicAddress(_ address: Substring) -> Bool {
        let parts = address.split(separator: ".").compactMap { Int($0) }
        guard parts.count == 4, parts.allSatisfy({ $0 <= 255 }) else { return false }
        switch (parts[0], parts[1]) {
        case (0, _), (10, _), (127, _), (192, 168), (169, 254), (172, 16...31): return false
        default: return true
        }
    }

    /// Harmless text of the same kind and shape, to show in place of a private detail. It
    /// keeps nothing private from the original: digits become zeros, a key keeps only its
    /// well-known start.
    public static func standIn(for original: String, kind: Kind) -> String {
        switch kind {
        case .email:
            return "name@example.com"
        case .phone, .card, .ip:
            return String(original.map { $0.isNumber ? "0" : $0 })
        case .account:
            // The country letters stay; everything after them becomes zeros.
            return String(original.enumerated().map { index, character in
                index < 2 || character == " " ? character : "0"
            })
        case .name:
            // A handle or account name reads as "you"; a written-out name keeps its shape.
            if original.hasPrefix("@") { return "@you" }
            if original.contains(" ") { return "Your Name" }
            return original.first?.isUppercase == true && original.dropFirst().allSatisfy(\.isLowercase) ? "Name" : "you"
        case .key:
            let start = keyStarts.first { original.hasPrefix($0) } ?? ""
            return start + String(repeating: "•", count: 12)
        }
    }
}
