#if DEBUG
import ScreenCaptureKit
import SnaparioCore
import SwiftUI

/// Draws what the app shows and what it sends, on made-up captures, as pictures to look at or
/// to compare with those from before a change. `Tools/check.sh look` runs it. The windows are
/// real, glass included, but sit below the desktop picture, where nobody sees them.
extension SelfCheck {
    /// The folder the pictures go to.
    private static let out = ProcessInfo.processInfo.environment["SNAPARIO_LOOK"].map { URL(fileURLWithPath: $0, isDirectory: true) }
    /// Draws only what has one of these at the start of its name.
    private static let only = ProcessInfo.processInfo.environment["SNAPARIO_LOOK_ONLY"]?.split(separator: ",").map(String.init)
    /// The site's pictures, for a shelf of real captures in place of the made-up ones.
    private static let samples = ProcessInfo.processInfo.environment["SNAPARIO_LOOK_SAMPLES"].map { URL(fileURLWithPath: $0, isDirectory: true) }
    /// A folder of real pictures, to draw each on the backgrounds Snapario makes and nothing else.
    private static let pictures = ProcessInfo.processInfo.environment["SNAPARIO_LOOK_PICTURES"].map { URL(fileURLWithPath: $0, isDirectory: true) }

    func drawLooks() async {
        store.onNewItem = nil
        panel.orderOut(nil)
        guard let out = Self.out else { return expect(false, "SNAPARIO_LOOK names a folder") }
        try? FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        if let pictures = Self.pictures { return drawBackgrounds(of: pictures) }
        if Self.samples != nil { return await drawShelf() }
        await drawExports()
        await drawShelf()
        drawDrag()
        await drawSelection()
        await drawEditor()
        await drawLong()
        await drawWindows()
        await drawTitleBars()
        await drawEmptyShelf()
    }

    // MARK: Scenes

    /// The finished pictures. These come out the same on every run, pixel for pixel.
    private func drawExports() async {
        guard var item = store.items.first(where: { $0.title == "Orders" }) else { return expect(false, "a page is on the shelf") }
        item.createdAt = Date(timeIntervalSince1970: 1_700_000_000)
        item.markers = Self.notes()
        item.hidden = Self.covers
        func export(_ name: String, _ frame: CaptureFrame, _ options: Annotator.Options = ShelfExports.options) {
            guard wants(name) else { return }
            item.frame = frame
            save(Annotator.render(item, options)?.0, as: name)
        }
        for look in CaptureFrame.Background.allCases where look != .custom && look != .desktop {
            export("export-\(look.rawValue)", CaptureFrame(look))
        }
        for canvas in CaptureFrame.Canvas.allCases where canvas != .custom {
            var frame = CaptureFrame(.adaptive)
            frame.canvas = canvas
            export("export-shape-\(canvas.rawValue.replacingOccurrences(of: ":", with: "x"))", frame)
        }
        var tuned = CaptureFrame(.studio)
        (tuned.insetShare, tuned.rounding, tuned.shadowStrength, tuned.patternStrength) = (0.2, 0.05, 0.6, 0.9)
        export("export-tuned", tuned)
        var bare = CaptureFrame(.adaptive)
        (bare.footer, bare.shadowStrength) = (false, 0)
        export("export-bare", bare)
        export("export-agent", CaptureFrame(.studio), .agent)
    }

