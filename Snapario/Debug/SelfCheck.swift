import Observation
import SnaparioCore
import SwiftUI

extension View {
    /// Marks a control so the click-through check can find it and click it. Nothing in a
    /// release build.
    func checkpoint(_ name: String) -> some View {
        #if DEBUG
        background(Checkpoint(name: name))
        #else
        self
        #endif
    }
}

#if DEBUG
import AVKit
import ScreenCaptureKit
import UniformTypeIdentifiers

private struct Checkpoint: NSViewRepresentable {
    let name: String

    func makeNSView(context: Context) -> NSView { Mark() }

    func updateNSView(_ view: NSView, context: Context) {
        SelfCheck.marks.setObject(name as NSString, forKey: view)
    }

    private final class Mark: NSView {
        override func hitTest(_ point: NSPoint) -> NSView? { nil }
    }
}

/// Clicks through the app the way a person would and says what broke. `Tools/check.sh` runs
/// it. It keeps to itself: a made-up shelf in a temporary folder, its own clipboard, no
/// shortcuts or watched folders, and it captures and records only a test window of its own.
final class SelfCheck {
    static let isOn = ProcessInfo.processInfo.environment["SNAPARIO_CHECK"] != nil
    static let folder = FileManager.default.temporaryDirectory.appendingPathComponent("snapario-check-\(UUID().uuidString)", isDirectory: true)
    /// The marked controls now in some window.
    static let marks = NSMapTable<NSView, NSString>.weakToStrongObjects()

    /// More sets than one screenful, so the list has to load as it goes.
    private static let olderCount = 80

    private let store: ShelfStore
    private let panel: ShelfPanel
    private let capture: AreaCapture
    private let menuBarTitle: () -> String
    private var failures = 0

    init(store: ShelfStore, panel: ShelfPanel, capture: AreaCapture, menuBarTitle: @escaping () -> String) {
        self.store = store
        self.panel = panel
        self.capture = capture
        self.menuBarTitle = menuBarTitle
    }

    /// Writes the made-up shelf the check starts from. Called before the store reads it.
    static func seed() {
        try? FileManager.default.removeItem(at: folder)
        let pictures = folder.appendingPathComponent("Captures", isDirectory: true)
        try? FileManager.default.createDirectory(at: pictures, withIntermediateDirectories: true)
        let now = Date()
        // The newest two arrived just now; the rest, far enough apart to be a set each, are older.
        let items = (0..<(olderCount + 2)).map { index in
            let url = pictures.appendingPathComponent("\(index).png")
            try? picture(wide: index % 3 == 0).write(to: url)
            let age = index < 2 ? Double(index) * 60 : 3600 + Double(index) * 25 * 60
            var item = ShelfItem(url: url, kind: .image, source: .snapario, createdAt: now - age, ownsFile: true)
            item.title = "Made-up capture \(index)"
            // The name that once pushed the whole shelf out of shape.
            if index == 0 {
                item.title = String(repeating: "A very long name for a capture ", count: 4)
                item.sourceHost = "an-extremely-long-made-up-subdomain-for-the-layout-check.trycloudflare.example"
            }
            return item
        }
        try? JSONEncoder().encode(items).write(to: folder.appendingPathComponent("items.json"))
    }

    private static func picture(wide: Bool) -> Data {
        let size = wide ? CGSize(width: 900, height: 300) : CGSize(width: 600, height: 460)
        let image = NSImage(size: size, flipped: false) { rect in
            NSColor.darkGray.setFill()
            rect.fill()
            NSColor.systemIndigo.setFill()
            NSRect(x: 30, y: 30, width: rect.width / 2, height: 24).fill()
            if !wide {
                let legend = NSAttributedString(string: "marigold.test", attributes: [
                    .foregroundColor: NSColor.white, .font: NSFont.systemFont(ofSize: 44, weight: .semibold)
                ])
                legend.draw(at: NSPoint(x: 55, y: 120))
            }
            return true
        }
        return image.tiffRepresentation.flatMap(NSBitmapImageRep.init(data:))?.representation(using: .png, properties: [:]) ?? Data()
    }

    func run() async {
        if ProcessInfo.processInfo.environment["SNAPARIO_CHECK"] == "store" {
            store.onNewItem = nil
            checkBatch()
            checkBoard()
            await checkFrames()
            await checkStyles()
            checkEditorTools()
            await checkProjects()
            finish()
        }
        await pause(1.5)
        if ProcessInfo.processInfo.environment["SNAPARIO_CHECK"] == "video" {
            let card = Card()
            capture.onlyWindow = card.asAppWindow
            await recordingLands(card)
            finish()
        }
        let isolationOnly = ProcessInfo.processInfo.environment["SNAPARIO_CHECK"] == "isolation"
        if !isolationOnly {
            await shelfKeepsItsShape()
            await selectionAndCrop()
            await longListLoadsAsItGoes()
        }
        await isolation()
        let card = Card()
        capture.onlyWindow = card.asAppWindow
        if !isolationOnly {
            await captureLands(card)
            await recordingLands(card)
        }
        await selectionBarCancels()
        await clickTakesWhatIsUnderIt(card)
        await markButtonMarksAndEscapeDrops(card)
        await markedAreaKeepsTheMoment(card)
        await markedWindowStaysOnTarget(card)
        if !isolationOnly { await hideButtonHides() }
        card.window.orderOut(nil)
        finish()
    }

    private func finish() -> Never {
        print(failures == 0 ? "All checks passed." : "\(failures) checks failed.")
        fflush(stdout)
        try? FileManager.default.removeItem(at: Self.folder)
        NSPasteboard.shelf.clearContents()
        exit(failures == 0 ? 0 : 1)
    }

    // MARK: Scenarios

    private func shelfKeepsItsShape() async {
        panel.show(asked: true)
        await pause(1)
        expect(!pictures.isEmpty, "the shelf shows pictures")
        expect(picturesInsideGlass, "a very long name leaves every picture inside the shelf")
        expect(panel.screen.map { $0.visibleFrame.contains(panel.frame) } == true, "the shelf is wholly on screen")
    }

    private func selectionAndCrop() async {
        let ids = pictures.compactMap(\.id).prefix(2)
        guard ids.count == 2, let first = ids.first, let item = store.item(first) else {
            return expect(false, "two recent thumbnails are visible")
        }
        for id in ids {
            guard let view = CellMarker.view(of: id, in: panel) else { continue }
            let point = view.convert(NSPoint(x: view.bounds.midX, y: view.bounds.midY), to: nil)
            mouse(.leftMouseDown, at: point, in: panel, with: .command)
            mouse(.leftMouseUp, at: point, in: panel, with: .command)
            await pause(0.35)
        }
        expect(store.selected == Array(ids), "command-click keeps both picks in order")
        expect(picturesInsideGlass, "the selection strip fits the shelf")
        store.selected = []
        store.onPreview?(item)
        await pause(0.5)
        guard let preview = NSApp.windows.first(where: { $0 !== panel && $0 is NSPanel && $0.isVisible && $0.title == item.outgoingTitle }) else {
            return expect(false, "quick preview opens")
        }
        let count = store.items.count
        let middle = NSPoint(x: preview.frame.width / 2, y: preview.frame.height / 2)
        expect(await click("crop"), "the preview has a crop tool")
        await drag(in: preview, from: middle, to: NSPoint(x: middle.x + 120, y: middle.y + 55))
        expect(await click("saveCrop"), "a crop can be saved")
        expect(await wait { store.items.count > count }, "the crop lands as a new image")
        expect(FileManager.default.fileExists(atPath: item.url.path), "the original remains after cropping")
        press(" ", code: Key.space, in: preview)
        expect(await wait { !preview.isVisible }, "Space closes quick preview")
        if preview.isVisible { preview.close() }
        if store.items.count > count { store.remove(Array(store.items.dropFirst(count)).map(\.id)) }
        await pause(0.4)
    }

