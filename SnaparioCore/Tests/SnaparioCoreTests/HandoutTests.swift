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
private let sources: [ShelfItem.Source] = [.clipboard, .screenshotFolder, .snapario, .downloads, .dropped]

private func item(
    _ source: ShelfItem.Source = .snapario, kind: ShelfItem.Kind = .image,
    title: String? = windowTitle, page: String? = pageAddress, site: String? = siteName,
    hidden: [HiddenArea]? = nil, guarded: Bool? = nil, awaiting: Bool? = nil, named: String? = nil
) -> ShelfItem {
    var item = ShelfItem(
        url: original, kind: kind, source: source, createdAt: Date(timeIntervalSince1970: 1_000_000),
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

private let somethingHidden = [
    Areas("detail", [area(standIn: "name@example.com")]),
    Areas("person's name", [area(standIn: "Person 1", person: true)]),
    Areas("face", [area(face: true)]),
    Areas("hand-drawn box", [area()]),
    Areas("explicitly on", [area(off: false)]),
    Areas("one on among switched off", [area(off: true), area(off: true, person: true), area(face: true)]),
]

// Words are kept in here too, with nothing covered.
private let heldBack = [
    Areas("guarded", nil, guarded: true),
    Areas("awaiting a check", nil, awaiting: true),
]

private let nothingHidden = [
    Areas("no areas", nil),
    Areas("empty list", []),
    Areas("all switched off", [
        area(standIn: "name@example.com", off: true), area(standIn: "Person 1", off: true, person: true),
        area(off: true, face: true), area(off: true),
    ]),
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

/// Prevents the title, file name, page address or project spelling out, in text or in the strip
/// drawn into the picture, what is covered or held back.
@Test("Text that goes out says nothing private while words are kept in", arguments: somethingHidden + heldBack, origins)
private func hiddenDetailsStayOutOfText(areas: Areas, origin: Origin) {
    for source in sources {
        let item = item(
            source, title: origin.title, page: origin.page, site: origin.site, hidden: areas.list,
            guarded: areas.guarded, awaiting: areas.awaiting, named: fileName)
        let strip = item.strip?.joined(separator: "\n") ?? ""
        let outgoing = [
            ("caption", item.caption ?? ""), ("outgoingTitle", item.outgoingTitle),
            ("outgoingName", item.outgoingName), ("strip", strip),
            ("agent metadata", item.agentSource.values.joined(separator: " ")),
        ]
        for (field, text) in outgoing {
            let leaked = privateWords.filter { text.lowercased().contains($0) }
            #expect(leaked.isEmpty, "\(field) from \(source) leaked \(leaked): \(text)")
        }
        // Prevents the leak being fixed by sending the picture out under no name at all.
        #expect(!item.outgoingName.isEmpty, "\(source)")
        // Prevents the leak being fixed by dropping where the picture came from off the strip.
        if source == .snapario {
            #expect(strip.contains(app), "strip: \(strip)")
            #expect(origin.site == nil || strip.contains(siteName), "strip: \(strip)")
        }
    }
}

/// Prevents covering a detail from also dropping where the picture came from.
@Test("A covered capture's caption still names the app and site", arguments: somethingHidden)
private func coveredCaptionNamesAppAndSite(areas: Areas) {
    for page in [pageAddress, nil] {
        let caption = item(page: page, hidden: areas.list).caption ?? ""
        #expect(caption.contains(app), "page: \(page ?? "none"), caption: \(caption)")
        #expect(caption.contains(siteName), "page: \(page ?? "none"), caption: \(caption)")
    }
    let noSite = item(site: nil, hidden: areas.list).caption ?? ""
    #expect(noSite.contains(app), "no site, caption: \(noSite)")
}

/// Prevents the guard firing with nothing covered: a stripped caption, a renamed file or a
/// picture that cannot be sent.
@Test("With nothing covered, the item goes out as it is", arguments: nothingHidden)
private func uncoveredItemGoesOutAsIs(areas: Areas) {
    let withPage = item(hidden: areas.list).caption ?? ""
    #expect(withPage.contains(app) && withPage.contains("\(siteName)/staff/janez-horvat/payslips"), "caption: \(withPage)")
    let withoutPage = item(page: nil, hidden: areas.list).caption ?? ""
    #expect(withoutPage.contains(app) && withoutPage.contains(windowTitle), "caption: \(withoutPage)")
    let strip = item(hidden: areas.list).strip?.joined(separator: "\n") ?? ""
    for part in [app, "\(siteName)/staff/janez-horvat/payslips", windowTitle, projectName] {
        #expect(strip.contains(part), "no \(part), strip: \(strip)")
    }

    // Prevents a name given after the file was written being lost on the way out.
    for source in sources {
        #expect(item(source, hidden: areas.list, named: "Payslip review").outgoingName == "Payslip review", "\(source)")
    }
    for source in sources {
        let item = item(source, hidden: areas.list)
        #expect(item.outgoingName == fileName, "\(source)")
        #expect(item.handout(finished: nil) == original, "\(source)")
        #expect(item.handout(finished: finished) == finished, "\(source)")

        // Prevents switched-off areas still changing anything that goes out.
        var bare = item
        bare.hidden = nil
        #expect(item.caption == bare.caption, "\(source)")
        #expect(item.strip == bare.strip, "\(source)")
        #expect(item.outgoingTitle == bare.outgoingTitle, "\(source)")
        #expect(item.outgoingName == bare.outgoingName, "\(source)")
        #expect(item.handout(finished: nil) == bare.handout(finished: nil), "\(source)")
    }
}

/// Prevents a caption or strip being drawn on, or copied with, a picture Snapario did not capture.
@Test("Only Snapario captures have a caption or strip", arguments: sources.filter { $0 != .snapario })
private func otherSourcesHaveNoCaption(source: ShelfItem.Source) {
    for areas in nothingHidden + somethingHidden + heldBack {
        for page in [pageAddress, nil] {
            let item = item(source, page: page, hidden: areas.list, guarded: areas.guarded, awaiting: areas.awaiting)
            #expect(item.caption == nil, "\(areas)")
            #expect(item.strip == nil, "\(areas)")
        }
    }
}

/// Prevents the uncovered original being sent while the covered copy is not ready.
@Test("A covered item hands out the finished copy or nothing", arguments: somethingHidden)
private func uncoveredOriginalIsNeverHandedOut(areas: Areas) {
    for source in sources {
        for kind in [ShelfItem.Kind.image, .video, .file] {
            let item = item(source, kind: kind, hidden: areas.list)
            #expect(item.handout(finished: nil) == nil, "\(source), \(kind)")
            #expect(item.handout(finished: finished) == finished, "\(source), \(kind)")
        }
    }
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
