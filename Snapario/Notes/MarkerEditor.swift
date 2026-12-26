import AppKit
import SnaparioCore
import SwiftUI

/// The editor of one picture, which moves on to the copy when the picture is cropped.
struct MarkerEditor: View {
    /// The window this editor fills.
    private weak var window: NSWindow?
    private let preview: Bool
    @State private var history: CropHistory

    init(item: ShelfItem, store: ShelfStore, window: NSWindow?, preview: Bool = false, tool: MarkupModel.Tool = .mark) {
        self.window = window
        self.preview = preview
        let model = MarkupModel(item: store.item(item.id) ?? item, store: store)
        model.tool = tool
        _history = State(initialValue: CropHistory(model))
    }

    var body: some View {
        if let model = history.models.last {
            EditorCanvas(model: model, window: window, preview: preview)
                .id(model.item.id)
        }
    }
}

/// Keep earlier pictures for Undo only while the editor is open.
@Observable final class CropHistory {
    private(set) var models: [MarkupModel] = []

    init(_ first: MarkupModel) { append(first) }

    private func append(_ model: MarkupModel) {
        model.onCropped = { [weak self, store = model.store] copy in
            self?.append(MarkupModel(item: copy, store: store) { [weak self, id = copy.id] in
                self?.undo(id, store: store)
            })
        }
        models.append(model)
    }

    private func undo(_ id: UUID, store: ShelfStore) {
        guard models.last?.item.id == id else { return }
        models.removeLast()
        models.last?.comeBack()
        // Once the editor has left it, or it would close along with its picture.
        DispatchQueue.main.async { store.remove([id]) }
    }
}

/// One picture on its background, just as it will be shared, with the tools under it. Click a
/// thing to mark it and type what is off, hide what is private, or change the background.
///
/// Every change is saved as it is made (`MarkupModel`), and changes made on the shelf show up
/// here, so the window and the shelf never disagree.
private struct EditorCanvas: View {
    let model: MarkupModel
    weak var window: NSWindow?
    let preview: Bool

    @State private var zoom = PictureZoom()
    @State private var stage: Stage?
    @State private var drawing: Task<Void, Never>?
    @Environment(\.displayScale) private var density
    @Environment(\.accessibilityReduceMotion) private var calm
    @FocusState private var focused: UUID?
    /// Watches the keys that end a note. The text field swallows them before SwiftUI sees them.
    @State private var keys: Any?

    private var item: ShelfItem { model.item }
    private var store: ShelfStore { model.store }

