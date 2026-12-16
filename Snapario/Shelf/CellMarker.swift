import AppKit
import SwiftUI

/// Marks where one picture sits, so the row's drag surface can find it. It takes no clicks.
/// With `line` it marks a file's whole line, which stands for the file as much as its small
/// picture does.
struct CellMarker: NSViewRepresentable {
    let id: UUID
    var line = false

    func makeNSView(context: Context) -> MarkerView { MarkerView() }

    func updateNSView(_ view: MarkerView, context: Context) {
        view.line = line
        guard view.id != id else { return }
        Self.unregister(view)
        view.id = id
        // A table is an object, so a default made by the dictionary's subscript is not kept.
        let table = Self.markers[id] ?? .weakObjects()
        table.add(view)
        Self.markers[id] = table
    }

    static func dismantleNSView(_ view: MarkerView, coordinator: ()) { unregister(view) }

    private static func unregister(_ view: MarkerView) {
        guard let id = view.id, let table = markers[id] else { return }
        table.remove(view)
        if table.count == 0 { markers[id] = nil }
        view.id = nil
    }

    final class MarkerView: NSView {
        var id: UUID?
        var line = false
        override func hitTest(_ point: NSPoint) -> NSView? { nil }
    }

    /// SwiftUI can keep a hidden copy of a regrouped item in the same window.
    private static var markers: [UUID: NSHashTable<MarkerView>] = [:]

    static func view(of id: UUID, line: Bool = false, in window: NSWindow?) -> MarkerView? {
        guard let window else { return nil }
        return markers[id]?.allObjects.first {
            $0.window === window && $0.line == line && $0.id == id && !$0.isHiddenOrHasHiddenAncestor
        }
    }

    /// Every marker now in a window.
    static func views(in window: NSWindow, line: Bool = false) -> [MarkerView] {
        markers.keys.compactMap { view(of: $0, line: line, in: window) }
    }
}

/// Where each item sits in its row, so the row can place the controls on the hovered one.
nonisolated struct CellBoundsKey: PreferenceKey {
    static var defaultValue: [UUID: Anchor<CGRect>] { [:] }
    static func reduce(value: inout [UUID: Anchor<CGRect>], nextValue: () -> [UUID: Anchor<CGRect>]) {
        value.merge(nextValue()) { $1 }
    }
}
