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

    /// The strip drawn into the picture, top line first: what it shows, its page, and then the
    /// app, the project and the time, for whoever it is pasted to, a person or an agent. Nil
    /// for anything Snapario did not capture. With its words kept in, only the app and the site
    /// remain.
    var strip: [String]? {
        guard source == .snapario else { return nil }
        var lines: [String] = []
        var about = [sourceApp].compactMap { $0 }
        if keepsWordsIn {
            if let sourceHost { lines.append(sourceHost) }
        } else {
            if let title { lines.append(title) }
            if let pageURL { lines.append(Self.bare(pageURL, within: 200)) }
        }
        guard !lines.isEmpty || !about.isEmpty else { return nil }
        if !keepsWordsIn, let project { about.append("project \(project)") }
        // So that a stand-in, such as name@example.com, is not taken for what was there.
        if !covered.isEmpty { about.append("private parts covered or replaced") }
        about.append(createdAt.formatted(date: .abbreviated, time: .shortened))
        return lines + [about.joined(separator: "  ·  ")]
    }

    private static func bare(_ page: String, within limit: Int) -> String {
        let bare = page.replacingOccurrences(of: #"^https?://(www\.)?"#, with: "", options: .regularExpression)
        return bare.count > limit ? String(bare.prefix(limit - 1)) + "…" : bare
    }

    /// Where a capture came from, in one line, for the text copied with it and the notes
    /// window. With its words kept in, only the app and the site remain.
    var caption: String? {
        guard source == .snapario else { return nil }
        var parts: [String] = []
        if let sourceApp { parts.append(sourceApp) }
        if keepsWordsIn {
            if let sourceHost { parts.append(sourceHost) }
        } else if let pageURL {
            parts.append(Self.bare(pageURL, within: 90))
        } else if let title {
            parts.append(title)
        }
        guard !parts.isEmpty else { return nil }
        if let duration { parts.append("\(Int(duration.rounded())) s recording") }
        if let pixelWidth, let pixelHeight { parts.append("\(pixelWidth) × \(pixelHeight) px") }
        parts.append(createdAt.formatted(date: .abbreviated, time: .shortened))
        return parts.joined(separator: "  ·  ")
    }

    /// Context for agents travels outside the pixels. A protected picture may
    /// identify its app and site, but never its page, project or window title.
    var agentSource: [String: String] {
        var fields: [String: String] = [:]
        fields["app"] = sourceApp
        fields["site"] = sourceHost
        if !keepsWordsIn {
            fields["project"] = project
            fields["title"] = title
            if let pageURL, var page = URLComponents(string: pageURL),
               page.scheme == "https" || page.scheme == "http" {
                page.user = nil
                page.password = nil
                page.query = nil
                page.fragment = nil
                fields["page"] = page.string
            }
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
        guard keepsWordsIn else { return url.deletingPathExtension().lastPathComponent }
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
    func matches(_ query: String, visibleText: String? = nil) -> Bool {
        let always = [outgoingTitle, sourceApp, sourceHost]
        let named = keepsWordsIn ? [] : [title, url.lastPathComponent, project, visibleText]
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
