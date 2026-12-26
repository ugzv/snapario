import AppKit
import Observation
import SnaparioCore

/// Site icons for captures of browser pages, fetched from the site itself and kept on disk.
@Observable
final class Favicons {
    static let shared = Favicons()

    /// Each site's icon as an app tile.
    private(set) var images: [String: NSImage] = [:]
    @ObservationIgnored private var loading: [String: Task<Void, Never>] = [:]

    static let folder = ShelfDisk.folder.appendingPathComponent("Favicons", isDirectory: true)
    @ObservationIgnored var onDownload: ((String) -> Void)?

    nonisolated private static func file(_ host: String, in folder: URL) -> URL? {
        guard !host.isEmpty, host != ".", host != "..", !host.contains("/") else { return nil }
        return folder.appendingPathComponent(host, isDirectory: false)
    }

    /// Private sites can redirect icon requests to a login page. Check only
    /// public assets in the project whose folder matches the full hostname.
    nonisolated static func image(_ host: String, in folder: URL, projects: [URL]) -> NSImage? {
        guard let cache = file(host, in: folder) else { return nil }
        if let icon = NSImage(contentsOf: cache), icon.isValid { return icon }
        guard host.contains("."), !host.hasPrefix("."), let projects = projects.first(where: { folder in
            file(host, in: folder).map { FileManager.default.fileExists(atPath: $0.path) } == true
        }) else { return nil }
        let root = projects.resolvingSymlinksInPath().appendingPathComponent(host, isDirectory: true)
        for asset in ["public/app-icon-192.png", "public/favicon.png", "public/favicon.ico", "src/app/favicon.ico"] {
            for path in [asset, "frontend/" + asset] {
                let url = root.appendingPathComponent(path)
                guard FileManager.default.fileExists(atPath: url.path),
                      url.resolvingSymlinksInPath().path == url.path,
                      let icon = NSImage(contentsOf: url), icon.isValid else { continue }
                return icon
            }
        }
        return nil
    }

    func stopDownloads() {
        for task in loading.values { task.cancel() }
        loading.removeAll()
    }

    func load(_ host: String) {
        guard images[host] == nil, loading[host] == nil, let file = Self.file(host, in: Self.folder) else { return }
        loading[host] = Task {
            let kept = Self.image(host, in: Self.folder, projects: ProjectFolders.roots)
            guard !Task.isCancelled else { return }
            if let kept { images[host] = kept.siteTileImage() }
            guard UserDefaults.standard.on(Setting.siteIcons), kept.map({ Self.mayImprove($0, file) }) ?? true else {
                loading[host] = nil
                return
            }
            if let fetched = await Self.fetch(host), !Task.isCancelled,
               let image = NSImage(data: fetched), Self.side(image) > kept.map(Self.side) ?? 0 {
                images[host] = image.siteTileImage()
                try? FileManager.default.createDirectory(at: Self.folder, withIntermediateDirectories: true)
                if (try? fetched.write(to: file, options: .atomic)) != nil { onDownload?(host) }
            } else if kept != nil, !Task.isCancelled {
                try? FileManager.default.setAttributes([.modificationDate: Date.now], ofItemAtPath: file.path)
            }
            // A failed host stays in `loading`, so it is tried once per launch, not per redraw.
            if images[host] != nil { loading[host] = nil }
        }
    }

    /// The most pixels an icon has across. A drawn one is sharp at any size.
    private static func side(_ icon: NSImage) -> Int {
        icon.representations.map { $0 is NSBitmapImageRep ? $0.pixelsWide : .max }.max() ?? 0
    }

    /// When Snapario began to look for sharp icons. What it kept before that may have a better one.
    private static let sharpSince: Date = {
        let kept = UserDefaults.standard.object(forKey: Setting.sharpIconsSince) as? Date ?? .now
        UserDefaults.standard.set(kept, forKey: Setting.sharpIconsSince)
        return kept
    }()

    /// A small icon is looked up again once, and then after a week, in case the site has a sharper one.
    private static func mayImprove(_ icon: NSImage, _ file: URL) -> Bool {
        guard side(icon) < SiteIcon.sharp,
              let saved = try? file.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate else { return false }
        return saved < max(sharpSince, .now.addingTimeInterval(-7 * 24 * 3600))
    }

    /// The system's own name for the app makes some sites send their phone page, which names only small icons.
    private static let web: URLSession = {
        let plain = URLSessionConfiguration.default
        plain.httpAdditionalHeaders = ["User-Agent": "Snapario (+https://snapario.com/)"]
        return URLSession(configuration: plain)
    }()

    /// Takes the icon at the standard address when it is sharp. If not, looks for a sharper one that
    /// the site's front page names, and keeps the best.
    private static func fetch(_ host: String) async -> Data? {
        guard let root = URL(string: "https://\(host)/") else { return nil }
        var best: (data: Data, side: Int)?
        func isSharp(_ url: URL) async -> Bool {
            guard let data = await imageData(at: url), let icon = NSImage(data: data) else { return false }
            if side(icon) > best?.side ?? 0 { best = (data, side(icon)) }
            return side(icon) >= SiteIcon.sharp
        }
        let standard = root.appendingPathComponent("favicon.ico")
        if await isSharp(standard) { return best?.data }
        var links: [URL] = []
        if !Task.isCancelled, let (page, response) = try? await web.data(from: root) {
            links = SiteIcon.links(in: String(decoding: page.prefix(2_000_000), as: UTF8.self), of: response.url ?? root)
        }
        // Phones look for this one even when the page does not name it.
        for url in links.filter({ $0 != standard }).prefix(4) + [root.appendingPathComponent("apple-touch-icon.png")] {
            if await isSharp(url) { break }
        }
        return best?.data
    }

    private static func imageData(at url: URL) async -> Data? {
        guard !Task.isCancelled, let (data, response) = try? await web.data(from: url),
              url.scheme == "data" || (response as? HTTPURLResponse)?.statusCode == 200,
              NSImage(data: data) != nil
        else { return nil }
        return data
    }
}
