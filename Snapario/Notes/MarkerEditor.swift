import AppKit
import SnaparioCore
import SwiftUI

/// The notes window. Click a picture to drop a numbered note right where something is off,
/// and type it in place. Drag to hide a part, or let one button hide and show the private
/// details.
///
/// Every change is saved as it is made (`MarkupModel`), and changes made on the shelf show up
/// here, so the window and the shelf never disagree.
struct MarkerEditor: View {
    let item: ShelfItem
    let store: ShelfStore
    /// The window this editor fills.
    weak var window: NSWindow?
    let preview: Bool

    @State private var model: MarkupModel
    @State private var zoom = PictureZoom()
    @State private var image: NSImage?
    @FocusState private var focused: UUID?
    /// Watches the keys that end a note. The text field swallows them before SwiftUI sees them.
    @State private var keys: Any?
    /// The key that opened a note by typing, kept until the field has the keyboard, then sent on.
    @State private var firstKey: NSEvent?

    init(item: ShelfItem, store: ShelfStore, window: NSWindow?, preview: Bool = false) {
        self.preview = preview
        self.item = item
        self.store = store
        self.window = window
        _model = State(initialValue: MarkupModel(item: item, store: store))
    }

    var body: some View {
        // Keep the key monitor and copy-on-close attached while changing modes.
        VStack(spacing: 0) {
            if model.styling {
                FrameEditor(model: model, window: window)
            } else {
                canvas
                    .padding(.horizontal, 24)
                    .padding(.top, 8)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .safeAreaInset(edge: .top, spacing: 4) {
                        if model.tool != .crop {
                            EditorActions(model: model, zoom: zoom, close: { window?.close() })
                                .padding(.horizontal, 16).padding(.top, 6)
                        }
                    }
                    .safeAreaInset(edge: .bottom, spacing: 12) {
                        EditorBar(model: model).padding(.bottom, 12)
                    }
            }
        }
        .background(.background.secondary)
        .task {
            image = NSImage(contentsOf: item.url)
            zoom.picture = image?.size ?? .zero
        }
        .onAppear {
            keys = NSEvent.addLocalMonitorForEvents(matching: [
                .keyDown, .keyUp, .scrollWheel, .magnify, .smartMagnify,
                .otherMouseDown, .otherMouseDragged, .otherMouseUp,
            ]) { event in
                // Every open notes window watches, and each is shown every window's
                // events: only its own are its business.
                guard event.window === window, !model.styling else { return event }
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
        .onChange(of: store.item(item.id)?.hidden) { _, saved in
            if saved ?? [] != model.hidden { model.hidden = saved ?? [] }
        }
        .onChange(of: store.item(item.id) == nil) { if store.item(item.id) == nil { window?.close() } }
        .onDisappear {
            keys.map(NSEvent.removeMonitor)
            model.save()
            if model.changed { store.copyFinishedPicture(of: item.id) }
        }
    }

    /// True when the key was taken.
    private func pressed(_ event: NSEvent) -> Bool {
        // While a note is being typed the keys are the field's, but for those that end it.
        guard model.editing == nil else { return model.endNote(on: event.keyCode) }
        if model.tool == .crop, event.keyCode == Key.escape { return false }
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
            EditorPicture(model: model, image: image, focused: $focused)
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
    static func open(_ item: ShelfItem, store: ShelfStore) {
        guard item.kind == .image else {
            NSWorkspace.shared.open(item.url)
            return
        }
        let aspect = CGFloat(item.pixelWidth ?? 16) / CGFloat(max(item.pixelHeight ?? 10, 1))
        let pictureHeight: CGFloat = 600
        let width = min(max(pictureHeight * aspect, 560), 1180) + 48
        Windows.shared.show(title: item.title ?? "Notes", subtitle: item.caption, size: NSSize(width: width, height: pictureHeight + 120)) { window in
            MarkerEditor(item: item, store: store, window: window)
        }
    }
}
