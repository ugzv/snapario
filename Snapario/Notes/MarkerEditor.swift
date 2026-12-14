import AppKit
import SnaparioCore
import SwiftUI

/// The editor of one picture, which moves on to the copy when the picture is cropped.
struct MarkerEditor: View {
    /// The window this editor fills.
    private weak var window: NSWindow?
    private let preview: Bool
    /// The picture being edited, last, after the ones it was cropped from.
    @State private var models: [MarkupModel]

    init(item: ShelfItem, store: ShelfStore, window: NSWindow?, preview: Bool = false, tool: MarkupModel.Tool = .mark) {
        self.window = window
        self.preview = preview
        let model = MarkupModel(item: store.item(item.id) ?? item, store: store)
        model.tool = tool
        _models = State(initialValue: [model])
    }

    var body: some View {
        if let model = models.last {
            EditorCanvas(model: model, window: window, preview: preview)
                .onAppear { model.onCropped = { goOn(to: $0, store: model.store) } }
                .id(model.item.id)
        }
    }

    private func goOn(to copy: ShelfItem, store: ShelfStore) {
        models.append(MarkupModel(item: copy, store: store) {
            models.removeLast()
            models.last?.comeBack()
            // Once the editor has left it, or it would close along with its picture.
            DispatchQueue.main.async { store.remove([copy.id]) }
        })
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
    /// A small copy of the picture, for the backgrounds to take their colours from.
    @State private var thumbnail: CGImage?
    @State private var drawing = false
    @Environment(\.displayScale) private var density
    @FocusState private var focused: UUID?
    /// Watches the keys that end a note. The text field swallows them before SwiftUI sees them.
    @State private var keys: Any?
    /// The key that opened a note by typing, kept until the field has the keyboard, then sent on.
    @State private var firstKey: NSEvent?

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
                EditorBar(model: model, thumbnail: thumbnail).padding(.bottom, 14)
            }
        .background(.background.secondary)
        .tint(Brand.orange)
        .onChange(of: request, initial: true) { draw() }
        .task {
            let url = item.url
            thumbnail = await Task.detached { StyleLibrary.thumbnail(url, limit: 320) }.value
            let found = await Task.detached(priority: .userInitiated) { MarkupModel.things(in: url) }.value
            model.learn(found.boxes, at: found.size)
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
            if id == nil { firstKey = nil }
            // The field only exists after this update, so focus it on the next turn.
            DispatchQueue.main.async { focused = id }
        }
        .onChange(of: focused) { _, id in
            // Typing started this note: the field has the keyboard now, so the key goes in.
            guard let id, let key = firstKey else { return }
            firstKey = nil
            window?.sendEvent(key)
            // Should the field not have taken it, write the character in, so it is never lost.
            DispatchQueue.main.async { write(key, to: id) }
        }
        .onChange(of: model.hidden) { model.save() }
        // The shelf can hide and show details too, while this window is open.
        .onChange(of: store.item(item.id)?.hidden, initial: true) { _, saved in
            if saved ?? [] != model.hidden { model.hidden = saved ?? [] }
        }
        .onChange(of: store.item(item.id)?.frame, initial: true) { _, saved in model.follow(saved) }
        .onChange(of: store.item(item.id) == nil) { if store.item(item.id) == nil { window?.close() } }
        .onDisappear {
            keys.map(NSEvent.removeMonitor)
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
        guard !drawing else { return }
        drawing = true
        Task {
            defer { drawing = false }
            var done: Request?
            while done != request {
                let now = request
                let options = await ShelfExports.presentation(for: now.item)
                let made = await Task.detached(priority: .userInitiated) { () -> Stage? in
                    let item = now.item
                    if !now.bare, let made = Annotator.stage(item, options, longSide: now.pixels) {
                        return Stage(image: made.image, place: made.place, covered: item.covered)
                    }
                    let plain = item.covered.isEmpty ? Upright.image(at: item.url) : Redactor.hiding(item.covered, in: item.url)
                    return plain.map { Stage(image: $0, covered: item.covered) }
                }.value
                done = now
                guard let made else { continue }
                withAnimation(stage == nil ? nil : .snappy(duration: 0.25)) {
                    stage = made
                    zoom.picture = made.size
                }
            }
        }
    }

    /// True when the key was taken.
    private func pressed(_ event: NSEvent) -> Bool {
        // While a note is being typed the keys are the field's, but for those that end it.
        guard model.editing == nil else { return model.endNote(on: event.keyCode) }
        if model.tool == .crop, event.keyCode == Key.escape {
            model.endCrop()
            return true
        }
        if preview, event.keyCode == Key.escape || event.keyCode == Key.space && zoom.scale == 1 {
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
        // Typing right after placing a mark writes its note.
        if let marker = model.markForTyping, Self.writesText(event) {
            firstKey = event
            model.editing = marker.id
            // If the field never takes the keyboard, the character goes in all the same.
            Task {
                try? await Task.sleep(for: .milliseconds(300))
                guard let key = firstKey, key === event else { return }
                firstKey = nil
                write(key, to: marker.id)
            }
            return true
        }
        return false
    }

    /// Puts the character of a key into a note that is still empty.
    private func write(_ key: NSEvent, to id: UUID) {
        guard model.markers.first(where: { $0.id == id })?.note.isEmpty == true else { return }
        model.text(of: id).wrappedValue = key.characters ?? ""
    }

    /// A key that types a character, as opposed to a shortcut, Return, Escape, Delete or an arrow.
    private static func writesText(_ event: NSEvent) -> Bool {
        guard event.modifierFlags.isDisjoint(with: [.command, .control]),
              let first = event.characters?.unicodeScalars.first else { return false }
        return !CharacterSet.controlCharacters.contains(first)
            && !CharacterSet.whitespacesAndNewlines.contains(first)
            // Arrows and function keys arrive as characters in this private range.
            && !(0xF700...0xF8FF).contains(first.value)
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
