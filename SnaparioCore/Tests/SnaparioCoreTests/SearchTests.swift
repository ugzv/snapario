import Foundation
import Testing
@testable import SnaparioCore

private func capture(hidden: Bool, address: Bool = true) -> ShelfItem {
    var item = ShelfItem(
        url: URL(fileURLWithPath: "/tmp/Salary review.png"), kind: .image, source: .snapario,
        createdAt: Date(timeIntervalSince1970: 0), sourceApp: "Dia")
    item.title = "Salary review"
    item.sourceHost = "github.com"
    item.pageURL = address ? "https://github.com/acme/web/pull/7" : nil
    item.guarded = hidden ? true : nil
    return item
}

/// Prevents a search missing what it should find, or answering by words that are kept in,
/// which would tell an agent what a hidden capture's title says.
@Test("A search looks only through what could go out", arguments: [
    ("github", false, true), ("PULL web", false, true), ("salary", false, true), ("", false, true),
    ("github gitlab", false, false),
    ("github", true, true), ("dia", true, true), ("salary", true, false), ("pull", true, false),
])
func search(query: String, hidden: Bool, found: Bool) {
    #expect(capture(hidden: hidden).matches(query) == found)
}

/// Prevents a site being unfindable when no page address was read for the capture.
@Test func findsTheSiteWithoutAPageAddress() {
    #expect(capture(hidden: false, address: false).matches("github.com"))
}

@Test func localTextMatchesAcrossFieldsButNeverAfterRedaction() {
    var item = capture(hidden: false)
    #expect(item.matches("dia annual", visibleText: "Annual report"))
    item.awaitingCheck = true
    #expect(!item.matches("annual", visibleText: "Annual report"))
    item.awaitingCheck = nil
    item.hidden = [HiddenArea(x: 0, y: 0, width: 1, height: 1)]
    #expect(!item.matches("annual", visibleText: "Annual report"))
}
