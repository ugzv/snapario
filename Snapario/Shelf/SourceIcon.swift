import SnaparioCore
import SwiftUI

/// The icon of the site or app a capture came from, or a plain symbol when that is not known.
struct SourceIcon: View {
    let item: ShelfItem
    @AppStorage(Setting.siteIcons) private var downloadIcons = true

    var body: some View {
        if item.source.isCapture, let site = item.sourceHost, let icon = Favicons.shared.images[site] {
            Image(nsImage: icon)
                .resizable()
                .interpolation(.high)
                .frame(width: 16, height: 16)
                .clipShape(.rect(cornerRadius: 3.5))
        } else {
            appIcon
                .frame(width: 16, height: 16)
                .task(id: IconRequest(host: item.sourceHost, download: downloadIcons)) {
                    if item.source.isCapture, let site = item.sourceHost { Favicons.shared.load(site) }
                }
        }
    }

    private struct IconRequest: Equatable {
        let host: String?
        let download: Bool
    }

    @ViewBuilder private var appIcon: some View {
        if let icon = item.sourceBundleID.flatMap(Self.icon) {
            Image(nsImage: icon).resizable()
        } else {
            Image(systemName: item.source.isCapture ? "camera.viewfinder" : "arrow.down.circle")
                .foregroundStyle(.secondary)
        }
    }

    /// App icons already looked up. Finding one asks the system where the app is, which is
    /// too slow to repeat every time a row is drawn.
    private static var icons: [String: NSImage] = [:]
    private static var names: [String: String] = [:]

    static func icon(of bundleID: String) -> NSImage? {
        if let known = icons[bundleID] { return known }
        guard let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return nil }
        let icon = NSWorkspace.shared.icon(forFile: app.path)
        icons[bundleID] = icon
        return icon
    }

    /// The app's name as the Finder shows it, without ".app".
    static func name(of bundleID: String) -> String? {
        if let known = names[bundleID] { return known }
        guard let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID) else { return nil }
        let name = FileManager.default.displayName(atPath: app.path).replacing(/\.app$/, with: "")
        names[bundleID] = name
        return name
    }
}
