import Foundation
import Testing
@testable import SnaparioCore

// MARK: - Rules

private let browser = "com.apple.Safari"
private let ruledBrowser = "com.google.Chrome"
private let ruledApp = "com.tinyspeck.slackmacgap"
private let otherApp = "com.apple.TextEdit"
private let detailsHost = "hr.acme.test"
private let peopleHost = "clinic.acme.test"
private let unruledHost = "example.org"

private enum Want: Sendable {
    case nothing, details, people, both

    var levels: HideRule.Levels {
        switch self {
        case .nothing: []
        case .details: .details
        case .people: .people
        case .both: [.details, .people]
        }
    }
}

private func appRule(_ id: String, _ levels: HideRule.Levels) -> HideRule {
    HideRule(source: .app(id), name: id, levels: levels)
}

private func siteRule(_ host: String, _ levels: HideRule.Levels) -> HideRule {
    HideRule(source: .site(host), name: host, levels: levels)
}

private var appRules: [HideRule] { [appRule(ruledApp, .people), appRule(ruledBrowser, .people)] }
// One rule written with capitals, so matching has to ignore case on both sides.
private var siteRules: [HideRule] { [siteRule("HR.Acme.test", .details), siteRule(peopleHost, .people)] }

private func describe(_ source: HideRule.Source) -> String {
    switch source {
    case .app(let id): "app \(id)"
    case .site(let host): "site \(host)"
    }
}

private func describe(_ rules: [HideRule]) -> [String] {
    rules.map { "\(describe($0.source)), \($0.name), levels \($0.levels.rawValue)" }.sorted()
}

private struct Lookup: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var app: String?
    var site: String?
    var isBrowser: Bool
    var want: Want
}

private let lookups = [
    Lookup(testDescription: "no matching rule", app: otherApp, site: nil, isBrowser: false, want: .nothing),
    Lookup(testDescription: "no app, not a browser", app: nil, site: nil, isBrowser: false, want: .nothing),
    Lookup(testDescription: "app rule", app: ruledApp, site: nil, isBrowser: false, want: .people),
    Lookup(testDescription: "rule has capitals", app: browser, site: detailsHost, isBrowser: true, want: .details),
    Lookup(testDescription: "host has capitals", app: browser, site: "CLINIC.Acme.TEST", isBrowser: true, want: .people),
    Lookup(testDescription: "app and site rules add up", app: ruledBrowser, site: detailsHost, isBrowser: true, want: .both),
    Lookup(testDescription: "ruled browser, other site", app: ruledBrowser, site: unruledHost, isBrowser: true, want: .people),
    Lookup(testDescription: "browser, site with no rule", app: browser, site: unruledHost, isBrowser: true, want: .nothing),
    Lookup(testDescription: "browser, site unknown", app: browser, site: nil, isBrowser: true, want: .both),
    Lookup(testDescription: "unnamed browser, site unknown", app: nil, site: nil, isBrowser: true, want: .both),
]

/// Prevents a capture from a ruled app or site going out with a level not applied.
@Test("Levels add up over every matching rule", arguments: lookups)
private func levelsAddUp(lookup: Lookup) {
    let levels = (appRules + siteRules).levels(app: lookup.app, site: lookup.site, isBrowser: lookup.isBrowser)
    #expect(levels == lookup.want.levels)
}

/// Prevents a recording from a hidden source reaching an agent: video cannot be covered.
@Test("A recording from a source with any level is withheld, a picture or file never", arguments: lookups)
private func recordingsFromHiddenSourcesAreWithheld(lookup: Lookup) {
    for kind in [ShelfItem.Kind.image, .video, .file] {
        var item = ShelfItem(url: original, kind: kind, source: .snapario, createdAt: created)
        item.sourceBundleID = lookup.app
        item.sourceHost = lookup.site
        let withheld = (appRules + siteRules).withholds(item, isBrowser: lookup.isBrowser)
        #expect(withheld == (kind == .video && lookup.want != .nothing), "\(kind)")
    }
}

