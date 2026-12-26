import Foundation

/// The icons a site offers for itself.
public enum SiteIcon {
    /// Pixels an icon needs to look sharp under a shared picture. Many sites keep a smaller one at
    /// the standard address and name a better one on their page.
    public static let sharp = 64

    // An address is written with its own escapes, which must not be escaped again.
    private static let allowed = CharacterSet.urlQueryAllowed.union(CharacterSet(charactersIn: "%#"))

    /// The icons a page names, the likeliest sharp one first.
    public static func links(in html: String, of page: URL) -> [URL] {
        let found = html.matches(of: #/<link\s[^>]*>/#.ignoresCase()).compactMap { tag -> (url: URL, rank: Int, size: Int)? in
            var values: [String: String] = [:]
            for match in tag.output.matches(of: #/\s(href|rel|sizes)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>"']+))/#.ignoresCase()) {
                values[match.output.1.lowercased()] = String(match.output.2 ?? match.output.3 ?? match.output.4 ?? "")
            }
            let kinds = (values["rel"] ?? "").lowercased().split(whereSeparator: \.isWhitespace)
            let touch = kinds.contains { $0.hasPrefix("apple-touch-icon") }
            guard touch || kinds.contains("icon"), let href = values["href"]?.replacing("&amp;", with: "&").addingPercentEncoding(withAllowedCharacters: allowed), !href.isEmpty,
                  let url = URL(string: href, relativeTo: page)?.absoluteURL, ["https", "data"].contains(url.scheme) else { return nil }
            let size = (values["sizes"] ?? "").lowercased().split { !$0.isNumber }.compactMap { Int($0) }.max() ?? 0
            let drawn = url.scheme == "data" ? href.hasPrefix("data:image/svg") : url.pathExtension.lowercased() == "svg"
            // The site's own icon comes before the one it made for a phone's home screen.
            let rank = drawn || (!touch && size >= sharp) ? 0 : touch && (size == 0 || size >= sharp) ? 1 : size == 0 ? 2 : 3
            return (url, rank, size)
        }
        return found.enumerated().sorted {
            ($0.element.rank, -$0.element.size, $0.offset) < ($1.element.rank, -$1.element.size, $1.offset)
        }.map(\.element.url)
    }
}
