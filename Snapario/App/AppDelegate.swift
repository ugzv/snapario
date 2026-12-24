import AppKit
import SnaparioCore

/// Sets the app up, and carries out what the menu, the shortcuts and the shelf's buttons ask
/// for.
final class AppDelegate: NSObject, NSApplicationDelegate {
    let store = ShelfStore()
    private(set) var panel: ShelfPanel?
    private(set) var capture: AreaCapture?
    /// The last recording, on its way to the shelf's list.
    private var addingRecording: Task<UUID, Never>?
    private(set) var timeout: ShelfTimeout?
    private var menuBarIcon: MenuBarIcon?
    private var clipboard: ClipboardWatcher?
    private var screenshotFolders: [FolderWatcher] = []
    private var downloads: FolderWatcher?
    private var purgeTimer: Timer?
    private var cleaningCopies: Task<Void, Never>?

    func applicationDidFinishLaunching(_ notification: Notification) {
        let layout = ShelfLayout()
        let actions = ShelfActions(
            capture: { [weak self] in self?.capture?.begin() },
            // With one already set up, its own bar is what starts and stops it.
            record: { [weak self] in
                guard let self, let capture, capture.session == nil else { return }
                self.panel?.hide()
                capture.toggleRecording()
            },
            more: { [weak self] in self?.menuFromShelf() },
            privacy: { [weak self] in self?.showSettings(.privacy) })
        let view = ShelfView(store: store, layout: layout, actions: actions) { [weak self] in self?.panel?.hide() } onPointedAt: { [weak self] in
            self?.timeout?.restart()
        } onScrolling: { [weak self] in
            self?.panel?.scrolling = $0
        }
        let panel = ShelfPanel(rootView: view, layout: layout)
        self.panel = panel
        panel.onHide = { [weak store] in store?.selected = [] }
        store.onPreview = { [weak panel, weak store] item in
            if let store { panel?.preview.show(item, store: store) }
        }
        let timeout = ShelfTimeout(panel: panel, store: store)
        self.timeout = timeout

        // Clearing items whose file was deleted here keeps blank thumbnails off the shelf.
        store.onNewItem = { [store] source in
            store.purge()
            if Setting.shelfOpening.shows(source) {
                panel.show()
            } else {
                panel.justCaptured = nil
                guard panel.isShown else { return }
            }
            // More may follow, so the wait starts over.
            timeout.hide(after: panel.openedByHand ? ShelfTimeout.askedFor : ShelfTimeout.unused)
        }
        // A drop or a copy is what the shelf was up for, whatever else still waits on it.
        store.onUsed = { timeout.hide(after: ShelfTimeout.afterUse) }
        store.onCaptureAgain = { [weak self] in self?.captureAgain($0) }
        // An agent that read items through the agent server has used them.
        DistributedNotificationCenter.default().addObserver(forName: AgentServer.fetched, object: nil, queue: .main) { [store] note in
            let ids = (note.object as? String ?? "").split(separator: ",").compactMap { UUID(uuidString: String($0)) }
            MainActor.assumeIsolated { store.markUsed(ids, byHand: false) }
        }

        let intake = CaptureIntake(store: store, panel: panel)
        let capture = AreaCapture { intake.keep($0) }
        capture.onRecordingChange = { [weak self] in self?.menuBarIcon?.recordingChanged() }
        capture.onRecorded = { [weak self] in self?.addingRecording = intake.keep($0) }
        store.onUnsaved = {
            panel.show()
            timeout.hide(after: ShelfTimeout.unused)
        }
        capture.onRecordingFailed = { [store] in
            NSSound.beep()
            panel.show()
            store.reportLostRecording()
            timeout.hide(after: ShelfTimeout.unused)
        }
        capture.onNoAccess = { [weak self] in self?.showSetup() }
        self.capture = capture
        if !isChecking {
            ScreenBoxes.warmUp()
            HotKeys.shared.start([
                .record: { capture.toggleRecording() },
                .recordScreen: { capture.toggleRecording(wholeScreen: true) },
                .toggleShelf: { [weak self] in self?.toggleShelf() },
                .capture: { capture.begin() },
                .captureScreen: { capture.captureScreen() },
                .captureAgain: { capture.repeatLast() },
                .captureToMark: { capture.begin(marking: true) },
                .captureLong: { capture.beginLong() },
                .addNotes: { [weak self] in self?.annotateLatest() },
                .copyLatest: { [weak self] in self?.copyLatestSet() },
            ])
        }

        cleanCopies()
        purgeTimer = Timer.scheduledTimer(withTimeInterval: 600, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.store.purge()
                self?.cleanCopies()
            }
        }
        if hasUnusedSets || store.startupNotice != nil { showShelf() }
        if let notice = store.startupNotice { store.show(toast: notice) }
        if !isUnseen {
            menuBarIcon = MenuBarIcon(
                store: store, capture: capture,
                menu: { [weak self] in self?.menu() ?? NSMenu() },
                onClick: { [weak self] in self?.toggleShelf() })
        }
        // A new Mac is set up first, so the folders macOS asks about come after the reason.
        if isChecking || checkSetUp() { updateSources() } else { showSetup() }

        // Not in the middle of a capture or an edit.
        Updater.start { [weak self] in self?.capture?.isBusy == true || Windows.shared.hasOpen }
        UsageCount.shared.start()

