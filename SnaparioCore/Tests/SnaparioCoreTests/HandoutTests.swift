import Foundation
import Testing
@testable import SnaparioCore

private let app = "Safari"
private let siteName = "hr.acme.test"

// One person per place text can come from, so a leak shows its source.
private let windowTitle = "Petra Zelenko <petra.zelenko@posta.test> - Inbox"
private let fileName = "maja.kranjc@posta.test salary review"
private let pageAddress = "https://\(siteName)/staff/janez-horvat/payslips?email=janez.horvat@posta.test#iban-details"
private let projectName = "nina-oblak-severance"
private let privateWords = [
    "petra", "zelenko", "inbox",  // window title
    "maja", "kranjc", "salary", "review",  // file name
    "staff", "janez", "horvat", "payslips", "email=", "iban",  // page path, query, fragment
    "nina", "oblak", "severance",  // project
    "posta",  // every email address
]

private let original = URL(fileURLWithPath: "/tmp/shots/\(fileName).png")
private let finished = URL(fileURLWithPath: "/tmp/finished/covered.png")

private func item(
    _ source: ShelfItem.Source = .snapario,
    title: String? = windowTitle, page: String? = pageAddress, site: String? = siteName,
    hidden: [HiddenArea]? = nil, guarded: Bool? = nil, awaiting: Bool? = nil, named: String? = nil
) -> ShelfItem {
    var item = ShelfItem(
        url: original, kind: .image, source: source, createdAt: Date(timeIntervalSince1970: 1_000_000),
        sourceApp: app)
    item.title = title
    item.pageURL = page
    item.sourceHost = site
    item.hidden = hidden
    item.guarded = guarded
    item.awaitingCheck = awaiting
    item.project = projectName
    item.fileName = named
    return item
}

private func area(
    standIn: String? = nil, off: Bool? = nil, person: Bool? = nil, face: Bool? = nil
) -> HiddenArea {
    HiddenArea(CGRect(x: 0.1, y: 0.1, width: 0.3, height: 0.1), standIn: standIn, off: off, person: person, face: face)
}

private struct Areas: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var list: [HiddenArea]?
    var guarded: Bool?
    var awaiting: Bool?
    init(_ testDescription: String, _ list: [HiddenArea]?, guarded: Bool? = nil, awaiting: Bool? = nil) {
        self.testDescription = testDescription
        self.list = list
        self.guarded = guarded
        self.awaiting = awaiting
    }
}

private let keptIn = [
    Areas("a covered detail", [area(standIn: "name@example.com")]),
    Areas("one on among switched off", [area(off: true), area(off: true, person: true), area(face: true)]),
    Areas("guarded, with nothing covered", nil, guarded: true),
    Areas("awaiting a check, with nothing covered", nil, awaiting: true),
]

private let nothingHidden = [
    Areas("no areas", nil),
    Areas("empty list", []),
    Areas("all switched off", [area(standIn: "name@example.com", off: true), area(off: true, person: true), area(off: true, face: true)]),
]

/// Which of the title, page and site are on file. Each missing one is a fallback that could leak.
private struct Origin: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var title: String?
    var page: String?
    var site: String?
}

private let origins = [
    Origin(testDescription: "title, page and site", title: windowTitle, page: pageAddress, site: siteName),
    Origin(testDescription: "no title", title: nil, page: pageAddress, site: siteName),
    Origin(testDescription: "no site", title: windowTitle, page: pageAddress, site: nil),
    Origin(testDescription: "title only", title: windowTitle, page: nil, site: nil),
    Origin(testDescription: "file only", title: nil, page: nil, site: nil),
]

private func strip(of item: ShelfItem) -> String { item.strip?.joined(separator: "\n") ?? "" }

