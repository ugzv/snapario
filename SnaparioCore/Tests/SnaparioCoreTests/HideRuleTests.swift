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

    var levels: PrivacyLevel {
        switch self {
        case .nothing: []
        case .details: .details
        case .people: .people
        case .both: [.details, .people]
        }
    }
}

private func appRule(_ id: String, _ levels: PrivacyLevel) -> HideRule {
    HideRule(source: .app(id), name: id, levels: levels)
}

private func siteRule(_ host: String, _ levels: PrivacyLevel) -> HideRule {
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

/// Prevents a capture from a ruled app or site going out with a level not applied, or copied before
/// it is checked, and a recording from there reaching an agent: video cannot be covered.
@Test("Levels add up over every matching rule, and whatever gets one is held first", arguments: lookups)
private func levelsAddUp(lookup: Lookup) {
    let rules = appRules + siteRules
    #expect(rules.levels(app: lookup.app, site: lookup.site, isBrowser: lookup.isBrowser) == lookup.want.levels)
    #expect(lookup.want == .nothing || rules.mightCover(app: lookup.app, isBrowser: lookup.isBrowser))
    for kind in [ShelfItem.Kind.image, .video, .file] {
        var item = ShelfItem(url: original, kind: kind, source: .snapario, createdAt: created)
        item.sourceBundleID = lookup.app
        item.sourceHost = lookup.site
        #expect(rules.withholds(item, isBrowser: lookup.isBrowser) == (kind == .video && lookup.want != .nothing), "\(kind)")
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

/// Prevents a switch in settings touching another rule, doubling one, or leaving an empty one behind.
@Test("Switching a level changes only that level of that source", arguments: [true, false])
private func settingChangesOneThing(targetIsSite: Bool) {
    let id = "acme.test"
    let target: HideRule.Source = targetIsSite ? .site(id) : .app(id)
    // Same text, other kind: an app and a site must not be taken for each other.
    let twin = targetIsSite ? appRule(id, [.details, .people]) : siteRule(id, [.details, .people])
    let others = [twin] + appRules + siteRules
    let steps: [(level: PrivacyLevel, on: Bool, left: PrivacyLevel)] = [
        (.details, false, []),  // off with no rule yet
        (.details, true, .details),
        (.details, true, .details),
        (.people, true, [.details, .people]),
        (.details, false, .people),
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

/// Prevents "always hide this" making a rule for the wrong place, or one from a display name, or one
/// that misses the next capture from the same place.
@Test("An item's source is its site, else its app, else none, and a rule made from it covers it", arguments: places)
private func sourceOfAnItem(place: Place) {
    let found = HideRule.source(of: place.item)
    #expect(found.map { describe($0.source) } == place.want)
    guard let found else { return }
    #expect(!found.name.isEmpty)
    let rules = [HideRule]().setting(.details, on: true, for: found.source, named: found.name)
    #expect(rules.mightCover(app: place.bundleID, isBrowser: place.host != nil))
    #expect(rules.levels(app: place.bundleID, site: place.host, isBrowser: place.host != nil) == .details)
}

// MARK: - What leaves with an item

private let original = URL(fileURLWithPath: "/tmp/shots/original.png")
private let finished = URL(fileURLWithPath: "/tmp/finished/covered.png")
private let created = Date(timeIntervalSince1970: 1_000_000)

private struct Kept: Sendable {
    var covered = false
    var guarded: Bool?
    var awaiting: Bool?
    var ready: URL? = finished
    var unfinished: URL?
}

/// Prevents an unchecked capture, or the uncovered original of a kept-in one, being handed out.
@Test("Nothing is handed out unchecked, nor the original while words are kept in", arguments: [
    Kept(unfinished: original),
    Kept(guarded: false, awaiting: false, unfinished: original),
    Kept(covered: true),
    Kept(guarded: true),
    Kept(awaiting: true, ready: nil),
])
private func handoutNeverLeaksTheOriginal(kept: Kept) {
    let box = CGRect(x: 0.1, y: 0.1, width: 0.3, height: 0.1)
    var item = ShelfItem(url: original, kind: .image, source: .snapario, createdAt: created)
    item.hidden = [HiddenArea(box, off: true)] + (kept.covered ? [HiddenArea(box)] : [])
    item.guarded = kept.guarded
    item.awaitingCheck = kept.awaiting
    #expect(item.handout(finished: finished) == kept.ready)
    #expect(item.handout(finished: nil) == kept.unfinished)
}
