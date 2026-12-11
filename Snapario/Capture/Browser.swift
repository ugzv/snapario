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

    /// Asks a browser for the address of its front tab. macOS asks the user once per browser.
    static func pageURL(bundleID: String) async -> URL? {
        let property: String
        if chromiumBrowsers.contains(bundleID) {
            property = "URL of active tab of front window"
        } else if safariBrowsers.contains(bundleID) {
            property = "URL of front document"
        } else {
            return nil
        }
        let script = "tell application id \"\(bundleID)\" to get \(property)"
        // The first call waits on the system's permission prompt.
        return await Command.output("/usr/bin/osascript", ["-e", script]).flatMap { URL(string: $0) }
    }
}