private struct Hold: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var apps = false
    var sites = false
    var app: String?
    var isBrowser: Bool
    var held: Bool
}

private let holds = [
    Hold(testDescription: "no rules, browser", app: browser, isBrowser: true, held: false),
    Hold(testDescription: "app rule names it", apps: true, app: ruledApp, isBrowser: false, held: true),
    Hold(testDescription: "app rule names this browser", apps: true, app: ruledBrowser, isBrowser: true, held: true),
    Hold(testDescription: "app rules for others", apps: true, app: otherApp, isBrowser: false, held: false),
    Hold(testDescription: "browser, app rules for others", apps: true, app: browser, isBrowser: true, held: false),
    Hold(testDescription: "browser with a site rule", sites: true, app: browser, isBrowser: true, held: true),
    Hold(testDescription: "unnamed browser with a site rule", sites: true, app: nil, isBrowser: true, held: true),
    Hold(testDescription: "not a browser, site rules only", sites: true, app: otherApp, isBrowser: false, held: false),
]

/// Prevents a ruled capture being copied at once, or every unrelated capture being held.
@Test("Only captures that could need hiding are held", arguments: holds)
private func holdsOnlyWhatMightNeedHiding(hold: Hold) {
    let rules = (hold.apps ? appRules : []) + (hold.sites ? siteRules : [])
    #expect(rules.mightCover(app: hold.app, isBrowser: hold.isBrowser) == hold.held)
}

/// Prevents a capture that needs hiding being copied at once because nothing said to hold it.
@Test("Whatever gets levels is held first", arguments: [true, false])
private func whateverGetsLevelsIsHeld(isBrowser: Bool) {
    let pool = appRules + siteRules + [appRule(browser, .details)]
    let apps = [nil, browser, ruledBrowser, ruledApp, otherApp]
    let sites = [nil, detailsHost, "HR.ACME.TEST", peopleHost, unruledHost]
    var missed: Set<String> = []
    for mask in 0..<(1 << pool.count) {  // every subset of the pool
        let rules = pool.indices.filter { mask & (1 << $0) != 0 }.map { pool[$0] }
        for app in apps {
            for site in sites where !rules.levels(app: app, site: site, isBrowser: isBrowser).isEmpty {
                if !rules.mightCover(app: app, isBrowser: isBrowser) {
                    missed.insert("app \(app ?? "nil") on \(site ?? "no site")")
                }
            }
        }
    }
    #expect(missed.isEmpty, "isBrowser \(isBrowser), gets levels but is not held: \(missed.sorted())")
}

/// Prevents a switch in settings touching another rule, doubling one, or leaving an empty one behind.
@Test("Switching a level changes only that level of that source", arguments: [true, false])
private func settingChangesOneThing(targetIsSite: Bool) {
    let id = "acme.test"
    let target: HideRule.Source = targetIsSite ? .site(id) : .app(id)
    // Same text, other kind: an app and a site must not be taken for each other.
    let twin = targetIsSite ? appRule(id, [.details, .people]) : siteRule(id, [.details, .people])
    let others = [twin] + appRules + siteRules
    let steps: [(level: HideRule.Levels, on: Bool, left: HideRule.Levels)] = [
        (.details, false, []),  // off with no rule yet
        (.details, true, .details),
        (.details, true, .details),
        (.people, true, [.details, .people]),
        (.people, true, [.details, .people]),
        (.details, false, .people),
        (.details, false, .people),
        (.people, false, []),
        (.people, false, []),
    ]
    var rules = others
    for (number, step) in steps.enumerated() {
        rules = rules.setting(step.level, on: step.on, for: target, named: "Acme")
        let own = step.left.isEmpty ? [] : [HideRule(source: target, name: "Acme", levels: step.left)]
        #expect(describe(rules) == describe(others + own), "after step \(number)")
    }
}

// MARK: - Where an item came from