    private func longListLoadsAsItGoes() async {
        await pause(1.5)
        expect(!pictures.isEmpty && pictures.count < 30, "a long list loads only what is in view (\(pictures.count) of \(Self.olderCount + 2) loaded)")
        expect(picturesInsideGlass, "the long list's pictures are inside the shelf")
        expect(eachPictureCanBePickedUp, "each picture in the long list can be dragged by itself")
        expect(dragSurfaces.allSatisfy { row in
            let areas = row.trackingAreas.filter { $0.options.contains(.mouseMoved) }
            return !areas.isEmpty && areas.allSatisfy { area in
                let tracked = area.options.contains(.inVisibleRect) ? row.visibleRect : area.rect
                return tracked.isEmpty || row.bounds.contains(tracked)
            }
        }, "scrolling cannot leave one row tracking the pointer over another")

        let rows = dragSurfaces.filter { !$0.visibleRect.isEmpty }
        func point(at row: DragSurfaceView) {
            let rect = row.visibleRect
            row.updateHover(at: row.convert(NSPoint(x: rect.midX, y: rect.midY), to: nil))
        }
        if let first = rows.first, let last = rows.last, first !== last {
            point(at: first)
            expect(first.hover != .outside, "the pointer highlights a row before scrolling")
            panel.scrolling = true
            point(at: last)
            expect(rows.allSatisfy { $0.hover == .outside }, "passing rows stay unhighlighted while scrolling")
            panel.scrolling = false
            point(at: first)
            point(at: last)
            expect(rows.filter { $0.hover != .outside } == [last], "only the latest row keeps hover after scrolling")
            panel.hoveredRow = nil
        } else {
            expect(false, "two rows are visible for the scroll check")
        }

        // Grouping sets of one moves their pictures into one grid.
        let picked = Array(store.items.sorted { $0.createdAt > $1.createdAt }.prefix(6))
        store.group(picked, together: true)
        await pause(0.5)
        expect(picked.allSatisfy { CellMarker.view(of: $0.id, in: panel) != nil }, "regrouped pictures can each be pointed at")
        store.group(picked, together: false)
        await pause(0.5)
    }

