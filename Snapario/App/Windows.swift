import AppKit
import SwiftUI

/// Opens Snapario's own windows and keeps them alive while they are open. The app has no
/// Dock icon, so each window brings the app forward itself.
final class Windows: NSObject, NSWindowDelegate {
    static let shared = Windows()
    private var open: [NSWindow] = []
    static let settingsID = "settings"
    var hasOpen: Bool { !open.isEmpty }
    var editing: Bool { open.contains { $0.identifier?.rawValue != Self.settingsID } }
    /// The app that was in front before the first window opened. It gets the front back
    /// when the last one closes, so a paste lands where the work was.
    private var appBefore: NSRunningApplication?

    func show(title: String, subtitle: String? = nil, size: NSSize, id: String? = nil, @ViewBuilder content: (NSWindow) -> some View) {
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
        // The content runs to the top edge, so the window reads as one surface.
        window.titlebarAppearsTransparent = true
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.contentViewController = NSHostingController(rootView: content(window))
        window.setContentSize(size)
        window.center()
        comeForward(with: window)
        open.append(window)
        window.makeKeyAndOrderFront(nil)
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
        open.removeAll { $0 === notification.object as? NSWindow }
        stepBack()
    }

    private func stepBack() {
        guard open.isEmpty else { return }
        NSApp.setActivationPolicy(.accessory)
        appBefore?.activate()
        appBefore = nil
    }
}
