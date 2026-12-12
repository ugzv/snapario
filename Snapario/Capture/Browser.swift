import Foundation

/// The browsers Snapario can ask for the address of the page they show.
enum Browser {
    private static let chromiumBrowsers: Set<String> = [
        "company.thebrowser.dia", "company.thebrowser.Browser", "com.google.Chrome",
        "com.brave.Browser", "com.microsoft.edgemac", "com.vivaldi.Vivaldi",
    ]
    private static let safariBrowsers: Set<String> = ["com.apple.Safari", "com.apple.SafariTechnologyPreview"]

    /// True for an app whose pages `pageURL` can ask about.
    static func isOne(_ bundleID: String?) -> Bool {
        guard let bundleID else { return false }
        return chromiumBrowsers.contains(bundleID) || safariBrowsers.contains(bundleID)
    }

    /// Learning uses only the site. Capture asks for both values from the same
    /// tab in one request, with the address still usable if the title fails.
    static func page(bundleID: String, includeTitle: Bool) async -> (url: URL, title: String?)? {
        let reference: String, field: String
        if chromiumBrowsers.contains(bundleID) {
            (reference, field) = ("active tab of front window", "title")
        } else if safariBrowsers.contains(bundleID) {
            (reference, field) = ("front document", "name")
        } else {
            return nil
        }
        let script = includeTitle ? """
            tell application id "\(bundleID)"
                set selectedPage to \(reference)
                set theLink to URL of selectedPage
                try
                    return theLink & linefeed & (\(field) of selectedPage)
                on error
                    return theLink
                end try
            end tell
            """ : "tell application id \"\(bundleID)\" to get URL of \(reference)"
        guard let result = await Command.output("/usr/bin/osascript", ["-e", script]) else { return nil }
        let lines = result.split(maxSplits: 1, omittingEmptySubsequences: false, whereSeparator: \.isNewline)
        guard let first = lines.first, let url = URL(string: String(first)), url.siteName != nil else { return nil }
        return (url, lines.count == 2 ? String(lines[1]) : nil)
    }
}
