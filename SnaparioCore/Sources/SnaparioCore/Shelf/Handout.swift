import Foundation

/// What another app is told about an item, and given for it.
///
/// Hiding covers parts of the picture, but a capture is named after its window and says which
/// page it showed. Once anything is covered, none of that goes out with it, since it can
/// repeat what was just covered. The same holds for a capture from a source set to be
/// hidden, whether or not anything was found in it.
public extension ShelfItem {
    /// True when the item's own words, its title and page address, must not go out.
    var keepsWordsIn: Bool { !covered.isEmpty || guarded == true || awaitingCheck == true }

    /// Browser window titles can end in an ellipsis even at capture time.
    /// A delayed reply from a different tab must not replace the original title.
    static func captureTitle(window: String?, tab: String?) -> String? {
        func line(_ value: String?) -> String? {
            guard let value else { return nil }
            let title = value.split(whereSeparator: \.isWhitespace).joined(separator: " ")
            guard !title.isEmpty else { return nil }
            return webPage(title)?.absoluteString ?? String(title.prefix(240))
        }
        let window = line(window)
        guard let tab = line(tab) else { return window }
        guard let window else { return tab }
        var prefix = window
        if prefix.hasSuffix("…") { prefix.removeLast() }
        else if prefix.hasSuffix("...") { prefix.removeLast(3) }
        return !prefix.isEmpty && tab.hasPrefix(prefix) ? tab : window
    }

    /// The title a capture of this app's window gets, without what only says the app's state.
    static func captureTitle(window: String?, tab: String?, app: String?) -> String? {
        Naming.cleaned(captureTitle(window: window, tab: tab), app: app)
    }

    /// Only a web origin and path may travel with a capture. Apply the same
    /// rule to the footer, copied text and structured agent context.
    private static func webPage(_ address: String) -> URL? {
        guard var page = URLComponents(string: address),
              let scheme = page.scheme?.lowercased(), scheme == "https" || scheme == "http",
              page.host?.isEmpty == false else { return nil }
        page.user = nil
        page.password = nil
        page.query = nil
        page.fragment = nil
        return page.url
    }

    private var sharedPage: URL? { keepsWordsIn ? nil : pageURL.flatMap(Self.webPage) }

    private var location: String? {
        guard let page = sharedPage, let host = page.siteName else { return sourceHost }
        let path = page.path(percentEncoded: true)
        return host + (page.port.map { ":\($0)" } ?? "") + (path == "/" ? "" : path)
    }

    /// Some browser titles consist of the address itself. Honor the same
    /// privacy boundary even when that address arrives through the title.
    private var sharedTitle: String? {
        guard !keepsWordsIn, let title else { return nil }
        return Self.captureTitle(window: title, tab: nil)
    }

    private var heading: String? {
        guard var name = sharedTitle else { return nil }
        if let site = sourceHost {
            for separator in [" | ", " - ", " – ", " — "] {
                let suffix = separator + site
                if name.lowercased().hasSuffix(suffix.lowercased()) {
                    name.removeLast(suffix.count)
                    break
                }
            }
        }
        if name.isEmpty { return nil }
        if let sharedPage, Self.webPage(name) == sharedPage { return nil }
        return name
    }

    /// Two visual rows. Keep full, distinct context in copied details.
    var strip: [String]? {
        guard source == .snapario else { return nil }
        let page = location
        guard let first = heading ?? page ?? sourceApp else { return nil }
        var seen = Set([first.lowercased()])
        var about: [String] = []
        func add(_ part: String?) {
            if let part, !part.isEmpty, seen.insert(part.lowercased()).inserted { about.append(part) }
        }
        if !covered.isEmpty { add("Private details hidden") }
        add(page)
        add(sourceApp)
        if !keepsWordsIn, let project, project.lowercased() != sourceHost?.lowercased() { add(project) }
        add(createdAt.formatted(date: .omitted, time: .shortened))
        return [first, about.joined(separator: "  ·  ")]
    }

    /// Context for Copy Details and the notes window.
    var caption: String? {
        guard source == .snapario else { return nil }
        var parts: [String] = []
        for part in [heading, location, sourceApp].compactMap({ $0 }) where !parts.contains(part) { parts.append(part) }
        guard !parts.isEmpty else { return nil }
        if let duration { parts.append("\(Int(duration.rounded())) s recording") }
        if let pixelWidth, let pixelHeight { parts.append("\(pixelWidth) × \(pixelHeight) px") }
        parts.append(createdAt.formatted(date: .abbreviated, time: .shortened))
        return parts.joined(separator: "  ·  ")
    }

    /// A protected picture may identify its app and site, but never its page,
    /// project or window title.
    var agentSource: [String: String] {
        var fields: [String: String] = [:]
        fields["app"] = sourceApp
        fields["site"] = sourceHost
        if !keepsWordsIn {
            fields["project"] = project
            fields["title"] = sharedTitle
            fields["page"] = sharedPage?.absoluteString
        }
        return fields
    }

    /// The line that introduces the item in copied text.
    var outgoingTitle: String {
        if let caption { return caption }
        guard !keepsWordsIn else { return outgoingName }
        let name = title ?? url.lastPathComponent
        // A download or another tool's screenshot has no caption: say at least where from.
        guard let origin = sourceHost ?? sourceApp else { return name }
        return "\(name)  ·  from \(origin)"
    }

    /// The file name, without its extension, that a finished picture goes out under.
    var outgoingName: String {
        guard keepsWordsIn else { return fileStem }
        return Self.timeName(source.isCapture ? "Screenshot" : "Picture", at: createdAt)
    }

    /// A name that says only what kind of thing it is and when it arrived.
    static func timeName(_ kind: String, at date: Date) -> String {
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyy-MM-dd 'at' HH.mm.ss"
        return "\(kind) \(formatter.string(from: date))"
    }

    /// True when every word of `query` is in what could go out anyway. An agent searches
    /// with this, so it must not answer by words that are kept in.
    func matches(_ query: String) -> Bool {
        let always = [outgoingTitle, sourceApp, sourceHost]
        let named = keepsWordsIn ? [] : [title, url.lastPathComponent, project]
        let text = (always + named).compactMap { $0 }.joined(separator: " ")
        return query.split(whereSeparator: \.isWhitespace).allSatisfy { text.localizedStandardContains($0) }
    }

    /// The file to give another app: the finished picture, or else the original, but never
    /// the original of a picture whose words are kept in, and nothing at all while it is
    /// still being checked. Nil means give nothing.
    func handout(finished: URL?) -> URL? {
        if awaitingCheck == true { return nil }
        return finished ?? (keepsWordsIn ? nil : url)
    }
}

public extension [ShelfSet] {
    /// Each set cut down to the items `include` takes, leaving out sets with none.
    func keeping(_ include: (ShelfItem) -> Bool) -> [ShelfSet] {
        compactMap { set in
            var set = set
            set.items = set.items.filter(include)
            return set.items.isEmpty ? nil : set
        }
    }

    func matching(_ query: String) -> [ShelfSet] {
        keeping { $0.matches(query) }
    }
}