    /// Real pictures as they would be shared, small, to judge a change to the backgrounds side
    /// by side: `SNAPARIO_LOOK_PICTURES=<folder> Tools/check.sh look`.
    private func drawBackgrounds(of folder: URL) {
        let files = ((try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? [])
            .filter { ["png", "jpg", "jpeg", "webp"].contains($0.pathExtension.lowercased()) }
            .sorted { $0.lastPathComponent < $1.lastPathComponent }
        for file in files {
            guard let image = Upright.image(at: file) else { continue }
            let name = file.deletingPathExtension().lastPathComponent
            var item = ShelfItem(url: file, kind: .image, source: .snapario, createdAt: Date(timeIntervalSince1970: 1_700_000_000), sourceApp: "Safari",
                                 pixelWidth: image.width, pixelHeight: image.height, ownsFile: false)
            (item.title, item.sourceBundleID) = (name, "com.apple.Safari")
            for look in [CaptureFrame.Background.adaptive, .studio] {
                item.frame = CaptureFrame(look)
                save(Annotator.stage(item, ShelfExports.options, longSide: 1100)?.image, as: "picture-\(name)-\(look.rawValue)")
            }
        }
    }

    private func drawShelf() async {
        func shelf(_ small: Bool = false) -> some View {
            let layout = ShelfLayout()
            (layout.small, layout.screenHeight) = (small, 1500)
            return ShelfView(store: store, layout: layout, actions: ShelfActions(capture: {}, record: {}, more: {}), onClose: {}, onScrolling: { _ in })
                .fixedSize()
        }
        let size = CGSize(width: 380, height: 900)
        await shoot("shelf-light", size) { shelf() }
        await shoot("shelf-dark", size, dark: true) { shelf() }
        await shoot("shelf-small", size) { shelf(true) }
        await shoot("shelf-pointed-at", size, pointing: true) { shelf() }
        Updater.state.news = "0.1.340"
        await shoot("shelf-updated", size) { shelf() }
        await shoot("shelf-updated-small", size, dark: true) { shelf(true) }
        Updater.state.news = nil
        store.selected = store.items.suffix(2).map(\.id)
        await shoot("shelf-selected", size) { shelf() }
        store.selected = []
        await drawJoining(size, shelf)
    }

    /// A capture joins a project while the shelf is up, with more projects than fit side by side:
    /// the first of them, then the last, which has to come into view.
    private func drawJoining(_ size: CGSize, _ shelf: (Bool) -> some View) async {
        guard wants("shelf-joined") else { return }
        let before = store.items
        for (item, name) in zip(store.items, ["orchard", "field notes", "harbour", "lantern works", "marigold"]) {
            store.move([item.id], to: name)
        }
        for (name, project, small, dark) in [("shelf-joined", "marigold", false, false), ("shelf-joined-dark", "marigold", false, true),
                                             ("shelf-joined-last", "orchard", false, false), ("shelf-joined-small", "marigold", true, false)] {
            let joins = Task { await pause(0.4); store.joined = project }
            await shoot(name, size, dark: dark) { shelf(small) }
            await joins.value
            store.joined = nil
        }
        for item in before { store.record(item.id) { ($0.project, $0.projectFrom) = (item.project, item.projectFrom) } }
    }

    /// Pictures leaving the shelf: on their thumbnails as the drag begins, half way, and in the
    /// hand. One alone, then three.
    private func drawDrag() {
        let pictures = Array(store.items.filter { $0.kind == .image }.suffix(3))
        for (name, picked) in [("drag-one", Array(pictures.suffix(1))), ("drag-several", pictures)] where wants(name) {
            let grabbed = NSPoint(x: 90, y: 150)
            let lifts = picked.reversed().enumerated().map { place, item in
                let start = NSRect(x: 30 + CGFloat(place) * 128, y: 110, width: 120, height: 80)
                let face = Annotator.render(item, ShelfExports.options)?.0.scaled(by: 0.2)
                return DragLift(file: item.url, start: start, thumbnail: DragSurfaceView.preview(of: item, size: start.size, scale: 2),
                                face: face, place: place, count: picked.count, grabbedAt: grabbed, scale: 2)
            }
            let size = CGSize(width: 1260, height: 300)
            guard let canvas = CGContext.rgba(Int(size.width) * 2, Int(size.height) * 2, space: CGColorSpace(name: CGColorSpace.sRGB)) else { continue }
            canvas.scaleBy(x: 2, y: 2)
            canvas.setFillColor(CGColor(gray: 0.93, alpha: 1))
            canvas.fill(CGRect(origin: .zero, size: size))
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: canvas, flipped: false)
            for (column, progress) in [0, 0.5, 1].enumerated() {
                // The pointer has moved a little by the time the picture is in the hand.
                let pointer = NSPoint(x: grabbed.x + 60 * progress, y: grabbed.y - 20 * progress)
                for lift in lifts.reversed() {
                    let frame = lift.frame(at: progress, pointer: pointer, grabbed: grabbed, flipped: false).offsetBy(dx: CGFloat(column) * 420, dy: 0)
                    lift.image(at: progress).draw(in: frame)
                }
            }
            NSGraphicsContext.restoreGraphicsState()
            save(canvas.makeImage(), as: name)
        }
    }

    /// Each kind of window once more, with its title bar.
    private func drawTitleBars() async {
        await shoot("window-settings", CGSize(width: 764, height: 664), titled: "Settings") { SettingsView(store: store, updateSources: {}, page: .shelf) }
        await shoot("window-setup", SetupView.size(), titled: "Set Up Snapario", showsTitle: false) { SetupView(welcome: true) { _ in } }
        await shoot("window-setup-dark", SetupView.size(), dark: true, titled: "Set Up Snapario", showsTitle: false) { SetupView(welcome: true) { _ in } }
        let pictures = Array(store.items.filter { $0.kind == .image }.suffix(2))
        await shoot("window-board", CGSize(width: 940, height: 680), titled: "Compare & Combine", wait: 2) {
            PictureBoardView(store: store, window: nil, ids: pictures.map(\.id), mode: .wipe)
        }
        guard let page = store.items.first(where: { $0.title == "Orders" }) else { return }
        await shoot("window-editor", CGSize(width: 1010, height: 720), titled: "Orders", wait: 2.5) {
            MarkerEditor(item: page, store: store, window: nil, tool: .hide)
        }
    }

