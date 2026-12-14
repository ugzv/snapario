import Foundation

public extension URL {
    /// The host of an address without a leading "www.", which is what a site is called here.
    var siteName: String? {
        guard let host = host(), !host.isEmpty else { return nil }
        return host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
    }
}
