import AppKit

/// When the shelf leaves by itself. Showing it starts a wait, and a newer reason to hide, or
/// to stay, replaces the one waiting. A shelf in use stays: under the pointer, during a drag,
/// or while a notes window is open.
final class ShelfTimeout {
    /// How long the shelf stays after something was dropped or copied out of it, so it can
    /// be grabbed again for a second drop.
    static let afterUse: TimeInterval = 6
    /// Long enough to undo.
    static let afterClearing: TimeInterval = 10
    /// How long a shelf that opened by itself stays while nothing on it gets used.
    enum Delay: Int, CaseIterable {
        case brief = 10, normal = 30, minute = 60, twoMinutes = 120
    }

    static var unused: TimeInterval {
        let saved = UserDefaults.standard.integer(forKey: Setting.shelfDelay)
        return TimeInterval((Delay(rawValue: saved) ?? .normal).rawValue)
    }
    /// The same for a shelf the user opened: they wanted it there, so it gets much longer.
    static let askedFor: TimeInterval = 300
    /// A shelf about to leave unused fades for this long first, so it never just vanishes.
    private static let warning: TimeInterval = 4
    /// How often to look again while the shelf is in use.
    private static let inUseRecheck: TimeInterval = 1.5

    private let panel: ShelfPanel
    private let store: ShelfStore
    private var pendingHide: DispatchWorkItem?
    /// The warning that is waiting, and the wait it belongs to.
    private var pendingFade: DispatchWorkItem?
    private var lastDelay = ShelfTimeout.unused

    init(panel: ShelfPanel, store: ShelfStore) {
        self.panel = panel
        self.store = store
    }

    /// Hides the shelf after `delay`, in place of any hide already waiting. Once a shelf in
    /// use is free again it gets the same wait anew (`rest`), so it never leaves the moment
    /// the pointer does.
    func hide(after delay: TimeInterval, rest: TimeInterval? = nil) {
        hold()
        lastDelay = rest ?? delay
        // The long waits end with a fade. The short one after a drop needs none.
        if delay > Self.warning * 2 {
            let fade = DispatchWorkItem { [weak self] in
                guard let self, panel.isShown, !inUse else { return }
                panel.fade(true)
            }
            pendingFade = fade
            DispatchQueue.main.asyncAfter(deadline: .now() + delay - Self.warning, execute: fade)
        }
        let work = DispatchWorkItem { [weak self] in
            guard let self, panel.isShown else { return }
            if inUse {
                hide(after: Self.inUseRecheck, rest: rest ?? delay)
            } else if let rest {
                hide(after: rest)
            } else {
                panel.hide()
            }
        }
        pendingHide = work
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: work)
    }

    /// Pointing at the shelf, and leaving it again, starts its wait anew. So it never fades
    /// right after you looked at it.
    func restart() {
        if panel.isShown { hide(after: lastDelay) }
    }

    /// Stops the clock, as while the shelf's menu is open.
    func hold() {
        pendingHide?.cancel()
        pendingFade?.cancel()
        panel.fade(false)
    }

    private var inUse: Bool {
        panel.frame.contains(NSEvent.mouseLocation) || !store.dragging.isEmpty || panel.preview.isOpen || Windows.shared.editing
    }
}