    /// Last, since it takes everything off the made-up shelf.
    private func drawEmptyShelf() async {
        guard wants("shelf-empty") else { return }
        store.remove(store.items.map(\.id), forGood: true)
        await shoot("shelf-empty", CGSize(width: 380, height: 240)) {
            ShelfView(store: store, layout: ShelfLayout(), actions: ShelfActions(capture: {}, record: {}, more: {}), onClose: {}, onScrolling: { _ in })
                .fixedSize()
        }
    }

    /// What is drawn over the frozen screen, and the bars on it.
    private func drawSelection() async {
        let size = CGSize(width: 900, height: 620)
        let screen = Self.render(MadeUpPage().frame(width: size.width, height: size.height))
        func overlay(_ state: SelectionState) -> some View {
            ZStack {
                if let screen { Image(decorative: screen, scale: 2) }
                SelectionOverlay(state: state, still: screen, picture: { _ in nil })
            }
        }
        func state(_ set: (SelectionState) -> Void) -> SelectionState {
            let state = SelectionState()
            set(state)
            return state
        }
        let button = CGRect(x: 746, y: 34, width: 120, height: 40)
        await shoot("selection-target", size) {
            overlay(state {
                $0.target = .init(rect: button, cornerRadius: 10)
                ($0.thing, $0.hasLevels) = (.button, true)
            })
        }
        await shoot("selection-window", size) {
            overlay(state {
                $0.target = .init(rect: CGRect(x: 60, y: 20, width: 780, height: 520), cornerRadius: 12,
                                  window: .init(id: 0, name: "Safari", pid: getpid()))
                $0.hasLevels = true
            })
        }
        await shoot("selection-option", size) {
            overlay(state {
                $0.target = .init(rect: CGRect(x: 0, y: 0, width: 900, height: 620), cornerRadius: 12, window: .init(id: 0, name: "Safari", pid: getpid()),
                                  points: .init(rect: button, cornerRadius: 10))
                $0.hasLevels = true
            })
        }
        await shoot("selection-vanish", size) {
            overlay(state {
                $0.target = .init(rect: button, cornerRadius: 10)
                ($0.thing, $0.vanishNext) = (.button, true)
            })
        }
        // Halfway, and then the page without it.
        let area = HiddenArea(button.shares(of: size), erased: true)
        if let screen, let without = Redactor.hiding([area], in: screen) {
            for (name, wait) in [("selection-vanishing", 0.05), ("selection-vanished", 1.6)] {
                let going = state { $0.target = .init(rect: button, cornerRadius: 10) }
                await shoot(name, size, wait: 1 + wait) {
                    overlay(going).task {
                        try? await Task.sleep(for: .seconds(0.6))
                        going.vanishing.went = .init(spot: HideSpot.Spot(area.rect, corner: 10 / size.width))
                        going.target = .init(rect: CGRect(x: 20, y: 20, width: 860, height: 560), cornerRadius: 10)
                        (going.vanishing.hand, going.vanishing.hidden) = (CGPoint(x: 0.86, y: 0.09), [area])
                        try? await Task.sleep(for: .seconds(0.3))
                        going.vanishing.covered = (without, [area])
                    }
                }
            }
        }
        await shoot("selection-scroll", CGSize(width: 900, height: 700)) {
            overlay(state {
                $0.setScrolling(true)
                $0.target = .init(rect: CGRect(x: 60, y: 20, width: 780, height: 420), cornerRadius: 12,
                                  window: .init(id: 0, name: "Safari", pid: getpid()))
                $0.bar = CGRect(x: 100, y: 610, width: 700, height: 80)
            })
        }
        await shoot("selection-mark-next", CGSize(width: 900, height: 700)) {
            overlay(state {
                $0.toggleMarking()
                $0.target = .init(rect: button, cornerRadius: 14)
                $0.bar = CGRect(x: 100, y: 610, width: 700, height: 80)
            })
        }
        await shoot("selection-vanish-next", CGSize(width: 900, height: 700)) {
            overlay(state {
                $0.vanishNext = true
                $0.bar = CGRect(x: 100, y: 610, width: 700, height: 80)
            })
        }
        await shoot("selection-scroll-column", CGSize(width: 900, height: 700)) {
            overlay(state {
                $0.setScrolling(true, whole: false)
                $0.thing = .text
                $0.target = .init(rect: CGRect(x: 234, y: 124, width: 200, height: 536), cornerRadius: 0, isColumn: true)
            })
        }
        await shoot("selection-drag", size) {
            overlay(state {
                $0.pointer = CGPoint(x: 420, y: 300)
                $0.drag(to: CGRect(x: 40, y: 120, width: 380, height: 180))
            })
        }
        await shoot("selection-fit", size) {
            overlay(state { $0.drag(to: button.insetBy(dx: -12, dy: -12), fit: .init(held: button, cornerRadius: 14)) })
        }
        await shoot("selection-marking", size) {
            overlay(state {
                $0.marking = Self.marking
            })
        }
        await shoot("selection-marking-numbers", size) {
            overlay(state {
                $0.marking = Self.marking
                $0.marking?.numbers = true
                $0.marking?.hover = nil
            })
        }
        func bar(_ state: SelectionState) -> some View {
            SelectionBar(state: state, onKind: { _ in }, onWindowMode: { _ in }, onScreen: {}, onScroll: {}, onMark: {}, onVanish: {}, onCollect: { _ in }, onSave: {}, onCancel: {})
        }
        let wide = CGSize(width: 850, height: 110)
        await shoot("bar-screenshot", wide) { bar(state { _ in }) }
        await shoot("bar-mark", wide) { bar(state { $0.toggleMarking() }) }
        await shoot("bar-vanish", wide) { bar(state { ($0.vanishNext, $0.vanishing.hidden) = (true, [HiddenArea(button)]) }) }
        await shoot("bar-scroll", wide) { bar(state { $0.setScrolling(true) }) }
        await shoot("scroll-steps", CGSize(width: 850, height: 90)) { StepCard(steps: SelectionState.Step.scrolling(itself: false)) }
        await shoot("scroll-steps-itself", CGSize(width: 850, height: 90)) { StepCard(steps: SelectionState.Step.scrolling(itself: true)) }
        await shoot("bar-video", wide) { bar(state { $0.recording = true }) }
        await shoot("bar-multiple", wide) { bar(state { $0.batch.collecting = true }) }
        await shoot("bar-multiple-picked", wide) {
            bar(state {
                $0.batch.collecting = true
                $0.batch.picks.toggle(screen: 0, rect: button)
                $0.batch.picks.toggle(screen: 0, rect: button.offsetBy(dx: -200, dy: 0))
            })
        }
        await shoot("bar-marking", wide) {
            MarkingBar(state: state { $0.marking = .init(rect: .zero) }, onTool: { _ in }, onHighlight: {}, onColor: { _ in }, onNumbers: {}, onErase: {}, onUndo: {}, onDone: {}, onCancel: {})
        }
        await shoot("bar-marking-color", wide) {
            MarkingBar(state: state { $0.marking = .init(rect: .zero, style: .pencil, color: Marker.palette[1], choosingColor: true) }, onTool: { _ in }, onHighlight: {}, onColor: { _ in }, onNumbers: {}, onErase: {}, onUndo: {}, onDone: {}, onCancel: {})
        }
        await shoot("bar-marking-hide", wide) {
            MarkingBar(state: state { $0.marking = .init(rect: .zero, hiding: true) }, onTool: { _ in }, onHighlight: {}, onColor: { _ in }, onNumbers: {}, onErase: {}, onUndo: {}, onDone: {}, onCancel: {})
        }
        for (name, phase, starting) in [("", RecordingSession.Phase.ready, false), ("-starting", .ready, true), ("-running", .recording(since: Date() - 65), false), ("-saving", .saving, false)] {
            let session = RecordingSession(area: .zero, window: nil, source: { nil }, onChange: {}, onEnd: { _, _ in })
            session.pose(phase, starting: starting)
            await shoot("bar-recording\(name)", wide) { RecordingBarView(session: session) }
        }
    }

