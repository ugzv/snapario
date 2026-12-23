#if DEBUG
import AVKit
import ScreenCaptureKit
import SnaparioCore
import SwiftUI

/// Clicks through the app the way a person would. It needs the screen and the keyboard, and
/// captures and records only a test window of its own.
extension SelfCheck {
    func checkByClicking(_ mode: Mode) async {
        await pause(1.5)
        if mode == .video {
            let card = Card()
            capture.onlyWindow = card.asAppWindow
            return await recordingLands(card)
        }
        let all = mode == .clicks
        if all {
            await shelfKeepsItsShape()
            await selectionAndCrop()
            await longListLoadsAsItGoes()
        }
        await isolation()
        let card = Card()
        capture.onlyWindow = card.asAppWindow
        if all {
            await captureLands(card)
            await recordingLands(card)
        }
        await selectionBarCancels()
        await clickTakesWhatIsUnderIt(card)
        await markButtonMarksAndEscapeDrops(card)
        await markedAreaKeepsTheMoment(card)
        await markedWindowStaysOnTarget(card)
        if all { await hideButtonHides() }
        card.window.orderOut(nil)
    }

    // MARK: Scenarios

    func shelfKeepsItsShape() async {
        panel.show(asked: true)
        await pause(1)
        expect(!pictures.isEmpty, "the shelf shows pictures")
        expect(picturesInsideGlass, "a very long name leaves every picture inside the shelf")
        expect(panel.screen.map { $0.visibleFrame.contains(panel.frame) } == true, "the shelf is wholly on screen")
    }