    /// Runs on the same disposable shelf without needing a visible screen.
    private func checkBatch() {
        guard let image = NSBitmapImageRep(data: Self.picture(wide: true))?.cgImage else {
            return expect(false, "batch fixture renders")
        }
        let board = NSPasteboard.shelf.changeCount
        let shot = Shot(image: image, scale: 1)
        let batch = UUID()
        var ids: [UUID] = []
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let view = SelectionView(frame: bounds)
        let window = NSWindow(contentRect: bounds, styleMask: .borderless, backing: .buffered, defer: false)
        window.contentView = view
        view.still = NSView(frame: bounds)
        let frames = [30, 180].map { CGRect(x: $0, y: 30, width: 100, height: 42) }
        view.boxes = frames.map { ScreenBox($0, .surface) }
        let collection = view.state.batch
        var chosen: [CGRect] = []
        view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {},
            marking: { _ in }, picture: { _ in nil }, done: { _, _ in },
            collect: { collection.collecting = $0 }, finishBatch: { chosen = collection.picks.items.map(\.rect) })
        // Direct delivery to an offscreen view leaves the user's keyboard and mouse alone.
        func event(_ type: NSEvent.EventType, _ point: CGPoint, _ flags: NSEvent.ModifierFlags = []) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: CGPoint(x: point.x, y: bounds.height - point.y),
                modifierFlags: flags, timestamp: 0, windowNumber: window.windowNumber,
                context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
        }
        for (index, frame) in frames.enumerated() {
            let point = CGPoint(x: frame.midX, y: frame.midY)
            view.mouseDown(with: event(.leftMouseDown, point, index == 0 ? .shift : []))
            view.mouseUp(with: event(.leftMouseUp, point, index == 0 ? .shift : []))
        }
        view.keyDown(with: NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0,
            windowNumber: window.windowNumber, context: nil, characters: "\r", charactersIgnoringModifiers: "\r",
            isARepeat: false, keyCode: Key.returns.min()!)!)
        expect(chosen == frames, "Shift-click, click and Return keep the exact two outlines")
        for frame in chosen {
            guard let part = shot.cut(frame, height: CGFloat(image.height)),
                  let id = store.addCapture(Capture(image: part.image, scale: 1, area: frame, windowID: nil,
                                                    marks: [], batch: batch), window: nil, hold: false) else {
                return expect(false, "batch crop succeeds")
            }
            ids.append(id)
        }
        let set = store.sets.first { $0.items.first?.setID == batch }
        expect(set?.items.map(\.id) == ids, "one freeze keeps separate files in click order")
        // A fast drag can stop before the frozen picture has been analysed.
        view.boxes = []
        let start = CGPoint(x: 18, y: 18), end = CGPoint(x: 148, y: 90)
        let balanced = frames[0].insetBy(dx: -12, dy: -12)
        view.mouseDown(with: event(.leftMouseDown, start))
        view.mouseDragged(with: event(.leftMouseDragged, end))
        view.boxes = frames.map { ScreenBox($0, .surface) }
        expect(view.state.area == balanced && view.state.fit?.held == frames[0], "late detection balances a still drag")
        view.flagsChanged(with: event(.leftMouseDragged, end, .command))
        expect(view.state.fit == nil && view.state.area == CGRect(from: start, to: end), "Command lets the frame go back to the hand")
        view.flagsChanged(with: event(.leftMouseDragged, end))
        view.mouseUp(with: event(.leftMouseUp, end))
        expect(collection.picks.items.last?.rect == balanced && view.state.area == nil, "release keeps the fitted crop")
        expect(NSPasteboard.shelf.changeCount == board, "collecting a batch preserves the clipboard")
    }

    private func checkBoard() {
        guard var first = store.items.first, var last = store.items.dropFirst().first else {
            return expect(false, "board fixtures exist")
        }
        for item in [first, last] {
            guard let image = Upright.image(at: item.url) else { return expect(false, "board opens the image") }
            if item.id == first.id { first.pixelWidth = image.width; first.pixelHeight = image.height }
            else { last.pixelWidth = image.width; last.pixelHeight = image.height }
        }
        var request = PictureBoard.Request(items: [first, first], mode: .changes, gap: 12, paper: .light)
        expect(PictureBoard.render(request)?.changes == 0, "identical frames have no highlighted changes")
        var mark = Marker(CGRect(x: 30, y: 10, width: 32, height: 18),
                          on: CGRect(x: 0, y: 0, width: 100, height: 42), cornerRadius: 8)
        let rendered = Marker.Style.allCases.compactMap { style -> Data? in
            mark.style = style
            request.items[0].markers = [mark]
            guard let result = PictureBoard.render(request), (result.changes ?? 0) > 0 else { return nil }
            return result.image.dataProvider?.data as Data?
        }
        expect(Set(rendered).count == Marker.Style.allCases.count, "each annotation style produces a different export")
        first.hidden = [HiddenArea(x: 0, y: 0, width: 1, height: 1, standIn: "Hidden")]
        request.items[0] = first
        expect((PictureBoard.render(request)?.changes ?? 0) > 0, "comparison sees the covered result")
        request.items[1] = last
        request.mode = .column
        request.items[0].pixelHeight = nil
        let made = PictureBoard.render(request)
        expect(made?.image.height == (first.pixelHeight ?? 0) + (last.pixelHeight ?? 0) + request.gap * 3,
               "the saved stack contains both pictures and equal gaps")
        request.items[0].awaitingCheck = true
        expect(PictureBoard.render(request) == nil, "a pending privacy check blocks the whole composition")
    }

    private func checkEditorTools() {
        guard let item = store.items.last else { return expect(false, "editor fixture exists") }
        let size = CGSize(width: 600, height: 460)
        let point = CGPoint(x: 260, y: 180)
        let model = MarkupModel(item: item, store: store)
        model.tool = .arrow
        model.click(at: point, in: size)
        expect(model.markers.last?.style == .arrow && model.editing == model.markers.last?.id,
               "An arrow opens its note as it is placed")
        let arrow = model.markers.last
        model.tool = .crop
        model.endCrop()
        expect(model.tool == .arrow, "Canceling a crop restores the tool that was in use")
        model.tool = .mark
        expect(model.markers.last == arrow, "Picking Mark leaves the previous arrow alone")
        model.undo()
        let (markers, hidden) = (model.markers, model.hidden)
        for tool in [MarkupModel.Tool.hide, .crop, .background] {
            model.tool = tool
            model.click(at: point, in: size)
            expect(model.markers == markers && model.hidden == hidden && model.editing == nil, "A bare click with \(tool) changes nothing")
        }
        let box = ScreenBox(CGRect(x: 200, y: 120, width: 130, height: 75), .surface)
        let other = ScreenBox(CGRect(x: 400, y: 300, width: 120, height: 60), .surface)
        model.learn([box, other], at: size)
        model.tool = .mark
        model.click(at: point, in: size)
        let boxed = model.markers.last
        expect(boxed?.width != nil && model.editing == boxed?.id, "Clicking a thing boxes it and opens its note")
        let count = model.markers.count
        model.editing = nil
        model.click(at: point, in: size)
        expect(model.markers.count == count && model.editing == boxed?.id,
               "A second click on the same thing writes about its box, not a second one")
        model.toggleHighlight()
        expect(model.markers.last?.style == .highlight, "Highlight changes the box whose note is open")
        if let id = model.editing { model.text(of: id).wrappedValue = "Here" }
        model.click(at: CGPoint(x: 460, y: 330), in: size)
        expect(model.markers.count == count + 1 && model.editing == model.markers.last?.id && model.markers[count - 1].note == "Here",
               "With a note open, a click on the next thing marks it and keeps the words")
        let bare = CGPoint(x: 40, y: 430)
        model.click(at: bare, in: size)
        expect(model.editing == nil && model.markers.count == count + 1, "A click on a bare spot only closes the open note")
        model.click(at: bare, in: size)
        expect(model.editing == model.markers.last?.id && model.markers.count == count + 2, "A bare spot gets a note of its own")
        _ = model.endNote(on: Key.escape)
        expect(model.markers.count == count + 1, "Escape drops a spot that has no words")
        model.tool = .arrow
        model.click(at: bare, in: size)
        model.undo()
        expect(model.markers.count == count + 1 && model.editing == nil, "Undo takes back an arrow just placed")
        model.tool = .hide
        model.click(at: point, in: size)
        expect(model.hidden.covered.count == hidden.covered.count + 1, "Clicking a thing with Hide covers it")
        model.hidden = hidden
        model.save()
        checkLooks(model)
    }

    /// Prevents a capture of one terminal tab being filed under the project of another.
    private func checkProjects() async {
        let files = FileManager.default
        let root = ProjectFolders.roots[0], worktree = Self.folder.appendingPathComponent("elsewhere/fix")
        for folder in ["marigold.test/web", "harbour.test/.git/worktrees/fix"].map(root.appendingPathComponent) + [worktree] {
            try? files.createDirectory(at: folder, withIntermediateDirectories: true)
        }
        try? "gitdir: \(root.path)/harbour.test/.git/worktrees/fix\n".write(to: worktree.appendingPathComponent(".git"), atomically: true, encoding: .utf8)
        let marigold = root.path + "/marigold.test/web", harbour = worktree.path
        func placed(_ title: String, in folders: [String?]) async -> String? {
            guard let id = store.items.first(where: { $0.title == title })?.id else { return "no such capture" }
            store.update(id) { ($0.project, $0.projectFrom) = (nil, nil) }
            await store.placeCaptured(id, windowTitle: "zsh", folders: folders)
            return store.item(id)?.project
        }
        let plain = "Made-up capture 3", worded = "Made-up capture 1"
        expect(await placed(plain, in: [harbour]) == "harbour.test", "a tab in a worktree gives its repository's project")
        expect(await placed(plain, in: [marigold, harbour]) == nil, "with two tabs that may be in front, a capture is in neither project")
        expect(await placed(worded, in: [marigold, harbour]) == "marigold.test", "the picture tells which of two tabs it is of")
        // The name of a tab behind is in the picture as well.
        expect(await placed(worded, in: [NSHomeDirectory(), marigold]) == nil, "a tab in no project does not take the project of another")
        expect(await placed(worded, in: [harbour]) == "harbour.test", "the tab in front counts for more than a word in the picture")
    }

    /// Changing the background in the editor: kept at once, and one step to undo.
    private func checkLooks(_ model: MarkupModel) {
        let before = store.item(model.item.id)?.frame
        model.look = model.look.on(.ember)
        for share in stride(from: CGFloat(0.1), to: 0.3, by: 0.02) { model.look.insetShare = share }
        model.keepLook()
        let dragged = store.item(model.item.id)?.frame
        expect(dragged?.background == .ember && dragged?.insetShare == model.look.insetShare, "A background picked in the editor is kept without applying it")
        model.undo()
        expect(store.item(model.item.id)?.frame == before && model.look == before ?? CaptureFrame(),
               "One Undo takes back the background and the slider drag with it")
    }

    private func checkFrames() async {
        guard var item = store.items.first, let original = try? Data(contentsOf: item.url),
              let image = Upright.image(at: item.url) else { return expect(false, "frame fixture opens") }
        let size = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let model = MarkupModel(item: item, store: store)
        var style = CaptureFrame(.studio)
        style.footer = false
        model.look = style
        model.keepLook()
        expect(ShelfDisk.items().first(where: { $0.id == item.id })?.frame == style, "framing survives a shelf reload")
        model.undo()
        expect(store.item(item.id)?.frame == item.frame, "Undo restores a legacy capture with no frame")
        model.look = style
        model.keepLook()
        item.frame = style
        let box = CGRect(x: 60, y: 50, width: 110, height: 48)
        item.markers = [Marker(box, on: size, cornerRadius: 9)]
        // A mosaic intentionally randomises its colours on every export. Use
        // a deterministic blur over part of the coloured bar for exact alignment.
        var cover = HiddenArea(x: 0.3, y: 0.65, width: 0.45, height: 0.3)
        cover.blur = true
        item.hidden = [cover]
        let options = Annotator.Options(context: true, shrink: false, presentation: true)
        guard let shared = Annotator.render(item, options)?.0,
              let clean = Annotator.render(item, .agent)?.0 else { return expect(false, "frame renders") }
        let offset = (shared.width - image.width) / 2
        expect(offset > 0 && shared.height == image.height + 2 * offset, "sharing adds an even frame without a footer")
        expect(clean.width == image.width && clean.height == image.height, "agent omits the background and strip")
        let stage = Annotator.stage(item, options)
        let place = stage.map { $0.place.applying(CGAffineTransform(scaleX: CGFloat($0.image.width), y: CGFloat($0.image.height))) }
        expect(place.map { abs($0.minX - CGFloat(offset)) < 0.5 && abs($0.minY - CGFloat(offset)) < 0.5
            && abs($0.width - size.width) < 0.5 && abs($0.height - size.height) < 0.5 } == true,
               "the editor knows where the picture lies on its background")
        let corner = CGRect(x: 0, y: 0, width: offset / 2, height: offset / 2)
        expect(stage?.image.cropping(to: corner)?.rgbaBytes(width: 8, height: 8) == shared.cropping(to: corner)?.rgbaBytes(width: 8, height: 8),
               "marks leave the background as it was")
        let aligned = shared.cropping(to: size.offsetBy(dx: CGFloat(offset), dy: CGFloat(offset)))
        let expected = clean.rgbaBytes(width: clean.width, height: clean.height)
        expect(aligned?.rgbaBytes(width: clean.width, height: clean.height) == expected, "frame preserves every covered and marked pixel")
        expect(expected != image.rgbaBytes(width: image.width, height: image.height), "covers and marks are drawn on the agent copy")
        for type in [UTType.png, UTType.jpeg] {
            let bytes = shared.encoded(as: type)
            let decoded = bytes.flatMap { CGImageSourceCreateWithData($0 as CFData, nil) }
            expect(decoded.flatMap { CGImageSourceGetType($0) as String? } == type.identifier, "Save As encodes a real \(type.identifier)")
        }
        let revision = NSPasteboard.shelf.changeCount
        store.copyForAgent(item.id)
        let copied = await wait { NSPasteboard.shelf.changeCount != revision && store.clipboard.forAgent }
        let clipboard = NSPasteboard.shelf.data(forType: .png).flatMap(NSBitmapImageRep.init(data:))
        expect(copied && clipboard?.pixelsWide == image.width, "Copy for Agent bypasses a saved Studio frame")
        store.copyForAgent(item.id)
        let newer = UUID().uuidString
        NSPasteboard.shelf.clearContents()
        NSPasteboard.shelf.setString(newer, forType: .string)
        await pause(0.35)
        expect(NSPasteboard.shelf.string(forType: .string) == newer, "delayed agent export preserves a newer clipboard copy")
        expect((try? Data(contentsOf: item.url)) == original, "style, undo and export leave original PNG bytes unchanged")
        item.awaitingCheck = true
        expect(Annotator.render(item, .agent) == nil && Annotator.render(item, options) == nil, "both exports wait for privacy checks")
    }

    private func checkStyles() async {
        let library = StyleLibrary.shared
        guard var first = store.items.first, let second = store.items.dropFirst().first,
              let original = Upright.image(at: first.url),
              let asset = await library.load(second.url, logo: false),
              let logo = await library.load(first.url, logo: true) else {
            return expect(false, "sample assets import")
        }
        var design = CaptureFrame(.custom)
        design.wallpaper = asset
        design.watermark = logo
        design.blur = 0.02
        design.canvas = .custom
        design.customSize = CGSize(width: 720, height: 480)
        design.footer = true
        library.save(design, named: "Example")
        library.setDefault(design, for: .window)
        let loaded = StyleLibrary(folder: Self.folder)
        expect(loaded.presets.first?.frame == design && loaded.defaultFrame(for: .window) == design,
               "custom presets and defaults survive restart")
        let fixture = Capture(image: original, scale: 1, area: .zero, windowID: 1, marks: [])
        expect(loaded.frame(for: fixture) == design, "window default is used at capture time")
        let ids = [first.id, second.id]
        expect(store.applyStyle(design, to: ids) && ids.allSatisfy { store.item($0)?.frame == design },
               "a design applies to all picked pictures")
        expect(!store.applyStyle(CaptureFrame(), to: [first.id, UUID()]) && store.item(first.id)?.frame == design,
               "a stale selection cannot restyle part of a group")
        first.frame = design
        let made = Annotator.render(first, ShelfExports.options)?.0
        expect(made?.width == 720 && made?.height == 480, "fixed dimensions include the footer")
        let agent = Annotator.render(first, .agent)?.0
        expect(agent?.rgbaBytes(width: 128, height: 80) == original.rgbaBytes(width: 128, height: 80),
               "custom background, blur, logo and canvas stay out of agent pixels")
        first.frame?.watermark = UUID()
        expect(Annotator.render(first, ShelfExports.options) == nil, "a missing logo cannot silently produce an unbranded export")
        first.frame?.watermark = nil
        first.frame?.wallpaper = UUID()
        expect(Annotator.render(first, ShelfExports.options) == nil, "a missing custom wallpaper cannot export a different background")
        first.frame = CaptureFrame(.desktop)
        first.desktopImage = asset
        let options = await ShelfExports.presentation(for: first)
        expect(options.wallpaper != nil, "saved desktop resolves without a live display")
        first.frame = CaptureFrame(.transparent)
        first.frame?.footer = false
        first.frame?.shadow = false
        let alpha = Annotator.render(first, ShelfExports.options)?.0.rgbaBytes(width: 100, height: 100)
        expect(alpha?[3] == 0 && alpha?[(50 * 100 + 50) * 4 + 3] == 255, "transparent padding keeps the subject opaque")
        var device = CaptureFrame(.transparent)
        device.device = true
        device.padding = .compact
        if let page = WindowFrame(original, frame: device).compose(wallpaper: nil, logo: nil, strip: nil),
           let pixels = page.rgbaBytes(width: page.width, height: page.height) {
            let bottom = ((page.height - 1) * page.width + page.width / 2) * 4
            expect(pixels[bottom + 3] <= 1, "the device shadow fades out before the canvas cuts it off")
        } else { expect(false, "device frame renders") }
        first.frame = CaptureFrame(.solid)
        first.frame?.color = 0xfff8ef
        first.frame?.footer = true
        first.frame?.shadow = false
        first.frame?.canvas = .custom
        first.frame?.customSize = CGSize(width: 960, height: 600)
        first.title = "Example"
        first.sourceHost = nil
        first.sourceBundleID = nil
        var presentation = ShelfExports.options
        presentation.branding = true
        presentation.blendStrip = true
        if let page = Annotator.render(first, presentation)?.0, let pixels = page.rgbaBytes(width: 960, height: 600) {
            let bottom = 599 * 960 * 4
            expect(abs(Int(pixels[bottom]) - Int(pixels[0])) < 3 && pixels[bottom] > 240,
                   "the background continues behind the source and logo")
            // On a left-aligned strip only the end of the metadata row may change.
            func inlineCredit(_ signed: [UInt8]?, _ plain: [UInt8]?) -> Bool {
                guard let signed, let plain else { return false }
                var added = CGRect.null, source = CGRect.null, orange = CGRect.null
                // The footer starts under the picture, wherever the canvas puts it.
                let below = (300..<600).first { plain[($0 * 960 + 480) * 4] == plain[0] } ?? 510
                for y in below..<600 {
                    let row = y * 960 * 4
                    for x in 0..<960 {
                        let i = row + x * 4
                        let pixel = CGRect(x: x, y: y, width: 1, height: 1)
                        if signed[i] != plain[i] || signed[i + 1] != plain[i + 1] {
                            added = added.union(pixel)
                            if signed[i] > 208 && (50...135).contains(signed[i + 1]) && signed[i + 2] < 95 {
                                orange = orange.union(pixel)
                            }
                        }
                        if plain[i] != plain[row] { source = source.union(pixel) }
                    }
                }
                // Compare the line, allowing the p to descend below the digits.
                guard !added.isNull, !source.isNull, added.midY > source.midY, added.midY <= source.maxY else { return false }
                let rowEnd = (Int(source.midY)..<Int(source.maxY)).compactMap { y in
                    let row = y * 960 * 4
                    return (0..<960).last { plain[row + $0 * 4] != plain[row] }
                }.max()
                guard let rowEnd else { return false }
                let gap = added.minX - CGFloat(rowEnd)
                return gap > 0 && gap <= added.height && !orange.isNull && orange.midY < added.midY
            }
            presentation.branding = false
            let unsigned = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
            expect(inlineCredit(pixels, unsigned), "dark credit follows the time and keeps the orange dot on a light frame")
            first.frame?.color = 0x18202d
            let night = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
            presentation.branding = true
            let signedNight = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
            expect(inlineCredit(signedNight, night), "light credit follows the time and keeps the orange dot on a dark frame")
            let narrow = CaptureFrame(.adaptive)
            let details = ["Title", String(repeating: "1234567890", count: 8)]
            func height(branding: Bool) -> CGFloat {
                CaptureStrip(details, source: nil, frame: narrow, width: 250, noteSize: 20,
                             branding: branding, inset: 20).height
            }
            expect(height(branding: true) == height(branding: false), "a narrow capture never gets a third row")
            first.frame?.color = 0xfff8ef
            presentation.branding = false
            presentation.blendStrip = false
            let separate = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
            expect((separate?[bottom] ?? 255) < 80, "the separate strip remains available on light backgrounds")
        } else { expect(false, "integrated footer renders") }
        // The footer must switch away from the browser even when the icon arrives late.
        first.sourceHost = "example.test"
        first.sourceBundleID = "com.apple.Safari"
        first.pageURL = "https://example.test/"
        presentation.blendStrip = true
        let browser = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
        var noStrip = first
        noStrip.frame?.background = .adaptive
        noStrip.frame?.footer = false
        noStrip.sourceBundleID = nil
        let plain = Annotator.render(noStrip, presentation)?.0.rgbaBytes(width: 96, height: 60)
        let icons = Self.folder.appendingPathComponent("Favicons")
        try? FileManager.default.createDirectory(at: icons, withIntermediateDirectories: true)
        let file = icons.appendingPathComponent("example.test")
        let dotPositions = Array(stride(from: 6, to: 26, by: 2))
        if let icon = CGContext.rgba(32, 32) {
            icon.setFillColor(CGColor(srgbRed: 1, green: 0, blue: 1, alpha: 1))
            icon.fill(CGRect(x: 0, y: 0, width: 32, height: 32))
            // Keep one-pixel dots clear of the rounded corners.
            icon.setFillColor(CGColor(gray: 0, alpha: 1))
            for n in dotPositions {
                icon.fill(CGRect(x: n, y: n, width: 1, height: 1))
            }
            _ = icon.makeImage()?.writePNG(to: file)
        }
        let website = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
        let favicon = website.map { bytes in
            (300..<600).contains { y in (0..<140).contains { x in
                let i = (y * 960 + x) * 4
                return bytes[i] > 230 && bytes[i + 1] < 30 && bytes[i + 2] > 230
            } }
        }
        expect(browser != nil && website != browser && favicon == true, "cached favicon replaces the browser in exported pixels")
        // A footer that fits the frame's bottom margin adds no height, so the margin below matches the one above.
        var spacious = CaptureFrame(.solid)
        spacious.insetShare = 0.4
        let size = CGSize(width: original.width, height: original.height)
        let icon = CaptureStrip.SourceIcon(appBundleID: nil, favicon: NSImage(contentsOf: file))
        if let plan = spacious.layout(for: size) {
            let strip = CaptureStrip(["Sample", "10:13"], source: icon, frame: spacious, width: plan.size.width,
                                     noteSize: 22, branding: true, inset: plan.gap)
            let page = WindowFrame(original, frame: spacious).compose(wallpaper: nil, logo: nil, strip: strip)
            let band = Int(plan.gap + strip.height)
            if let page, let bytes = page.rgbaBytes(width: page.width, height: page.height) {
                let rows = (0..<band).filter { row in
                    (0..<page.width).contains { x in
                        let i = ((page.height - 1 - row) * page.width + x) * 4
                        return bytes[i] > 230 && bytes[i + 1] < 30 && bytes[i + 2] > 230
                    }
                }
                let above = band - 1 - (rows.last ?? -1)
                expect(strip.height == 0 && page.height == Int(plan.size.height) && abs(above - (rows.first ?? -1)) <= 2,
                       "a footer that fits the margin adds no height and sits centered in it")
            } else { expect(false, "spacious footer renders") }
        }
        var small = first
        small.frame?.customSize = CGSize(width: 416, height: 202)
        if let page = Annotator.render(small, presentation)?.0, let data = page.rgbaBytes(width: page.width, height: page.height) {
            var dots = 0
            for y in 1..<(page.height - 1) {
                for x in 1..<(page.width - 1) {
                    let i = (y * page.width + x) * 4
                    if data[i] < 5 && [i - 4, i + 4, i - page.width * 4, i + page.width * 4].allSatisfy({
                        data[$0] > 250 && data[$0 + 1] < 5 && data[$0 + 2] > 250
                    }) { dots += 1 }
                }
            }
            expect(dots == dotPositions.count, "a 32px favicon keeps its one-pixel details on a compact export")
        } else { expect(false, "compact favicon renders") }
        let branded = Annotator.render(noStrip, presentation)?.0.rgbaBytes(width: 96, height: 60)
        expect(plain != nil && branded != nil && plain != branded, "Adaptive uses the favicon even with the strip hidden")
        let local = ProjectFolders.roots[0].appendingPathComponent("example.test/frontend/public/app-icon-192.png")
        let iconData = try? Data(contentsOf: file)
        try? Data().write(to: file)
        let corrupt = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
        expect(corrupt == browser, "a broken favicon falls back to the browser")
        try? FileManager.default.createDirectory(at: local.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? iconData?.write(to: local)
        defer { try? FileManager.default.removeItem(at: local) }
        let project = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
        expect(project == website, "a private site can use the icon from its exact local project")
        first.sourceHost = "other.example.test"
        let sibling = Annotator.render(first, presentation)?.0.rgbaBytes(width: 960, height: 600)
        expect(sibling == browser, "a subdomain cannot inherit a different project’s icon")
        store.nextBackground(ids)
        let look = store.item(first.id)?.frame
        store.nextBackground(ids)
        expect(look?.background != store.item(first.id)?.frame?.background &&
               store.item(first.id)?.frame == store.item(second.id)?.frame, "Next Background moves a group on together")
        library.setDefault(nil, for: .window)
        library.cleanUp(items: ShelfDisk.items())
        expect(FileManager.default.fileExists(atPath: library.url(logo).path), "referenced artwork survives cleanup")
    }

    private func captureLands(_ card: Card) async {
        let count = store.items.count
        // macOS lists a new window only after a moment.
        await pause(0.5)
        capture.captureForTesting(window: card.id, bounds: card.bounds)
        guard await wait(until: { store.items.count > count }), let item = store.items.last else {
            return expect(false, "a capture lands on the shelf")
        }
        expect(FileManager.default.fileExists(atPath: item.url.path), "a capture lands on the shelf, with its file")
        expect(NSPasteboard.shelf.pasteboardItems?.isEmpty == false, "the capture is on the clipboard")
        store.remove([item.id])
    }

    private func recordingLands(_ card: Card) async {
        var count = store.items.count
        panel.show(asked: true)
        await pause(0.6)
        expect(await click("shelfVideo"), "the shelf video button can be clicked")
        guard await wait(until: { capture.overlayForTesting != nil }),
              let overlay = capture.overlayForTesting as? SelectionPanel else {
            return expect(false, "the shelf opens the recording picker")
        }
        expect(overlay.selectionView.state.recording, "the shelf opens in video mode")
        let area = card.frame(in: overlay).insetBy(dx: 20, dy: 20)
        await pause(0.5)
        expect(overlay.selectionView.bar?.isHidden == false, "the video picker shows its controls before the mouse moves")
        mouse(.mouseMoved, at: area.origin, in: overlay)
        await pause(0.3)
        await snapshot("video-pick")
        expect(overlay.selectionView.bar?.isHidden == false, "the picker controls remain visible while hovering")
        expect(!panel.isShown, "the shelf is out of the way while choosing what to record")
        let empty = NSPoint(x: 40, y: 180)
        await drag(in: overlay, from: empty, to: empty)
        expect(capture.isSelecting, "clicking empty space keeps the video picker open")
        guard capture.isSelecting else { return }
        await drag(in: overlay, from: area.origin, to: NSPoint(x: area.maxX, y: area.maxY))
        await snapshot("video-ready")
        expect(capture.session?.phase == .ready && !capture.isSelecting, "dragging prepares a video and waits for Start")
        expect(await click("recordStart"), "Start Recording can be clicked")
        expect(await wait { capture.isRecording }, "the recording starts")
        await pause(1.2)
        card.look.turned = true
        await pause(1.3)
        await snapshot("video-running")
        expect(menuBarTitle().contains(":"), "the menu bar shows the time while recording")
        expect(await click("recordStop"), "Stop can be clicked")
        expect(await wait(10) { newRecording(after: count) }, "a stopped recording lands on the shelf")
        card.look.turned = false
        if let item = store.items.last, item.kind == .video {
            expect(await copiedFile() == item.url, "the clipboard points to the saved video")
            await pause(0.5)
            await snapshot("video-saved")
            await playRecording(item)
        }

        // A live highlight used to be a hole through to the app below. Posting a
        // click straight to the picker bypasses the window server's hit testing.
        guard let live = await openSelection() as? SelectionPanel else { return }
        expect(await click("Video"), "Video can be selected from screenshot mode")
        let cardFrame = card.frame(in: live)
        let text = NSPoint(x: cardFrame.midX, y: cardFrame.midY + 25)
        live.selectionView.pointerMoved(to: CGPoint(x: text.x, y: live.frame.height - text.y))
        await pause(0.2)
        expect(live.selectionView.state.target?.window == nil && live.selectionView.state.target != nil,
               "the test points at text inside the window")
        let top = NSWindow.windowNumber(at: live.convertPoint(toScreen: text), belowWindowWithWindowNumber: 0)
        expect(top == live.windowNumber, "a highlighted detail receives clicks instead of the app below")
        await drag(in: live, from: text, to: text)
        guard let ready = NSApp.keyWindow as? RecordingBar, let session = capture.session else {
            return expect(false, "clicking a detail gives the recording controls keyboard focus")
        }
        let picked = session.area.flippedOnMainScreen
        expect(ready.frame.contains(NSPoint(x: picked.midX, y: picked.midY)), "Start appears on the selection")
        press("\u{1B}", code: Key.escape, in: ready)
        guard await wait(until: { capture.session == nil }) else { return expect(false, "Escape clears the selected detail") }

        count = store.items.count
        guard let picker = await openSelection() as? SelectionPanel else { return }
        expect(await click("Video") && picker.selectionView.state.recording, "the capture bar switches to video")
        expect(await click("Window"), "window mode can be picked")
        let frame = card.frame(in: picker)
        // A real mouse move can replace a posted one while the check is running.
        picker.selectionView.pointerMoved(to: CGPoint(x: frame.midX, y: picker.frame.height - frame.midY))
        press("\r", code: 36, in: picker)
        await pause(0.5)
        expect(capture.session?.area == card.bounds, "Return confirms the highlighted window")
        guard let bar = NSApp.keyWindow as? RecordingBar else {
            return expect(false, "a window pick shows the recording controls")
        }
        press("\r", code: 36, in: bar)
        expect(await wait { capture.isRecording }, "Return starts the prepared window recording")
        await pause(2.5)
        capture.session?.stopAsMacOSDoes()
        expect(await wait(10) { newRecording(after: count) }, "one stopped by macOS's own button lands too")

        capture.toggleRecording()
        guard await wait(until: { capture.isSelecting }) else { return expect(false, "the video shortcut opens the picker") }
        capture.toggleRecording(wholeScreen: true)
        await pause(0.4)
        expect(capture.session?.phase == .ready && !capture.isSelecting, "the whole-screen shortcut works inside the picker")
        guard let screenBar = NSApp.windows.first(where: { $0 is RecordingBar && $0.isVisible }) else {
            return expect(false, "the whole screen has a Start button")
        }
        press("\u{1B}", code: Key.escape, in: screenBar)
        expect(await wait { capture.session == nil }, "Escape cancels before recording")

        count = store.items.count
        capture.toggleRecording()
        guard await wait(until: { capture.isSelecting }) else { return expect(false, "the picker reopens after Cancel") }
        expect(await click("Screen"), "the Screen button can be clicked")
        guard capture.session?.phase == .ready else { return expect(false, "Screen waits for Start") }
        capture.toggleRecording()
        expect(await wait { capture.isRecording }, "the shortcut starts a whole-screen recording")
        await pause(1.8)
        capture.toggleRecording()
        expect(await wait(10) { newRecording(after: count) }, "the shortcut stops and saves the whole-screen recording")
    }

    private func playRecording(_ item: ShelfItem) async {
        guard let cell = CellMarker.view(of: item.id, in: panel) else {
            return expect(false, "the saved video is visible on the shelf")
        }
        let point = cell.convert(NSPoint(x: cell.bounds.midX, y: cell.bounds.midY), to: nil)
        let surface = panel.contentView?.hitTest(point) as? DragSurfaceView
        expect(surface?.wouldDragOne(at: point) == true && store.fileURL(for: item) == item.url,
               "a drag on the video picks up its MP4")
        for modifiers: NSEvent.ModifierFlags in [.command, []] {
            mouse(.leftMouseDown, at: point, in: panel, with: modifiers)
            mouse(.leftMouseUp, at: point, in: panel, with: modifiers)
            await pause(0.35)
            if modifiers.contains(.command) {
                expect(store.selected.contains(item.id) && !panel.hasPreview, "Command-click selects a video without playing it")
                store.selected = []
                await pause(0.35)
            }
        }
        guard let window = NSApp.windows.first(where: { $0.isVisible && $0.contentView is AVPlayerView }),
              let player = (window.contentView as? AVPlayerView)?.player else {
            return expect(false, "one click opens the video player")
        }
        expect(await wait { player.currentTime().seconds > 0 }, "the shelf video plays without a second click")
        await snapshot("video-play")
        press("\u{1B}", code: Key.escape, in: window)
        expect(await wait { !panel.hasPreview && player.rate == 0 }, "Escape closes the player and stops playback")
        let frames = await KeyFrames.write(of: item.url, into: Self.folder)
        expect(frames.count >= 2, "the saved video decodes and contains motion")
    }

    private func selectionBarCancels() async {
        capture.begin()
        await pause(0.8)
        await snapshot("selecting")
        expect(await click("Cancel"), "the selection bar is on screen and Cancel can be clicked")
        expect(await wait { !capture.isSelecting }, "Cancel closes the selection")
    }

    /// Only these two test windows enter the frozen screen. A drag must keep the
    /// pink overlap, while a window click must reveal the white card below it.
    private func isolation() async {
        let card = Card()
        card.window.contentView = NSHostingView(rootView:
            RoundedRectangle(cornerRadius: 18, style: .circular).fill(.indigo)
                .frame(width: 180, height: 72).frame(width: 520, height: 220).background(.white))
        capture.onlyWindow = card.asAppWindow
        let overlap = NSWindow(contentRect: NSRect(x: card.window.frame.minX + 30, y: card.window.frame.minY + 40,
                                                  width: 90, height: 130), styleMask: .borderless, backing: .buffered, defer: false)
        overlap.backgroundColor = .systemPink
        overlap.level = .floating
        overlap.orderFrontRegardless()
        capture.testOverlap = CGWindowID(overlap.windowNumber)
        defer { overlap.orderOut(nil); card.window.orderOut(nil); capture.testOverlap = nil }
        await pause(0.5)
        guard let overlay = await openSelection() else { return }
        let rect = card.frame(in: overlay)
        let point = CGPoint(x: rect.midX, y: rect.midY)
        let scale = overlay.backingScaleFactor
        let count = store.items.count
        await highlight(at: point, in: overlay)
        await snapshot("element")
        await drag(in: overlay, from: point, to: point)
        guard await wait(until: { store.items.count == count + 1 }), let item = store.items.last else {
            return expect(false, "the rounded control lands on the shelf")
        }
        keep(item.url, as: "control")
        keep(await copiedFile(), as: "copied-control")
        expect(abs(CGFloat(item.pixelWidth ?? 0) - 180 * scale) <= 3 * scale &&
               colour(in: item.url, at: 0, 0)?.alphaComponent == 0 &&
               colour(in: item.url, at: 90 * scale, 36 * scale)?.alphaComponent == 1,
               "a clicked control keeps its centre and loses the page in its corners")
        guard let batch = await openSelection() else { return }
        let start = CGPoint(x: rect.minX + 4, y: rect.minY + 4)
        let end = CGPoint(x: rect.maxX - 4, y: rect.maxY - 4)
        await drag(in: batch, from: start, to: end, with: [.shift, .command])
        press(" ", code: Key.space, in: batch)
        await pause(0.15)
        mouse(.mouseMoved, at: point, in: batch)
        await pause(0.4)
        await snapshot("window")
        await drag(in: batch, from: point, to: point)
        press("\r", code: 36, in: batch)
        guard await wait(until: { store.items.count == count + 3 }) else {
            return expect(false, "the area and window land together")
        }
        let area = store.items[count + 1], whole = store.items[count + 2]
        keep(area.url, as: "drag")
        keep(whole.url, as: "whole")
        expect(area.capturedWindow == nil && colour(in: area.url, at: 60 * scale, 90 * scale).map { $0.saturationComponent > 0.6 } == true,
               "manual drag keeps the overlapping window")
        expect(whole.capturedWindow == card.id && colour(in: whole.url, at: 60 * scale, 90 * scale).map { $0.saturationComponent < 0.1 } == true,
               "batch window capture excludes the overlap and keeps the window for repeat")

        guard let marked = await openSelection() else { return }
        await highlight(at: point, in: marked)
        await drag(in: marked, from: point, to: point, with: .option)
        guard await wait(until: { capture.isMarking }) else { return expect(false, "Option-click enters marking") }
        await snapshot("isolated-mark")
        expect(await click("Copy"), "a marked element can be copied")
        guard await wait(until: { store.items.count == count + 4 }), let saved = store.items.last else {
            return expect(false, "marked element reaches the shelf")
        }
        expect(saved.capturedWindow == card.id && saved.markers?.count == 1 &&
               colour(in: saved.url, at: 60 * scale, 90 * scale).map { $0.saturationComponent < 0.1 } == true,
               "marking a control keeps its window and excludes the overlap")

        overlap.setFrameOrigin(CGPoint(x: card.window.frame.minX + 104, y: card.window.frame.midY - 14))
        await pause(0.3)
        guard let partlyCovered = await openSelection() else { return }
        await highlight(at: point, in: partlyCovered)
        await snapshot("covered-control")
        await drag(in: partlyCovered, from: point, to: point)
        guard await wait(until: { store.items.count == count + 5 }), let control = store.items.last else {
            return expect(false, "partly covered control reaches the shelf")
        }
        keep(control.url, as: "uncovered")
        expect(colour(in: control.url, at: 0, 0)?.alphaComponent == 0 &&
               abs(CGFloat(control.pixelWidth ?? 0) - 180 * scale) <= 3 * scale &&
               colour(in: control.url, at: 12 * scale, 36 * scale).map { $0.blueComponent > $0.redComponent } == true,
               "a partly covered control comes from its own window")
        overlap.orderOut(nil)
        capture.testOverlap = nil
        var popup = card.asAppWindow
        popup.isOrdinary = false
        capture.onlyWindow = popup
        guard let floating = await openSelection() else { return }
        press(" ", code: Key.space, in: floating)
        await pause(0.2)
        card.window.orderOut(nil)
        await drag(in: floating, from: point, to: point)
        expect(await wait { store.items.count == count + 6 && store.items.last?.capturedWindow == card.id },
               "a popup dismissed after the freeze can still be taken by itself")
    }

    private func clickTakesWhatIsUnderIt(_ card: Card) async {
        let count = store.items.count
        guard let overlay = await openSelection() else { return }
        // Near a corner of the card, clear of its words.
        let corner = NSPoint(x: card.frame(in: overlay).minX + 12, y: card.frame(in: overlay).minY + 12)
        await drag(in: overlay, from: corner, to: corner)
        expect(await wait { !capture.isSelecting && store.items.count > count }, "a click takes what is under it")
    }

    private func markButtonMarksAndEscapeDrops(_ card: Card) async {
        let count = store.items.count
        guard let overlay = await openSelection() else { return }
        expect(await click("Mark"), "Mark can be clicked")
        let area = card.frame(in: overlay).insetBy(dx: 20, dy: 20)
        await drag(in: overlay, from: area.origin, to: NSPoint(x: area.maxX, y: area.maxY))
        expect(await wait { capture.isMarking }, "with Mark on, a pick is held to be marked")
        press("\u{1B}", code: 53, in: overlay)
        let dropped = await wait { !capture.isSelecting }
        await pause(0.5)
        expect(dropped && store.items.count == count, "Escape drops it, and nothing lands")
    }

    /// The screen moves on after the shortcut. The picture must show it as it was, with the
    /// box on what it was drawn around.
    private func markedAreaKeepsTheMoment(_ card: Card) async {
        let count = store.items.count
        NSPasteboard.shelf.clearContents()
        guard let overlay = await openSelection() else { return }
        card.look.turned = true
        await pause(0.8)
        let area = card.frame(in: overlay).insetBy(dx: 20, dy: 20)
        await drag(in: overlay, from: NSPoint(x: area.minX, y: area.maxY), to: NSPoint(x: area.maxX, y: area.minY), with: .option)
        expect(await wait { capture.isMarking }, "⌥ as you let go holds the pick to be marked")
        // A box 100 by 40, 60 in and 50 down from the pick's top left, then a spot to take back.
        await drag(in: overlay, from: NSPoint(x: area.minX + 60, y: area.maxY - 50), to: NSPoint(x: area.minX + 160, y: area.maxY - 90))
        let spot = NSPoint(x: area.minX + 300, y: area.minY + 30)
        await drag(in: overlay, from: spot, to: spot)
        await snapshot("marking")
        press("\u{7F}", code: 51, in: overlay)
        await pause(0.3)
        expect(await click("Copy"), "Copy can be clicked")
        guard await wait(until: { store.items.count > count }), let item = store.items.last else {
            return expect(false, "a marked area lands on the shelf")
        }
        expect(item.markers?.count == 1 && item.markers?.first?.width != nil, "one box is kept, and Backspace took the spot back")
        let scale = overlay.backingScaleFactor
        expect(colour(in: item.url, at: 10 * scale, 10 * scale).map { $0.brightnessComponent > 0.9 } == true, "the picture is of the screen as it was at the shortcut")
        let sent = await copiedFile()
        keep(sent, as: "sent-area")
        expect(sent.flatMap { colour(in: $0, at: 60 * scale, 70 * scale) }.map { $0.saturationComponent > 0.5 } == true, "the copied picture has the box where it was drawn")
        card.look.turned = false
        MarkerEditor.open(store.item(item.id) ?? item, store: store)
        expect(await wait { Windows.shared.hasOpen }, "the notes window opens on a marked picture")
        await pause(1.5)
        await snapshot("notes")
        NSApp.windows.first { $0.isVisible && $0.styleMask.contains(.titled) }?.close()
        _ = await wait { !Windows.shared.hasOpen }
        await pause(0.5)
    }

    private func markedWindowStaysOnTarget(_ card: Card) async {
        let count = store.items.count
        NSPasteboard.shelf.clearContents()
        guard let overlay = await openSelection() else { return }
        card.look.turned = true
        await pause(0.8)
        capture.markForTesting(window: card.asAppWindow)
        expect(await wait { capture.isMarking }, "a picked window can be marked")
        let frame = card.frame(in: overlay)
        await drag(in: overlay, from: NSPoint(x: frame.minX + 60, y: frame.maxY - 50), to: NSPoint(x: frame.minX + 160, y: frame.maxY - 90))
        await snapshot("marking-window")
        // A note typed beside the box: ↩ finishes it, and ↩ again copies.
        press("h", code: 4, in: overlay)
        press("i", code: 34, in: overlay)
        press("\r", code: 36, in: overlay)
        await pause(0.3)
        press("\r", code: 36, in: overlay)
        guard await wait(until: { store.items.count > count }), let item = store.items.last else {
            return expect(false, "a marked window lands on the shelf")
        }
        let scale = overlay.backingScaleFactor
        expect(colour(in: item.url, at: 10 * scale, 10 * scale).map { $0.brightnessComponent > 0.9 } == true, "the window is as it was at the shortcut")
        expect(item.markers?.first?.note == "hi", "the note typed while marking is kept")
        let sent = await copiedFile()
        keep(sent, as: "sent-window")
        let width = sent.flatMap { Upright.pixelSize(at: $0)?.width } ?? 0
        let inset = (CGFloat(width) - frame.width * scale) / 2
        expect(sent.flatMap { colour(in: $0, at: inset + 60 * scale, inset + 70 * scale) }.map { $0.saturationComponent > 0.5 } == true, "its box moves with it onto the wallpaper")
        card.look.turned = false
    }

    private func hideButtonHides() async {
        panel.show(asked: true)
        await pause(0.8)
        expect(await click("hide"), "the close button can be clicked")
        expect(await wait { !panel.isShown }, "the close button hides the shelf")
    }

    // MARK: Looking and clicking

    private func openSelection() async -> NSWindow? {
        capture.begin()
        _ = await wait { capture.overlayForTesting != nil }
        // A busy Mac may not freeze the screen in time. It then opens on the live one, where
        // only windows can be picked, which is not what is checked here.
        for _ in 0..<5 {
            guard let panel = capture.overlayForTesting as? SelectionPanel, panel.selectionView.frozenImage == nil else { break }
            press("\u{1b}", code: Key.escape, in: panel)
            _ = await wait { !capture.isSelecting }
            await pause(1)
            capture.begin()
            _ = await wait { capture.overlayForTesting != nil }
        }
        await pause(0.5)
        expect(capture.overlayForTesting != nil, "the selection opens")
        return capture.overlayForTesting
    }

    /// The file on the check's clipboard, once there is one.
    private func copiedFile() async -> URL? {
        func copied() -> URL? { NSPasteboard.shelf.pasteboardItems?.first?.string(forType: .fileURL).flatMap(URL.init(string:)) }
        _ = await wait(10) { copied() != nil }
        return copied()
    }

    /// The colour of one pixel of a picture file, counted from its top left.
    private func colour(in url: URL, at x: CGFloat, _ y: CGFloat) -> NSColor? {
        (try? Data(contentsOf: url)).flatMap(NSBitmapImageRep.init(data:))?.colorAt(x: Int(x), y: Int(y))?.usingColorSpace(.sRGB)
    }

    /// With SNAPARIO_CHECK_SHOTS=<folder>, a copy of a picture to look at afterwards.
    private func keep(_ file: URL?, as name: String) {
        guard let file, let folder = ProcessInfo.processInfo.environment["SNAPARIO_CHECK_SHOTS"] else { return }
        try? FileManager.default.copyItem(at: file, to: URL(fileURLWithPath: folder).appendingPathComponent("\(name).png"))
    }

    /// With SNAPARIO_CHECK_SHOTS=<folder>, saves how the check's own windows look right now.
    private func snapshot(_ name: String) async {
        guard let folder = ProcessInfo.processInfo.environment["SNAPARIO_CHECK_SHOTS"],
              let content = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true),
              let display = content.displays.first(where: { $0.displayID == CGMainDisplayID() })
        else { return }
        // An application filter also includes a running release with the same bundle ID.
        let own = content.windows.filter { $0.owningApplication?.processID == ProcessInfo.processInfo.processIdentifier }
        let config = SCStreamConfiguration()
        config.width = display.width * 2
        config.height = display.height * 2
        guard let image = try? await SCScreenshotManager.captureImage(
            contentFilter: SCContentFilter(display: display, including: own), configuration: config)
        else { return }
        let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
        try? png?.write(to: URL(fileURLWithPath: folder).appendingPathComponent("\(name).png"))
    }

    /// A real press, drag and release on a window, in its own points.
    private func drag(in window: NSWindow, from start: NSPoint, to end: NSPoint, with modifiers: NSEvent.ModifierFlags = []) async {
        mouse(.leftMouseDown, at: start, in: window, with: modifiers)
        mouse(.leftMouseDragged, at: end, in: window, with: modifiers)
        mouse(.leftMouseUp, at: end, in: window, with: modifiers)
        await pause(0.4)
    }

    private func mouse(_ type: NSEvent.EventType, at point: NSPoint, in window: NSWindow, with modifiers: NSEvent.ModifierFlags = []) {
        if let event = NSEvent.mouseEvent(
            with: type, location: point, modifierFlags: modifiers, timestamp: ProcessInfo.processInfo.systemUptime,
            windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1) {
            NSApp.postEvent(event, atStart: false)
        }
    }

    /// Points at a control and waits until it is found: until then a click takes its window.
    private func highlight(at point: NSPoint, in overlay: NSWindow) async {
        guard let view = (overlay as? SelectionPanel)?.selectionView else { return }
        _ = await wait {
            view.pointerMoved(to: CGPoint(x: point.x, y: overlay.frame.height - point.y))
            return view.state.target.map { $0.window == nil } == true
        }
    }

    private func expect(_ ok: Bool, _ what: String) {
        if !ok { failures += 1 }
        print(ok ? "ok    \(what)" : "FAIL  \(what)")
        fflush(stdout)
    }

    private func newRecording(after count: Int) -> Bool {
        guard store.items.count > count, let item = store.items.last, item.kind == .video else { return false }
        return (item.duration ?? 0) >= 1 && FileManager.default.fileExists(atPath: item.url.path)
    }

    /// The thumbnails the shelf has built, one for each item.
    private var pictures: [CellMarker.MarkerView] { CellMarker.views(in: panel) }

    private var dragSurfaces: [DragSurfaceView] {
        func rows(in view: NSView) -> [DragSurfaceView] {
            // A long list keeps rows it no longer shows, hidden.
            if view.isHidden { return [] }
            return ((view as? DragSurfaceView).map { [$0] } ?? []) + view.subviews.flatMap(rows)
        }
        return panel.contentView.map(rows) ?? []
    }

    /// Every picture in a row on the shelf is known to that row, so a drag or the pointer
    /// finds the one picture and not the whole set.
    private var eachPictureCanBePickedUp: Bool {
        let items = dragSurfaces.flatMap(\.items)
        return !items.isEmpty && items.allSatisfy { CellMarker.view(of: $0.id, in: panel) != nil }
    }

    private var picturesInsideGlass: Bool {
        guard let glass = panel.contentView?.bounds.insetBy(dx: ShelfPanel.glassInset - 0.5, dy: 0) else { return false }
        return (pictures + CellMarker.views(in: panel, line: true)).allSatisfy { view in
            let frame = view.convert(view.bounds, to: nil)
            return frame.minX >= glass.minX && frame.maxX <= glass.maxX
        }
    }

    /// Sends a real mouse press to the middle of a marked control, so it counts only if the
    /// control is on screen and takes the click.
    private func click(_ name: String) async -> Bool {
        var target: NSView?
        let seen = await wait(3) {
            target = (Self.marks.keyEnumerator().allObjects as? [NSView] ?? []).first { view in
                Self.marks.object(forKey: view) as String? == name && view.window?.isVisible == true
                    && !view.isHiddenOrHasHiddenAncestor && view.bounds.width > 0
            }
            return target != nil
        }
        guard seen, let view = target, let window = view.window else { return false }
        let point = view.convert(NSPoint(x: view.bounds.midX, y: view.bounds.midY), to: nil)
        guard window.screen?.frame.contains(window.convertPoint(toScreen: point)) == true else { return false }
        mouse(.leftMouseDown, at: point, in: window)
        mouse(.leftMouseUp, at: point, in: window)
        await pause(0.3)
        return true
    }

    private func press(_ key: String, code: UInt16, with modifiers: NSEvent.ModifierFlags = [], in window: NSWindow) {
        if let event = NSEvent.keyEvent(
            with: .keyDown, location: .zero, modifierFlags: modifiers, timestamp: ProcessInfo.processInfo.systemUptime,
            windowNumber: window.windowNumber, context: nil, characters: key, charactersIgnoringModifiers: key,
            isARepeat: false, keyCode: code) {
            NSApp.postEvent(event, atStart: false)
        }
    }

    private func pause(_ seconds: Double) async {
        try? await Task.sleep(for: .seconds(seconds))
    }

    private func wait(_ seconds: Double = 5, until ready: () -> Bool) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while !ready() {
            if Date() > end { return false }
            await pause(0.1)
        }
        return true
    }

    /// The window that gets captured and recorded: made-up words and a counter that keeps
    /// the picture changing.
    @Observable
    fileprivate final class Look {
        /// Turns the card dark, as the screen moving on.
        var turned = false
    }

    private struct Card {
        let window: NSWindow
        let look = Look()

        init() {
            window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 220), styleMask: .borderless, backing: .buffered, defer: false)
            window.isReleasedWhenClosed = false
            window.level = .floating
            window.contentView = NSHostingView(rootView: TimelineView(.periodic(from: .now, by: 0.2)) { [look] timeline in
                VStack(spacing: 16) {
                    Text("snapario check").font(.system(size: 30, weight: .semibold))
                    Text(timeline.date, format: .dateTime.second().secondFraction(.fractional(1))).font(.system(size: 24).monospaced())
                }
                .foregroundStyle(look.turned ? .white : .black)
                .frame(width: 520, height: 220)
                .background(look.turned ? Color.black : .white)
            })
            window.center()
            window.orderFrontRegardless()
        }

        var id: CGWindowID { CGWindowID(window.windowNumber) }
        /// Where it is, from the top left of the main screen.
        var bounds: CGRect { window.frame.flippedOnMainScreen }
        var asAppWindow: WindowProbe.AppWindow {
            .init(id: id, bounds: bounds, pid: ProcessInfo.processInfo.processIdentifier, ownerName: "Check", title: nil)
        }
        /// Where it is in the points of a window that covers its screen.
        func frame(in overlay: NSWindow) -> NSRect {
            window.frame.offsetBy(dx: -overlay.frame.minX, dy: -overlay.frame.minY)
        }
    }
}
#endif
