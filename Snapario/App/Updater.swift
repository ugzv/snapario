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
        guard Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String != "1" else { return nil }
        return SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: whenLocked, userDriverDelegate: nil)
        #endif
    }()
    private static let whenLocked = InstallWhenLocked()

    static var isOn: Bool { controller != nil }

    /// `isBusy` says when the app must not be relaunched.
    static func start(isBusy: @escaping () -> Bool) {
        whenLocked.isBusy = isBusy
        _ = controller
    }

    static func check() { controller?.checkForUpdates(nil) }

    static var isAutomatic: Bool {
        get { controller?.updater.automaticallyChecksForUpdates ?? false }
        set {
            controller?.updater.automaticallyChecksForUpdates = newValue
            controller?.updater.automaticallyDownloadsUpdates = newValue
        }
    }

    static var lastCheck: Date? { controller?.updater.lastUpdateCheckDate }
}

/// A menu bar app is rarely quit, so an update left for that could wait for weeks. It goes in
/// when the screen locks instead, where nobody sees the app restart.
private final class InstallWhenLocked: NSObject, SPUUpdaterDelegate {
    var isBusy: () -> Bool = { false }
    private var install: (() -> Void)?
    private var watch: NSObjectProtocol?

    func updater(_ updater: SPUUpdater, willInstallUpdateOnQuit item: SUAppcastItem, immediateInstallationBlock install: @escaping () -> Void) -> Bool {
        self.install = install
        watch = watch ?? DistributedNotificationCenter.default().addObserver(
            forName: .init("com.apple.screenIsLocked"), object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, !self.isBusy() else { return }
                self.install?()
            }
        }
        return true
    }

    /// An install that fell through ends here. A later update brings its own.
    func updater(_ updater: SPUUpdater, didFinishUpdateCycleFor updateCheck: SPUUpdateCheck, error: (any Error)?) { install = nil }
}