    func selectionAndCrop() async {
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

    func longListLoadsAsItGoes() async {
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

    func captureLands(_ card: Card) async {
        let count = store.items.count
        // macOS lists a new window only after a moment.
        await pause(0.5)
        capture.repeatCapture(of: card.bounds, window: card.id, frame: nil)
        guard await wait(until: { store.items.count > count }), let item = store.items.last else {
            return expect(false, "a capture lands on the shelf")
        }
        expect(FileManager.default.fileExists(atPath: item.url.path), "a capture lands on the shelf, with its file")
        expect(NSPasteboard.shelf.pasteboardItems?.isEmpty == false, "the capture is on the clipboard")
        store.remove([item.id])
    }

    func recordingLands(_ card: Card) async {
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

    func playRecording(_ item: ShelfItem) async {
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
                expect(store.selected.contains(item.id) && !panel.preview.isOpen, "Command-click selects a video without playing it")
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
        expect(await wait { !panel.preview.isOpen && player.rate == 0 }, "Escape closes the player and stops playback")
        let frames = await KeyFrames.write(of: item.url, into: Self.folder)
        expect(frames.count >= 2, "the saved video decodes and contains motion")
    }

    func selectionBarCancels() async {
        capture.begin()
        await pause(0.8)
        await snapshot("selecting")
        expect(await click("Cancel"), "the selection bar is on screen and Cancel can be clicked")
        expect(await wait { !capture.isSelecting }, "Cancel closes the selection")
    }

    /// Only these two test windows enter the frozen screen. A drag must keep the
    /// pink overlap, while a window click must reveal the white card below it.
    func isolation() async {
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

    func clickTakesWhatIsUnderIt(_ card: Card) async {
        let count = store.items.count
        guard let overlay = await openSelection() else { return }
        // Near a corner of the card, clear of its words.
        let corner = NSPoint(x: card.frame(in: overlay).minX + 12, y: card.frame(in: overlay).minY + 12)
        await drag(in: overlay, from: corner, to: corner)
        expect(await wait { !capture.isSelecting && store.items.count > count }, "a click takes what is under it")
    }

    func markButtonMarksAndEscapeDrops(_ card: Card) async {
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
    func markedAreaKeepsTheMoment(_ card: Card) async {
        let count = store.items.count
        NSPasteboard.shelf.clearContents()
        guard let overlay = await openSelection() else { return }
        card.look.turned = true
        await pause(0.8)
        let area = card.frame(in: overlay).insetBy(dx: 20, dy: 20)
        await drag(in: overlay, from: NSPoint(x: area.minX, y: area.maxY), to: NSPoint(x: area.maxX, y: area.minY), with: .option)
        expect(await wait { capture.isMarking }, "⌥ as you let go holds the pick to be marked")
        // A box 100 by 40, 60 in and 50 down from the pick's top left, then an arrow to take back.
        expect(await click("Box"), "Box can be clicked")
        await drag(in: overlay, from: NSPoint(x: area.minX + 60, y: area.maxY - 50), to: NSPoint(x: area.minX + 160, y: area.maxY - 90))
        expect(await click("Arrow"), "Arrow can be clicked")
        let spot = NSPoint(x: area.minX + 300, y: area.minY + 30)
        await drag(in: overlay, from: spot, to: spot)
        await snapshot("marking")
        press("\u{7F}", code: 51, in: overlay)
        await pause(0.3)
        expect(await click("Copy"), "Copy can be clicked")
        guard await wait(until: { store.items.count > count }), let item = store.items.last else {
            return expect(false, "a marked area lands on the shelf")
        }
        expect(item.markers?.count == 1 && item.markers?.first?.width != nil, "one box is kept, and Backspace took the arrow back")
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

    func markedWindowStaysOnTarget(_ card: Card) async {
        let count = store.items.count
        NSPasteboard.shelf.clearContents()
        guard let overlay = await openSelection() else { return }
        card.look.turned = true
        await pause(0.8)
        capture.markForTesting(window: card.asAppWindow)
        expect(await wait { capture.isMarking }, "a picked window can be marked")
        expect(await click("Box"), "Box can be clicked")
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

    func hideButtonHides() async {
        panel.show(asked: true)
        await pause(0.8)
        expect(await click("hide"), "the close button can be clicked")
        expect(await wait { !panel.isShown }, "the close button hides the shelf")
    }

    // MARK: Looking and clicking

    func openSelection() async -> NSWindow? {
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
    func copiedFile() async -> URL? {
        func copied() -> URL? { NSPasteboard.shelf.pasteboardItems?.first?.string(forType: .fileURL).flatMap(URL.init(string:)) }
        _ = await wait(10) { copied() != nil }
        return copied()
    }

    /// The colour of one pixel of a picture file, counted from its top left.
    func colour(in url: URL, at x: CGFloat, _ y: CGFloat) -> NSColor? {
        (try? Data(contentsOf: url)).flatMap(NSBitmapImageRep.init(data:))?.colorAt(x: Int(x), y: Int(y))?.usingColorSpace(.sRGB)
    }

    /// With SNAPARIO_CHECK_SHOTS=<folder>, a copy of a picture to look at afterwards.
    func keep(_ file: URL?, as name: String) {
        guard let file, let folder = ProcessInfo.processInfo.environment["SNAPARIO_CHECK_SHOTS"] else { return }
        try? FileManager.default.copyItem(at: file, to: URL(fileURLWithPath: folder).appendingPathComponent("\(name).png"))
    }

    /// With SNAPARIO_CHECK_SHOTS=<folder>, saves how the check's own windows look right now.
    func snapshot(_ name: String) async {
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
    func drag(in window: NSWindow, from start: NSPoint, to end: NSPoint, with modifiers: NSEvent.ModifierFlags = []) async {
        mouse(.leftMouseDown, at: start, in: window, with: modifiers)
        mouse(.leftMouseDragged, at: end, in: window, with: modifiers)
        mouse(.leftMouseUp, at: end, in: window, with: modifiers)
        await pause(0.4)
    }

    func mouse(_ type: NSEvent.EventType, at point: NSPoint, in window: NSWindow, with modifiers: NSEvent.ModifierFlags = []) {
        if let event = NSEvent.mouseEvent(
            with: type, location: point, modifierFlags: modifiers, timestamp: ProcessInfo.processInfo.systemUptime,
            windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1) {
            NSApp.postEvent(event, atStart: false)
        }
    }

    /// Points at a control and waits until it is found: until then a click takes its window.
    func highlight(at point: NSPoint, in overlay: NSWindow) async {
        guard let view = (overlay as? SelectionPanel)?.selectionView else { return }
        _ = await wait {
            view.pointerMoved(to: CGPoint(x: point.x, y: overlay.frame.height - point.y))
            return view.state.target.map { $0.window == nil } == true
        }
    }

    func newRecording(after count: Int) -> Bool {
        guard store.items.count > count, let item = store.items.last, item.kind == .video else { return false }
        return (item.duration ?? 0) >= 1 && FileManager.default.fileExists(atPath: item.url.path)
    }

    /// The thumbnails the shelf has built, one for each item.
    var pictures: [CellMarker.MarkerView] { CellMarker.views(in: panel) }

    private var dragSurfaces: [DragSurfaceView] { panel.contentView.map(Self.rows) ?? [] }

    /// The shelf's rows in a window.
    static func rows(in view: NSView) -> [DragSurfaceView] {
        // A long list keeps rows it no longer shows, hidden.
        if view.isHidden { return [] }
        return ((view as? DragSurfaceView).map { [$0] } ?? []) + view.subviews.flatMap(rows)
    }

    /// Every picture in a row on the shelf is known to that row, so a drag or the pointer
    /// finds the one picture and not the whole set.
    var eachPictureCanBePickedUp: Bool {
        let items = dragSurfaces.flatMap(\.items)
        return !items.isEmpty && items.allSatisfy { CellMarker.view(of: $0.id, in: panel) != nil }
    }

    var picturesInsideGlass: Bool {
        guard let glass = panel.contentView?.bounds.insetBy(dx: ShelfPanel.glassInset - 0.5, dy: 0) else { return false }
        return (pictures + CellMarker.views(in: panel, line: true)).allSatisfy { view in
            let frame = view.convert(view.bounds, to: nil)
            return frame.minX >= glass.minX && frame.maxX <= glass.maxX
        }
    }

    /// Sends a real mouse press to the middle of a marked control, so it counts only if the
    /// control is on screen and takes the click.
    func click(_ name: String) async -> Bool {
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

    func press(_ key: String, code: UInt16, with modifiers: NSEvent.ModifierFlags = [], in window: NSWindow) {
        if let event = NSEvent.keyEvent(
            with: .keyDown, location: .zero, modifierFlags: modifiers, timestamp: ProcessInfo.processInfo.systemUptime,
            windowNumber: window.windowNumber, context: nil, characters: key, charactersIgnoringModifiers: key,
            isARepeat: false, keyCode: code) {
            NSApp.postEvent(event, atStart: false)
        }
    }

    /// The window that gets captured and recorded: made-up words and a counter that keeps
    /// the picture changing.
    @Observable
    final class Look {
        /// Turns the card dark, as the screen moving on.
        var turned = false
    }

    struct Card {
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
