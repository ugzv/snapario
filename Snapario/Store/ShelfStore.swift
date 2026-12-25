import AppKit
import Observation
import SnaparioCore

/// Holds the shelf's items and saves them between launches. This file keeps the list itself;
/// what else the shelf does is in the extensions beside it: taking things in, handing them
/// out, hiding private details and naming pictures.
@Observable
final class ShelfStore {
    private(set) var items: [ShelfItem] = []
    /// Items being dragged right now, so the shelf can dim them.
    var dragging: Set<UUID> = []
    var relatedPicks: [UUID] = []
    @ObservationIgnored var groupingTask: Task<Void, Never>?
    /// A temporary selection can span sets. It never changes what an agent reads.
    var selected: [UUID] = []
    var selection: [ShelfItem] { selected.compactMap(item) }

    func toggleSelection(_ id: UUID) {
        if let index = selected.firstIndex(of: id) { selected.remove(at: index) }
        else { selected.append(id) }
        prepareExports(for: selection)
    }

    func pin(_ group: ShelfSet) {
        let ids = Set(group.items.map(\.id))
        for index in items.indices where ids.contains(items[index].id) {
            items[index].pinned = group.isPinned ? nil : true
        }
        save()
    }

    func group(_ picked: [ShelfItem], together: Bool) {
        let ids = Set(picked.map(\.id))
        guard !ids.isEmpty, picked.allSatisfy({ $0.source.isCapture }) else { return }
        let setID = together ? UUID() : nil
        for index in items.indices where ids.contains(items[index].id) {
            items[index].setID = setID
            if together, picked.contains(where: { $0.pinned == true }) { items[index].pinned = true }
        }
        selected = []
        save()
    }
    /// Captures still on their way to the shelf, whose cells wait empty for them to land.
    var arriving: Set<UUID> = []
    /// The project a fresh capture just joined, lit on the shelf for a moment.
    var joined: String?
    /// The sites and apps whose captures are hidden as soon as they are taken.
    private(set) var hideRules: [HideRule] = []
    /// The sites whose captures the person has given to a project.
    private(set) var sites: [String: String] = [:]
    /// A short message for the shelf to show, such as what was just put on the clipboard.
    private(set) var toast: String?
    /// Takes back what the message tells of, while it shows.
    private(set) var undo: (() -> Void)?
    @ObservationIgnored private var showing: Task<Void, Never>?
    /// The picture whose background was just changed on the shelf, as it will be sent. The shelf
    /// shows it so while it is pointed at.
    var restyled: (id: UUID, face: CGImage)?
    @ObservationIgnored var restyling: UUID?
    /// The picture that is on the clipboard and was not pasted yet.
    var copied: UUID?
    /// Something to tell the user once the shelf is up.
    @ObservationIgnored private(set) var startupNotice: String?

    /// Called after a new item lands on the shelf.
    @ObservationIgnored var onNewItem: ((ShelfItem.Source) -> Void)?
    /// Called to show an item large.
    @ObservationIgnored var onPreview: ((ShelfItem) -> Void)?
    /// Called after items were dragged out or copied.
    @ObservationIgnored var onUsed: (() -> Void)?
    /// Called to capture once more the place a capture on the shelf shows.
    @ObservationIgnored var onCaptureAgain: ((ShelfItem) -> Void)?

    /// Called when changes could not be saved, so the shelf can come up and say so.
    @ObservationIgnored var onUnsaved: (() -> Void)?
    /// The lists that are newer here than on disk, and the task that keeps trying to save them.
    @ObservationIgnored private var unsaved: Set<SavedList> = []
    @ObservationIgnored private var savingAgain: Task<Void, Never>?

    // Kept here for the extensions, which cannot hold state of their own.
    @ObservationIgnored let exports = ShelfExports()
    @ObservationIgnored let clipboard = OwnClipboard()
    /// Items to put on the clipboard as soon as their dressed-up picture is ready, each with
    /// what to say then.
    @ObservationIgnored var awaitingClipboard: [UUID: String] = [:]
    /// One copy per capture, once its privacy check and first export finish.
    @ObservationIgnored var awaitingFolder: [UUID: URL] = [:]
    @ObservationIgnored var recentCopies: Set<String> = []
    /// Files in your own folders are being looked for now.
    @ObservationIgnored private var isLooking = false
    /// Fresh captures whose page is still being read, so their project cannot be told yet.
    @ObservationIgnored var unread: Set<UUID> = []
    /// Places items in projects, while there are any to place.
    @ObservationIgnored var placing: Task<Void, Never>?
    /// Items the on-device model is naming now or has been asked to.
    @ObservationIgnored var naming: Set<UUID> = []
    /// The newest naming asked for. Each waits for the one before, since the model answers
    /// one picture at a time.
    @ObservationIgnored var lastNaming: Task<Void, Never>?
    /// Items the model had no name for. They are asked again only after a restart.
    @ObservationIgnored var namingFailed: Set<UUID> = []