private struct Place: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var host: String?
    var bundleID: String?
    var appName: String?
    var want: String?

    var item: ShelfItem {
        var item = ShelfItem(url: original, kind: .image, source: .snapario, createdAt: created, sourceApp: appName)
        item.sourceHost = host
        item.sourceBundleID = bundleID
        return item
    }
}

private let places = [
    Place(testDescription: "site, host in capitals", host: "HR.Acme.TEST", bundleID: browser, appName: "Safari", want: "site \(detailsHost)"),
    Place(testDescription: "site with no app", host: detailsHost, want: "site \(detailsHost)"),
    Place(testDescription: "app", bundleID: ruledApp, appName: "Slack", want: "app \(ruledApp)"),
    Place(testDescription: "app with no display name", bundleID: ruledApp, want: "app \(ruledApp)"),
    Place(testDescription: "display name only", appName: "Slack"),
    Place(testDescription: "nothing known"),
]

/// Prevents "always hide this" making a rule for the wrong place, or one from a display name.
@Test("An item's source is its site, else its app, else none", arguments: places)
private func sourceOfAnItem(place: Place) {
    let found = HideRule.source(of: place.item)
    #expect(found.map { describe($0.source) } == place.want)
    #expect(found?.name.isEmpty != true)
}

/// Prevents "always hide this" on an item not covering the next capture from the same place.
@Test("A rule made from an item covers that item's source", arguments: places.filter { $0.want != nil })
private func ruleFromAnItemCoversIt(place: Place) throws {
    let found = try #require(HideRule.source(of: place.item))
    let rules = [HideRule]().setting(.details, on: true, for: found.source, named: found.name)
    let isBrowser = place.host != nil
    #expect(rules.mightCover(app: place.bundleID, isBrowser: isBrowser))
    #expect(rules.levels(app: place.bundleID, site: place.host, isBrowser: isBrowser) == .details)
}

// MARK: - What leaves with an item

// One person per place text can come from, so a leak shows its source.
private let windowTitle = "Petra Zelenko <petra.zelenko@posta.test> - Odpoved"
private let fileName = "maja.kranjc@posta.test dismissal"
private let fullPage =
    "https://\(detailsHost)/staff-files/janez-horvat/payslips?employee=janez.horvat@posta.test&iban=SI5619100#termination"
private let queryPage = "https://\(detailsHost)/?employee=janez.horvat&iban=SI5619100"
private let fragmentPage = "https://\(detailsHost)/#termination-of-janez-horvat"
private let privateWords = [
    "petra", "zelenko", "odpoved",  // window title
    "maja", "kranjc", "dismissal",  // file name
    "staff-files", "janez", "horvat", "payslips", "employee=", "iban", "si5619100", "termination",  // page
    "posta",  // every email address
]

private let original = URL(fileURLWithPath: "/tmp/shots/\(fileName).png")
private let finished = URL(fileURLWithPath: "/tmp/finished/covered.png")
private let created = Date(timeIntervalSince1970: 1_000_000)
private let sources: [ShelfItem.Source] = [.clipboard, .screenshotFolder, .snapario, .downloads, .dropped]

private struct Covering: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var areas: [HiddenArea]?
    var covers: Bool
}

private func box(off: Bool?) -> HiddenArea {
    HiddenArea(x: 0.1, y: 0.1, width: 0.3, height: 0.1, off: off)
}

private let coverings = [
    Covering(testDescription: "no areas", areas: nil, covers: false),
    Covering(testDescription: "empty list", areas: [], covers: false),
    Covering(testDescription: "all switched off", areas: [box(off: true), box(off: true)], covers: false),
    Covering(testDescription: "one area", areas: [box(off: nil)], covers: true),
    Covering(testDescription: "one on among switched off", areas: [box(off: true), box(off: false)], covers: true),
]

private struct Flags: Sendable, CustomTestStringConvertible {
    var guarded: Bool?
    var awaiting: Bool?
    var testDescription: String {
        "guarded \(guarded.map { "\($0)" } ?? "nil"), awaitingCheck \(awaiting.map { "\($0)" } ?? "nil")"
    }

