import AVFoundation
import AppKit
import SnaparioCore

/// Puts what Snapario itself captured or recorded on the shelf: the picture flies to its
/// place, the page it shows is filled in once the browser says, and then its project.
struct CaptureIntake {
    let store: ShelfStore
    let panel: ShelfPanel

    /// Returns the new item, or nil when it could not be saved.
    @discardableResult func keep(_ taken: Capture) -> UUID? {
        var window = taken.windowID.flatMap(WindowProbe.window(id:))
            ?? taken.source.map { WindowProbe.window(of: $0, at: taken.area) }
            ?? WindowProbe.window(under: taken.area)
        #if DEBUG
        // The check keeps your windows' names off its shelf.
        if SelfCheck.isOn { window = nil }
        #endif
        // The shelf opens beside what was captured, not on top of it. `area` counts from the
        // top of the main screen; AppKit counts from its bottom.
        panel.justCaptured = taken.area.flippedOnMainScreen
        // A capture that might fall under a hiding rule waits to be copied until that is known.
        let held = store.hideRules.mightCover(app: window?.bundleID, isBrowser: Browser.isOne(window?.bundleID))
        // Off the page before it is saved, which for a whole screen takes long enough to feel.
        let release = taken.release ?? Release(hand: CGPoint(x: taken.area.width, y: taken.area.height))
        let flight = if let longer = taken.longer {
            // Off the strip that showed it grow: at its own size it is taller than the screen.
            CaptureFlight.lift(longer.small, scale: CGFloat(longer.small.width) / longer.place.width, area: longer.place)
        } else {
            CaptureFlight.lift(taken.image, scale: taken.scale, area: taken.area, from: release)
        }
        taken.selection?.leave(fading: flight != nil)
        if flight == nil { CaptureFlash.show(over: taken.area) }
        var folder = UserDefaults.standard.string(forKey: Setting.screenshotFolder)
        #if DEBUG
        if SelfCheck.isOn { folder = nil }
        #endif
        let id = store.addCapture(taken, window: window, hold: held,
                                  screenshotFolder: folder.map { URL(fileURLWithPath: $0, isDirectory: true) })
        flight?.land(on: id, store: store, panel: panel)
        guard let id else {
            store.show(toast: "Couldn’t save the screenshot.")
            return nil
        }
        // Only now that the longer one is safe.
        if let short = taken.longer?.replaces { store.remove([short], forGood: true) }
        let correction = taken.correction, automaticCopy = taken.batch == nil
        let folders = workingFolders(of: window)
        Task {
            await readPage(of: window, into: id)
            // Now that the site is known, or cannot be.
            if held { store.release(id, copy: automaticCopy) }
            if let correction, let item = store.item(id) { SelectionLearning.learn(correction, from: item) }
            await store.placeCaptured(id, windowTitle: window?.title, folders: folders.value)
        }
        return id
    }

    /// Adds a finished recording, its first picture flying into the shelf as a capture does.
    /// The task ends once it is on the shelf's list. Quitting before that would leave the file
    /// without its app, and so without its privacy rules.
    func keep(_ recording: Recording) -> Task<UUID, Never> {
        let folders = workingFolders(of: recording.window)
        let added = Task {
            // Read before the item appears, so its cell never shows empty and then flies.
            let generator = AVAssetImageGenerator(asset: AVURLAsset(url: recording.file))
            let first = try? await generator.image(at: .zero).image
            panel.justCaptured = recording.area.flippedOnMainScreen
            let flight = first.flatMap { CaptureFlight.lift($0, scale: CGFloat($0.width) / recording.area.width, area: recording.area) }
            let id = store.addRecording(recording)
            flight?.land(on: id, store: store, panel: panel)
            return id
        }
        Task {
            let id = await added.value
            await readPage(of: recording.window, into: id)
            await store.placeCaptured(id, windowTitle: recording.window?.title, folders: folders.value)
        }
        return added
    }

    /// Asked at once, and off the main thread, where the picture is in flight.
    private func workingFolders(of window: CapturedWindow?) -> Task<[String?], Never> {
        Task.detached(priority: .userInitiated) { window.map(WorkingFolders.of) ?? [] }
    }

    /// Fills in the page a browser's window showed. Only the front window's can be asked for, and
    /// only as it is now: after a switch to another tab or window the page stays unknown, which
    /// has every site's privacy rule apply.
    private func readPage(of window: CapturedWindow?, into id: UUID) async {
        guard let window, window.isFrontWindow, let browser = window.bundleID,
              let page = await Browser.page(bundleID: browser, includeTitle: true), let site = page.url.siteName,
              let now = WindowProbe.window(id: window.id), now.isFrontWindow, Naming.isSamePage(window.title, now.title)
        else { return }
        store.update(id) {
            $0.sourceHost = site
            $0.pageURL = page.url.absoluteString
            if let title = ShelfItem.captureTitle(window: window.title, tab: page.title, app: window.appName) { $0.title = title }
        }
        Favicons.shared.load(site)
    }
}