    /// Raise this when the search for private details learns to find more.
    private static let searchRules = 9
    private static let searchRulesKey = "privateSearchRules"

    var sets: [ShelfSet] { Grouper.sets(from: items) }

    init() {
        #if DEBUG
        if SelfCheck.isOn { SelfCheck.seed() }
        #endif
        try? FileManager.default.createDirectory(at: ShelfDisk.captures, withIntermediateDirectories: true)
        // An early drag or paste uses the browser icon while the site icon loads.
        Favicons.shared.onDownload = { [weak self] site in
            guard let self else { return }
            for item in self.items where item.sourceHost == site && self.exports.hasExport(item.id) {
                self.refreshExport(item.id)
            }
        }
        let saved = ShelfDisk.load()
        items = saved.items
        if saved.notice == nil { StyleLibrary.shared.cleanUp(items: items) }
        hideRules = saved.rules
        startupNotice = saved.notice
        sites = ShelfDisk.sites()
        purge()
        // Without its list a recording would come back without its app, and so without its rules.
        if !saved.isBlind {
            searchOutdated()
            recoverRecordings()
        }
        // A check that was cut off by quitting is made again.
        for item in items where item.awaitingCheck == true { release(item.id, copy: false) }
        // Exports are remade from the items, so stale ones never pile up.
        ShelfDisk.clearExports()
        prepareCurrentExports()
        placeItems()
    }

    /// Pictures searched under older rules are searched again when their details are next asked
    /// for, so they gain what the newer rules find. Those with finds on file are searched right
    /// away, since what older rules found may be the wrong size, or the wrong person's photo.
    /// The old finds, and their covers, stay until that search has succeeded.
    func searchOutdated() {
        if UserDefaults.standard.integer(forKey: Self.searchRulesKey) < Self.searchRules {
            for index in items.indices { items[index].searched.remove(.details) }
            UserDefaults.standard.set(Self.searchRules, forKey: Self.searchRulesKey)
            save()
        }
        // Also those whose search failed or was cut off by quitting.
        for item in items where !(item.hidden ?? []).at(.details, onlyFound: true).isEmpty { searchForPrivate(item.id) }
    }

    func item(_ id: UUID) -> ShelfItem? {
        items.first { $0.id == id }
    }

    // MARK: Changing

    func add(_ item: ShelfItem) {
        guard !items.contains(where: { $0.url == item.url }) else { return }
        if items.contains(where: { Grouper.mayBeSameCapture($0, item) }) {
            Task { await addUnlessTwin(item) }
        } else {
            insert(item)
        }
    }

    /// Adds an item that may be a capture already here, once their pixels have been compared.
    private func addUnlessTwin(_ item: ShelfItem) async {
        var compared: Set<UUID> = []
        // Another one may arrive during a comparison, so the shelf is asked again each time.
        while let twin = items.first(where: { !compared.contains($0.id) && Grouper.mayBeSameCapture($0, item) }) {
            compared.insert(twin.id)
            guard await Self.looksSame(twin.url, item.url), self.item(twin.id) != nil else { continue }
            // The same capture arrived as a clipboard copy and a saved file: keep the saved file.
            if item.source == .clipboard { return deleteOwnedFile(item) }
            items.removeAll { $0.id == twin.id }
            selected.removeAll { $0 == twin.id }
            deleteOwnedFile(twin)
        }
        insert(item)
    }

    /// False also when one cannot be opened, so that both are kept.
    @concurrent private static func looksSame(_ first: URL, _ second: URL) async -> Bool {
        guard let first = Upright.image(at: first), let second = Upright.image(at: second) else { return false }
        return first.looksSame(as: second)
    }

    private func insert(_ item: ShelfItem) {
        dismissTask()
        var item = item
        item.fileName = fileName(for: item)
        items.append(item)
        save()
        refreshExport(item.id)
        onNewItem?(item.source)
        name(item)
        // A fresh capture is placed once its page has been read.
        if !unread.contains(item.id) { placeItems() }
        if item.awaitingCheck != true { searchForPrivate(item.id) }
    }

