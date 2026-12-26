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
    /// The picture's own choice of whether marks carry numbers. Nil for none.
    private(set) var numbering: Numbering?
    /// The mark whose note is open. A mark opens its own as it is placed, so there is nothing to
    /// click before saying what is off, and one left empty is simply no note.
    var editing: UUID? {
        didSet { if editing != oldValue { openSide = editing.flatMap(calmSide) } }
    }
    /// Where the open note sits, settled as it opens so that it never moves while it is typed.
    private(set) var openSide: Marker.Side?
    /// What an open note says before it has words.
    static let prompt = "Add a note"
    /// A small copy of the picture, for notes to stay clear of what is in it.
    var small: CGImage?
    /// How far off a mark's line a click still counts as on it, in points on screen.
    static let hitReach: CGFloat = 7
    /// A shorter drag is a click with an unsteady hand.
    static let shortestDrag: CGFloat = 8
    /// A second click this near the first is about the same mark.
    static let sameSpot: CGFloat = 16
    /// The arrow placed by the last click, and where that was, in shares of the picture.
    @ObservationIgnored private var clicked: (arrow: UUID, spot: CGPoint)?

    enum Tool: CaseIterable {
        case mark, arrow, pencil, hide, crop, background

        /// Whether the marks answer to the pointer while this tool is in use.
        var marks: Bool { self == .mark || self == .arrow || self == .pencil }
    }

    var tool = Tool.mark {
        didSet {
            guard oldValue != tool else { return }
            if tool == .hide { HideAim.warmUp() }
            editing = nil
            choosingColor = false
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

    /// The colour the next mark gets. Nil for the one that stands out from the picture.
    private(set) var color = Setting.markingColor
    /// The one that does, as the picture sent will have it.
    var clearest = Annotator.markerColor
    /// Whether the colours to choose from are out.
    var choosingColor = false
    /// Whether what is hidden next is erased.
    private(set) var erases = Setting.erases
    /// Where the hand was last, in shares of the picture. What is hidden goes from there.
    @ObservationIgnored var hand: CGPoint?
    /// What was found there last, to know its shape.
    @ObservationIgnored private(set) var went: HideAim.Thing?
    /// The part hidden last, which Erase is about too.
    @ObservationIgnored private var covered: UUID?

    /// The picture itself, to measure what is hidden in it.
    @ObservationIgnored private var picture: CGImage?
    @ObservationIgnored private let aim = HideAim()
    /// Counts up when a photo was looked at, so what is under the pointer is asked again.
    private(set) var looked = 0
    /// What is in the picture: the things a click can mean. Found once, at `scanned` size.
    @ObservationIgnored private var things: [ScreenBox] = []
    @ObservationIgnored private var scanned = CGSize.zero
    @ObservationIgnored private var scaled: (size: CGSize, targets: SmartSelect.Targets, content: [CGRect])?
    /// The arrow last shown under the pointer.
    @ObservationIgnored private var shown: Marker?

    func learn(_ boxes: [ScreenBox], at size: CGSize, in picture: CGImage? = nil) {
        (things, scanned, self.picture) = (boxes, size, picture)
        scaled = nil
        aim.image = picture
        aim.onFound = { [weak self] in self?.looked += 1 }
    }

    nonisolated static func things(in url: URL) async -> (boxes: [ScreenBox], size: CGSize, picture: CGImage)? {
        guard let image = Upright.image(at: url) else { return nil }
        let factor = min(1, 1800 / CGFloat(max(image.width, image.height)))
        let size = CGSize(width: CGFloat(image.width) * factor, height: CGFloat(image.height) * factor)
        let boxes = await ScreenBoxes.read(ScreenBoxes.find(in: image, size: size), in: image, size: size)
        return (ThingShape.sharpen(boxes, in: image, size: size), size, image)
    }

    /// Pointer moves share the same geometry until a zoom, resize or new reading.
    func targets(in size: CGSize) -> SmartSelect.Targets {
        if let scaled, scaled.size == size { return scaled.targets }
        guard scanned.width > 0, scanned.height > 0 else { return SmartSelect.Targets([]) }
        let fit = CGAffineTransform(scaleX: size.width / scanned.width, y: size.height / scanned.height)
        let targets = SmartSelect.Targets(things.map { box in
            var box = box
            box.rect = box.rect.applying(fit)
            box.cornerRadius = box.cornerRadius.map { $0 * min(fit.a, fit.d) }
            return box
        })
        scaled = (size, targets, ArrowPlan.content(of: targets.boxes))
        return targets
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
    func copyOnClose() { changed = true }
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
        case numbering(Numbering?)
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

    /// Shows or leaves out the numbers, here and in the next picture that gets marked.
    func toggleNumbers() {
        let wanted = !showsNumbers
        history.append(.numbering(numbering))
        numbering = wanted ? .always : .never
        Setting.numbersMarks = wanted
        store.update(item.id) { $0.numbering = self.numbering }
        changed = true
    }

    var canUndo: Bool { !history.isEmpty || uncrop != nil || look != store.item(item.id)?.frame ?? CaptureFrame() }

    func save() {
        let before = store.item(item.id).map { Step.markup(markers: $0.markers ?? [], hidden: $0.hidden ?? []) }
        guard store.setMarkup(markers: markers, hidden: hidden, for: item.id) else { return }
        changed = true
        if let before { history.append(before) }
        // The first mark on a picture goes by the last choice.
        if numbering == nil, !markers.isEmpty, case .markup(let earlier, _) = before, earlier.isEmpty, Setting.numbersMarks {
            numbering = .always
            store.update(item.id) { $0.numbering = .always }
        }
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
        switch step {
        case .frame(let frame):
            store.update(item.id) { $0.frame = frame }
            look = frame ?? CaptureFrame()
        case .numbering(let before):
            numbering = before
            store.update(item.id) { $0.numbering = before }
        case .markup(let previous, let covers):
            (markers, hidden) = (previous, covers)
            store.setMarkup(markers: markers, hidden: hidden, for: item.id)
        }
    }

    /// Back here from a cropped copy: what was changed before the crop still counts.
    func comeBack() { changed = !history.isEmpty }

    func clear() {
        editing = nil
        markers = []
        // Boxes drawn by hand go. Found details stay known, switched off.
        let found = hidden.filter(\.wasFound)
        hidden = found.switching(found, off: true)
        save()
    }

    // MARK: Notes

    /// What a click does. The preview under the pointer is drawn from the same answer, so a click
    /// never does anything else than what was shown.
    enum Click: Equatable {
        /// Opens the note of a mark that is already there.
        case write(UUID)
        case box(ScreenBox), arrow(Marker), pin(Marker), line(Marker)
        case hide(HideAim.Thing), hideAgain(UUID)
        case keep(ScreenBox)
        case nothing
    }

    /// `now` is for the click itself, which does not wait for a photo to be looked at.
    func meaning(of point: CGPoint, in size: CGSize, now: Bool = false) -> Click {
        let free = NSEvent.modifierFlags.contains(.command)
        func target() -> ScreenBox? {
            free ? nil : Marker.target(at: point, in: targets(in: size).boxes, picture: CGRect(origin: .zero, size: size))
        }
        // A click on an arrow or a box is about that mark, not a second one beside it.
        if tool.marks, let there = Marker.hit(at: point, in: size, among: markers, reach: Self.hitReach) { return .write(there.id) }
        switch tool {
        case .mark:
            if let box = target() {
                if let there = Marker.around(box.rect, in: size, among: markers) { return .write(there.id) }
                return .box(box)
            }
            return .pin(Marker(x: point.x / size.width, y: point.y / size.height))
        case .arrow:
            if let clicked, markers.contains(where: { $0.id == clicked.arrow }), case let spot = clicked.spot.scaled(to: size),
               hypot(spot.x - point.x, spot.y - point.y) <= Self.sameSpot { return .write(clicked.arrow) }
            let arrow = plan(in: size).arrow(at: target()?.rect ?? CGRect(origin: point, size: .zero), spot: point,
                                   note: CGSize(width: Self.noteRoom, height: Self.radius * 2), shown: shown)
            shown = arrow
            return .arrow(arrow)
        case .pencil:
            let frame = CGRect(origin: .zero, size: size)
            guard let thing = target()?.rect else { return .line(Marker(stroke: Pencil.dot(at: point, unit: Self.radius), on: frame)) }
            let circle = Marker(stroke: Pencil.circle(round: thing, unit: Self.radius, in: frame), on: frame)
            if let box = circle.box, let there = Marker.around(box.scaled(to: size), in: size, among: markers) { return .write(there.id) }
            return .line(circle)
        case .hide:
            let spot = point.shares(of: size)
            if let known = hidden.first(where: { $0.off == true && $0.rect.contains(spot) }) { return .hideAgain(known.id) }
            return free ? .nothing : aim.thing(at: point, in: targets(in: size).boxes, size: size, now: now).map(Click.hide) ?? .nothing
        case .crop:
            return target().map(Click.keep) ?? .nothing
        case .background:
            return .nothing
        }
    }

    func click(at point: CGPoint, in size: CGSize) {
        hand = point.shares(of: size)
        switch meaning(of: point, in: size, now: true) {
        case .write(let id): editing = id
        case .box(let box): addBox(box.rect, corner: box.cornerRadius, in: size)
        case .arrow(let marker):
            clicked = (marker.id, point.shares(of: size))
            place(marker)
        case .pin(let marker), .line(let marker): place(marker)
        case .hide(let thing):
            went = thing
            cover(thing.spot.rect.scaled(to: size), shape: thing.mask.flatMap(ShapeMask.init), in: size)
        case .hideAgain(let id): if let index = hidden.firstIndex(where: { $0.id == id }) { hidden[index].off = nil }
        case .keep(let box): keep(box.rect, in: size)
        case .nothing: break
        }
    }

    /// Adds a mark and opens its note.
    private func place(_ marker: Marker) {
        var marker = marker
        marker.color = color
        markers.append(marker)
        save()
        editing = marker.id
    }

    /// The side where a mark's note covers the least. An arrow's follows the arrow instead.
    private func calmSide(of id: UUID) -> Marker.Side? {
        guard let small, let index = markers.firstIndex(where: { $0.id == id }), markers[index].arrowTail == nil else { return nil }
        var markers = markers
        if markers[index].note.isEmpty { markers[index].note = Self.prompt }
        return Annotator.noteLayout(for: markers, numbered: showsNumbers, on: item, small: small, ShelfExports.options)?.notes[index].side
    }

    /// Picks the part a crop keeps.
    func keep(_ rect: CGRect, in size: CGSize) {
        let part = rect.intersection(CGRect(origin: .zero, size: size))
        guard part.width > 4, part.height > 4 else { return }
        crop = part.shares(of: size)
    }

    /// About how much room a note takes beside an arrow's tail, on screen.
    private static let noteRoom: CGFloat = 120

    /// Half a number's size on screen, which the rest is measured from.
    static let radius: CGFloat = 13

    /// How to point at things on this picture, clear of what is in it and of the other marks.
    private func plan(in size: CGSize, without index: Int? = nil) -> ArrowPlan {
        _ = targets(in: size)
        let others = markers.indices.filter { $0 != index }.map { markers[$0] }
        return ArrowPlan(size: size, unit: Self.radius, content: scaled?.content ?? [], markers: others, numbered: showsNumbers)
    }

    /// The arrow a drag leaves, tidied unless ⌘ is held.
    func arrow(from start: CGPoint, to tip: CGPoint, in size: CGSize, without index: Int? = nil) -> Marker {
        guard !NSEvent.modifierFlags.contains(.command) else { return .pointing(to: tip, from: start, in: size) }
        let thing = Marker.target(at: tip, in: targets(in: size).boxes, picture: CGRect(origin: .zero, size: size))
        return plan(in: size, without: index).arrow(from: start, to: tip, on: thing?.rect)
    }

    func addArrow(to tip: CGPoint, from start: CGPoint, in size: CGSize) {
        place(arrow(from: start, to: tip, in: size))
    }

    func addLine(_ points: [CGPoint], in size: CGSize) {
        place(Marker(stroke: points, on: CGRect(origin: .zero, size: size)))
    }

    func addBox(_ rect: CGRect, corner: CGFloat?, in size: CGSize) {
        let bounds = CGRect(origin: .zero, size: size)
        let cut = rect.intersection(bounds)
        guard !cut.isEmpty else { return }
        var marker = Marker(cut, on: bounds, cornerRadius: corner)
        marker.style = boxStyle
        place(marker)
    }

    /// Whether the open box, or the next one, is a highlight.
    var highlights: Bool { (markers.first { $0.id == editing && $0.isBox }?.style ?? boxStyle) == .highlight }

    /// Turns the open box into a highlight or back, and the ones that follow with it.
    func toggleHighlight() {
        boxStyle = highlights ? .outline : .highlight
        guard let index = markers.firstIndex(where: { $0.id == editing && $0.isBox }) else { return }
        markers[index].style = boxStyle
        save()
    }

    /// The colour in force: the open mark's, or else the next one's.
    var ink: Int? { markers.first { $0.id == editing }.map(\.color) ?? color }

    /// Colours the open mark, and the ones that follow with it.
    func choose(color: Int?) {
        (self.color, Setting.markingColor) = (color, color)
        guard let index = markers.firstIndex(where: { $0.id == editing }) else { return }
        markers[index].color = color
        save()
    }

    func remove(_ marker: Marker) {
        editing = nil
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
                // The field also sets its text as it opens, which changes nothing.
                guard let index = self.markers.firstIndex(where: { $0.id == id }), self.markers[index].note != text else { return }
                self.markers[index].note = text
                // The note stays on the side it was typed on, in the picture sent too.
                if self.markers[index].side == nil, id == self.editing { self.markers[index].side = self.openSide }
            })
    }

    /// Puts a note on the side of its mark that the pointer is on.
    func pull(_ id: UUID, to side: Marker.Side) {
        guard let index = markers.firstIndex(where: { $0.id == id }) else { return }
        markers[index].side = side
        if id == editing { openSide = side }
    }

    /// Moves a pin, a box, or an arrow's tail with its note. The arrow goes on pointing at the same thing.
    func move(_ id: UUID, to point: CGPoint, in size: CGSize) {
        guard let index = markers.firstIndex(where: { $0.id == id }) else { return }
        let x = point.x / size.width, y = point.y / size.height
        if markers[index].arrowTail != nil {
            let tail = CGPoint(x: min(max(x, 0), 1), y: min(max(y, 0), 1))
            guard clears(tail, markers[index].tip, in: size) else { return }
            markers[index].arrowTail = tail
            markers[index].side = nil
            return
        }
        // A box stays on the picture.
        markers[index].x = min(max(x, 0), 1 - (markers[index].width ?? 0))
        markers[index].y = min(max(y, 0), 1 - (markers[index].height ?? 0))
    }

    /// The mark a drag from `point` moves, and by what: an arrow, or a box by its edge or corner.
    func grip(at point: CGPoint, in size: CGSize) -> (marker: Marker, grip: Marker.Grip)? {
        // The pencil draws across anything.
        guard tool == .mark || tool == .arrow, let marker = Marker.hit(at: point, in: size, among: markers, reach: Self.hitReach) else { return nil }
        return marker.grip(at: point, in: size, reach: Self.hitReach).map { (marker, $0) }
    }

    /// Moves what was gripped of a mark, which was `marker` when the drag began. An arrow's tip
    /// catches on what it is pointed at, as a new arrow's does.
    func drag(_ marker: Marker, by grip: Marker.Grip, from start: CGPoint, to end: CGPoint, in size: CGSize) {
        guard let index = markers.firstIndex(where: { $0.id == marker.id }) else { return }
        let now = marker.dragged(grip, from: start, to: end, in: size)
        if let tail = now.arrowTail {
            guard clears(tail, now.tip, in: size) else { return }
            let drawn = grip == .whole ? now : arrow(from: tail.scaled(to: size), to: now.tip.scaled(to: size), in: size, without: index)
            (markers[index].x, markers[index].y, markers[index].arrowTail, markers[index].side) = (drawn.x, drawn.y, drawn.arrowTail, nil)
        } else {
            (markers[index].x, markers[index].y, markers[index].width, markers[index].height) = (now.x, now.y, now.width, now.height)
        }
    }

    /// Points an arrow at something else. Its tail and its note stay.
    func aim(_ id: UUID, at point: CGPoint, in size: CGSize) {
        guard let index = markers.firstIndex(where: { $0.id == id }), let tail = markers[index].arrowTail else { return }
        let tip = CGPoint(x: min(max(point.x / size.width, 0), 1), y: min(max(point.y / size.height, 0), 1))
        guard clears(tail, tip, in: size) else { return }
        (markers[index].x, markers[index].y) = (tip.x, tip.y)
        markers[index].side = nil
    }

    /// An arrow shorter than this on screen is only a head.
    private func clears(_ tail: CGPoint, _ tip: CGPoint, in size: CGSize) -> Bool {
        hypot((tail.x - tip.x) * size.width, (tail.y - tip.y) * size.height) > 30
    }

    // MARK: Hiding

    /// Hides or shows what was found at one level. A cover drawn by hand stays: a click on it
    /// takes it away. The change comes back through the store.
    func toggleHiding(_ level: PrivacyLevel = .details) {
        save()
        store.togglePrivateDetails(in: item.id, level, onlyFound: true)
    }

    /// Shows a covered part again. A found detail stays known, so it can be hidden again;
    /// a box drawn by hand just goes.
    func show(_ area: HiddenArea) {
        guard let index = hidden.firstIndex(where: { $0.id == area.id }) else { return }
        if area.wasFound { hidden[index].off = true } else { hidden.remove(at: index) }
    }

    /// Hides what a box was drawn over: whole letters, and the whole button or card it is round.
    /// ⌘ leaves it as drawn.
    func hide(drawn box: CGRect, in size: CGSize) {
        guard box.width > 4, box.height > 4, let picture, !NSEvent.modifierFlags.contains(.command) else { return cover(box, in: size) }
        let box = box.intersection(CGRect(origin: .zero, size: size))
        cover(HideSpot.area(drawn: box.shares(of: size), in: picture).scaled(to: size), in: size)
    }

    /// Erases what was hidden last and what is hidden next, or only covers it.
    func toggleErase() {
        erases.toggle()
        Setting.erases = erases
        guard let index = hidden.firstIndex(where: { $0.id == covered && !$0.wasFound }) else { return }
        hidden[index].erased = erases ? true : nil
    }

    /// Hides what a drawn box is over. A box drawn just around known private details
    /// switches those back on, so they get their natural stand-in text. Any other box
    /// becomes a new hidden area of its own, and everything inside it goes.
    func cover(_ box: CGRect, shape: ShapeMask? = nil, in size: CGSize) {
        let box = box.intersection(CGRect(origin: .zero, size: size))
        guard box.width > 4, box.height > 4 else { return }
        let before = Set(hidden.map(\.id))
        hidden.cover(box.shares(of: size), erasing: erases, shape: shape)
        covered = hidden.last { !before.contains($0.id) }?.id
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
            guard var copy = ShelfDisk.keep(png, width: width, height: height) else {
                return store.show(toast: "Couldn’t save the crop.")
            }
            copy.sourceApp = current.sourceApp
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
    nonisolated static func croppedImage(_ item: ShelfItem, region: CGRect) -> (Data, CGRect, Int, Int)? {
        guard let image = Redactor.picture(at: item.url, hiding: item.covered) else { return nil }
        let size = CGSize(width: image.width, height: image.height)
        let pixels = region.scaled(to: size).integral
            .intersection(CGRect(origin: .zero, size: size))
        guard pixels.width > 1, pixels.height > 1, let cropped = image.cropping(to: pixels),
              let data = cropped.encoded(as: .png, dpi: Upright.dpi(at: item.url)) else { return nil }
        return (data, pixels.shares(of: size), cropped.width, cropped.height)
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
                let data = await Task.detached(priority: .userInitiated) {
                    Annotator.render(latest, options)?.0.encoded(as: type, dpi: Upright.dpi(at: latest.url))
                        .map { PackedPNG.pack($0) ?? $0 }
                }.value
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