    var body: some View {
        canvas
            .padding(.horizontal, 24)
            .padding(.top, 8)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .safeAreaInset(edge: .top, spacing: 4) {
                EditorActions(model: model, zoom: zoom, window: window)
                    .padding(.horizontal, 16).padding(.top, 6)
            }
            .safeAreaInset(edge: .bottom, spacing: 14) {
                EditorBar(model: model).padding(.bottom, 14)
            }
        .background(.background.secondary)
        .tint(Brand.orange)
        .onChange(of: request, initial: true) { draw() }
        .task {
            let url = item.url
            let small = await Task.detached(priority: .userInitiated) { Upright.image(at: url, limit: 480) }.value
            guard !Task.isCancelled else { return }
            model.small = small
            let found = await Task.detached(priority: .userInitiated) { await MarkupModel.things(in: url) }.value
            guard !Task.isCancelled, let found else { return }
            model.learn(found.boxes, at: found.size, in: found.picture)
        }
        .onAppear {
            keys = NSEvent.addLocalMonitorForEvents(matching: [
                .keyDown, .keyUp, .scrollWheel, .magnify, .smartMagnify,
                .otherMouseDown, .otherMouseDragged, .otherMouseUp,
            ]) { event in
                // Every open notes window watches, and each is shown every window's
                // events: only its own are its business.
                guard event.window === window else { return event }
                let taken = switch event.type {
                case .keyDown: pressed(event)
                case .keyUp: zoom.keyUp(event)
                case .otherMouseDown, .otherMouseDragged, .otherMouseUp: zoom.wheelButton(event)
                default: zoom.scrolled(event)
                }
                return taken ? nil : event
            }
        }
        .onChange(of: model.editing) { _, id in
            model.save()
            // The field only exists after this update, so focus it on the next turn.
            DispatchQueue.main.async { focused = id }
        }
        .onChange(of: focused) { _, id in
            // A field selects its words as it opens, and the next key would replace them all.
            guard id != nil else { return }
            DispatchQueue.main.async { (window?.firstResponder as? NSTextView)?.moveToEndOfDocument(nil) }
        }
        .onChange(of: model.hidden) { model.save() }
        // The shelf can hide and show details too, while this window is open.
        .onChange(of: store.item(item.id)?.hidden, initial: true) { _, saved in
            if saved ?? [] != model.hidden { model.hidden = saved ?? [] }
        }
        .onChange(of: store.item(item.id)?.frame, initial: true) { _, saved in model.follow(saved) }
        .onChange(of: store.item(item.id) == nil) { if store.item(item.id) == nil { window?.close() } }
        .onDisappear {
            drawing?.cancel()
            drawing = nil
            keys.map(NSEvent.removeMonitor)
            keys = nil
            model.save()
            model.keepLook()
            if model.changed { store.copyFinishedPicture(of: item.id) }
        }
    }

    /// All that changes how the picture is drawn. Marks are drawn on top, so they are not part of it.
    private struct Request: Equatable {
        let item: ShelfItem
        /// A crop is picked from the whole picture, without its background.
        let bare: Bool
        let strip: [String]?
        let hasSiteIcon: Bool
        let pixels: Int

        static func == (a: Self, b: Self) -> Bool {
            a.item.covered == b.item.covered && a.item.frame == b.item.frame && a.item.desktopImage == b.item.desktopImage
                && a.item.awaitingCheck == b.item.awaitingCheck
                && a.bare == b.bare && a.strip == b.strip && a.hasSiteIcon == b.hasSiteIcon
                && a.pixels == b.pixels
        }
    }

    private var request: Request {
        var item = store.item(item.id) ?? item
        item.hidden = model.hidden
        item.frame = model.look
        return Request(item: item, bare: model.tool == .crop, strip: item.strip,
                       hasSiteIcon: item.sourceHost.flatMap { Favicons.shared.images[$0] } != nil,
                       pixels: zoom.pixels(density: density))
    }

    /// Draws the picture as it will be shared. While one is being drawn newer requests wait, and
    /// only the last of them is drawn next, so it keeps up with a slider.
    private func draw() {
        guard drawing == nil else { return }
        drawing = Task {
            defer { if !Task.isCancelled { drawing = nil } }
            var done: Request?
            while done != request {
                let now = request
                let options = await ShelfExports.presentation(for: now.item)
                guard !Task.isCancelled else { return }
                guard now == request else { continue }
                let made = await Task.detached(priority: .userInitiated) { () -> Stage? in
                    let item = now.item
                    if !now.bare, let made = Annotator.stage(item, options, longSide: now.pixels) {
                        return Stage(background: item.frame?.background, image: made.image, place: made.place, covered: item.covered)
                    }
                    let plain = Redactor.picture(at: item.url, hiding: item.covered, limit: now.pixels)
                    return plain.map { Stage(image: $0, covered: item.covered) }
                }.value
                guard !Task.isCancelled else { return }
                done = now
                guard let made, now.item.covered == request.item.covered else { continue }
                // A sharper copy during a pinch should replace the old pixels in place.
                let animate = !calm && stage != nil && stage?.background != made.background && now == request
                withAnimation(animate ? .snappy(duration: 0.22) : nil) {
                    stage = made
                    zoom.picture = made.size
                }
            }
        }
    }