    /// Changes what is known about an item and saves it, without drawing its picture again:
    /// for what does not show on the picture. False when the item has left the shelf.
    @discardableResult
    func record(_ id: UUID, _ change: (inout ShelfItem) -> Void) -> Bool {
        guard let index = items.firstIndex(where: { $0.id == id }) else { return false }
        let title = items[index].title
        change(&items[index])
        if items[index].title != title { items[index].fileName = fileName(for: items[index]) }
        save()
        return true
    }

    /// Changes an item, saves it and draws its picture again.
    func update(_ id: UUID, _ change: (inout ShelfItem) -> Void) {
        if record(id, change) { refreshExport(id) }
    }

    /// Validate the whole selection before making a single change. Reuse a
    /// design, never the source item's redactions, notes or corner measurements.
    @discardableResult
    func applyStyle(_ frame: CaptureFrame, to ids: [UUID]) -> Bool {
        let wanted = Set(ids)
        let indices = items.indices.filter { wanted.contains(items[$0].id) }
        guard !indices.isEmpty, indices.count == wanted.count,
              indices.allSatisfy({ items[$0].isReadyPicture }) else { return false }
        for index in indices { items[index].frame = frame.applying(to: items[index].frame) }
        save()
        for id in wanted { refreshExport(id) }
        return true
    }

    /// Steps the pictures on to the next background, all of them to the same one.
    func nextBackground(_ ids: [UUID]) {
        guard let id = ids.first, let item = item(id) else { return }
        let frame = (item.frame ?? CaptureFrame()).next
        if ids.count == 1 { restyling = id }
        if applyStyle(frame, to: ids), ids.count > 1 { show(toast: "\(frame.background.title) background.") }
    }

    /// Saves the notes and hidden areas on a picture. Returns false when nothing changed.
    @discardableResult
    func setMarkup(markers: [Marker], hidden: [HiddenArea], for id: UUID) -> Bool {
        guard let item = item(id), item.markers ?? [] != markers || item.hidden ?? [] != hidden else { return false }
        update(id) {
            $0.markers = markers.isEmpty ? nil : markers
            $0.hidden = hidden.isEmpty ? nil : hidden
            $0.stampMarkup()
        }
        return true
    }

    /// Switches hiding as a rule on or off for one level of a source. Switched on from an
    /// item, that item is hidden right away.
    func setRule(_ level: PrivacyLevel, on: Bool, for source: HideRule.Source, named name: String, applyingTo id: UUID? = nil) {
        hideRules = hideRules.setting(level, on: on, for: source, named: name)
        save(.rules)
        guard on, let id, let item = self.item(id) else { return }
        update(id) { $0.guarded = true }
        if item.privacyStep(level) != .show { togglePrivateDetails(in: id, level) }
    }

    /// Gives every capture of a site to a project, from now on, or takes that back with nil.
    /// Items from the site that are in no project move there at once.
    func alwaysPlace(site host: String, in project: String?) {
        sites[host.lowercased()] = project
        save(.sites)
        guard let project else { return }
        let unplaced = items.filter { $0.sourceHost?.lowercased() == host.lowercased() && $0.project == nil && $0.projectFrom != .hand }
        move(unplaced.map(\.id), to: project)
    }

    /// `byHand` is false for an agent reading through the agent server: that is no reason for
    /// the shelf to leave.
    /// `app` is where they went, by bundle identifier, when that is known.
    func markUsed(_ ids: [UUID], byHand: Bool = true, in app: String? = nil) {
        let now = Date()
        for index in items.indices where ids.contains(items[index].id) {
            items[index].usedAt = now
            if let app, app != Bundle.main.bundleIdentifier { items[index].usedIn = app }
        }
        save()
        if byHand { onUsed?() }
    }

    // MARK: Removing

    /// Files Snapario owns go to the Trash, so whatever is removed can be brought back.
    /// With `forGood` they are deleted, for what was used and has had its day. Returns where in
    /// the Trash each file went.
    @discardableResult
    func remove(_ ids: [UUID], forGood: Bool = false) -> [UUID: URL] {
        var trashed: [UUID: URL] = [:]
        for item in items where ids.contains(item.id) {
            if forGood {
                deleteOwnedFile(item)
            } else if item.ownsFile {
                var place: NSURL?
                try? FileManager.default.trashItem(at: item.url, resultingItemURL: &place)
                trashed[item.id] = place as URL?
            }
            exports.forget(item.id)
            awaitingFolder[item.id] = nil
        }
        selected.removeAll { ids.contains($0) }
        items.removeAll { ids.contains($0.id) }
        save()
        return trashed
    }