    private func drawEditor() async {
        guard let page = store.items.first(where: { $0.title == "Orders" }) else { return }
        store.update(page.id) { ($0.markers, $0.hidden) = (Self.notes(), Self.covers) }
        let size = CGSize(width: 1010, height: 720)
        for (name, tool) in [("mark", MarkupModel.Tool.mark), ("arrow", .arrow), ("pencil", .pencil), ("hide", .hide), ("crop", .crop), ("background", .background)] {
            await shoot("editor-\(name)", size, wait: 2.5) { MarkerEditor(item: page, store: store, window: nil, tool: tool) }
        }
        await shoot("editor-dark", size, dark: true, wait: 2.5) { MarkerEditor(item: page, store: store, window: nil, tool: .background) }
        let looks = CaptureFrame(.desktop)
        await shoot("editor-adjust", CGSize(width: 322, height: 460)) {
            StyleControls(frame: .constant(looks)).padding(16).frame(width: 290).frame(maxWidth: .infinity, maxHeight: .infinity).background(.background)
        }
    }

    /// A long page: the strip while it grows, and what becomes of it.
    private func drawLong() async {
        guard ["long"].contains(where: { name in Self.only?.contains { $0.hasPrefix(name) } ?? true }),
              let page = store.items.first(where: { $0.title == "Orders" }), let screen = Upright.image(at: page.url) else { return }
        let times = 9
        guard let canvas = CGContext.rgba(screen.width, screen.height * times, space: screen.colorSpace) else { return }
        for index in 0..<times { canvas.draw(screen, in: CGRect(x: 0, y: screen.height * index, width: screen.width, height: screen.height)) }
        guard let whole = canvas.makeImage(), let png = whole.png(scale: 2) else { return }
        let area = CGRect(x: 0, y: 0, width: screen.width / 2, height: screen.height / 2)
        if let long = LongCapture(after: Capture(image: screen, scale: 2, area: area), base: screen, source: { nil }, onDone: { _ in }) {
            func piece(_ share: CGFloat) -> CGImage { whole.cropping(to: CGRect(x: 0, y: 0, width: whole.width, height: Int(CGFloat(whole.height) * share)))!.scaled(by: 0.2)! }
            for (name, phase, share) in [("waiting", LongCapture.Phase.waiting, 0.111), ("growing", LongCapture.Phase.growing, 0.12), ("longer", .growing, 0.6), ("lost", .lost, 0.2), ("full", .full, 1), ("saving", .saving, 0.6)] {
                long.pose(phase, showing: piece(share))
                await shoot("long-strip-\(name)", CGSize(width: 148, height: 560)) { LongCaptureView(capture: long, height: 560) }
            }
            for (name, itself, held, asking, offering) in [("itself", true, false, false, false), ("held", true, true, false, false), ("asking", false, false, true, false), ("offering", false, false, false, true)] {
                long.pose(.growing, showing: piece(offering ? 1 : 0.3), itself: itself, held: held, asking: asking, offering: offering)
                await shoot("long-strip-\(name)", CGSize(width: 148, height: 560)) { LongCaptureView(capture: long, height: 560) }
            }
            long.cancel()
        }
        await shoot("long-hint", CGSize(width: 340, height: 70)) { LongCaptureHintView() }
        await shoot("long-hint-asked", CGSize(width: 340, height: 70)) { LongCaptureHintView(words: .scrollNow) }

        var taken = Capture(image: whole, scale: 2, area: area)
        taken.longer = .init(png: png, replaces: nil, small: screen, place: area)
        guard let id = store.addCapture(taken, window: nil, hold: false), let item = store.item(id) else { return expect(false, "a long page goes on the shelf") }
        await shoot("long-editor", CGSize(width: 1010, height: 720), wait: 5) { MarkerEditor(item: item, store: store, window: nil, tool: .mark) }
        await shoot("long-shelf", CGSize(width: 380, height: 640), wait: 2) {
            ShelfView(store: store, layout: ShelfLayout(), actions: ShelfActions(capture: {}, record: {}, more: {}), onClose: {}, onScrolling: { _ in })
        }
        for (name, options) in [("shared", ShelfExports.options), ("agent", .agent)] {
            guard let made = Annotator.render(item, options)?.0 else { expect(false, "a long page is drawn"); continue }
            print("long-\(name): \(made.width)x\(made.height)")
            if wants("long-\(name)") { save(made, as: "long-\(name)") }
        }
        // Six to a screenful, all the way down.
        let found = await PrivateDetails.find(.details, in: item.url)?.count ?? 0
        expect(found == times * 6, "every address on a long page is found: \(found) of \(times * 6)")
        store.remove([id], forGood: true)
    }