    func keepsWordsIn(_ covering: Covering) -> Bool {
        covering.covers || guarded == true || awaiting == true
    }
}

private let allFlags: [Flags] = {
    let values: [Bool?] = [nil, false, true]
    return values.flatMap { guarded in values.map { Flags(guarded: guarded, awaiting: $0) } }
}()

private func item(
    _ source: ShelfItem.Source, kind: ShelfItem.Kind, covering: Covering, flags: Flags,
    title: String? = windowTitle, page: String? = fullPage, site: String? = detailsHost
) -> ShelfItem {
    var item = ShelfItem(url: original, kind: kind, source: source, createdAt: created, sourceApp: "Safari")
    item.sourceBundleID = browser
    item.title = title
    item.pageURL = page
    item.sourceHost = site
    item.hidden = covering.areas
    item.guarded = flags.guarded
    item.awaitingCheck = flags.awaiting
    return item
}

/// Prevents words leaving with a guarded or unchecked capture just because nothing is covered.
@Test("Words are kept in when covered, guarded or awaiting a check", arguments: coverings, allFlags)
private func wordsAreKeptIn(covering: Covering, flags: Flags) {
    let item = item(.snapario, kind: .image, covering: covering, flags: flags)
    #expect(item.keepsWordsIn == flags.keepsWordsIn(covering))
}

/// Prevents an unchecked capture, or the uncovered original of a kept-in one, being handed out.
@Test("Nothing is handed out unchecked, nor the original while words are kept in", arguments: coverings, allFlags)
private func handoutNeverLeaksTheOriginal(covering: Covering, flags: Flags) {
    for source in sources {
        for kind in [ShelfItem.Kind.image, .video, .file] {
            let item = item(source, kind: kind, covering: covering, flags: flags)
            let ready = flags.awaiting == true ? nil : finished
            let unfinished = flags.keepsWordsIn(covering) ? nil : original
            #expect(item.handout(finished: finished) == ready, "\(source), \(kind)")
            #expect(item.handout(finished: nil) == unfinished, "\(source), \(kind)")
        }
    }
}

/// Which of the title, page and site are on file. Each missing one is a fallback that could leak.
private struct Origin: Sendable, CustomTestStringConvertible {
    var testDescription: String
    var title: String?
    var page: String?
    var site: String?
}

private let origins = [
    Origin(testDescription: "title, page and site", title: windowTitle, page: fullPage, site: detailsHost),
    Origin(testDescription: "no title", page: fullPage, site: detailsHost),
    Origin(testDescription: "no site", title: windowTitle, page: fullPage),
    Origin(testDescription: "no page", title: windowTitle, site: detailsHost),
    Origin(testDescription: "file only"),
    Origin(testDescription: "page with a query only", page: queryPage, site: detailsHost),
    Origin(testDescription: "page with a fragment only", page: fragmentPage),
]

/// Prevents a covered, guarded or unchecked capture spelling out its title, file name or page.
@Test("Text that goes out says nothing private while words are kept in", arguments: coverings, origins)
private func keptInTextSaysNothingPrivate(covering: Covering, origin: Origin) {
    for flags in allFlags where flags.keepsWordsIn(covering) {
        for source in sources {
            for kind in [ShelfItem.Kind.image, .video, .file] {
                let item = item(
                    source, kind: kind, covering: covering, flags: flags,
                    title: origin.title, page: origin.page, site: origin.site)
                let outgoing = [
                    ("caption", item.caption ?? ""), ("outgoingTitle", item.outgoingTitle),
                    ("outgoingName", item.outgoingName),
                ]
                for (field, text) in outgoing {
                    let leaked = privateWords.filter { text.lowercased().contains($0) }
                    #expect(leaked.isEmpty, "\(field), \(source), \(kind), \(flags) leaked \(leaked): \(text)")
                }
            }
        }
    }
}