    /// Takes items off the shelf by hand, with a way back.
    func clear(_ ids: [UUID]) {
        let gone = items.enumerated().filter { ids.contains($0.element.id) }
        guard !gone.isEmpty else { return }
        let trashed = remove(ids)
        // Files in your own folders stay there, so not all of them are in the Trash.
        let place = trashed.count == gone.count ? "oved to the Trash." : "emoved from the shelf."
        let first = trashed.count == gone.count ? ("M", "m") : ("R", "r")
        show(toast: gone.count == 1 ? first.0 + place : "\(gone.count) \(first.1)\(place)") { [weak self] in
            self?.putBack(gone.map { ($0.offset, $0.element) }, from: trashed)
        }
    }

    /// Each goes back to its old place. A capture whose file is no longer in the Trash stays away.
    private func putBack(_ gone: [(place: Int, item: ShelfItem)], from trashed: [UUID: URL]) {
        for (place, item) in gone where self.item(item.id) == nil {
            if let file = trashed[item.id] { try? FileManager.default.moveItem(at: file, to: item.url) }
            guard !item.ownsFile || FileManager.default.fileExists(atPath: item.url.path) else { continue }
            items.insert(item, at: min(place, items.count))
            if item.awaitingCheck == true { release(item.id, copy: false) }
        }
        save()
        prepareCurrentExports()
    }

    func clearUsed() {
        clear(items.filter { $0.usedAt != nil && $0.pinned != true }.map(\.id))
    }

    func clearAll() {
        clear(items.map(\.id))
    }

    /// Drops items past their lifetime and items whose file is gone. A capture that was
    /// never used goes to the Trash, since nobody chose to let it go; a used one is deleted.
    func purge() {
        let now = Date()
        let keepDays = UserDefaults.standard.integer(forKey: Setting.keepDays)
        drop(items.filter {
            Grouper.isExpired($0, now: now, keepDays: keepDays) || $0.ownsFile && !FileManager.default.fileExists(atPath: $0.url.path)
        })
        dropMissing()
        nameUnnamed()
    }

    /// Looks for the files in your own folders off the main thread, since a network share can take
    /// long to answer.
    private func dropMissing() {
        let files = items.filter { !$0.ownsFile }
        guard !isLooking, !files.isEmpty else { return }
        isLooking = true
        Task {
            let gone = await Task.detached(priority: .utility) { files.filter { MissingFile.isGone($0.url) } }.value
            isLooking = false
            drop(gone.compactMap { was in item(was.id).flatMap { $0.url == was.url ? $0 : nil } })
        }
    }

    private func drop(_ stale: [ShelfItem]) {
        let unused = stale.filter { $0.usedAt == nil }.map(\.id)
        if !unused.isEmpty { remove(unused) }
        let used = stale.filter { $0.usedAt != nil }.map(\.id)
        if !used.isEmpty { remove(used, forGood: true) }
    }

    private func deleteOwnedFile(_ item: ShelfItem) {
        if item.ownsFile { try? FileManager.default.removeItem(at: item.url) }
    }

    func show(toast message: String, undo: (() -> Void)? = nil) {
        toast = message
        self.undo = undo
        showing?.cancel()
        showing = Task {
            // Leave time to read messages that wrap on a narrow shelf, and to think again.
            guard (try? await Task.sleep(for: .seconds(undo != nil ? 8 : message.count > 40 ? 5 : 2.5))) != nil else { return }
            (toast, self.undo) = (nil, nil)
        }
    }

    func takeBack() {
        let undo = undo
        showing?.cancel()
        (toast, self.undo) = (nil, nil)
        undo?()
    }

    // MARK: Saving

    enum SavedList { case items, rules, sites }

    /// Saves a list. One that cannot be saved is told once, and tried again until it is.
    private func save(_ list: SavedList = .items) {
        guard !write(list) else { return }
        guard savingAgain == nil else { return }
        onUnsaved?()
        show(toast: "Couldn’t save your changes. Check your disk space. Snapario keeps trying.")
        savingAgain = Task {
            while !saveUnsaved() { try? await Task.sleep(for: .seconds(10)) }
            savingAgain = nil
            show(toast: "Your changes are saved.")
        }
    }

    private func write(_ list: SavedList) -> Bool {
        let saved = switch list {
        case .items: ShelfDisk.save(items)
        case .rules: ShelfDisk.save(hideRules)
        case .sites: ShelfDisk.save(sites: sites)
        }
        if saved { unsaved.remove(list) } else { unsaved.insert(list) }
        return saved
    }

    /// Tries once more to save what could not be saved. False while something still cannot.
    func saveUnsaved() -> Bool {
        for list in unsaved { _ = write(list) }
        return unsaved.isEmpty
    }
}
