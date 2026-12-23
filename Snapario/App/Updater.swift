import AppKit
import Sparkle

/// Keeps a downloaded copy up to date. Sparkle looks once a day at the list each release comes
/// with and installs only what is signed with our key (see `Config/Info.plist` and
/// `Tools/release.sh`). It sends nothing about the person or the Mac.
enum Updater {
    /// Nil in a copy built from source, which has no build number to compare and would be
    /// replaced by an older release.
    private static let controller: SPUStandardUpdaterController? = {
        #if DEBUG
        return nil
        #else
        guard version != "1" else { return nil }
        return SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: unseen, userDriverDelegate: nil)
        #endif
    }()
    private static let unseen = InstallUnseen()
    private static var watch: NSKeyValueObservation?
    private static var version: String? { Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String }

    static let state = UpdateState()
    static var isOn: Bool { controller != nil }

    /// `isBusy` says when the app must not be relaunched.
    static func start(isBusy: @escaping () -> Bool) {
        unseen.isBusy = isBusy
        watch = controller?.updater.observe(\.canCheckForUpdates, options: [.initial, .new]) { updater, _ in
            MainActor.assumeIsolated { state.canCheck = updater.canCheckForUpdates }
        }
    }

    static func check() { controller?.checkForUpdates(nil) }

    /// Puts the waiting version in now. Snapario quits as it does by hand, so a recording is
    /// saved first.
    static func restart() { unseen.install?() }

    /// Opens what is new in this version.
    static func openNotes() {
        dismissNews()
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        NSWorkspace.shared.open(URL(string: "https://snapario.com/release-notes?platform=mac#v\(version)")!)
    }

    static func dismissNews() {
        state.news = nil
        UserDefaults.standard.removeObject(forKey: UpdateState.newsKey)
    }

    static var isAutomatic: Bool {
        get { controller?.updater.automaticallyChecksForUpdates ?? false }
        set {
            controller?.updater.automaticallyChecksForUpdates = newValue
            controller?.updater.automaticallyDownloadsUpdates = newValue
        }
    }

    static var lastCheck: Date? { controller?.updater.lastUpdateCheckDate }
}

/// Where updating stands, for the menu, the settings and the shelf.
@Observable final class UpdateState {
    /// The version that is downloaded and goes in at the next chance. Sparkle answers no
    /// other check until it has.
    fileprivate(set) var ready: String?
    /// False while Sparkle is looking or downloading by itself.
    fileprivate(set) var canCheck = true
    /// This version, while it came in unseen and its notes were neither opened nor dismissed.
    var news: String? = {
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String
        return UserDefaults.standard.string(forKey: newsKey) == version ? version : nil
    }()

    fileprivate static let newsKey = "updateNews"
}

/// A menu bar app is rarely quit, so an update left for that could wait for weeks. It goes in
/// when the screen locks or goes dark instead, where nobody sees the app restart.
private final class InstallUnseen: NSObject, SPUUpdaterDelegate {
    var isBusy: () -> Bool = { false }
    private(set) var install: (() -> Void)?
    private var watching = false

    func updater(_ updater: SPUUpdater, willInstallUpdateOnQuit item: SUAppcastItem, immediateInstallationBlock install: @escaping () -> Void) -> Bool {
        self.install = install
        Updater.state.ready = item.displayVersionString
        // A release that changed nothing on the Mac comes without notes, and is not announced.
        if item.itemDescription?.isEmpty == false {
            UserDefaults.standard.set(item.displayVersionString, forKey: UpdateState.newsKey)
        }
        if !watching {
            watching = true
            DistributedNotificationCenter.default().addObserver(self, selector: #selector(unseen), name: .init("com.apple.screenIsLocked"), object: nil)
            NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(unseen), name: NSWorkspace.screensDidSleepNotification, object: nil)
        }
        return true
    }

    @objc private func unseen() {
        if !isBusy() { install?() }
    }

    /// An install that fell through ends here. A later update brings its own.
    func updater(_ updater: SPUUpdater, didFinishUpdateCycleFor updateCheck: SPUUpdateCheck, error: (any Error)?) {
        install = nil
        Updater.state.ready = nil
    }
}
