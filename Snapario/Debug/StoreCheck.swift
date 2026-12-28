#if DEBUG
import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// What can be checked on a made-up shelf without a visible screen: picks, boards, the editor,
/// projects, frames and styles.
extension SelfCheck {
    func checkStore() async {
        store.onNewItem = nil
        checkMenuDot()
        checkBatch()
        await checkScrollingFrom()
        await checkVanishing()
        await checkMarking()
        checkNaming()
        await checkScreenshotFolder()
        await checkFreeze()
        await checkSeeThrough()
        checkBoard()
        await checkComparing()
        await checkFrames()
        await checkStyles()
        await checkTwins()
        await checkAwayDrive()
        await checkCovers()
        await checkUnsaved()
        checkEditorTools()
        checkEditorLifetime()
        await checkProjects()
    }

    private func checkMenuDot() {
        let now = Date()
        guard store.items.count >= 3 else { return expect(false, "menu dot fixtures exist") }
        var old = store.items[0]
        old.createdAt = now - Grouper.currentWindow - 60
        old.pinned = true
        func deadline(_ items: [ShelfItem]) -> Date? {
            MenuBarIcon.dotDeadline(for: Grouper.sets(from: items), now: now)
        }
        expect(deadline([old]) == .distantFuture, "An unused pin keeps the dot without scheduling a refresh in the past")
        old.usedAt = now
        expect(deadline([old]) == nil, "A used pin does not keep the dot")
        var first = store.items[1], last = store.items[2]
        first.createdAt = now - 240
        last.createdAt = now
        expect(deadline([first, last]) == now + Grouper.currentWindow, "The dot waits for the last unused set to expire")
    }

    /// A capture goes out under the best name known, while its file on disk keeps the name
    /// it was written under, since a paste may point at it.
    func checkNaming() {
        guard let image = NSBitmapImageRep(data: Self.picture(wide: false))?.cgImage else {
            return expect(false, "naming fixture renders")
        }
        let window = CapturedWindow(id: 1, pid: 1, appName: "Warp", bundleID: "dev.warp.Warp-Stable", title: "✳ build-server", isFrontWindow: true)
        func capture() -> ShelfItem? {
            let area = CGRect(x: 0, y: 0, width: image.width, height: image.height)
            // A batch leaves the clipboard alone.
            let shot = Capture(image: image, scale: 1, area: area, windowID: nil, batch: UUID())
            return store.addCapture(shot, window: window, hold: false).flatMap(store.item)
        }
        guard let first = capture(), let second = capture() else { return expect(false, "naming captures are kept") }
        let stem = { (item: ShelfItem) in item.url.deletingPathExtension().lastPathComponent }
        expect(first.title == "build-server" && Naming.isMade(stem(first), from: "build-server"),
               "a capture is called after its window, without the spinner")
        expect(stem(second) != stem(first) && second.fileName == nil, "a second capture of the window gets its time on disk only")

        let page = "Pricing: Plans | Example"
        store.update(first.id) { $0.title = page }
        store.update(second.id) { $0.title = page }
        guard let named = store.item(first.id), let twin = store.item(second.id) else { return expect(false, "named captures stay") }
        expect(named.fileName == "Pricing - Plans - Example" && twin.fileName == Naming.unused("Pricing - Plans - Example", at: twin.createdAt) { $0 == "Pricing - Plans - Example" },
               "a later title names what goes out, with its time when another has it")
        expect(named.url == first.url && FileManager.default.fileExists(atPath: first.url.path), "the file on disk keeps its name")
        let plain = store.exports.plain(named)
        expect(plain?.lastPathComponent == "Pricing - Plans - Example.png"
               && plain.flatMap { try? Data(contentsOf: $0) } == (try? Data(contentsOf: first.url)),
               "a plain picture goes out as a copy under its new name")
        expect(store.exports.plain(named) == plain, "the copy is made once for each name")
        store.update(first.id) { $0.title = "Warp" }
        expect(store.item(first.id)?.fileName == nil, "a title that is only the app's name leaves the file its own name")
        let video = ShelfDisk.newRecording(at: Date())
        try? Data("video".utf8).write(to: video)
        let recorded = store.addRecording(Recording(file: video, area: .zero, window: window, size: .zero, seconds: 1))
        let copied = NSPasteboard.shelf.string(forType: .fileURL).flatMap(URL.init(string:))
        expect(copied.map { Naming.isMade($0.deletingPathExtension().lastPathComponent, from: "build-server") } == true
               && copied?.pathExtension == "mp4" && copied == store.item(recorded)?.url
               && copied.flatMap { try? Data(contentsOf: $0) } == Data("video".utf8),
               "a new recording is pasted under its window's name")
        store.unread.subtract([first.id, second.id, recorded])
        store.remove([first.id, second.id, recorded], forGood: true)
    }

    private func checkScreenshotFolder() async {
        let files = FileManager.default
        let folder = Self.folder.appendingPathComponent("Screenshots", isDirectory: true)
        try? files.createDirectory(at: folder, withIntermediateDirectories: true)
        func contents() -> [URL]? { try? files.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil) }
        guard let image = NSBitmapImageRep(data: Self.picture(wide: true))?.cgImage else {
            return expect(false, "screenshot fixture renders")
        }
        let area = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let box = CGRect(x: 60, y: 50, width: 110, height: 48)
        let shot = Capture(image: image, scale: 1, area: area, windowID: nil,
                           marks: [Marker(box, on: area, cornerRadius: 9)], batch: UUID())
        guard let id = store.addCapture(shot, window: nil, hold: true, screenshotFolder: folder) else {
            return expect(false, "held screenshot is added")
        }
        defer { store.remove([id], forGood: true) }
        let ready = await wait { !self.store.exports.isRemaking(id) }
        expect(ready && contents() == [], "a held screenshot stays out of the selected folder")

        let board = NSPasteboard.shelf.changeCount
        store.release(id, copy: false)
        _ = await wait { contents()?.count == 1 && !self.store.exports.isRemaking(id) }
        guard let item = store.item(id), let shared = store.fileURL(for: item),
              let saved = contents()?.first, let pixels = Self.pixels(saved) else {
            return expect(false, "release saves the screenshot without copying it")
        }
        expect(NSPasteboard.shelf.changeCount == board, "saving a batch leaves the clipboard alone")
        expect(contents() == [saved] && saved.pathExtension == "png" && pixels != Self.pixels(item.url)
               && pixels == Self.pixels(shared), "the folder gets one marked PNG at release")

        store.addFile(saved, source: .downloads)
        expect(!store.items.contains { $0.url == saved }, "a watched folder skips Snapario’s own copy")

        let (first, second) = (folder.appendingPathComponent("a.pdf"), folder.appendingPathComponent("b.pdf"))
        try? Data([1]).write(to: first)
        store.addFile(first, source: .downloads)
        let download = store.items.first { $0.url == first }
        try? FileManager.default.moveItem(at: first, to: second)
        store.fileRenamed(from: first, to: second)
        expect(download != nil && store.items.first { $0.url == second }?.id == download?.id, "a renamed download keeps its place")
        store.addFile(second, source: .downloads)
        let again = store.items.filter { $0.url == second }
        expect(again.count == 1 && again.first?.id != download?.id && FileManager.default.fileExists(atPath: second.path),
               "a file downloaded again comes back as new")
        store.remove(again.map(\.id))
        try? FileManager.default.removeItem(at: second)

