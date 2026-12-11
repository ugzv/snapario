import SnaparioCore
import SwiftUI

/// What is marked on one picture while its editor is open: the numbered notes and the hidden
/// parts. Every change is saved as it is made, and can be taken back.
@Observable
final class MarkupModel {
    let item: ShelfItem
    let store: ShelfStore
    var markers: [Marker]
    var hidden: [HiddenArea]
    /// The note being typed.
    var editing: UUID?
    /// True once anything was changed here, so the finished picture is copied on the way out.
    private(set) var changed = false
    /// The notes and hidden parts as they were before each change, newest last.
    private var history: [Step] = []

    private struct Step {
        var markers: [Marker]
        var hidden: [HiddenArea]
    }

    init(item: ShelfItem, store: ShelfStore) {
        self.item = item
        self.store = store
        markers = item.markers ?? []
        hidden = item.hidden ?? []
    }

    var canUndo: Bool { !history.isEmpty }

    func save() {
        let before = store.item(item.id).map { Step(markers: $0.markers ?? [], hidden: $0.hidden ?? []) }
        guard store.setMarkup(markers: markers, hidden: hidden, for: item.id) else { return }
        changed = true
        if let before { history.append(before) }
    }

    /// Takes back the last change: a note, a moved number, a hidden part, or Clear.
    func undo() {
        guard let step = history.popLast() else { return }
        editing = nil
        (markers, hidden) = (step.markers, step.hidden)
        // Saved directly, so taking a step back does not count as a new step.
        store.setMarkup(markers: markers, hidden: hidden, for: item.id)
    }

    func clear() {
        editing = nil
        markers = []
        // Boxes drawn by hand go. Found details stay known, switched off.
        hidden = hidden.filter(\.wasFound).all(off: true)
        save()
    }

    // MARK: Notes

    /// A click on the bare picture. While a note with text is being typed it only finishes
    /// that note, so clicking away never leaves a stray number. Otherwise it drops a new one.
    func click(at point: CGPoint, in size: CGSize) {
        if let id = editing, markers.contains(where: { $0.id == id && !$0.note.isEmpty }) {
            editing = nil
            return
        }
        let marker = Marker(x: point.x / size.width, y: point.y / size.height)
        markers.append(marker)
        editing = marker.id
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
        if marker.note.isEmpty, marker.width == nil || keyCode == Key.backspace {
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
        let dx = point.x - markers[index].x * size.width
        let dy = point.y - markers[index].y * size.height
        markers[index].side = abs(dx) > abs(dy) ? (dx > 0 ? .right : .left) : (dy > 0 ? .below : .above)
    }

    func move(_ id: UUID, to point: CGPoint, in size: CGSize) {
        guard let index = markers.firstIndex(where: { $0.id == id }) else { return }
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