/// Prevents the title, file name, page address or project spelling out, in text or in the strip
/// drawn into the picture, what is covered or held back.
@Test("Text that goes out says nothing private while words are kept in, only the app and site", arguments: keptIn, origins)
private func hiddenDetailsStayOutOfText(areas: Areas, origin: Origin) {
    for source in [ShelfItem.Source.snapario, .downloads] {
        let item = item(
            source, title: origin.title, page: origin.page, site: origin.site, hidden: areas.list,
            guarded: areas.guarded, awaiting: areas.awaiting, named: fileName)
        for text in [item.caption ?? "", item.outgoingTitle, item.outgoingName, strip(of: item), item.agentSource.values.joined(separator: " ")] {
            let leaked = privateWords.filter { text.lowercased().contains($0) }
            #expect(leaked.isEmpty, "\(source) leaked \(leaked): \(text)")
        }
        // Prevents the leak being fixed by naming nothing at all.
        #expect(!item.outgoingName.isEmpty)
        guard source == .snapario else { continue }
        for text in [item.caption ?? "", strip(of: item)] {
            #expect(text.contains(app) && text.contains(origin.site ?? app), "\(text)")
        }
    }
}

/// Prevents the guard firing with nothing covered: a stripped caption, a renamed file or a
/// picture that cannot be sent.
@Test("With nothing covered, the item goes out as it is", arguments: nothingHidden)
private func uncoveredItemGoesOutAsIs(areas: Areas) throws {
    let page = "\(siteName)/staff/janez-horvat/payslips"
    let plain = item(hidden: areas.list)
    let caption = try #require(plain.caption)
    #expect(caption.contains(app) && caption.contains(page))
    for part in [app, page, windowTitle, projectName] { #expect(strip(of: plain).contains(part)) }
    #expect(item(page: nil, hidden: areas.list).caption?.contains(windowTitle) == true)
    #expect(plain.outgoingName == fileName)
    #expect(plain.handout(finished: nil) == original)
    #expect(plain.handout(finished: finished) == finished)
    // Prevents a name given after the file was written being lost on the way out.
    #expect(item(hidden: areas.list, named: "Payslip review").outgoingName == "Payslip review")
}

/// Prevents a caption or strip being drawn on, or copied with, a picture Snapario did not capture.
@Test("Only Snapario captures have a caption or strip", arguments: [ShelfItem.Source.clipboard, .screenshotFolder, .downloads, .dropped])
private func otherSourcesHaveNoCaption(source: ShelfItem.Source) {
    #expect(item(source).caption == nil)
    #expect(item(source).strip == nil)
}

@Test func browserContextFitsTwoRowsAndDoesNotRepeatTheProjectOrExposeURLParameters() throws {
    var capture = item(title: "Cars for sale | find.auto", page: "https://www.find.auto/?ref=tracking#private", site: "find.auto")
    capture.project = "Find.Auto"
    let rows = try #require(capture.strip)
    #expect(rows.count == 2)
    #expect(rows.first == "Cars for sale")
    #expect(rows.joined().lowercased().components(separatedBy: "find.auto").count == 2)
    #expect(rows.last?.contains("find.auto/") == false)
    capture.pageURL = "https://user:password@www.find.auto:8443/cars/42?ref=tracking#private"
    let text = (capture.strip ?? []) + [capture.outgoingTitle] + Array(capture.agentSource.values)
    for part in text {
        #expect(!part.contains("tracking") && !part.contains("private") && !part.contains("password"))
    }
    #expect(capture.caption?.contains("find.auto:8443/cars/42") == true)
    #expect(capture.agentSource["page"] == "https://www.find.auto:8443/cars/42")
    #expect(capture.agentSource["project"] == capture.project)
}

@Test func missingPageTitleFallsBackToTheSiteWithoutDuplicatingTheApp() {
    var capture = item(title: nil, page: nil, site: siteName)
    capture.project = nil
    #expect(capture.strip?.first == siteName)
    capture.sourceHost = nil
    capture.title = app
    #expect(capture.strip?.joined().components(separatedBy: app).count == 2)
}

@Test func tabTitleOnlyExpandsAMatchingClippedWindowTitle() {
    let full = "Search Used Cars Across Europe"
    for clipped in ["Search Used Cars Across...", "Search Used Cars Across…", "Search Used Cars Across"] {
        #expect(ShelfItem.captureTitle(window: clipped, tab: full) == full)
        #expect(ShelfItem.captureTitle(window: clipped, tab: "Unrelated tab") == clipped)
    }
    #expect(ShelfItem.captureTitle(window: nil, tab: "  Search\nused cars  ") == "Search used cars")
    #expect(ShelfItem.captureTitle(window: full, tab: nil) == full)
    #expect(ShelfItem.captureTitle(window: "  ", tab: nil) == nil)
}