    /// True when the key was taken.
    private func pressed(_ event: NSEvent) -> Bool {
        if let open = model.markers.first(where: { $0.id == model.editing }) {
            // While a note is being typed the keys are the field's, but for those that end it and
            // those that zoom. Until it has words, Space and ⌘Z are about the picture.
            let empty = open.note.isEmpty, command = event.modifierFlags.contains(.command)
            let undoes = command && event.charactersIgnoringModifiers?.lowercased() == "z"
            guard empty && (event.keyCode == Key.space || undoes) || command && !undoes else { return model.endNote(on: event.keyCode) }
        }
        if model.tool == .crop, event.keyCode == Key.escape {
            model.endCrop()
            return true
        }
        if preview, event.keyCode == Key.escape || event.keyCode == Key.space && zoom.scale == zoom.home {
            if !event.isARepeat { window?.close() }
            return true
        }
        if zoom.keyDown(event) { return true }
        // ⌘Z takes back the last change. While a note is being typed it undoes typing instead.
        // Matched by letter, not by key position: Z sits elsewhere on some keyboards.
        if event.charactersIgnoringModifiers?.lowercased() == "z",
           event.modifierFlags.contains(.command), !event.modifierFlags.contains(.shift) {
            model.undo()
            return true
        }
        return false
    }

    /// The room the picture lives in. At first the picture fits it; zoomed in, the room
    /// shows a part of the picture and the rest is reached by moving it.
    private var canvas: some View {
        GeometryReader { room in
            let fit = zoom.fitSize(in: room.size)
            EditorPicture(model: model, stage: stage, focused: $focused)
                .frame(width: fit.width * zoom.scale, height: fit.height * zoom.scale)
                .position(x: room.size.width / 2 + zoom.pan.width, y: room.size.height / 2 + zoom.pan.height)
        }
        // A click beside the picture, or on its background, closes the open note.
        .contentShape(.rect)
        .onTapGesture { model.editing = nil }
        .onGeometryChange(for: CGSize.self, of: \.size) { zoom.fit(room: $0) }
        .onContinuousHover(coordinateSpace: .local) { phase in
            if case .active(let point) = phase { zoom.pointer = point } else { zoom.pointer = nil }
        }
        // Held Space turns a drag into moving the picture, as in design tools.
        .highPriorityGesture(
            DragGesture(minimumDistance: 1)
                .onChanged { zoom.drag(by: $0.translation) }
                .onEnded { _ in zoom.endDrag() },
            including: zoom.spaceDown ? .all : .subviews)
        // The cursor is set again as the pointer moves the picture, since views under it
        // would put the arrow back.
        .onChange(of: zoom.grabbing) { zoom.showHand() }
        .onChange(of: zoom.spaceDown) { zoom.showHand() }
        .onChange(of: zoom.pan) { zoom.showHand() }
        // A zoomed picture stays inside its room. At full view nothing is cut, so a note
        // near the picture's edge can still stick out.
        .clipShape(Rectangle().inset(by: zoom.scale > 1 ? 0 : -400))
    }
}

extension MarkerEditor {
    /// Opens the editor for an item, sized to the picture.
    static func open(_ item: ShelfItem, store: ShelfStore, tool: MarkupModel.Tool = .mark) {
        guard item.kind == .image else {
            NSWorkspace.shared.open(item.url)
            return
        }
        let aspect = CGFloat(item.pixelWidth ?? 16) / CGFloat(max(item.pixelHeight ?? 10, 1))
        let pictureHeight: CGFloat = 600
        let width = min(max(pictureHeight * aspect, 640), 1180) + 48
        Windows.shared.show(title: item.title ?? "Edit Picture", subtitle: item.caption, size: NSSize(width: width, height: pictureHeight + 120)) { window in
            MarkerEditor(item: item, store: store, window: window, tool: tool)
        }
    }
}
