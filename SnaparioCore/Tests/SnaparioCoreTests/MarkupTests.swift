import Foundation
import Testing
@testable import SnaparioCore

private func box(_ x: Double, _ width: Double) -> HiddenArea {
    HiddenArea(x: x, y: 0.1, width: width, height: 0.1)
}

@Test("A detail found again is not covered twice, and a neighbour is not taken for it", arguments: [
    (found: box(0.1, 0.2), isNew: false),
    (found: box(0.15, 0.2), isNew: false),
    // A small box wholly inside a larger known one is the same spot.
    (found: box(0.12, 0.05), isNew: false),
    (found: box(0.25, 0.2), isNew: true),
    (found: box(0.5, 0.2), isNew: true),
])
func searchFindsOnlyWhatIsNew(found: HiddenArea, isNew: Bool) {
    #expect([box(0.1, 0.2)].new(in: [found]).count == (isNew ? 1 : 0))
}

private struct PrivacyCase: Sendable {
    /// One entry per area on file: true when that area is switched off.
    var off: [Bool]
    var searched = false
    var step: ShelfItem.PrivacyStep
}

private let privacyCases = [
    PrivacyCase(off: [], step: .search),
    PrivacyCase(off: [], searched: true, step: .nothing),
    PrivacyCase(off: [true, true], searched: true, step: .hide),
    PrivacyCase(off: [false, true], searched: true, step: .show),
    // A box drawn by hand on a picture that was never searched is still shown first.
    PrivacyCase(off: [false], step: .show),
]

/// Prevents the hide button from showing details when asked to hide them, and prevents an
/// area that is switched off from being covered in the picture that is sent.
@Test("One press hides or shows private details, whichever is the opposite of now", arguments: privacyCases)
private func privacyToggle(_ example: PrivacyCase) {
    var item = ShelfItem(url: URL(fileURLWithPath: "/tmp/a.png"), kind: .image, source: .snapario, createdAt: Date())
    let areas = example.off.map { HiddenArea(x: 0, y: 0, width: 0.1, height: 0.1, off: $0 ? true : nil) }
    item.hidden = areas.isEmpty ? nil : areas
    item.searchedForPrivate = example.searched ? true : nil
    #expect(item.privacyStep == example.step)
    #expect(item.covered.count == example.off.filter { !$0 }.count)
    #expect(areas.all(off: false).covered.count == areas.count)
    #expect(areas.all(off: true).covered.isEmpty)

    // Prevents: the main hide button covering or uncovering other people's names, which are
    // a level of their own.
    item.hidden = areas + [HiddenArea(x: 0.5, y: 0.5, width: 0.1, height: 0.1, standIn: "Person 1", off: true, person: true)]
    #expect(item.privacyStep == example.step)
    #expect(item.peopleStep == .hide)
    #expect(item.hidden?.all(off: false, people: false).last?.off == true)
    #expect(item.hidden?.all(off: false, people: true).covered.count == item.covered.count + 1)
}
