import AppKit
import Observation

/// Site icons for captures of browser pages, fetched from the site itself and kept on disk.
@Observable
final class Favicons {
    static let shared = Favicons()

    private(set) var images: [String: NSImage] = [:]
    @ObservationIgnored private var loading: [String: Task<Void, Never>] = [:]

    private static let folder = ShelfDisk.folder.appendingPathComponent("Favicons", isDirectory: true)

    func stopDownloads() {
        for task in loading.values { task.cancel() }
        loading.removeAll()
    }

    func load(_ host: String) {
        guard images[host] == nil, loading[host] == nil else { return }
        loading[host] = Task {
            let file = Self.folder.appendingPathComponent(host)
            var data = try? Data(contentsOf: file)
            guard !Task.isCancelled else { return }
            if data == nil, !UserDefaults.standard.on(Setting.siteIcons) {
                loading[host] = nil
                return
            }
            if data == nil, let fetched = await Self.fetch(host), !Task.isCancelled {
                try? FileManager.default.createDirectory(at: Self.folder, withIntermediateDirectories: true)
                try? fetched.write(to: file, options: .atomic)
                data = fetched
            }
            if let data, let image = NSImage(data: data) { images[host] = image }
            if data != nil, !Task.isCancelled { loading[host] = nil }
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