    private func drawWindows() async {
        let pictures = Array(store.items.filter { $0.kind == .image }.suffix(3))
        await shoot("set-backgrounds", CGSize(width: 920, height: 640), wait: 6) { SetLooks(store: store, items: pictures, window: nil) }
        // Without the editor's notes, so what changed is what the page changed.
        let noted = pictures.filter { $0.markers != nil || $0.hidden != nil }
        for item in noted { store.record(item.id) { ($0.markers, $0.hidden) = (nil, nil) } }
        for (name, mode) in [("slider", PictureBoard.Mode.wipe), ("changes", .changes), ("row", .row), ("column", .column)] {
            await shoot("board-\(name)", CGSize(width: 940, height: 680), wait: 2) {
                PictureBoardView(store: store, window: nil, ids: pictures.suffix(2).map(\.id), mode: mode)
            }
        }
        for (name, mode) in [("slider", PictureBoard.Mode.wipe), ("changes", .changes)] where wants("board-\(name)-copied") {
            guard let item = await compared(pictures.suffix(2), mode) else { save(nil, as: "board-\(name)-copied"); continue }
            save(Upright.image(at: item.url), as: "board-\(name)-copied")
            store.remove([item.id], forGood: true)
        }
        await shoot("board-grid", CGSize(width: 940, height: 680), wait: 2) {
            PictureBoardView(store: store, window: nil, ids: store.items.filter { $0.kind == .image }.map(\.id), mode: .grid)
        }
        await shoot("board-dark", CGSize(width: 940, height: 680), dark: true, wait: 2) {
            PictureBoardView(store: store, window: nil, ids: pictures.suffix(2).map(\.id), mode: .wipe)
        }
        for item in noted { store.record(item.id) { ($0.markers, $0.hidden) = (item.markers, item.hidden) } }
        for page in SettingsView.Page.allCases {
            await shoot("settings-\(page.rawValue.lowercased())", CGSize(width: 764, height: 664)) {
                SettingsView(store: store, updateSources: {}, page: page)
            }
        }
        // Once macOS lets it scroll, that row is a switch.
        AutoScroll.pushForTesting = { _ in }
        await shoot("settings-capture-allowed", CGSize(width: 764, height: 664)) { SettingsView(store: store, updateSources: {}, page: .capture) }
        AutoScroll.pushForTesting = nil
        await shoot("settings-default", CGSize(width: 732, height: 548), wait: 2.5) { DefaultStyleEditor(slot: .selection, initial: CaptureFrame(.adaptive)) }
        await shoot("settings-default-dark", CGSize(width: 732, height: 548), dark: true, wait: 2.5) { DefaultStyleEditor(slot: .window, initial: CaptureFrame(.ember)) }
        // A shortcut waiting for new keys, once the last window's fields are gone.
        await pause(0.5)
        HotKeys.shared.listen(for: .record)
        await shoot("settings-shortcuts-typing", CGSize(width: 764, height: 664)) { SettingsView(store: store, updateSources: {}, page: .shortcuts) }
        HotKeys.shared.stopListening()
        await shoot("setup", SetupView.size()) { SetupView(welcome: true) { _ in } }
        await shoot("setup-dark", SetupView.size(), dark: true) { SetupView(welcome: true) { _ in } }
        await shoot("setup-misplaced", SetupView.size(misplaced: true), titled: "Set Up Snapario", showsTitle: false) { SetupView(welcome: true, misplaced: true) { _ in } }
        await shoot("setup-first", SetupView.size(), titled: "Set Up Snapario", showsTitle: false) { SetupView(welcome: true, allowed: false) { _ in } }
        await shoot("setup-again", SetupView.size(welcome: false), titled: "Set Up Snapario", showsTitle: false) { SetupView(welcome: false, allowed: false) { _ in } }
    }

