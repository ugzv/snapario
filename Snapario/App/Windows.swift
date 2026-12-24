import AppKit
import SwiftUI

/// Opens Snapario's own windows and keeps them alive while they are open. The app has no
/// Dock icon, so each window brings the app forward itself.
final class Windows: NSObject, NSWindowDelegate {
    static let shared = Windows()
    private var open: [NSWindow] = []
    private var onClose: [ObjectIdentifier: () -> Void] = [:]
    static let settingsID = "settings"
    static let setupID = "setup"
    var hasOpen: Bool { !open.isEmpty }
    /// True while a picture is open for editing, which keeps the shelf up.
    var editing: Bool { open.contains { ![Self.settingsID, Self.setupID].contains($0.identifier?.rawValue) } }
    /// The app that was in front before the first window opened. It gets the front back
    /// when the last one closes, so a paste lands where the work was.
    private var appBefore: NSRunningApplication?

    /// Opens a window, or brings forward the one already open with this `id`. `onClose` runs
    /// when it closes, however that happens. Without `showsTitle` the title bar stays empty,
    /// for a window whose own heading says the same, and the title still names it elsewhere.
    func show(title: String, subtitle: String? = nil, showsTitle: Bool = true, size: NSSize, id: String? = nil, onClose: (() -> Void)? = nil,
              @ViewBuilder content: (NSWindow) -> some View) {
        if let id, let window = open.first(where: { $0.identifier?.rawValue == id }) {
            NSApp.activate(ignoringOtherApps: true)
            window.makeKeyAndOrderFront(nil)
            return
        }
        let window = NSWindow(
            contentRect: NSRect(origin: .zero, size: size),
            styleMask: [.titled, .closable, .resizable, .fullSizeContentView], backing: .buffered, defer: false)
        if let id { window.identifier = NSUserInterfaceItemIdentifier(id) }
        window.title = title
        window.subtitle = subtitle ?? ""
        if !showsTitle { window.titleVisibility = .hidden }
        // The content runs to the top edge, so the window reads as one surface.
        window.titlebarAppearsTransparent = true
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.contentViewController = NSHostingController(rootView: content(window))
        window.setContentSize(size)
        place(window)
        comeForward(with: window)
        open.append(window)
        if let onClose { self.onClose[ObjectIdentifier(window)] = onClose }
        window.makeKeyAndOrderFront(nil)
    }

    /// In the middle, or beside the shelf, which floats over every window and would cover a part of it.
    private func place(_ window: NSWindow) {
        window.center()
        guard let shelf = NSApp.windows.first(where: { $0 is ShelfPanel && $0.isVisible })?.frame.insetBy(dx: -12, dy: 0),
              let screen = window.screen?.visibleFrame, shelf.intersects(window.frame) else { return }
        let left = shelf.minX - screen.minX, right = screen.maxX - shelf.maxX, room = max(left, right)
        guard room >= 700 else { return }
        var frame = window.frame
        frame.size.width = min(frame.width, room)
        frame.origin.x = left >= right ? min(frame.minX, shelf.minX - frame.width) : max(frame.minX, shelf.maxX)
        window.setFrame(frame, display: false)
    }

    /// Asks something in front of everything, so that typing goes into it.
    func ask(_ alert: NSAlert) -> NSApplication.ModalResponse {
        comeForward(with: alert.window)
        defer { stepBack() }
        return alert.runModal()
    }

    private func comeForward(with window: NSWindow) {
        if open.isEmpty, let front = NSWorkspace.shared.frontmostApplication, front != .current { appBefore = front }
        // An app that lives in the menu bar is not let in front of the app in use, so its
        // window would open behind and typing would go elsewhere. While a window is open,
        // Snapario is a regular app with a Dock icon, which may come forward.
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
        // The change to a regular app lands a moment later, so ask once more then.
        DispatchQueue.main.async { [weak window] in
            NSApp.activate(ignoringOtherApps: true)
            window?.makeKeyAndOrderFront(nil)
        }
    }

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow else { return }
        open.removeAll { $0 === window }
        stepBack()
        onClose.removeValue(forKey: ObjectIdentifier(window))?()
    }

    private func stepBack() {
        guard open.isEmpty else { return }
        NSApp.setActivationPolicy(.accessory)
        appBefore?.activate()
        appBefore = nil
    }
}
