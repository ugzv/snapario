import AppKit
import SnaparioCore

/// Tells snapario.com once a day that a copy is in use, so that we know how many there are and
/// which versions. It sends the version, the macOS version, the chip and what `DailyCount` says,
/// and no ID. `functions/count.js` adds it to a total.
///
/// Nothing is sent before the person was told, by the setup window or by a line on the shelf.
@Observable final class UsageCount {
    static let shared = UsageCount()

    static let isOnKey = "countCopies"
    private static let toldKey = "countTold", firstKey = "countFirstDay", lastKey = "countLastDay"
    private static let address = URL(string: "https://snapario.com/count")!

    /// Keeps no cookie that could tell copies apart.
    private static let session = URLSession(configuration: .ephemeral)

    /// True while the shelf has to say that copies are counted.
    private(set) var asks = false
    private var timer: Timer?
    /// Leaves time to turn counting off first.
    private var wait: TimeInterval = 60
    private let defaults = UserDefaults.standard

    /// Only a downloaded copy counts, and not on a build server.
    func start(sendingTo address: URL = address, after wait: TimeInterval = 60) {
        guard Updater.isOn, ProcessInfo.processInfo.environment["CI"] == nil else { return }
        self.wait = wait
        asks = defaults.on(Self.isOnKey) && defaults.string(forKey: Self.toldKey) != "answered" && defaults.string(forKey: Setting.setup) == "done"
        // Asked every hour whether today was counted, since a Mac sleeps through longer waits.
        timer = Timer.scheduledTimer(withTimeInterval: 3600, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.count(at: address) }
        }
        timer?.fireDate = Date(timeIntervalSinceNow: wait)
    }

    /// The shelf is up, with the line on it.
    func shown() {
        if asks { defaults.set("shown", forKey: Self.toldKey) }
    }

    func answered() {
        asks = false
        defaults.set("answered", forKey: Self.toldKey)
    }

    /// The setup window has closed, and it said so. Someone who tries Snapario for a few minutes
    /// is counted too, instead of at the next full hour.
    func setUp() {
        answered()
        timer?.fireDate = Date(timeIntervalSinceNow: wait)
    }

    private func count(at address: URL) {
        let today = DailyCount.day(of: Date())
        let first = defaults.object(forKey: Self.firstKey) as? Int
        guard defaults.on(Self.isOnKey), defaults.string(forKey: Self.toldKey) != nil,
              let due = DailyCount.due(first: first, last: defaults.object(forKey: Self.lastKey) as? Int, today: today) else { return }
        let system = ProcessInfo.processInfo.operatingSystemVersion
        #if arch(arm64)
        let chip = "arm64"
        #else
        let chip = "x64"
        #endif
        let said: [String: Any] = [
            "platform": "mac", "version": Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "",
            "system": "\(system.majorVersion).\(system.minorVersion)", "chip": chip,
            "age": due.age.rawValue, "week": due.week, "month": due.month,
        ]
        var request = URLRequest(url: address)
        request.httpMethod = "POST"
        request.httpBody = try? JSONSerialization.data(withJSONObject: said)
        Task {
            // One that did not arrive is sent again within the hour.
            guard let (_, answer) = try? await Self.session.data(for: request), (answer as? HTTPURLResponse)?.statusCode == 204 else { return }
            defaults.set(first ?? today, forKey: Self.firstKey)
            defaults.set(today, forKey: Self.lastKey)
        }
    }
}