        #if DEBUG
        if SelfCheck.isOn {
            let check = SelfCheck(store: store, panel: panel, capture: capture) { [weak self] in self?.menuBarIcon?.title ?? "" }
            Task { await check.run() }
        }
        #endif
    }

    private func cleanCopies() {
        let defaults = UserDefaults.standard
        let days = defaults.integer(forKey: Setting.copyDays)
        guard !isChecking, cleaningCopies == nil, ScreenshotCopies.periods.contains(days),
              let path = defaults.string(forKey: Setting.screenshotFolder) else { return }
        let copies = ShelfDisk.copies
        cleaningCopies = Task {
            await Task.detached(priority: .utility) {
                copies.purge(in: URL(fileURLWithPath: path, isDirectory: true), after: days, now: Date()) { file in
                    guard UserDefaults.standard.integer(forKey: Setting.copyDays) == days else { return false }
                    return (try? FileManager.default.trashItem(at: file, resultingItemURL: nil)) != nil
                }
            }.value
            cleaningCopies = nil
        }
    }

    /// Start each watch at the current clipboard or folder contents. A change to one
    /// source leaves pending arrivals from the other sources alone.
    func updateSources() {
        guard !isChecking else { return }
        let defaults = UserDefaults.standard
        if !defaults.on(Setting.clipboard) { clipboard = nil }
        else if clipboard == nil { clipboard = ClipboardWatcher(store: store) }

        if !defaults.on(Setting.screenshots) { screenshotFolders = [] }
        else if screenshotFolders.isEmpty { screenshotFolders = FolderWatcher.screenshots(into: store) }

        if !defaults.on(Setting.downloads) { downloads = nil }
        else if downloads == nil {
            let folder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads")
            downloads = FolderWatcher(folder: folder) { [store] in store.addFile($0, source: .downloads) }
        }
    }

    /// True while the click-through check runs the app, which then keeps to itself: nothing
    /// of yours comes onto its shelf, and no shortcut is taken.
    private var isChecking: Bool {
        #if DEBUG
        SelfCheck.isOn
        #else
        false
        #endif
    }

    /// True in a check nobody sees. Its icon would sit beside yours, and a click meant for yours
    /// would open its menu, which takes the keyboard.
    private var isUnseen: Bool {
        #if DEBUG
        SelfCheck.isUnseen
        #else
        false
        #endif
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        store.stopWatchingPaste()
        let session = capture?.session.flatMap { $0.phase == .ready ? nil : $0 }
        guard session != nil || addingRecording != nil || !store.saveUnsaved() else { return .terminateNow }
        // The file is only whole once the recording has been stopped and saved.
        Task {
            if let session {
                await session.finish(keeping: true)
                while capture?.session != nil { try? await Task.sleep(for: .milliseconds(100)) }
            }
            _ = await addingRecording?.value
            NSApp.reply(toApplicationShouldTerminate: store.saveUnsaved() || quitsUnsaved())
        }
        return .terminateLater
    }

    /// Asks before what could not be saved is lost.
    private func quitsUnsaved() -> Bool {
        let alert = NSAlert()
        alert.messageText = "Your latest changes aren’t saved"
        alert.informativeText = "Snapario can’t write to your disk. If you quit now, new captures, notes and hidden areas may be lost. Free up some space, then quit again."
        alert.addButton(withTitle: "Keep Open")
        alert.addButton(withTitle: "Quit Anyway").hasDestructiveAction = true
        NSApp.activate()
        return alert.runModal() == .alertSecondButtonReturn
    }

    // MARK: Commands

    /// Shows or hides the shelf because the user asked. Any hide that was waiting gives way
    /// to the long wait of a shelf opened by hand.
    func toggleShelf() {
        store.purge()
        panel?.toggle()
        timeout?.hide(after: ShelfTimeout.askedFor)
    }

    /// The icon's menu, opened from the shelf, which stays while it is open.
    private func menuFromShelf() {
        timeout?.hold()
        menu().popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
        timeout?.hide(after: ShelfTimeout.askedFor)
    }

    /// Captures the place an earlier capture showed once more.
    func captureAgain(_ item: ShelfItem) {
        guard let area = item.capturedArea else { return }
        capture?.repeatCapture(of: area.rect, window: item.capturedWindow, frame: item.frame)
    }

    /// Opens the notes editor for the newest picture on the shelf.
    func annotateLatest() {
        guard let latest = store.items.last(where: { $0.kind == .image }) else {
            NSSound.beep()
            return
        }
        MarkerEditor.open(latest, store: store)
    }

    /// Puts the newest unused set on the clipboard, so one paste drops all of it. The shelf
    /// comes up to show what was copied, then leaves on its own.
    func copyLatestSet() {
        guard let latest = store.sets.last(where: { !$0.isUsed }) else {
            NSSound.beep()
            return
        }
        // The copy below shortens the shelf's wait. The wait is here for a copy that is held back.
        showShelf()
        store.copy(latest.items)
    }

    /// True when the shelf holds a fresh set that has not been used yet.
    private var hasUnusedSets: Bool {
        let now = Date()
        let opening = Setting.shelfOpening
        return store.sets.contains { set in
            !set.isUsed && Grouper.isCurrent(set, now: now) && set.items.contains { opening.shows($0.source) }
        }
    }
}
