import AppKit
import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// What is marked on one picture while its editor is open: the numbered notes and the hidden
/// parts. Every change is saved as it is made, and can be taken back.
@Observable
final class MarkupModel {
    let item: ShelfItem
    let store: ShelfStore
    var markers: [Marker]
    var hidden: [HiddenArea]
    /// The picture's own choice of whether marks carry numbers. Nil leaves it to the marks.
    private(set) var numbering: Numbering?
    /// The note being typed.
    var editing: UUID? {
        didSet { if editing != nil { fresh = nil } }
    }
    /// The arrow or box just placed, until anything else happens. Typing then writes its note,
    /// so a mark needs no click to start saying what is off.
    private(set) var fresh: UUID?
    /// How far off a mark's line a click still counts as on it, in points on screen.
    static let hitReach: CGFloat = 12

    enum Tool: CaseIterable {
        case mark, arrow, hide, crop, background

        /// Whether the marks answer to the pointer while this tool is in use.
        var marks: Bool { self == .mark || self == .arrow }
    }

    var tool = Tool.mark {
        didSet {
            guard oldValue != tool else { return }
            editing = nil
            fresh = nil
            if oldValue == .crop { crop = nil } else if tool == .crop { beforeCrop = oldValue }
            keepLook()
        }
    }
    private var beforeCrop = Tool.mark
    /// The part to keep, in shares of the picture.
    var crop: CGRect?

    func endCrop() { tool = beforeCrop }

    /// How the next box is drawn. A mark switched to a highlight makes the next one a highlight too.
    private(set) var boxStyle = Marker.Style.outline

    /// What is in the picture: the things a click can mean. Found once, at `scanned` size.
    private var things: [ScreenBox] = []
    private var scanned = CGSize.zero

    func learn(_ boxes: [ScreenBox], at size: CGSize) { (things, scanned) = (boxes, size) }

    nonisolated static func things(in url: URL) -> (boxes: [ScreenBox], size: CGSize) {
        guard let image = Upright.image(at: url) else { return ([], .zero) }
        let factor = min(1, 1800 / CGFloat(max(image.width, image.height)))
        let size = CGSize(width: CGFloat(image.width) * factor, height: CGFloat(image.height) * factor)
        return (ScreenBoxes.find(in: image, size: size), size)
    }

    func things(in size: CGSize) -> [ScreenBox] {
        guard scanned.width > 0, scanned.height > 0 else { return [] }
        let fit = CGAffineTransform(scaleX: size.width / scanned.width, y: size.height / scanned.height)
        return things.map { box in
            var box = box
            box.rect = box.rect.applying(fit)
            box.cornerRadius = box.cornerRadius.map { $0 * min(fit.a, fit.d) }
            return box
        }
    }

    /// The background and frame on screen. A change is kept a moment after the last one, so a
    /// slider leaves one step to undo, not fifty.
    var look: CaptureFrame {
        didSet {
            guard look != oldValue else { return }
            keeping?.cancel()
            keeping = Task {
                try? await Task.sleep(for: .milliseconds(350))
                if !Task.isCancelled { keepLook() }
            }
        }
    }
    private var keeping: Task<Void, Never>?

    /// Keeps a change that is still waiting, as one step to undo.
    func keepLook() {
        guard let waiting = keeping else { return }
        waiting.cancel()
        keeping = nil
        guard let current = store.item(item.id), (current.frame ?? CaptureFrame()) != look else { return }
        history.append(.frame(current.frame))
        store.update(item.id) { $0.frame = self.look }
        changed = true
    }

    /// The background was changed on the shelf. One still being chosen here wins.
    func follow(_ frame: CaptureFrame?) {
        guard keeping == nil, let frame, frame != look else { return }
        look = frame
    }

    var processing = false
    /// True once anything was changed here, so the finished picture is copied on the way out.
    private(set) var changed = false
    /// The notes and hidden parts as they were before each change, newest last.
    private var history: [Step] = []
    /// Leaves a cropped copy for the picture it was cut from. Undo does this once there is
    /// nothing else to take back.
    private let uncrop: (() -> Void)?
    /// Moves the editor on to the copy just cropped.
    @ObservationIgnored var onCropped: ((ShelfItem) -> Void)?

    private enum Step {
        case markup(markers: [Marker], hidden: [HiddenArea])
        case frame(CaptureFrame?)
    }

    /// `uncrop` is given for a copy that was just cropped here, which is a change to copy on the way out.
    init(item: ShelfItem, store: ShelfStore, uncrop: (() -> Void)? = nil) {
        self.item = item
        self.store = store
        self.uncrop = uncrop
        changed = uncrop != nil
        look = item.frame ?? CaptureFrame()
        markers = item.markers ?? []
        hidden = item.hidden ?? []
        numbering = item.numbering
    }

