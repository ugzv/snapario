import Foundation
import Testing
@testable import SnaparioCore

private let account = ["jdoe", "Jane Doe"]

/// Prevents a file going out named after an app's state, such as "✳ build" or
/// "3 unread messages", or losing the words that do say what the window shows.
@Test("A title loses what only says the app's state", arguments: [
    ("✳ build-server", "Warp", "build-server"),
    ("◐ build-server", "Warp", "build-server"),
    ("🤖 Next Models", "Dia", "Next Models"),
    ("(15) Inbox · mail.example.com", "Dia", "Inbox · mail.example.com"),
    ("3 unread messages - Ana K. - Team.chat - design", "Rocket.Chat", "Ana K. - Team.chat - design"),
    ("1 unread message - Team.chat", "Rocket.Chat", "Team.chat"),
    ("jdoe — -zsh — 80×24", "Terminal", "Terminal"),
    ("Slack | #general | Acme", "Slack", "#general | Acme"),
    ("Pricing – Stripe - Google Chrome", "Google Chrome", "Pricing – Stripe"),
    ("Claude", "Claude", "Claude"),
    // Kept as they are: a project title, a phone number, a channel.
    ("main.swift — snapario", "Xcode", "main.swift — snapario"),
    ("+386 41 123 456", "Messages", "+386 41 123 456"),
    ("#general", "Slack", "#general"),
] as [(String, String, String)])
func cleanedTitle(title: String, app: String, expected: String) {
    #expect(Naming.cleaned(title, app: app, account: account) == expected)
}

/// Prevents a window with no title being called after its app, which would stop the model
/// being asked, and a page's cut title winning over the full one the browser gives.
@Test func captureTitleIsCleanedAfterTheTabFillsItIn() {
    #expect(ShelfItem.captureTitle(window: nil, tab: nil, app: "Claude") == nil)
    #expect(ShelfItem.captureTitle(window: "  ", tab: nil, app: "Claude") == nil)
    #expect(ShelfItem.captureTitle(window: "(3) Search Used Cars…", tab: "(3) Search Used Cars Across Europe", app: "Dia")
            == "Search Used Cars Across Europe")
}

/// Prevents the model being skipped for a title that names only the app or was cut short,
/// and being asked about one that already says what the window shows.
@Test func titlesThatSayLittle() {
    for title in [nil, "", "  ", "Claude", "claude", "Search Used Cars Across…", "Checking..."] {
        #expect(Naming.saysLittle(title, app: "Claude"), "\(title ?? "nil")")
    }
    for title in ["Improve search", "Claude pricing chat"] {
        #expect(!Naming.saysLittle(title, app: "Claude"), "\(title)")
    }
}

/// Prevents a file name a PC, a chat or Finder refuses or hides, or one that ends in half a
/// word because the window cut its title short.
@Test("A title becomes a file name any disk takes", arguments: [
    ("Pricing: Top-ups and Plans | Find.auto", "Pricing - Top-ups and Plans - Find.auto"),
    ("Home / X", "Home - X"),
    ("Bazzly – Get Customers F…", "Bazzly – Get Customers"),
    ("BMW X5 sport -…", "BMW X5 sport"),
    ("Superlongword…", "Superlongword"),
    ("a/b\\c*d?e\"f<g>h", "a b c d e f g h"),
    (".hidden", "hidden"),
    ("line one\nline two", "line one line two"),
] as [(String, String)])
func fileName(title: String, expected: String) {
    #expect(Naming.fileName(title) == expected)
}

@Test func longTitlesAreCutBetweenWordsAndEmptyOnesGiveNoName() throws {
    let long = "Comprehensive website audit covering performance, security, search and usability | Inteldo"
    let name = try #require(Naming.fileName(long))
    #expect(name.count <= Naming.maxLength)
    #expect(long.hasPrefix(name) && long.dropFirst(name.count).first == " ", "\(name)")
    #expect(Naming.fileName(String(repeating: "x", count: 90))?.count == Naming.maxLength)
    #expect(Naming.fileName("  ") == nil)
    #expect(Naming.fileName("…") == nil)
}

/// Prevents two items going out under one name, which makes Finder ask to replace a file,
/// and an item getting another name each time it is worked out. "Next Models 2" looked like a
/// title of its own.
@Test func theTimeTellsSameNamesApart() throws {
    let date = try #require(Calendar.current.date(from: DateComponents(year: 2026, month: 12, day: 26, hour: 9, minute: 5)))
    func name(_ name: String, _ taken: Set<String>) -> String { Naming.unused(name, at: date, isTaken: taken.contains) }
    #expect(name("Claude", []) == "Claude")
    #expect(name("Claude", ["Claude"]) == "Claude 09.05")
    #expect(name("Claude", ["Claude", "Claude 09.05"]) == "Claude 09.05 2")
    let screenshot = "Screenshot 2026-12-26 at 09.05.10"
    #expect(name(screenshot, [screenshot]) == screenshot + " 2")
    for made in ["Claude", "Claude 3", "Claude 09.05", "Claude 09.05 2"] { #expect(Naming.isMade(made, from: "Claude")) }
    for other in ["Claude pricing", "Claude 3b", "Claude3"] { #expect(!Naming.isMade(other, from: "Claude")) }
}

/// A picture got the site of the tab switched to right after it was taken.
@Test(arguments: [
    ("(2) Inbox – Mail", "(3) Inbox – Mail", true), ("Song", "▶ Song – Player", true), (nil, nil, true),
    ("Pricing – Acme", "Accounts – Bank", false), ("Pricing – Acme", nil, false), ("Fox news", "X", false),
] as [(String?, String?, Bool)])
func aTitleTellsASwitchedTab(before: String?, after: String?, same: Bool) {
    #expect(Naming.isSamePage(before, after) == same && Naming.isSamePage(after, before) == same)
}
