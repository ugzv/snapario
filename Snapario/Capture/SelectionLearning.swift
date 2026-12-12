import AppKit
import CryptoKit
import SnaparioCore

enum SelectionLearning {
    private static let key = "selectionCorrections"
    private static var history = UserDefaults.standard.data(forKey: key)
        .flatMap { try? JSONDecoder().decode(PickHistory.self, from: $0) } ?? PickHistory()

    static var hasCorrections: Bool { !history.isEmpty }
    static var active: Bool { UserDefaults.standard.on(Setting.learnPicks) }
    static func reset() {
        history = PickHistory()
        UserDefaults.standard.removeObject(forKey: key)
    }

    private static func digest(_ value: String) -> String {
        Data(SHA256.hash(data: Data(value.utf8))).base64EncodedString()
    }

    static func learn(_ choice: PickHistory.Choice, from item: ShelfItem) {
        guard active, !item.keepsWordsIn, let app = item.sourceBundleID else { return }
        let site = item.sourceHost?.lowercased()
        if Browser.isOne(app), site == nil { return }
        history.learn(choice, source: digest(app) + ":" + digest(site ?? ""))
        UserDefaults.standard.set(try? JSONEncoder().encode(history), forKey: key)
    }

    static func preferred(_ levels: [ScreenBox], source: String?) -> Int? {
        guard active, let source else { return nil }
        return history.preferred(levels, source: source)
    }

    /// Query only a browser that already supplied a site for accepted corrections.
    /// No background tab scanning and no app-wide fallback for a missing host.
    static func scope(for pid: pid_t) async -> String? {
        guard active, !history.isEmpty, let app = NSRunningApplication(processIdentifier: pid)?.bundleIdentifier else { return nil }
        let prefix = digest(app) + ":"
        guard history.hasSource(startingWith: prefix) else { return nil }
        if !Browser.isOne(app) { return prefix + digest("") }
        guard let site = await Browser.page(bundleID: app, includeTitle: false)?.url.siteName else { return nil }
        return prefix + digest(site.lowercased())
    }
}