    /// Whether the marks carry numbers in this picture right now.
    var showsNumbers: Bool { Numbering.shows(numbering, markers: markers.count) }

    /// Shows or leaves out the numbers. A choice the marks would make themselves is not kept, so
    /// the picture goes on deciding by how many there are.
    func toggleNumbers() {
        let wanted = !showsNumbers
        numbering = Numbering.shows(nil, markers: markers.count) == wanted ? nil : wanted ? .always : .never
        store.update(item.id) { $0.numbering = self.numbering }
        changed = true
    }

    var canUndo: Bool { !history.isEmpty || uncrop != nil || look != store.item(item.id)?.frame ?? CaptureFrame() }

    func save() {
        let before = store.item(item.id).map { Step.markup(markers: $0.markers ?? [], hidden: $0.hidden ?? []) }
        guard store.setMarkup(markers: markers, hidden: hidden, for: item.id) else { return }
        changed = true
        if let before { history.append(before) }
    }

    /// Take back only the edited layer. Undoing a style never changes privacy covers.
    func undo() {
        keepLook()
        guard let step = history.popLast() else {
            guard let uncrop else { return }
            changed = false
            return uncrop()
        }
        editing = nil
        fresh = nil
        switch step {
        case .frame(let frame):
            store.update(item.id) { $0.frame = frame }
            look = frame ?? CaptureFrame()
        case .markup(let previous, let covers):
            (markers, hidden) = (previous, covers)
            store.setMarkup(markers: markers, hidden: hidden, for: item.id)
        }
    }

    /// Back here from a cropped copy: what was changed before the crop still counts.
    func comeBack() { changed = !history.isEmpty }

    func clear() {
        editing = nil
        fresh = nil
        markers = []
        // Boxes drawn by hand go. Found details stay known, switched off.
        hidden = hidden.filter(\.wasFound).all(off: true)
        save()
    }

    // MARK: Notes

    /// What a click at this point would act on, drawn as a preview under the pointer.
    func target(at point: CGPoint, in size: CGSize) -> ScreenBox? {
        guard tool == .mark || tool == .hide || tool == .crop, !NSEvent.modifierFlags.contains(.command) else { return nil }
        return Marker.target(at: point, in: things(in: size), picture: CGRect(origin: .zero, size: size), finest: tool == .hide)
    }

    /// The mark a click here is about, if it is one that is already on the picture.
    func marked(at point: CGPoint, in size: CGSize, target: ScreenBox? = nil) -> Marker? {
        Marker.hit(at: point, in: size, among: markers, reach: Self.hitReach)
            ?? target.flatMap { Marker.around($0.rect, in: size, among: markers) }
    }

    func click(at point: CGPoint, in size: CGSize, target: ScreenBox? = nil) {
        // A click away from a written note only finishes it.
        if tool.marks, let id = editing, markers.contains(where: { $0.id == id && !$0.note.isEmpty }) {
            editing = nil
            return
        }
        switch tool {
        case .mark:
            // A click on an arrow or a box is about that mark, not a second one beside it.
            if let marked = marked(at: point, in: size, target: target) {
                editing = marked.id
            } else if let target {
                addBox(target.rect, corner: target.cornerRadius, in: size)
            } else {
                let marker = Marker(x: point.x / size.width, y: point.y / size.height)
                markers.append(marker)
                editing = marker.id
            }
        case .arrow:
            addArrow(to: point, in: size)
        case .hide:
            let spot = CGPoint(x: point.x / size.width, y: point.y / size.height)
            if let known = hidden.firstIndex(where: { $0.off == true && $0.contains(spot) }) {
                hidden[known].off = nil
            } else if let target {
                cover(target.rect, in: size)
            }
        case .crop:
            if let target { keep(target.rect, in: size) }
        case .background:
            break
        }
    }

    /// Picks the part a crop keeps.
    func keep(_ rect: CGRect, in size: CGSize) {
        let part = rect.intersection(CGRect(origin: .zero, size: size))
        guard part.width > 4, part.height > 4 else { return }
        crop = part.applying(CGAffineTransform(scaleX: 1 / size.width, y: 1 / size.height))
    }

    func addArrow(to tip: CGPoint, from start: CGPoint? = nil, in size: CGSize) {
        let marker = Marker.pointing(to: tip, from: start, in: size)
        markers.append(marker)
        fresh = marker.id
        save()
    }

    func addBox(_ rect: CGRect, corner: CGFloat?, in size: CGSize) {
        let bounds = CGRect(origin: .zero, size: size)
        let cut = rect.intersection(bounds)
        guard !cut.isEmpty else { return }
        var marker = Marker(cut, on: bounds, cornerRadius: corner)
        marker.style = boxStyle
        markers.append(marker)
        fresh = marker.id
        save()
    }