    // MARK: Pictures

    private func wants(_ name: String) -> Bool { Self.only?.contains(where: name.hasPrefix) ?? true }

    private func save(_ image: CGImage?, as name: String) {
        guard let file = Self.out?.appendingPathComponent(name + ".png") else { return }
        expect(image?.writePNG(to: file) == true, "draws \(name)")
    }

    /// Shows a view in a window under the desktop picture and takes that window alone. Only the
    /// system can draw glass, so the view cannot be asked to draw itself.
    ///
    /// With `titled` the window is one of Snapario's own, as `Windows.show` opens it, so the
    /// picture shows how the title bar sits with what is under it.
    private func shoot(_ name: String, _ size: CGSize, dark: Bool = false, pointing: Bool = false, titled: String? = nil, showsTitle: Bool = true, wait seconds: Double = 1.2,
                       @ViewBuilder _ view: () -> some View) async {
        guard wants(name) else { return }
        let window = NSWindow(contentRect: CGRect(origin: CGPoint(x: 100, y: 100), size: size),
                              styleMask: titled == nil ? .borderless : [.titled, .closable, .resizable, .fullSizeContentView], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.ignoresMouseEvents = true
        window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        window.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)) - 1)
        let content: NSView
        if let titled {
            window.title = titled
            if !showsTitle { window.titleVisibility = .hidden }
            window.titlebarAppearsTransparent = true
            window.contentViewController = NSHostingController(rootView: view())
            window.setContentSize(size)
            content = window.contentView ?? NSView()
        } else {
            content = NSHostingView(rootView: ZStack(alignment: .top) {
                LinearGradient(colors: dark ? [.indigo, .black] : Self.samples == nil ? [.cyan, .mint] : [.white, Color(white: 0.82)], startPoint: .topLeading, endPoint: .bottomTrailing)
                view()
            }.frame(width: size.width, height: size.height))
            window.contentView = content
        }
        window.orderFrontRegardless()
        defer { window.close() }
        await pause(seconds)
        // The newest picture of the newest set: an older one may be folded away as similar.
        if pointing, let newest = store.items.last, let row = Self.rows(in: content).first(where: { $0.items.contains { $0.id == newest.id } }) {
            row.onHover?(.item(newest.id))
            await pause(0.5)
        }
        let shown = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: false)
        guard let own = shown?.windows.first(where: { $0.windowID == CGWindowID(window.windowNumber) }) else { return save(nil, as: name) }
        let config = SCStreamConfiguration()
        (config.width, config.height, config.showsCursor) = (Int(size.width * 2), Int(size.height * 2), false)
        save(try? await SCScreenshotManager.captureImage(contentFilter: SCContentFilter(desktopIndependentWindow: own), configuration: config), as: name)
    }

    // MARK: Made-up captures

    /// One mark of each shape, with and without a note, and what a click would add.
    private static let marking: SelectionState.Marking = {
        var marking = SelectionState.Marking(
            rect: CGRect(x: 20, y: 10, width: 860, height: 540), marks: [
                .init(rect: CGRect(x: 746, y: 34, width: 120, height: 40), cornerRadius: 10, note: "Make this green"),
                .init(rect: CGRect(x: 34, y: 278, width: 200, height: 40), style: .highlight),
                .init(rect: CGRect(x: 236, y: 150, width: 160, height: 34), style: .outline, note: "Who is this?"),
                .init(rect: CGRect(x: 236, y: 214, width: 160, height: 34), stroke: Pencil.circle(in: CGRect(x: 222, y: 204, width: 188, height: 54)),
                      color: Marker.palette[1], style: .pencil),
                .init(rect: CGRect(x: 460, y: 440, width: 200, height: 40), stroke: scribble(at: CGPoint(x: 460, y: 460)), color: Marker.palette[3], style: .pencil, note: "Why empty?"),
            ], hover: .init(rect: CGRect(x: 236, y: 342, width: 150, height: 34)))
        @MainActor func pointed(_ mark: SelectionState.Mark) -> Marker {
            marking.plan(over: [], without: 0).arrow(at: mark.rect.offsetBy(dx: -marking.rect.minX, dy: -marking.rect.minY), note: marking.fewWords)
        }
        let (first, next) = (pointed(marking.marks[0]), pointed(marking.hover!))
        marking.marks[0].arrow = first
        marking.marks[0].side = first.side
        marking.hover?.arrow = next
        return marking
    }()

    private static func scribble(at start: CGPoint) -> [CGPoint] {
        (0...60).map { CGPoint(x: start.x + CGFloat($0) * 3, y: start.y + sin(CGFloat($0) / 4) * 14) }
    }

    private static func notes() -> [Marker] {
        let page = CGRect(x: 0, y: 0, width: 900, height: 620)
        var box = Marker(CGRect(x: 746, y: 34, width: 120, height: 40), on: page, cornerRadius: 10)
        box.note = "Make this green"
        var arrow = Marker.pointing(to: CGPoint(x: 560, y: 250), from: CGPoint(x: 640, y: 420), in: page.size)
        arrow.note = "Newest first?"
        var highlight = Marker(CGRect(x: 34, y: 322, width: 200, height: 34), on: page, cornerRadius: 4)
        highlight.style = .highlight
        var circle = Marker(stroke: Pencil.circle(in: CGRect(x: 226, y: 180, width: 200, height: 54)), on: page)
        circle.color = Marker.palette[1]
        var scribble = Marker(stroke: scribble(at: CGPoint(x: 420, y: 520)), on: page)
        (scribble.color, scribble.note) = (Marker.palette[3], "Why empty?")
        return [box, arrow, highlight, circle, scribble]
    }

    /// One written over and one melted. Pixels would be drawn differently every time.
    private static let covers = [
        HiddenArea(CGRect(x: 0.267, y: 0.365, width: 0.22, height: 0.045), standIn: "someone@example.com"),
        HiddenArea(CGRect(x: 0.26, y: 0.6, width: 0.22, height: 0.13), face: true),
    ]

    private static func render(_ view: some View) -> CGImage? {
        let renderer = ImageRenderer(content: view)
        renderer.scale = 2
        return renderer.cgImage
    }

    static func seedLook() {
        if let samples { return seedTrip(from: samples) }
        let pictures = folder.appendingPathComponent("Captures", isDirectory: true)
        try? FileManager.default.createDirectory(at: pictures, withIntermediateDirectories: true)
        var items: [ShelfItem] = []
        func add(_ title: String, _ view: some View, _ size: CGSize, minutes: Double, app: String, host: String? = nil, project: String? = nil, used: Bool = false) {
            let file = pictures.appendingPathComponent(title + ".png")
            _ = render(view.frame(width: size.width, height: size.height))?.writePNG(to: file)
            var item = ShelfItem(url: file, kind: .image, source: .snapario, createdAt: Date() - minutes * 60, sourceApp: app,
                                 pixelWidth: Int(size.width * 2), pixelHeight: Int(size.height * 2), ownsFile: true)
            (item.title, item.sourceHost, item.project) = (title, host, project)
            item.sourceBundleID = app == "Terminal" ? "com.apple.Terminal" : app == "Photos" ? "com.apple.Photos" : "com.apple.Safari"
            item.projectFrom = project == nil ? nil : .hand
            item.frame = CaptureFrame(.adaptive)
            item.usedAt = used ? item.createdAt : nil
            item.usedIn = used ? "com.apple.mail" : nil
            items.append(item)
        }
        add("Evening", MadeUpPhoto(), CGSize(width: 640, height: 400), minutes: 900, app: "Photos", used: true)
        let file = pictures.appendingPathComponent("Invoice.pdf")
        try? Data().write(to: file)
        items.append(ShelfItem(url: file, kind: .file, source: .downloads, createdAt: Date() - 95 * 60, ownsFile: false))
        add("Build failed", MadeUpTerminal(), CGSize(width: 760, height: 300), minutes: 40, app: "Terminal", project: "harbour")
        add("Orders", MadeUpPage(), CGSize(width: 900, height: 620), minutes: 2, app: "Safari", host: "marigold.test", project: "marigold")
        add("Orders, paid", MadeUpPage(paid: true), CGSize(width: 900, height: 620), minutes: 1, app: "Safari", host: "marigold.test", project: "marigold")
        try? JSONEncoder().encode(items).write(to: folder.appendingPathComponent("items.json"))
    }

    /// A shelf from planning a trip, with the site's real pictures, for the README:
    /// `SNAPARIO_LOOK_SAMPLES=site/assets SNAPARIO_LOOK_ONLY=shelf-light Tools/check.sh look`.
    private static func seedTrip(from assets: URL) {
        var items: [ShelfItem] = []
        func add(_ file: String, minutes: Double, app: String, bundle: String, title: String, host: String? = nil, set: UUID) {
            let url = assets.appendingPathComponent(file)
            let size = NSImage(contentsOf: url).flatMap { $0.representations.first }.map { CGSize(width: $0.pixelsWide, height: $0.pixelsHigh) }
            var item = ShelfItem(url: url, kind: .image, source: .snapario, createdAt: Date() - minutes * 60, sourceApp: app,
                                 pixelWidth: size.map { Int($0.width) }, pixelHeight: size.map { Int($0.height) }, ownsFile: false)
            (item.title, item.sourceHost, item.sourceBundleID, item.setID) = (title, host, bundle, set)
            (item.project, item.projectFrom) = ("Lisbon trip", .hand)
            items.append(item)
        }
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let (stay, video, walk) = (UUID(), UUID(), UUID())
        add("photos/room.jpg", minutes: 3, app: "Safari", bundle: "com.apple.Safari", title: "Loft with a terrace", host: "airbnb.com", set: stay)
        add("made/shot-loft.webp", minutes: 2, app: "Safari", bundle: "com.apple.Safari", title: "Loft with a terrace", host: "airbnb.com", set: stay)
        add("photos/flat.jpg", minutes: 1, app: "Safari", bundle: "com.apple.Safari", title: "Sunny flat in Alfama", host: "airbnb.com", set: stay)
        add("photos/tram.jpg", minutes: 42, app: "Safari", bundle: "com.apple.Safari", title: "48 hours in Lisbon", host: "youtube.com", set: video)
        add("photos/viewpoint.jpg", minutes: 41, app: "Safari", bundle: "com.apple.Safari", title: "48 hours in Lisbon", host: "youtube.com", set: video)
        add("photos/sardines.jpg", minutes: 40, app: "Safari", bundle: "com.apple.Safari", title: "48 hours in Lisbon", host: "youtube.com", set: video)
        add("map.webp", minutes: 125, app: "Maps", bundle: "com.apple.Maps", title: "12 min walk", set: walk)
        try? JSONEncoder().encode(items).write(to: folder.appendingPathComponent("items.json"))
    }
}