        let moved = Marker(box.offsetBy(dx: 120, dy: 0), on: area, cornerRadius: 9)
        store.setMarkup(markers: [moved], hidden: [], for: id)
        _ = await wait { !self.store.exports.isRemaking(id) }
        expect(contents() == [saved] && pixels == Self.pixels(saved), "later edits leave the saved PNG alone")
    }

    /// Runs on the same disposable shelf without needing a visible screen.
    func checkBatch() {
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
        view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {}, toggleScrolling: {},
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

    /// S goes on from what is pointed at, and only with nothing pointed at from the whole window.
    func checkScrollingFrom() async {
        let bounds = CGRect(x: 0, y: 0, width: 800, height: 600), card = CGRect(x: 200, y: 150, width: 300, height: 100)
        let view = SelectionView(frame: bounds)
        view.screenFrame = bounds
        view.windows = [WindowProbe.AppWindow(id: 1, bounds: bounds.offsetBy(dx: 0, dy: NSScreen.primaryHeight - bounds.height), pid: 0)]
        view.boxes = [ScreenBox(CGRect(x: 220, y: 180, width: 60, height: 30), .surface), ScreenBox(card, .surface)]
        var taken: AreaCapture.Pick?
        view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {}, toggleScrolling: {}, marking: { _ in },
                                      picture: { _ in nil }, done: { pick, _ in taken = pick }, collect: { _ in }, finishBatch: {})
        func scroll(_ on: Bool, whole: Bool = false) {
            view.state.setScrolling(on, whole: whole)
            view.setWindowMode(false)
        }
        func press(_ code: UInt16, _ letter: String = "") {
            view.keyDown(with: NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil,
                                                characters: letter, charactersIgnoringModifiers: letter, isARepeat: false, keyCode: code)!)
        }
        let column = CGRect(x: 200, y: 150, width: 300, height: 450)
        view.pointerMoved(to: CGPoint(x: 400, y: 200))
        expect(view.state.target?.rect == card, "a card is pointed at")
        scroll(true)
        expect(view.state.target?.rect == column && view.state.target?.isColumn == true, "S keeps its sides and top, and goes down to the bottom")
        scroll(false)
        expect(view.state.target?.rect == card, "S again goes back to it")
        view.pointerMoved(to: CGPoint(x: 250, y: 195))
        scroll(true)
        expect(view.state.target?.rect == column, "a button too small to follow gives way to its card")
        press(Key.up)
        expect(view.state.target?.window != nil, "one step larger is the window")
        press(Key.down)
        expect(view.state.target?.rect == column, "and one step back is the card")
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            let event = NSEvent.mouseEvent(with: type, location: CGPoint(x: 250, y: bounds.height - 195), modifierFlags: [], timestamp: 0,
                                           windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
            if type == .leftMouseDown { view.mouseDown(with: event) } else { view.mouseUp(with: event) }
        }
        if case .area(let rect, let frame, _) = taken {
            expect(rect == CGRect(x: 200, y: 0, width: 300, height: 450) && frame == nil, "a click takes just that")
        } else { expect(false, "a click takes just that") }
        func drag(from start: CGPoint, to end: CGPoint, _ flags: NSEvent.ModifierFlags = []) async -> CGRect? {
            taken = nil
            for (type, point) in [(NSEvent.EventType.leftMouseDown, start), (.leftMouseDragged, end), (.leftMouseUp, end)] {
                let event = NSEvent.mouseEvent(with: type, location: CGPoint(x: point.x, y: bounds.height - point.y), modifierFlags: flags, timestamp: 0,
                                               windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
                switch type { case .leftMouseDown: view.mouseDown(with: event); case .leftMouseDragged: view.mouseDragged(with: event); default: view.mouseUp(with: event) }
            }
            try? await Task.sleep(for: .milliseconds(300))
            view.setWindowMode(false)
            guard case .area(let rect, _, _) = taken else { return nil }
            return CGRect(x: rect.minX, y: bounds.height - rect.maxY, width: rect.width, height: rect.height)
        }
        view.boxes = []
        let (corner, end) = (CGPoint(x: 100, y: 100), CGPoint(x: 400, y: 200))
        expect(await drag(from: corner, to: end) == CGRect(x: 100, y: 100, width: 300, height: 500), "an area drawn for a long page goes down to the bottom")
        expect(await drag(from: corner, to: end, .command) == CGRect(x: 100, y: 70, width: 300, height: 160), "with Command it is only made as tall as can be followed")
        scroll(false)
        expect(await drag(from: corner, to: end) == CGRect(x: 100, y: 100, width: 300, height: 100), "for any other picture it stays as drawn")
        view.pointerMoved(to: CGPoint(x: 400, y: 200))
        scroll(true, whole: true)
        expect(view.state.target?.window != nil, "asked for with nothing pointed at, it is the whole window")
        // The key needs no click after it, and the button does.
        scroll(false)
        view.boxes = [ScreenBox(card, .surface)]
        view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {}, toggleScrolling: { scroll(!view.state.scrollChosen) },
                                      marking: { _ in }, picture: { _ in nil }, done: { pick, _ in taken = pick }, collect: { _ in }, finishBatch: {})
        view.pointerMoved(to: CGPoint(x: 400, y: 200))
        taken = nil
        press(1, "s")
        if case .area(let rect, _, _) = taken {
            expect(rect == CGRect(x: 200, y: 0, width: 300, height: 450), "S follows what is lit at once")
        } else { expect(false, "S follows what is lit at once") }
        scroll(false)
        view.pointerMoved(to: nil)
        taken = nil
        press(1, "s")
        expect(taken == nil && view.state.scrollChosen, "with nothing lit, S waits for a pick")
    }

    /// V takes what is lit off a made-up screen. A note that lay over a page gives way to the page, and
    /// a button is erased from whatever is taken next.
    func checkVanishing() async {
        let bounds = CGRect(x: 0, y: 0, width: 800, height: 500), note = CGRect(x: 480, y: 40, width: 260, height: 90), button = CGRect(x: 100, y: 300, width: 120, height: 40)
        func screen(noted: Bool) -> CGImage {
            let canvas = CGContext.rgba(800, 500)!
            func fill(_ rect: CGRect, _ color: NSColor) {
                canvas.setFillColor(color.cgColor)
                canvas.fill(CGRect(x: rect.minX, y: 500 - rect.maxY, width: rect.width, height: rect.height))
            }
            fill(bounds, .white)
            for row in 0..<10 { fill(CGRect(x: 60, y: 30 + row * 22, width: 690 - row * 9, height: 9), .black) }
            fill(button, .systemBlue)
            if noted { fill(note, .darkGray); fill(CGRect(x: 495, y: 60, width: 40, height: 40), .orange) }
            return canvas.makeImage()!
        }
        let page = screen(noted: false), seen = screen(noted: true)
        let view = SelectionView(frame: bounds)
        view.screenFrame = bounds
        view.windows = [WindowProbe.AppWindow(id: 1, bounds: bounds.offsetBy(dx: 0, dy: NSScreen.primaryHeight - bounds.height), pid: 0)]
        view.frozenImage = seen
        view.boxes = [ScreenBox(note, .surface), ScreenBox(button, .surface)]
        view.knowsEdges = true
        view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {}, toggleScrolling: {}, marking: { _ in },
                                      picture: { _ in Shot(image: page, scale: 1) }, done: { _, _ in }, collect: { _ in }, finishBatch: {})
        func key(_ text: String, _ code: UInt16 = 9) async {
            view.keyDown(with: NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil,
                                                characters: text, charactersIgnoringModifiers: text, isARepeat: false, keyCode: code)!)
            await view.vanish?.work?.value
        }
        func bytes(_ image: CGImage?, _ rect: CGRect) -> [UInt8]? { image?.cropping(to: rect)?.rgbaBytes(width: Int(rect.width), height: Int(rect.height)) }
        view.pointerMoved(to: CGPoint(x: 600, y: 110))
        expect(view.state.target?.rect == note, "a note over a page is lit")
        await key("v")
        expect(view.state.vanishing.hidden.count == 1 && bytes(view.state.vanishing.covered?.picture, note) == bytes(page, note), "V takes it off, and the page behind it is the real one")
        expect(view.state.target?.rect != note && view.vanish?.hidden(in: bounds, window: nil).isEmpty == true, "it is no longer lit, and there is nothing left to hide")
        view.pointerMoved(to: CGPoint(x: 160, y: 320))
        await key("v")
        let part = CGRect(x: 50, y: 250, width: 300, height: 200), hidden = view.vanish?.hidden(in: part, window: nil) ?? []
        expect(hidden.count == 1 && hidden.first?.erased == true && hidden.first.map { $0.rect.scaled(to: part.size).isClose(to: button.offsetBy(dx: -50, dy: -250), within: 1) } == true,
               "a button of the page is erased, at its place in the picture taken")
        let word = CGContext.rgba(600, 2000).flatMap { canvas in
            canvas.setFillColor(gray: 1, alpha: 1)
            canvas.fill(CGRect(x: 0, y: 0, width: 600, height: 2000))
            canvas.setFillColor(gray: 0, alpha: 1)
            for at in 0..<8 { canvas.fill(CGRect(x: 100 + at * 16, y: 1000, width: 10, height: 40)) }
            return canvas.makeImage()
        }
        let covered = [word, word?.cropping(to: CGRect(x: 80, y: 940, width: 200, height: 80))].compactMap(\.self).map { image in
            let size = CGSize(width: image.width, height: image.height), box = size.height > 80 ? CGRect(x: 90, y: 950, width: 150, height: 60) : CGRect(x: 10, y: 10, width: 150, height: 60)
            return bytes(Redactor.hiding([HiddenArea(box.shares(of: size))], in: image), box)?.count { $0 < 100 } ?? 0
        }
        expect(covered.count == 2 && covered[0] > 0 && abs(covered[0] - covered[1]) * 10 < covered[0], "a covered word is the same dots in a small picture as on the screen")
        let cut = CGRect(x: 100, y: 330, width: 300, height: 120), kept = view.vanish?.hidden(in: cut, window: nil) ?? []
        // A picture of only a dark line has nothing of the page to paint it from.
        let dark = CGContext.rgba(300, 120).flatMap { canvas in canvas.setFillColor(gray: 0, alpha: 1); canvas.fill(CGRect(x: 0, y: 0, width: 300, height: 120)); return canvas.makeImage() }
        let there = CGRect(x: 40, y: 0, width: 20, height: 5)
        expect(bytes(dark.flatMap { Redactor.hiding(kept, in: $0) }, there)?.min() == 255, "what was painted on the screen is what the picture gets")
        let over = kept + [HiddenArea(CGRect(x: 0, y: 0, width: 1, height: 1))]
        expect(bytes(dark.flatMap { Redactor.hiding(over, in: $0) }, there) != bytes(dark.flatMap { Redactor.hiding(kept, in: $0) }, there), "and what is hidden later covers that too")
        expect(view.vanish?.hidden(in: bounds, window: 1, whole: true).first?.painted == nil, "a whole window has all it needs itself")
        expect(view.vanish?.hidden(in: bounds, window: 1).count == 1 && view.vanish?.hidden(in: bounds, window: 2).isEmpty == true, "it is only gone from the window it was in")
        expect(bytes(view.state.vanishing.covered?.picture, button)?.min() == 255, "and the page has closed over it")
        await key("", Key.backspace)
        expect(view.state.vanishing.hidden.count == 1, "Delete brings back the last one")
        view.pointerMoved(to: CGPoint(x: 160, y: 320))
        expect(view.state.target?.rect == button, "which can be pointed at again")
        view.state.vanishNext = true
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            let event = NSEvent.mouseEvent(with: type, location: CGPoint(x: 160, y: 180), modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
            if type == .leftMouseDown { view.mouseDown(with: event) } else { view.mouseUp(with: event) }
        }
        await view.vanish?.work?.value
        expect(view.state.vanishing.hidden.count == 2 && !view.state.vanishNext && view.state.marking == nil, "with the button on, one click does the same and takes no picture")
        view.state.markChosen = true
        view.take(.window(1, view.windows[0].bounds))
        expect(view.state.marking?.hidden.count == 1 && view.state.marking?.covered != nil, "a picture held to be marked starts without it")
        view.keyDown(with: NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil,
                                            characters: "", charactersIgnoringModifiers: "", isARepeat: false, keyCode: Key.backspace)!)
        expect(view.state.marking?.hidden.isEmpty == true, "and Undo brings it back there too")
        view.state.marking = nil
        view.seesLive()
        await view.vanish?.work?.value
        expect(view.state.vanishing.hidden.isEmpty && view.state.vanishing.covered == nil, "for a page that is followed live everything comes back")
        view.state.setScrolling(true)
        view.pointerMoved(to: CGPoint(x: 160, y: 320))
        await key("v")
        expect(view.state.vanishing.hidden.isEmpty, "and nothing vanishes from it")
    }

    /// Marks a made-up window by clicks, drags and keys sent straight to a view that is not on
    /// screen.
    func checkMarking() async {
        let defaults = UserDefaults.standard, kept = [Setting.markStyle, Setting.markColor, Setting.markNumbers].map { ($0, defaults.object(forKey: $0)) }
        defer { for (key, value) in kept { defaults.set(value, forKey: key) } }
        for (key, _) in kept { defaults.removeObject(forKey: key) }

        let bounds = CGRect(x: 0, y: 0, width: 800, height: 500), button = CGRect(x: 400, y: 200, width: 120, height: 30)
        var sent: [Marker]?
        func open() -> (SelectionView, NSWindow) {
            let view = SelectionView(frame: bounds)
            let window = NSWindow(contentRect: bounds, styleMask: .borderless, backing: .buffered, defer: false)
            window.isReleasedWhenClosed = false
            window.contentView = view
            view.screenFrame = bounds
            view.windows = [WindowProbe.AppWindow(id: 1, bounds: bounds.offsetBy(dx: 0, dy: NSScreen.primaryHeight - bounds.height), pid: 0)]
            view.boxes = [ScreenBox(button, .surface)]
            view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {}, toggleScrolling: {}, marking: { _ in },
                                          picture: { _ in nil }, done: { sent = $1 }, collect: { _ in }, finishBatch: {})
            return (view, window)
        }
        func event(_ type: NSEvent.EventType, _ point: CGPoint, _ flags: NSEvent.ModifierFlags) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: CGPoint(x: point.x, y: bounds.height - point.y), modifierFlags: flags,
                               timestamp: 0, windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
        }
        func key(_ text: String, _ code: UInt16, _ flags: NSEvent.ModifierFlags = []) -> NSEvent {
            NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0, context: nil,
                             characters: text, charactersIgnoringModifiers: text, isARepeat: false, keyCode: code)!
        }
        func press(_ view: SelectionView, _ from: CGPoint, to: CGPoint? = nil, _ flags: NSEvent.ModifierFlags = []) {
            view.mouseDown(with: event(.leftMouseDown, from, flags))
            if let to { view.mouseDragged(with: event(.leftMouseDragged, to, flags)) }
            view.mouseUp(with: event(.leftMouseUp, to ?? from, flags))
        }
        let middle = CGPoint(x: button.midX, y: button.midY)

        let (view, window) = open()
        func typing() -> NSTextView? { window.firstResponder as? NSTextView }
        /// With Mark on, takes the whole window, as Space and a click do.
        func takeWindow(_ view: SelectionView) {
            view.state.markChosen = true
            view.setWindowMode(true)
            press(view, middle)
            view.setWindowMode(false)
        }
        let (part, _) = open()
        part.state.markChosen = true
        press(part, middle)
        expect(part.state.marking?.rect == button, "with Mark on, a click takes the thing under it, as without")
        takeWindow(view)
        expect(view.state.marking?.rect == bounds && view.state.marking?.marks.isEmpty == true, "with Mark on, the first click only takes the picture and marks nothing")
        press(view, middle)
        expect(view.state.marking?.marks.map(\.style) == [.arrow] && view.state.marking?.editing == 0 && view.state.marking?.numbers == false,
               "the next click points an arrow at the thing, without a number")
        typing()?.insertText("Hi", replacementRange: NSRange(location: NSNotFound, length: 0))
        typing()?.doCommand(by: #selector(NSResponder.insertTab(_:)))
        expect(view.state.marking?.marks.first?.style == .outline && view.state.marking?.marks.first?.note == "Hi", "Tab turns it into a box and keeps its note")
        press(view, CGPoint(x: 100, y: 400))
        expect(view.state.marking?.marks.count == 2 && view.state.marking?.marks.last?.rect.contains(CGPoint(x: 100, y: 400)) == true,
               "a click on a bare spot leaves a box there, also after a written note")
        view.keyDown(with: key("z", 6, .command))
        expect(view.state.marking?.marks.map(\.note) == ["Hi"], "one undo takes it away")
        press(view, middle)
        expect(view.state.marking?.marks.count == 1 && view.state.marking?.editing == 0, "a click on a boxed thing opens its note again")
        typing()?.doCommand(by: #selector(NSResponder.cancelOperation(_:)))
        view.keyDown(with: key("\u{19}", Key.tab, .shift))
        expect(view.state.marking?.style == .arrow && view.state.marking?.marks.first?.style == .outline, "with no note open, Tab changes only the next shape")
        press(view, CGPoint(x: 200, y: 215), to: middle)
        typing()?.doCommand(by: #selector(NSResponder.insertNewline(_:)))
        let arrow = sent?.last
        expect(sent?.map(\.note) == ["Hi", ""] && arrow?.arrowTail == CGPoint(x: 0.25, y: 0.43) && arrow.map { (390...398).contains($0.x * 800) && abs($0.y - 0.43) < 0.001 } == true,
               "a dragged arrow starts at the hand and stops at the thing, and Return copies both")

        // Every click with every tool leaves a mark, and a moved mark goes back with one undo.
        for style in Marker.Style.allCases {
            defaults.set(style.rawValue, forKey: Setting.markStyle)
            let (busy, field) = open()
            takeWindow(busy)
            let spots = [CGPoint(x: 90, y: 60), CGPoint(x: 300, y: 90), CGPoint(x: 620, y: 70), CGPoint(x: 790, y: 250), CGPoint(x: 120, y: 300), CGPoint(x: 600, y: 420)]
            for spot in spots {
                // Long enough to outgrow the side it was opened on, which once ended the app.
                press(busy, spot)
                (field.firstResponder as? NSTextView)?.insertText("Words that need far more room than a few", replacementRange: NSRange(location: NSNotFound, length: 0))
            }
            let marks = busy.state.marking?.marks ?? []
            expect(marks.count == spots.count && zip(marks, spots).allSatisfy { mark, spot in
                style == .arrow ? mark.arrow.map { hypot($0.x * 800 - spot.x, $0.y * 500 - spot.y) < 1 } == true : mark.rect.contains(spot)
            }, "every click with \(style.rawValue) leaves a mark at the spot, one after another")
        }
        defaults.set(Marker.Style.arrow.rawValue, forKey: Setting.markStyle)
        let (moving, _) = open()
        takeWindow(moving)
        press(moving, CGPoint(x: 100, y: 100), to: CGPoint(x: 250, y: 100))
        press(moving, CGPoint(x: 249, y: 100), to: CGPoint(x: 300, y: 300))
        let turned = moving.state.marking?.marks.first?.arrow
        expect(moving.state.marking?.marks.count == 1 && turned?.arrowTail == CGPoint(x: 0.125, y: 0.2) && turned.map { abs($0.x - 0.37625) < 0.001 && abs($0.y - 0.6) < 0.001 } == true,
               "a drag from an arrow's tip points it elsewhere and leaves its tail")
        moving.keyDown(with: key("z", 6, .command))
        expect(moving.state.marking?.marks.first?.arrow?.y == 0.2, "one undo puts a moved arrow back")
        moving.keyDown(with: key("\t", Key.tab))
        press(moving, CGPoint(x: 500, y: 300), to: CGPoint(x: 600, y: 400))
        press(moving, CGPoint(x: 600, y: 400), to: CGPoint(x: 700, y: 450))
        expect(moving.state.marking?.marks.last?.rect == CGRect(x: 500, y: 300, width: 200, height: 150), "a drag from a box's corner changes its size")

        defaults.set(Marker.Style.outline.rawValue, forKey: Setting.markStyle)
        let (boxing, _) = open()
        takeWindow(boxing)
        var taps: [Int] = []
        for _ in 1...2 {
            // Two taps closer than this are one.
            try? await Task.sleep(for: .milliseconds(150))
            Trackpad.felt = []
            press(boxing, CGPoint(x: button.minX - 6, y: button.minY - 6), to: CGPoint(x: button.maxX + 6, y: button.maxY + 6))
            taps.append(Trackpad.felt.count)
            boxing.keyDown(with: key("z", 6, .command))
        }
        expect(taps == [1, 1], "a box that catches on a thing is felt once, and again when it is drawn again: \(taps)")
        defaults.set(Marker.Style.arrow.rawValue, forKey: Setting.markStyle)

        let (quick, _) = open()
        quick.pointerMoved(to: middle)
        quick.flagsChanged(with: event(.leftMouseDragged, middle, .option))
        expect(quick.state.target?.rect == bounds && quick.state.target?.points?.rect == button, "with Option held the window it takes is lit, and the thing in it")
        quick.flagsChanged(with: event(.leftMouseDragged, middle, []))
        expect(quick.state.target?.rect == button && quick.state.target?.points == nil, "and without it the thing alone again")
        press(quick, middle, .option)
        expect(quick.state.marking?.rect == bounds && quick.state.marking?.marks.map(\.rect) == [button], "Option-click still takes the window and marks the thing")

        sent = nil
        quick.rightMouseDown(with: event(.rightMouseDown, middle, []))
        expect(sent == nil && quick.state.marking?.marks.count == 1, "a right-click leaves the marks alone")

        let (first, _) = open()
        first.state.markFirst = true
        press(first, middle)
        expect(first.state.marking?.rect == button && first.state.marking?.marks.isEmpty == true,
               "with the setting to mark first, a click still picks the thing and then holds it to be marked")

        let (skipping, _) = open()
        skipping.state.markFirst = true
        sent = nil
        press(skipping, middle, .option)
        expect(skipping.state.marking == nil && sent?.isEmpty == true, "with that setting, Option-click takes the thing straight away")

        defaults.set(Marker.Style.pencil.rawValue, forKey: Setting.markStyle)
        defaults.set(Marker.palette[1], forKey: Setting.markColor)
        let (drawing, _) = open()
        takeWindow(drawing)
        func draw(holding: Bool, _ points: [CGPoint]) async {
            drawing.mouseDown(with: event(.leftMouseDown, points[0], []))
            for point in points.dropFirst() { drawing.mouseDragged(with: event(.leftMouseDragged, point, [])) }
            if holding { try? await Task.sleep(for: .milliseconds(600)) }
            drawing.mouseUp(with: event(.leftMouseUp, points.last!, []))
        }
        let ring = (0...40).map { step -> CGPoint in
            let angle = Double(step) / 40 * 6.1
            return CGPoint(x: 200 + cos(angle) * 80 + Double(step % 3), y: 350 + sin(angle) * 40)
        }
        await draw(holding: false, ring)
        await draw(holding: true, ring.map { CGPoint(x: $0.x + 300, y: $0.y) })
        let strokes = drawing.state.marking?.marks.compactMap(\.stroke) ?? []
        expect(strokes.count == 2 && strokes[0] == ring && strokes[1].first.map { hypot($0.x - strokes[1].last!.x, $0.y - strokes[1].last!.y) < 0.01 } == true,
               "a pencil's line stays as drawn, and held still a rough circle is closed")
        press(drawing, middle)
        expect(drawing.state.marking?.marks.count == 3 && drawing.state.marking?.marks.last?.stroke.map { Pencil.bounds(of: $0).contains(button) } == true,
               "a click with the pencil circles the thing")
        sent = nil
        drawing.keyDown(with: key("\r", 36))
        expect(sent?.map(\.style) == [.pencil, .pencil, .pencil] && sent?.allSatisfy { $0.color == Marker.palette[1] } == true, "Return hands over the lines in the chosen color")

        // What Vanish shows while capturing is what is sent.
        let context = CGContext.rgba(Int(bounds.width), Int(bounds.height))
        context?.setFillColor(CGColor(gray: 1, alpha: 1))
        context?.fill(bounds)
        context?.setFillColor(CGColor(srgbRed: 0.1, green: 0.3, blue: 0.9, alpha: 1))
        context?.fill(CGRect(x: button.minX, y: bounds.height - button.maxY, width: button.width, height: button.height))
        let (hiding, _) = open()
        hiding.frozenImage = context?.makeImage()
        takeWindow(hiding)
        hiding.marking?.choose(.hide)
        var hidden: [HiddenArea] { hiding.state.marking?.hidden ?? [] }
        func covers(_ area: HiddenArea?) -> Bool { area.map { $0.rect.scaled(to: bounds.size).insetBy(dx: -1, dy: -1).contains(button) && $0.rect.width < 0.2 } == true }
        press(hiding, middle)
        expect(hidden.count == 1 && covers(hidden.first) && hiding.state.marking?.marks.isEmpty == true, "with Vanish on, a click hides the whole button and marks nothing")
        press(hiding, middle)
        expect(hidden.isEmpty, "a second click shows it again")
        hiding.keyDown(with: key("z", 6, .command))
        expect(hidden.count == 1, "undo hides it again")
        press(hiding, CGPoint(x: 100, y: 60))
        expect(hidden.count == 1, "a click on nothing hides nothing")
        expect(hidden.first?.erased == true, "Vanish erases, with nothing else chosen")
        hiding.marking?.toggleErase()
        expect(hidden.first?.erased == nil, "with Just Cover, what was hidden last is covered instead")
        hiding.marking?.toggleErase()
        expect(hidden.first?.erased == true, "and without it again, erased")
        for _ in 0..<100 where hiding.state.marking?.covered == nil { try? await Task.sleep(for: .milliseconds(20)) }
        try? await Task.sleep(for: .milliseconds(200))
        let shown = hiding.state.marking?.covered.flatMap { $0.picture.rgbaBytes(width: $0.picture.width, height: $0.picture.height) }
        expect(shown?.allSatisfy { $0 == 255 } == true, "the picture is drawn as if the button was never there")
        let grey = [Float](repeating: 0.5, count: PhotoFill.side * PhotoFill.side) + [Float](repeating: 0.2, count: PhotoFill.side * PhotoFill.side * 3)
        let painted = await Task.detached { ErasePainter.paint(grey) }.value
        expect(painted?.count == PhotoFill.side * PhotoFill.side * 3 && painted?.allSatisfy(\.isFinite) == true && Set(painted?.prefix(1000) ?? []).count > 1, "the network that paints over what is erased in a photo is in the app and runs")
        hiding.keyDown(with: key("\t", Key.tab))
        expect(hiding.state.marking?.hiding == false && hidden.count == 1, "Tab leaves Vanish and keeps what is hidden")
    }

    /// Freezes and captures a small card that lies behind every window. Only that card is let into
    /// the pictures.
    func checkFreeze() async {
        guard CGPreflightScreenCaptureAccess(), let screen = NSScreen.main else {
            return print("--    captures not checked: no Screen Recording access")
        }
        let card = NSWindow(contentRect: NSRect(x: screen.frame.minX + 140, y: screen.frame.minY + 160, width: 200, height: 100),
                            styleMask: .borderless, backing: .buffered, defer: false)
        card.isReleasedWhenClosed = false
        card.level = NSWindow.Level(Int(CGWindowLevelForKey(.desktopIconWindow)) + 1)
        card.backgroundColor = .red
        let right = NSView(frame: NSRect(x: 100, y: 0, width: 100, height: 100))
        right.wantsLayer = true
        right.layer?.backgroundColor = CGColor(srgbRed: 0, green: 0, blue: 1, alpha: 1)
        card.contentView?.addSubview(right)
        card.orderFrontRegardless()
        defer { card.orderOut(nil) }
        // macOS lists a new window only after a moment.
        await pause(0.6)
        let bounds = card.frame.flippedOnMainScreen, id = CGWindowID(card.windowNumber)
        let window = WindowProbe.AppWindow(id: id, bounds: bounds, pid: ProcessInfo.processInfo.processIdentifier)
        let half = CGRect(x: bounds.midX, y: bounds.minY, width: 100, height: 100)
        func middle(_ capture: Capture?) -> [UInt8]? {
            capture?.image.rgbaBytes(width: 3, height: 3).map { Array($0[16..<19]) }
        }
        func isBlue(_ capture: Capture?) -> Bool { middle(capture).map { $0[2] > 200 && $0[0] < 60 } ?? false }

        let shooter = ScreenShooter()
        shooter.onlyWindow = window
        shooter.lookUp()
        let frozen = await FrozenScreens.take([window], shooter: shooter)
        right.layer?.backgroundColor = CGColor(srgbRed: 0, green: 1, blue: 0, alpha: 1)
        await pause(0.3)
        let part = await frozen.resolve(.area(screen.local(half)), on: screen)
        expect(isBlue(part) && part?.area == half && part?.image.width == Int(100 * (part?.scale ?? 0)),
               "an area is cut from the screen as it was frozen")
        let whole = await frozen.resolve(.window(id, bounds), on: screen)
        expect(whole?.windowID == id && whole?.image.width == Int(200 * (whole?.scale ?? 0)), "a picked window is taken whole")

        var taken: [Capture] = []
        let capture = AreaCapture { taken.append($0); return nil }
        capture.onlyWindow = window
        capture.repeatCapture(of: half, window: nil, frame: nil)
        _ = await wait { taken.count == 1 }
        expect(taken.last?.area == half && !isBlue(taken.last) && middle(taken.last).map { $0[1] > 150 } == true,
               "capturing a place again shows it as it is now")
        capture.repeatLast()
        _ = await wait { taken.count == 2 }
        expect(taken.count == 2 && taken.last?.area == half, "the last place can be captured once more")
        capture.repeatCapture(of: half, window: id, frame: nil)
        _ = await wait { taken.count == 3 }
        expect(taken.count == 3 && taken.last?.area == bounds && taken.last?.windowID == id, "a window captured before is followed")
        await checkGlass(over: card)
    }

    /// Glass pictured alone is grey, so a menu has to keep the colours it had over the card,
    /// except where another window lay on it. Nothing here shows, as in `checkFreeze`.
    private func checkGlass(over card: NSWindow) async {
        let glass = NSGlassEffectView(frame: NSRect(x: 0, y: 0, width: 160, height: 60))
        glass.cornerRadius = 14
        glass.contentView = NSView(frame: glass.frame)
        let menu = NSWindow(contentRect: card.frame.insetBy(dx: 20, dy: 20), styleMask: .borderless, backing: .buffered, defer: false)
        menu.isReleasedWhenClosed = false
        menu.level = card.level
        menu.isOpaque = false
        menu.backgroundColor = .clear
        menu.contentView = glass
        menu.order(.above, relativeTo: card.windowNumber)
        defer { menu.orderOut(nil) }
        await pause(0.6)
        let bounds = menu.frame.flippedOnMainScreen
        var window = WindowProbe.AppWindow(id: CGWindowID(menu.windowNumber), bounds: bounds, pid: 0, isOrdinary: false)
        // Covers its right half.
        let cover = WindowProbe.AppWindow(id: 0, bounds: bounds.offsetBy(dx: 80, dy: 0), pid: 0)
        /// How far from grey the left half and the right half are, and how solid the corner is.
        func look(_ windows: [WindowProbe.AppWindow]) async -> (left: Int, right: Int, corner: UInt8)? {
            let shooter = ScreenShooter()
            shooter.onlyWindow = window
            shooter.testOverlap = CGWindowID(card.windowNumber)
            shooter.lookUp()
            let frozen = await FrozenScreens.take(windows, shooter: shooter)
            guard let screen = NSScreen.main, let shot = await frozen.resolve(.window(window.id, bounds), on: screen),
                  let pixels = shot.image.rgbaBytes(width: 160, height: 60) else { return nil }
            func tint(_ x: Int) -> Int {
                let pixel = pixels[(30 * 160 + x) * 4..<(30 * 160 + x) * 4 + 3]
                return Int(pixel.max() ?? 0) - Int(pixel.min() ?? 0)
            }
            return (tint(40), tint(130), pixels[3])
        }
        let whole = await look([window]), covered = await look([cover, window])
        expect(whole.map { $0.left > 40 && $0.right > 40 && $0.corner < 40 } ?? false,
               "a glass menu keeps the colours it had on screen, and its round corners (\(String(describing: whole)))")
        expect(window.isKnown && window.share(of: bounds) > 0.9, "and is not looked through (\(window.share(of: bounds)))")
        expect(covered.map { $0.left > 40 && $0.right < 10 } ?? false,
               "a window over a menu stays out of its picture (\(String(describing: covered)))")
        // Control Center shows the Wi-Fi menu, and has no window of its own under it.
        if let center = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.controlcenter").first {
            window.pid = center.processIdentifier
            expect(WindowProbe.window(of: window, at: bounds).bundleID == "com.apple.controlcenter",
                   "a menu is named after the app that shows it, not the window under it")
        }
        window.isOrdinary = true
        let ordinary = await look([window])
        expect(ordinary.map { $0.left < 10 && $0.right < 10 } ?? false, "an ordinary window is still pictured alone (\(String(describing: ordinary)))")
    }

    /// Dictation and screen-control tools keep a clear window over the whole screen. What is under it
    /// is pointed at, not that. Nothing here shows, as in `checkFreeze`.
    func checkSeeThrough() async {
        guard CGPreflightScreenCaptureAccess(), let screen = NSScreen.main else { return }
        func window(_ frame: NSRect, _ colour: NSColor) -> NSWindow {
            let window = NSWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
            window.isReleasedWhenClosed = false
            window.level = NSWindow.Level(Int(CGWindowLevelForKey(.desktopIconWindow)) + 1)
            window.isOpaque = false
            window.backgroundColor = colour
            window.ignoresMouseEvents = true
            window.orderFrontRegardless()
            return window
        }
        func listed(_ window: NSWindow) -> WindowProbe.AppWindow {
            .init(id: CGWindowID(window.windowNumber), bounds: window.frame.flippedOnMainScreen, pid: 0)
        }
        let corner = CGPoint(x: screen.frame.minX + 140, y: screen.frame.minY + 160)
        let card = window(NSRect(origin: corner, size: CGSize(width: 200, height: 100)), .red)
        let small = window(NSRect(x: corner.x + 60, y: corner.y, width: 60, height: 100), .clear)
        let faint = window(NSRect(origin: corner, size: CGSize(width: 50, height: 100)), NSColor(white: 0, alpha: 0.2))
        let sheet = window(screen.frame, .clear)
        let control = NSView(frame: NSRect(x: 280, y: 160, width: 40, height: 40))
        control.wantsLayer = true
        control.layer?.backgroundColor = .white
        sheet.contentView?.addSubview(control)
        defer { [card, small, faint, sheet].forEach { $0.orderOut(nil) } }
        await pause(0.6)
        let windows = [sheet, faint, small, card].map(listed), under = windows[3]
        let shooter = ScreenShooter()
        shooter.onlyWindow = under
        shooter.lookUp()
        WindowProbe.forget()
        _ = await FrozenScreens.take(windows, shooter: shooter)
        let view = SelectionView(frame: NSRect(origin: .zero, size: screen.frame.size))
        view.screenFrame = screen.frame
        view.windows = windows
        var looks = 0
        view.events = SelectionEvents(chooseRecording: { _ in }, windowMode: { _ in }, toggleMarking: {}, toggleScrolling: {}, marking: { _ in },
                                      picture: { _ in nil }, look: { window in looks += 1; await WindowProbe.look(with: shooter) { window } },
                                      done: { _, _ in }, collect: { _ in }, finishBatch: {})
        let place = view.local(under.bounds)
        func pointed(_ x: CGFloat, _ y: CGFloat = 50) -> CGWindowID? {
            view.pointerMoved(to: CGPoint(x: place.minX + x, y: place.minY + y))
            return view.state.target?.window?.id
        }
        expect(pointed(190, 20) == under.id, "a clear window over the whole screen is looked through")
        expect(pointed(160, 80) == windows[0].id, "and what is drawn in it can still be picked")
        expect(pointed(90) == windows[2].id && !windows[2].isKnown, "a window counts as drawn until it is looked at")
        expect(await wait { view.state.target?.window?.id == under.id }, "a smaller clear window is looked through once it is pointed at")
        _ = pointed(25)
        await pause(0.2)
        expect(windows[1].isKnown && pointed(25) == windows[1].id, "a partly transparent window can still be picked")
        let before = looks
        for x in 0..<200 { _ = pointed(CGFloat(x)) }
        await pause(0.2)
        expect(looks == before && looks == 2, "a window is looked at once, however the pointer moves (\(looks) looks)")
        await WindowProbe.look(under: under.bounds, among: windows, with: shooter)
        expect(windows.first { $0.share(of: under.bounds) >= 0.5 }?.id == under.id, "a picture of an area is named after what is seen there")
    }

    func checkBoard() {
        guard var first = store.items.first, var last = store.items.dropFirst().first else {
            return expect(false, "board fixtures exist")
        }
        for item in [first, last] {
            guard let image = Upright.image(at: item.url) else { return expect(false, "board opens the image") }
            if item.id == first.id { first.pixelWidth = image.width; first.pixelHeight = image.height }
            else { last.pixelWidth = image.width; last.pixelHeight = image.height }
        }
        var request = PictureBoard.Request(items: [first, first], mode: .changes)
        expect(PictureBoard.render(request)?.changes == 0, "identical frames have no highlighted changes")
        var mark = Marker(CGRect(x: 30, y: 10, width: 32, height: 18),
                          on: CGRect(x: 0, y: 0, width: 100, height: 42), cornerRadius: 8)
        let rendered = Marker.Style.allCases.compactMap { style -> Data? in
            mark.style = style
            let line = [CGPoint(x: 30, y: 10), CGPoint(x: 62, y: 28)]
            request.items[1].markers = [style == .pencil ? Marker(stroke: line, on: CGRect(x: 0, y: 0, width: 100, height: 42)) : mark]
            guard let result = PictureBoard.render(request), (result.changes ?? 0) > 0 else { return nil }
            return result.image.dataProvider?.data as Data?
        }
        expect(Set(rendered).count == Marker.Style.allCases.count, "each annotation style produces a different export")
        first.hidden = [HiddenArea(CGRect(x: 0, y: 0, width: 1, height: 1), standIn: "Hidden")]
        request.items[0] = first
        expect((PictureBoard.render(request)?.changes ?? 0) > 0, "comparison sees the covered result")
        request.items[1] = last
        request.mode = .column
        request.items[0].pixelHeight = nil
        let made = PictureBoard.render(request)
        expect(made.map { $0.image.height > (first.pixelHeight ?? 0) + (last.pixelHeight ?? 0) } == true, "the stack holds both pictures, apart")
        request.items[0].awaitingCheck = true
        expect(PictureBoard.render(request) == nil, "a pending privacy check blocks the whole composition")
    }

    /// Copies what the Compare window shows, in a window nobody sees, and gives what the shelf got.
    func compared(_ pictures: [ShelfItem], _ mode: PictureBoard.Mode) async -> ShelfItem? {
        let window = NSWindow(contentRect: CGRect(x: 100, y: 100, width: 940, height: 680), styleMask: .borderless, backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.ignoresMouseEvents = true
        window.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)) - 1)
        window.contentView = NSHostingView(rootView: PictureBoardView(store: store, window: nil, ids: pictures.map(\.id), mode: mode))
        window.orderFrontRegardless()
        defer { window.close() }
        let known = Set(store.items.map(\.id))
        func made() -> ShelfItem? { store.items.first { !known.contains($0.id) } }
        // Copy & Close answers once the picture is there.
        _ = await wait(20) {
            if made() == nil, let copy = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: 0, windowNumber: window.windowNumber,
                                                          context: nil, characters: "\r", charactersIgnoringModifiers: "\r", isARepeat: false, keyCode: 36) {
                _ = window.performKeyEquivalent(with: copy)
            }
            return made() != nil
        }
        return made()
    }

    private func checkComparing() async {
        let pictures = Array(store.items.filter(\.isReadyPicture).suffix(2))
        guard pictures.count == 2, let made = PictureBoard.render(.init(items: pictures, mode: .wipe)),
              let split = PictureBoard.split(made, at: 0.5, unit: 1, left: nil, right: nil) else { return expect(false, "the slider is drawn") }
        func half(_ image: CGImage?, _ x: Int) -> Data? {
            image?.cropping(to: CGRect(x: x, y: 0, width: split.width / 2 - 4, height: split.height))?.rgbaBytes(width: split.width / 2 - 4, height: split.height).map { Data($0) }
        }
        let right = split.width - split.width / 2 + 4
        expect(half(split, 0) == half(made.before, 0) && half(split, right) == half(made.image, right), "the slider is copied with one picture on each side of the line")
        let saved = await compared(pictures, .wipe)
        expect(saved?.title == "Before and After" && saved?.frame?.background == .clean && saved?.pixelWidth ?? 0 > split.width,
               "a comparison goes to the shelf with the background it was shown on")
        if let saved { store.remove([saved.id], forGood: true) }
    }

    private func checkEditorLifetime() {
        guard let item = store.items.first, let copy = store.items.last else { return expect(false, "crop fixtures exist") }
        weak var original: MarkupModel?
        weak var cropped: MarkupModel?
        do {
            let history = CropHistory(MarkupModel(item: item, store: store))
            original = history.models.last
            original?.onCropped?(copy)
            cropped = history.models.last
            expect(cropped?.item.id == copy.id && cropped?.canUndo == true, "The cropped picture can return to its original")
        }
        expect(original == nil && cropped == nil, "Closing an editor releases its pictures and crop history")
    }

    func checkEditorTools() {
        guard let item = store.items.last else { return expect(false, "editor fixture exists") }
        let size = CGSize(width: 600, height: 460)
        let zoom = PictureZoom()
        zoom.fit(room: size)
        zoom.zoom(to: 1.1, animated: false)
        expect((1320...2048).contains(zoom.pixels(density: 2)), "A slight pinch requests only enough pixels for the zoomed view")
        let point = CGPoint(x: 260, y: 180)
        let model = MarkupModel(item: item, store: store)
        model.tool = .arrow
        model.click(at: point, in: size)
        expect(model.markers.last?.style == .arrow && model.editing == model.markers.last?.id,
               "An arrow opens its note as it is placed")
        let arrow = model.markers.last
        if let id = model.editing { model.text(of: id).wrappedValue = "Here" }
        model.click(at: CGPoint(x: 100, y: 400), in: size)
        expect(model.markers.count(where: { $0.arrowTail != nil }) == 2 && model.markers.last?.id != arrow?.id, "A click after a written note places the next arrow")
        model.click(at: CGPoint(x: 100, y: 400), in: size)
        expect(model.markers.count(where: { $0.arrowTail != nil }) == 2, "A second click on the same spot stays with that arrow")
        model.undo()
        model.tool = .crop
        model.endCrop()
        expect(model.tool == .arrow, "Canceling a crop restores the tool that was in use")
        model.tool = .mark
        expect(model.markers.last?.arrowTail == arrow?.arrowTail && model.markers.last?.tip == arrow?.tip, "Picking Mark leaves the previous arrow alone")
        model.undo()
        let (markers, hidden) = (model.markers, model.hidden)
        for tool in [MarkupModel.Tool.hide, .crop, .background] {
            model.tool = tool
            model.click(at: point, in: size)
            expect(model.markers == markers && model.hidden == hidden && model.editing == nil, "A bare click with \(tool) changes nothing")
        }
        let box = ScreenBox(CGRect(x: 200, y: 120, width: 130, height: 75), .surface)
        let other = ScreenBox(CGRect(x: 400, y: 300, width: 120, height: 60), .surface)
        model.learn([other], at: size)
        let doubled = CGSize(width: size.width * 2, height: size.height * 2)
        expect(model.targets(in: doubled).boxes.first?.rect.width == other.rect.width * 2,
               "Zooming keeps the editor targets on the picture")
        model.learn([box, other], at: size, in: Upright.image(at: item.url))
        expect(model.targets(in: doubled).boxes.count == 2, "A new reading replaces targets even at the same zoom")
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
        expect(model.editing == model.markers.last?.id && model.markers.count == count + 2, "A bare spot gets a note of its own, also with another one open")
        _ = model.endNote(on: Key.escape)
        expect(model.markers.count == count + 1, "Escape drops a spot that has no words")
        model.tool = .arrow
        model.click(at: bare, in: size)
        model.undo()
        expect(model.markers.count == count + 1 && model.editing == nil, "Undo takes back an arrow just placed")
        let numbered = model.showsNumbers, marks = model.markers
        model.toggleNumbers()
        model.undo()
        expect(model.showsNumbers == numbered && model.markers == marks && store.item(model.item.id)?.numbering == model.numbering,
               "Undo takes back Numbers, not the mark before it")
        model.tool = .hide
        model.click(at: point, in: size)
        expect(model.hidden.covered.count == hidden.covered.count + 1, "Clicking a thing with Vanish covers it")
        model.hidden = hidden
        model.save()
        checkLooks(model)
    }

    /// Prevents a capture of one terminal tab being filed under the project of another.
    /// A cover drawn by hand stays through anything that looks for private details.
    /// A tool that copies a screenshot and saves it too gives one item, but two screenshots of the
    /// same size taken in a row are two.
    func checkTwins() async {
        let files = Self.folder.appendingPathComponent("Twins", isDirectory: true)
        try? FileManager.default.createDirectory(at: files, withIntermediateDirectories: true)
        func arrive(_ picture: Data, _ source: ShelfItem.Source, _ name: String) -> ShelfItem? {
            let file = files.appendingPathComponent(name + ".png")
            guard (try? picture.write(to: file)) != nil, let size = Upright.pixelSize(at: file) else { return nil }
            let item = ShelfItem(url: file, kind: .image, source: source, createdAt: Date(),
                                 pixelWidth: size.width, pixelHeight: size.height, ownsFile: source == .clipboard)
            store.add(item)
            return item
        }
        func kept(_ item: ShelfItem) -> Bool {
            store.item(item.id) != nil && FileManager.default.fileExists(atPath: item.url.path)
        }
        let picture = Self.picture(wide: true)
        // The same size, with one thing changed on it.
        guard let canvas = NSBitmapImageRep(data: picture)?.cgImage?.canvas() else { return expect(false, "twin fixture renders") }
        canvas.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
        canvas.fill(CGRect(x: 700, y: 200, width: 12, height: 12))
        guard let changed = canvas.makeImage()?.encoded(as: .png),
              let copied = arrive(picture, .clipboard, "copied"), let other = arrive(changed, .screenshotFolder, "other")
        else { return expect(false, "twin fixtures are added") }
        _ = await wait { kept(other) }
        expect(kept(copied) && kept(other), "two different screenshots of one size are both kept")
        guard let saved = arrive(picture, .screenshotFolder, "saved") else { return expect(false, "twin fixtures are added") }
        _ = await wait { kept(saved) }
        expect(kept(saved) && kept(other) && !kept(copied), "a screenshot both copied and saved is one item, the saved one")
        guard let late = arrive(picture, .clipboard, "late") else { return expect(false, "twin fixtures are added") }
        _ = await wait { !FileManager.default.fileExists(atPath: late.url.path) }
        expect(kept(saved) && !kept(late), "a copy that comes after its saved file is left out")
        store.remove([copied.id, other.id, saved.id, late.id], forGood: true)
    }

    /// Items on a USB drive left the shelf for good, notes and all, as soon as it was unplugged.
    func checkAwayDrive() async {
        func arrive(_ url: URL) -> UUID {
            let item = ShelfItem(url: url, kind: .file, source: .downloads, createdAt: Date(), ownsFile: false)
            store.add(item)
            return item.id
        }
        let away = arrive(URL(fileURLWithPath: "/Volumes/Snapario check \(UUID().uuidString)/plan.pdf"))
        let deleted = arrive(Self.folder.appendingPathComponent("deleted \(UUID().uuidString).pdf"))
        store.purge()
        _ = await wait { self.store.item(deleted) == nil }
        expect(store.item(deleted) == nil, "an item whose file was deleted leaves the shelf")
        expect(store.item(away) != nil, "an item whose drive is unplugged stays on the shelf")
        store.clear([away])
        store.takeBack()
        expect(store.item(away) != nil, "Undo brings back an item whose drive is unplugged")
        store.remove([away, deleted])
    }

    func checkCovers() async {
        guard let image = NSBitmapImageRep(data: Self.picture(wide: true))?.cgImage,
              let id = store.addCapture(Capture(image: image, scale: 1, area: .zero, windowID: nil, marks: []), window: nil, hold: false)
        else { return expect(false, "cover fixture is added") }
        _ = await wait { self.store.item(id)?.searched == .details }
        let drawn = HiddenArea(CGRect(x: 0.4, y: 0.4, width: 0.2, height: 0.2))
        store.setMarkup(markers: [], hidden: [drawn], for: id)
        // As after an update that finds more than before.
        store.record(id) { $0.searched = [] }
        store.searchForPrivate(id, thenHide: true)
        _ = await wait { self.store.item(id)?.searched == .details }
        await pause(0.3)
        expect(store.item(id)?.covered == [drawn], "searching again never takes off a cover drawn by hand")
        let found = HiddenArea(CGRect(x: 0.1, y: 0.1, width: 0.2, height: 0.1), standIn: "name@example.com")
        store.setMarkup(markers: [], hidden: [found, drawn], for: id)
        guard let item = store.item(id) else { return }
        MarkupModel(item: item, store: store).toggleHiding()
        expect(store.item(id)?.covered == [drawn], "the editor shows found details and keeps a cover drawn by hand")

        // As after an update that finds more, first with a picture that cannot be read right now.
        let defaults = UserDefaults.standard, rules = defaults.object(forKey: "privateSearchRules")
        defer { defaults.set(rules, forKey: "privateSearchRules") }
        store.setMarkup(markers: [], hidden: [found, drawn], for: id)
        let away = item.url.appendingPathExtension("away")
        try? FileManager.default.moveItem(at: item.url, to: away)
        defaults.set(0, forKey: "privateSearchRules")
        store.searchOutdated()
        expect(store.item(id)?.covered == [found, drawn], "a new search keeps the covers while it looks")
        await pause(0.5)
        expect(store.item(id)?.covered == [found, drawn], "a new search that fails keeps the covers")
        try? FileManager.default.moveItem(at: away, to: item.url)
        store.searchOutdated()
        _ = await wait { self.store.item(id)?.searched == .details }
        expect(store.item(id)?.searched == .details && store.item(id)?.hidden == [drawn],
               "the next search makes up for it, and what it no longer finds goes")
        store.remove([id])

        // The picture as it was taken stayed on the clipboard after its covered copy failed.
        guard let bare = store.addCapture(Capture(image: image, scale: 1, area: .zero, windowID: nil, marks: []), window: nil, hold: false),
              let taken = store.item(bare) else { return expect(false, "clipboard fixture is added") }
        _ = await wait { self.store.item(bare)?.searched == .details && !self.store.exports.isRemaking(bare) }
        expect(store.clipboard.item == bare && store.clipboard.holds, "a new capture is on the clipboard")
        try? FileManager.default.moveItem(at: taken.url, to: away)
        store.setMarkup(markers: [], hidden: [drawn], for: bare)
        store.copyFinishedPicture(of: bare)
        _ = await wait { !self.store.exports.isRemaking(bare) }
        expect((NSPasteboard.shelf.types ?? []).isEmpty, "a covered copy that fails takes the bare picture off the clipboard")
        try? FileManager.default.moveItem(at: away, to: taken.url)

        // What was hidden while capturing never goes out uncovered, not even for the moment it takes to draw.
        var capture = Capture(image: image, scale: 1, area: .zero, windowID: nil, marks: [])
        capture.hidden = [drawn]
        if let covered = store.addCapture(capture, window: nil, hold: false) {
            expect((NSPasteboard.shelf.types ?? []).isEmpty && store.item(covered)?.hidden == [drawn], "a capture with a hidden part waits with the clipboard empty")
            _ = await wait { self.store.clipboard.holds && !self.store.exports.isRemaking(covered) }
            let pasted = NSPasteboard.shelf.data(forType: .png).flatMap { NSBitmapImageRep(data: $0)?.cgImage }
            expect(pasted != nil && pasted?.rgbaBytes(width: image.width, height: image.height) != image.rgbaBytes(width: image.width, height: image.height), "then the covered picture is on it")
            store.remove([covered], forGood: true)
            store.copyFinishedPicture(of: bare)
        } else { expect(false, "a capture with a hidden part is added") }
        // Held for private details, and then no rule asks for it: it is let go as it was marked up.
        if let held = store.addCapture(capture, window: nil, hold: true) {
            store.release(held)
            expect((NSPasteboard.shelf.types ?? []).isEmpty, "a held capture with a hidden part is let go with the clipboard still empty")
            _ = await wait { self.store.clipboard.item == held && self.store.clipboard.holds }
            let pasted = NSPasteboard.shelf.data(forType: .png).flatMap { NSBitmapImageRep(data: $0)?.cgImage }
            expect(pasted != nil && pasted?.rgbaBytes(width: image.width, height: image.height) != image.rgbaBytes(width: image.width, height: image.height), "and its covered picture comes on it")
            store.remove([held], forGood: true)
            store.copyFinishedPicture(of: bare)
        }

        // What was removed by hand comes back whole, to its old place.
        let before = store.items.map(\.id)
        store.clear([before[0], bare])
        expect(store.items.map(\.id) == Array(before[1...].filter { $0 != bare }) && !FileManager.default.fileExists(atPath: taken.url.path), "removing takes items and their files away")
        store.takeBack()
        expect(store.items.map(\.id) == before && FileManager.default.fileExists(atPath: taken.url.path) && store.toast == nil, "Undo brings them back, files too")
        store.remove([bare], forGood: true)
    }

    /// A list that could not be written looked saved, and was gone at the next start.
    func checkUnsaved() async {
        let files = FileManager.default, id = store.items[0].id, project = store.items[0].project
        func onDisk() -> String? { ShelfDisk.items()?.first { $0.id == id }?.project }
        var told = 0
        let onUnsaved = store.onUnsaved
        store.onUnsaved = { told += 1 }
        try? files.setAttributes([.posixPermissions: 0o500], ofItemAtPath: Self.folder.path)
        store.record(id) { $0.project = "Unsaved" }
        store.record(id) { $0.project = "Unsaved 2" }
        expect(told == 1 && store.toast?.hasPrefix("Couldn’t save") == true && !store.saveUnsaved(), "a save that fails is told, once")
        try? files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: Self.folder.path)
        expect(onDisk() != "Unsaved 2" && store.saveUnsaved() && onDisk() == "Unsaved 2", "it is saved once it can be")
        store.onUnsaved = onUnsaved
        store.record(id) { $0.project = project }
    }

    func checkProjects() async {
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
        // Captures are also placed in the background, which would take the one being tried here.
        _ = await wait { store.placing == nil }
        expect(await placed(plain, in: [harbour]) == "harbour.test", "a tab in a worktree gives its repository's project")
        expect(await placed(plain, in: [marigold, harbour]) == nil, "with two tabs that may be in front, a capture is in neither project")
        expect(await placed(worded, in: [marigold, harbour]) == "marigold.test", "the picture tells which of two tabs it is of")
        // The name of a tab behind is in the picture as well.
        expect(await placed(worded, in: [NSHomeDirectory(), marigold]) == nil, "a tab in no project does not take the project of another")
        expect(await placed(worded, in: [harbour]) == "harbour.test", "the tab in front counts for more than a word in the picture")
    }

    /// Changing the background in the editor: kept at once, and one step to undo.
    func checkLooks(_ model: MarkupModel) {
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

    /// What a file shows. Its bytes change when it is packed, a moment after it is made.
    private static func pixels(_ file: URL) -> [UInt8]? {
        Upright.image(at: file).flatMap { $0.rgbaBytes(width: $0.width, height: $0.height) }
    }

    func checkFrames() async {
        guard var item = store.items.first, let original = Self.pixels(item.url),
              let image = Upright.image(at: item.url) else { return expect(false, "frame fixture opens") }
        let size = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let model = MarkupModel(item: item, store: store)
        var style = CaptureFrame(.studio)
        style.footer = false
        model.look = style
        model.keepLook()
        expect(ShelfDisk.items()?.first(where: { $0.id == item.id })?.frame == style, "framing survives a shelf reload")
        model.undo()
        expect(store.item(item.id)?.frame == item.frame, "Undo restores a legacy capture with no frame")
        model.look = style
        model.keepLook()
        item.frame = style
        let box = CGRect(x: 60, y: 50, width: 110, height: 48)
        item.markers = [Marker(box, on: size, cornerRadius: 9)]
        // Pixels get random colours on every export. A melted photo is the same each time.
        item.hidden = [HiddenArea(CGRect(x: 0.3, y: 0.65, width: 0.45, height: 0.3), face: true)]
        let options = Annotator.Options(context: true, shrink: false, presentation: true)
        guard let shared = Annotator.render(item, options)?.0,
              let clean = Annotator.render(item, .agent)?.0 else { return expect(false, "frame renders") }
        let offset = (shared.width - image.width) / 2
        expect(offset > 0 && shared.height == image.height + 2 * offset, "sharing adds an even frame without a footer")
        expect(clean.width == image.width && clean.height == image.height, "agent omits the background and strip")
        let stage = Annotator.stage(item, options)
        var plain = item
        plain.frame = CaptureFrame(.clean)
        plain.frame?.footer = false
        let small = Annotator.stage(plain, options, longSide: 220)?.image
        expect(small.map { max($0.width, $0.height) == 220 } == true, "A plain preview also fits the requested pixel budget")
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
        checkSharpness(of: image, as: item)
        checkLighterSharing(of: item)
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
        expect(Self.pixels(item.url) == original, "style, undo and export leave the original's pixels unchanged")
        item.awaitingCheck = true
        expect(Annotator.render(item, .agent) == nil && Annotator.render(item, options) == nil, "both exports wait for privacy checks")
    }

    /// What is shared must hold the capture pixel for pixel, and say it is a Retina one.
    private func checkSharpness(of image: CGImage, as item: ShelfItem) {
        // Nearly as wide as the shape, so the strip only fits once the canvas has grown.
        let (width, height) = (1601, 903)
        let canvas = CGContext.rgba(width, height, space: CGColorSpace(name: CGColorSpace.sRGB))
        canvas?.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        let file = Self.folder.appendingPathComponent("Retina.png")
        guard let picture = canvas?.makeImage(), picture.writePNG(to: file, dpi: 144) else { return expect(false, "Retina fixture is written") }
        defer { try? FileManager.default.removeItem(at: file) }
        var retina = item
        (retina.url, retina.pixelWidth, retina.pixelHeight, retina.title) = (file, width, height, "Example")
        (retina.markers, retina.hidden) = (nil, nil)
        var frame = CaptureFrame(.solid)
        (frame.footer, frame.rounding) = (true, 0)
        for shape in [CaptureFrame.Canvas.wide, .portrait, .story, .square] {
            frame.canvas = shape
            retina.frame = frame
            for blend in [true, false] {
                let options = Annotator.Options(context: true, shrink: false, presentation: true, blendStrip: blend)
                guard let (made, place) = Annotator.stage(retina, options) else { return expect(false, "\(shape.rawValue) renders") }
                let spot = CGRect(x: (place.minX * CGFloat(made.width)).rounded(), y: (place.minY * CGFloat(made.height)).rounded(),
                                  width: CGFloat(width), height: CGFloat(height))
                expect(made.cropping(to: spot)?.rgbaBytes(width: width, height: height) == picture.rgbaBytes(width: width, height: height),
                       "\(shape.rawValue) with \(blend ? "a blended" : "a separate") strip keeps every pixel")
                if !blend, let bytes = made.rgbaBytes(width: made.width, height: made.height) {
                    let last = (made.height - 1) * made.width * 4
                    expect(bytes[last] < 80 && bytes[last + (made.width - 1) * 4] < 80, "the strip spans the whole of \(shape.rawValue)")
                }
            }
        }
        let crop = MarkupModel.croppedImage(retina, region: CGRect(x: 0.1, y: 0.1, width: 0.5, height: 0.5))
        expect(crop.flatMap { NSBitmapImageRep(data: $0.0) }.map { abs($0.size.width * 2 - CGFloat($0.pixelsWide)) < 1 } == true,
               "a crop of a Retina capture stays one")
        for mode in PictureBoard.Mode.allCases {
            let board = PictureBoard.render(.init(items: [retina, retina], mode: mode))
            expect(board?.dpi.map { abs($0 - 144) < 0.1 } == true, "\(mode.rawValue) of Retina captures stays one")
        }
    }

    /// A grainy picture goes out light, with the exact one beside it for the folder and for apps that
    /// take only a PNG. With the setting off, and for an agent, it is a PNG.
    private func checkLighterSharing(of item: ShelfItem) {
        let side = 1600
        var pixels = [UInt8](repeating: 255, count: side * side * 4)
        for i in pixels.indices where i % 4 != 3 { pixels[i] = .random(in: 100...110) }
        let picture = pixels.withUnsafeMutableBytes { CGContext.rgba(side, side, space: CGColorSpace(name: CGColorSpace.sRGB), data: $0.baseAddress)?.makeImage() }
        let file = Self.folder.appendingPathComponent("Grain.png"), folder = ShelfDisk.newExportFolder(for: item.id)
        guard picture?.writePNG(to: file, dpi: 144) == true else { return expect(false, "grainy fixture is written") }
        defer { [file, folder].forEach { try? FileManager.default.removeItem(at: $0) } }
        var grainy = item
        (grainy.url, grainy.pixelWidth, grainy.pixelHeight, grainy.title) = (file, side, side, "Grain")
        (grainy.markers, grainy.hidden, grainy.frame) = (nil, nil, nil)
        var options = Annotator.Options(context: false, shrink: false, presentation: true, light: true)
        let light = Annotator.export(grainy, options, into: folder)
        let exact = light.map(Annotator.exact)
        expect(light?.pathExtension == "jpg" && light.flatMap(Upright.dpi(at:)).map { abs($0 - 144) < 1 } == true, "a grainy picture is shared as a lighter file")
        expect(exact?.pathExtension == "png", "a PNG is kept beside it (\(exact?.lastPathComponent ?? "nothing"))")
        expect(exact.flatMap(Self.pixels) == Self.pixels(file), "and it is the exact picture")
        if let light {
            let clipboard = OwnClipboard()
            clipboard.put(light, of: item.id) {}
            let types = NSPasteboard.shelf.types ?? []
            expect(types.contains(.png) && types.contains(NSPasteboard.PasteboardType("public.jpeg")) && types.contains(.fileURL),
                   "a paste gets the lighter file, or a PNG where only that is taken")
            NSPasteboard.shelf.clearContents()
        }
        options.light = false
        expect(!Annotator.hasAdditions(grainy, options), "with the setting off a plain picture goes out as it is")
        expect(Annotator.export(grainy, .agent, into: folder)?.pathExtension == "png", "an agent gets a PNG")
    }

    func checkStyles() async {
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
        let kept = Annotator.render(first, options)?.0.rgbaBytes(width: 96, height: 60)
        first.desktopImage = UUID()
        expect(kept != nil && Annotator.render(first, options)?.0.rgbaBytes(width: 96, height: 60) != kept,
               "saved desktop resolves without a live display")
        first.frame = CaptureFrame(.transparent)
        first.frame?.footer = false
        first.frame?.shadowStrength = 0
        let alpha = Annotator.render(first, ShelfExports.options)?.0.rgbaBytes(width: 100, height: 100)
        expect(alpha?[3] == 0 && alpha?[(50 * 100 + 50) * 4 + 3] == 255, "transparent padding keeps the subject opaque")
        if let page = FramedPicture(original, frame: CaptureFrame(.transparent)).compose(wallpaper: nil, logo: nil, strip: nil),
           let pixels = page.rgbaBytes(width: page.width, height: page.height) {
            let bottom = ((page.height - 1) * page.width + page.width / 2) * 4
            expect(pixels[bottom + 3] <= 1, "the shadow fades out before the canvas cuts it off")
        } else { expect(false, "a transparent frame renders") }
        first.frame = CaptureFrame(.solid)
        first.frame?.color = 0xfff8ef
        first.frame?.footer = true
        first.frame?.shadowStrength = 0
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
            let page = FramedPicture(original, frame: spacious).compose(wallpaper: nil, logo: nil, strip: strip)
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
                    // The tile's light changes each colour a little.
                    if data[i] < 45 && [i - 4, i + 4, i - page.width * 4, i + page.width * 4].allSatisfy({
                        data[$0] > 225 && data[$0 + 1] < 45 && data[$0 + 2] > 225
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
        library.cleanUp(items: ShelfDisk.items() ?? [])
        expect(FileManager.default.fileExists(atPath: library.url(logo).path), "referenced artwork survives cleanup")
    }
}
#endif