    /// Turns a box into a highlight, or back.
    func toggleHighlight(_ id: UUID) {
        guard let index = markers.firstIndex(where: { $0.id == id && $0.width != nil }) else { return }
        boxStyle = markers[index].style == .highlight ? .outline : .highlight
        markers[index].style = boxStyle
        save()
    }

    /// The mark that typing would write a note for: the one just placed, while it has no words.
    var markForTyping: Marker? {
        markers.first { $0.id == fresh && $0.note.isEmpty }
    }

    func remove(_ marker: Marker) {
        editing = nil
        fresh = nil
        markers.removeAll { $0.id == marker.id }
        save()
    }

    /// Escape ends the note being typed. Escape or Backspace in an empty note takes the
    /// note away, so a number dropped by mistake is gone with one key. False for any other
    /// key, which is the text field's own.
    func endNote(on keyCode: UInt16) -> Bool {
        guard let marker = markers.first(where: { $0.id == editing }),
              keyCode == Key.escape || keyCode == Key.backspace
        else { return false }
        // A box was drawn on purpose, so Escape only leaves its note; Backspace removes it.
        if marker.note.isEmpty, (marker.width == nil && marker.arrowTail == nil) || keyCode == Key.backspace {
            remove(marker)
        } else if keyCode == Key.escape {
            editing = nil
        } else {
            return false
        }
        return true
    }

    func text(of id: UUID) -> Binding<String> {
        Binding(
            get: { self.markers.first { $0.id == id }?.note ?? "" },
            set: { text in
                if let index = self.markers.firstIndex(where: { $0.id == id }) { self.markers[index].note = text }
            })
    }

    /// Puts a note on the side of its number that the pointer is on. `point` and `size` are
    /// in the picture's own points on screen.
    func pull(_ id: UUID, toward point: CGPoint, in size: CGSize) {
        guard let index = markers.firstIndex(where: { $0.id == id }), size != .zero else { return }
        let anchor = markers[index].anchor
        let dx = point.x - anchor.x * size.width
        let dy = point.y - anchor.y * size.height
        markers[index].side = abs(dx) > abs(dy) ? (dx > 0 ? .right : .left) : (dy > 0 ? .below : .above)
    }

    func move(_ id: UUID, to point: CGPoint, in size: CGSize) {
        guard let index = markers.firstIndex(where: { $0.id == id }) else { return }
        if let tail = markers[index].arrowTail {
            let tip = CGPoint(x: markers[index].x, y: markers[index].y)
            let dx = min(max(point.x / size.width - tail.x, -min(tail.x, tip.x)), 1 - max(tail.x, tip.x))
            let dy = min(max(point.y / size.height - tail.y, -min(tail.y, tip.y)), 1 - max(tail.y, tip.y))
            markers[index].arrowTail = CGPoint(x: tail.x + dx, y: tail.y + dy)
            markers[index].x += dx
            markers[index].y += dy
            return
        }
        // A box moves with its number, and stays on the picture.
        markers[index].x = min(max(point.x / size.width, 0), 1 - (markers[index].width ?? 0))
        markers[index].y = min(max(point.y / size.height, 0), 1 - (markers[index].height ?? 0))
    }

    // MARK: Hiding

    /// Hides or shows one level, as the shelf's button does. The change comes back through
    /// the store.
    func toggleHiding(people: Bool = false) {
        save()
        store.togglePrivateDetails(in: item.id, people: people)
    }

    /// Shows a covered part again. A found detail stays known, so it can be hidden again;
    /// a box drawn by hand just goes.
    func show(_ area: HiddenArea) {
        guard let index = hidden.firstIndex(where: { $0.id == area.id }) else { return }
        if area.wasFound { hidden[index].off = true } else { hidden.remove(at: index) }
    }

    /// Hides what a drawn box is over. A box drawn just around known private details
    /// switches those back on, so they get their natural stand-in text. Any other box
    /// becomes a new hidden area of its own, and everything inside it goes.
    func cover(_ box: CGRect, in size: CGSize) {
        let box = box.intersection(CGRect(origin: .zero, size: size))
        guard box.width > 4, box.height > 4 else { return }
        let drawn = HiddenArea(
            x: box.minX / size.width, y: box.minY / size.height,
            width: box.width / size.width, height: box.height / size.height)
        let known = hidden.indices.filter { hidden[$0].wasFound && hidden[$0].overlaps(drawn) }
        // Only when those details fill most of the box. A bigger box means more than them.
        let filled = known.reduce(0) { $0 + hidden[$1].width * hidden[$1].height }
        if !known.isEmpty, filled > 0.5 * drawn.width * drawn.height {
            for index in known { hidden[index].off = nil }
        } else {
            hidden.append(drawn)
        }
    }
}