private struct MadeUpPage: View {
    var paid = false

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                Text("Orders").font(.system(size: 30, weight: .bold))
                Spacer()
                Text("New order").fontWeight(.semibold).foregroundStyle(.white)
                    .frame(width: 120, height: 40).background(.blue, in: .rect(cornerRadius: 10))
            }
            ForEach(0..<6) { row in
                HStack {
                    Text("#10\(42 + row)").frame(width: 200, alignment: .leading)
                    Text(["anna@marigold.test", "ben@marigold.test", "cleo@marigold.test"][row % 3])
                    Spacer()
                    Text(paid || row > 2 ? "Paid" : "Open").foregroundStyle(paid || row > 2 ? .green : .orange)
                }
                .padding(.vertical, 4)
                Divider()
            }
            Spacer(minLength: 0)
        }
        .font(.system(size: 16))
        .padding(34)
        .foregroundStyle(.black)
        .background(.white)
        .environment(\.colorScheme, .light)
    }
}

private struct MadeUpTerminal: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("$ make release")
            Text("error: no such module ‘Harbour’").foregroundStyle(.red)
            Text("  --> Sources/App/main.swift:3:8").foregroundStyle(.secondary)
            Text("make: *** [release] Error 1")
        }
        .font(.system(size: 16).monospaced())
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(.black)
        .environment(\.colorScheme, .dark)
    }
}

private struct MadeUpPhoto: View {
    var body: some View {
        LinearGradient(colors: [.orange, .pink, .indigo], startPoint: .top, endPoint: .bottom)
            .overlay(alignment: .center) { Circle().fill(.yellow.gradient).frame(width: 120) }
            .overlay(alignment: .bottom) { Ellipse().fill(.black.opacity(0.7)).frame(height: 130).offset(y: 50) }
    }
}
#endif
