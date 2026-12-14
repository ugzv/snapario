import AppKit
import Observation

/// Site icons for captures of browser pages, fetched from the site itself and kept on disk.
@Observable
final class Favicons {
    static let shared = Favicons()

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
            var image = Self.image(host, in: Self.folder, projects: ProjectFolders.roots)
            guard !Task.isCancelled else { return }
            if image == nil, !UserDefaults.standard.on(Setting.siteIcons) {
                loading[host] = nil
                return
            }
            if image == nil, let fetched = await Self.fetch(host), !Task.isCancelled {
                image = NSImage(data: fetched)
                try? FileManager.default.createDirectory(at: Self.folder, withIntermediateDirectories: true)
                if (try? fetched.write(to: file, options: .atomic)) != nil { onDownload?(host) }
            }
            if let image, !Task.isCancelled {
                images[host] = image
                loading[host] = nil
            }
            // A failed host stays in `loading`, so it is tried once per launch, not per redraw.
        }
    }

    /// Tries the standard address first, then the icon the site's front page names.
    private static func fetch(_ host: String) async -> Data? {
        guard let root = URL(string: "https://\(host)/") else { return nil }
        if let data = await imageData(at: root.appendingPathComponent("favicon.ico")) { return data }
        guard !Task.isCancelled, let (page, _) = try? await URLSession.shared.data(from: root),
              let html = String(data: page.prefix(200_000), encoding: .utf8),
              let tag = html.firstMatch(of: /<link[^>]*rel=["'][^"']*icon[^"']*["'][^>]*>/.ignoresCase()),
              let href = tag.output.firstMatch(of: /href=["']([^"']+)["']/.ignoresCase()),
              let url = URL(string: String(href.output.1), relativeTo: root)
        else { return nil }
        return await imageData(at: url)
    }

    private static func imageData(at url: URL) async -> Data? {
        guard !Task.isCancelled, let (data, response) = try? await URLSession.shared.data(from: url),
              (response as? HTTPURLResponse)?.statusCode == 200,
              NSImage(data: data) != nil
        else { return nil }
        return data
    }
}