extension MarkupModel {
    func saveCrop() {
        save()
        guard let crop, let latest = store.item(item.id), !processing, latest.awaitingCheck != true else { return }
        processing = true
        Task {
            defer { processing = false }
            let result = await Task.detached(priority: .userInitiated) {
                Self.croppedImage(latest, region: crop)
            }.value
            guard let (png, region, width, height) = result, let current = store.item(item.id),
                  current.awaitingCheck != true, current.covered == latest.covered else {
                return store.show(toast: "Couldn’t crop this picture. Try again.")
            }
            let now = Date()
            let file = ShelfDisk.newCapture(named: nil, at: now)
            do { try png.write(to: file, options: [.atomic]) }
            catch { return store.show(toast: "Couldn’t save the crop.") }
            var copy = ShelfItem(url: file, kind: .image, source: .snapario, createdAt: now,
                                 sourceApp: current.sourceApp, pixelWidth: width, pixelHeight: height, ownsFile: true)
            copy.project = current.project
            copy.projectFrom = current.projectFrom
            copy.sourceBundleID = current.sourceBundleID
            copy.sourceHost = current.sourceHost
            copy.guarded = current.keepsWordsIn
            if !current.keepsWordsIn {
                copy.title = current.title
                copy.pageURL = current.pageURL
            }
            copy.markers = current.markers?.compactMap { $0.cropped(to: region) }
            copy.numbering = current.numbering
            copy.frame = current.frame?.applying(to: nil)
            store.add(copy)
            store.show(toast: "Cropped. The original is still on the shelf.")
            endCrop()
            // The copy is what gets shared from here, so the original is not put on the clipboard.
            changed = false
            onCropped?(copy)
        }
    }

    /// Cover first, then crop. No original hidden pixels get copied into the new file.
    nonisolated private static func croppedImage(_ item: ShelfItem, region: CGRect) -> (Data, CGRect, Int, Int)? {
        guard let image = item.covered.isEmpty ? Upright.image(at: item.url) : Redactor.hiding(item.covered, in: item.url)
        else { return nil }
        let size = CGSize(width: image.width, height: image.height)
        let pixels = region.applying(CGAffineTransform(scaleX: size.width, y: size.height)).integral
            .intersection(CGRect(origin: .zero, size: size))
        guard pixels.width > 1, pixels.height > 1, let cropped = image.cropping(to: pixels),
              let data = NSBitmapImageRep(cgImage: cropped).representation(using: .png, properties: [:]) else { return nil }
        return (data, pixels.applying(CGAffineTransform(scaleX: 1 / size.width, y: 1 / size.height)), cropped.width, cropped.height)
    }

    /// Saves the finished picture to a file. The shelf is left as it is.
    func saveAs(from window: NSWindow?) {
        guard let window else { return }
        editing = nil
        save()
        keepLook()
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.png, .jpeg]
        panel.showsContentTypes = true
        panel.nameFieldStringValue = store.item(item.id)?.outgoingName ?? item.outgoingName
        panel.beginSheetModal(for: window) { [self] response in
            guard response == .OK, let url = panel.url, let latest = store.item(item.id) else { return }
            let type = panel.currentContentType ?? .png
            let target = url.resolvingSymlinksInPath().standardizedFileURL
            let library = ShelfDisk.folder.resolvingSymlinksInPath().standardizedFileURL
            guard !target.path.hasPrefix(library.path + "/"),
                  !store.items.contains(where: { $0.url.resolvingSymlinksInPath().standardizedFileURL == target })
            else { return store.show(toast: "That file is on the shelf. Choose another place.") }
            Task {
                let options = await ShelfExports.presentation(for: latest)
                let data = await Task.detached(priority: .userInitiated) { Annotator.render(latest, options)?.0.encoded(as: type) }.value
                do {
                    guard let data else { throw CocoaError(.fileWriteUnknown) }
                    try data.write(to: url, options: .atomic)
                    store.show(toast: "Saved to \(url.deletingLastPathComponent().lastPathComponent).")
                } catch { store.show(toast: "Couldn’t save the picture. \(error.localizedDescription)") }
            }
        }
    }

    func copyText() {
        save()
        guard let latest = store.item(item.id), !processing, !latest.keepsWordsIn else { return }
        processing = true
        let board = NSPasteboard.shelf
        let revision = board.changeCount
        Task {
            defer { processing = false }
            let text = await Task.detached(priority: .userInitiated) { PrivateDetails.text(in: latest.url) }.value
            guard let current = store.item(item.id), !current.keepsWordsIn, hidden.covered.isEmpty,
                  board.changeCount == revision else { return store.show(toast: "Picture or clipboard changed. Try again.") }
            guard let text, !text.isEmpty else { return store.show(toast: "No text found.") }
            board.clearContents()
            board.setString(text, forType: .string)
            changed = false
            store.show(toast: "Text copied.")
        }
    }
}
