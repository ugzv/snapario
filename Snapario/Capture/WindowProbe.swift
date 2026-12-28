import AppKit
import SnaparioCore

/// What sits under a captured area.
nonisolated struct CapturedWindow: Sendable {
    var id: CGWindowID
    var pid: pid_t
    var appName: String?
    var bundleID: String?
    /// The window's title with the app's own name trimmed off the end.
    var title: String?
    /// True when this is the app's frontmost window, the one a browser reports its address for.
    var isFrontWindow: Bool
}

enum WindowProbe {
    /// An ordinary app window on screen.
    struct AppWindow {
        var id: CGWindowID
        /// In global top-left-origin points.
        var bounds: CGRect
        var pid: pid_t
        var ownerName: String?
        var title: String?
        /// False for a menu, a popover or a floating panel.
        var isOrdinary = true

        /// False until it has been looked at. Until then all of it counts as drawn.
        var isKnown: Bool { WindowProbe.known[id] != nil }

        /// How much of `area` it has something to see in, from 0 to 1.
        func share(of area: CGRect) -> CGFloat {
            let shared = bounds.intersection(area)
            guard !shared.isNull, area.width > 0, area.height > 0 else { return 0 }
            let drawn = WindowProbe.known[id]??.share(of: shared.offsetBy(dx: -bounds.minX, dy: -bounds.minY).shares(of: bounds.size)) ?? 1
            return drawn * shared.width * shared.height / (area.width * area.height)
        }

        /// Whether it has something to see at this point.
        func shows(at point: CGPoint) -> Bool {
            bounds.contains(point) && share(of: CGRect(x: point.x, y: point.y, width: 0.01, height: 0.01)) > 0
        }

        /// Some apps keep a clear window over everything, with nothing in it or a small control.
        var isSeeThrough: Bool { WindowProbe.known[id]??.share ?? 1 < 0.5 }
    }

    /// What is drawn in the windows looked at since the last capture began, or nil for one that
    /// could not be pictured. macOS does not tell, and a picture of each takes too long.
    private static var known: [CGWindowID: DrawnParts?] = [:]

    static func forget() { known = [:] }

    static func learn(_ window: CGWindowID, from picture: CGImage?) async {
        known[window] = .some(await Task.detached(priority: .userInitiated) { picture.flatMap(DrawnParts.init) }.value)
    }

    /// Looks at the window that `top` finds, and while that turns out clear, at the next one it finds.
    static func look(with shooter: ScreenShooter, _ top: () -> AppWindow?) async {
        while let window = top(), !window.isKnown {
            await learn(window.id, from: shooter.shot(ofWindow: window.id)?.image)
        }
    }

    /// The window levels of floating panels, dialogs and pop-up menus.
    private static let popupLayers: Set<Int> = [3, 8, 101]

    /// Other apps' windows on screen, front to back. With `popups`, also their menus,
    /// popovers and floating panels, which hold things to point at.
    static func appWindows(popups: Bool = false) -> [AppWindow] {
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        guard let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] else { return [] }
        let own = ProcessInfo.processInfo.processIdentifier
        let screens = NSScreen.screens.map(\.frame.flippedOnMainScreen)
        return list.compactMap { entry in
            // Layer 0 holds ordinary app windows; menus, the Dock and overlays sit above.
            let layer = entry[kCGWindowLayer as String] as? Int ?? -1
            guard layer == 0 || popups && popupLayers.contains(layer),
                  let pid = entry[kCGWindowOwnerPID as String] as? pid_t, pid != own,
                  ((entry[kCGWindowAlpha as String] as? Double) ?? 1) > 0,
                  let id = entry[kCGWindowNumber as String] as? CGWindowID,
                  let dict = entry[kCGWindowBounds as String] as? NSDictionary,
                  let bounds = CGRect(dictionaryRepresentation: dict),
                  // A raised sheet over a whole screen, such as one that dims it, is not a thing to point at.
                  layer == 0 || !screens.contains(where: {
                      let shared = $0.intersection(bounds)
                      return shared.width >= $0.width * 0.9 && shared.height >= $0.height * 0.9
                  })
            else { return nil }
            return AppWindow(
                id: id, bounds: bounds, pid: pid,
                ownerName: entry[kCGWindowOwnerName as String] as? String,
                title: entry[kCGWindowName as String] as? String, isOrdinary: layer == 0)
        }
    }

    /// Where a window is now, in global top-left-origin points, or nil once it has closed.
    static func bounds(of id: CGWindowID) -> CGRect? {
        guard let info = (CGWindowListCopyWindowInfo([.optionIncludingWindow], id) as? [[String: Any]])?.first,
              let bounds = info[kCGWindowBounds as String] as? NSDictionary
        else { return nil }
        return CGRect(dictionaryRepresentation: bounds)
    }

    /// The window a captured area belongs to: the frontmost one covering at least half of it,
    /// or else the one covering the most. `area` is in global top-left-origin points.
    static func window(under area: CGRect) -> CapturedWindow? {
        window(under: area, among: appWindows())
    }

    private static func window(under area: CGRect, among windows: [AppWindow]) -> CapturedWindow? {
        top(over: area, among: windows).map { describe($0, among: windows) }
    }

    private static func top(over area: CGRect, among windows: [AppWindow]) -> AppWindow? {
        let hit = windows.first { $0.share(of: area) >= 0.5 } ?? windows.max { $0.share(of: area) < $1.share(of: area) }
        return hit.flatMap { $0.share(of: area) > 0 ? $0 : nil }
    }

    /// Looks through what is clear over `area`, so `window(under:)` names what is seen there.
    static func look(under area: CGRect, among windows: [AppWindow], with shooter: ScreenShooter) async {
        await look(with: shooter) { top(over: area, among: windows) }
    }

    /// The app whose window is at this point of the screens, in AppKit's points, by bundle
    /// identifier: where a drop landed. The bare desktop is the Finder's. Nil on the Dock and
    /// the menu bar, where what is under the pointer is not a window to be found.
    static func app(at point: CGPoint) -> String? {
        if let window = appWindows(popups: true).first(where: { $0.shows(at: point.flippedOnMainScreen) }) {
            return NSRunningApplication(processIdentifier: window.pid)?.bundleIdentifier
        }
        return NSScreen.screens.contains { $0.visibleFrame.contains(point) } ? "com.apple.finder" : nil
    }

    /// The window with this id, for a capture of one picked window.
    static func window(id: CGWindowID) -> CapturedWindow? {
        let windows = appWindows(popups: true)
        return windows.first { $0.id == id }.map { describe($0, among: windows) }
    }

    /// The window a pick was made in. A menu or a panel says little itself, so its app's own
    /// window under it is named, which has the title and the page. A menu with none, like Wi-Fi's,
    /// is named after the app that shows it.
    static func window(of source: AppWindow, at area: CGRect) -> CapturedWindow {
        let windows = appWindows()
        let under = source.isOrdinary ? nil : window(under: area, among: windows.filter { $0.pid == source.pid })
        return under ?? describe(source, among: windows)
    }

    private static func describe(_ window: AppWindow, among windows: [AppWindow]) -> CapturedWindow {
        let app = NSRunningApplication(processIdentifier: window.pid)
        let appName = app?.localizedName ?? window.ownerName
        return CapturedWindow(
            id: window.id,
            pid: window.pid,
            appName: appName,
            bundleID: app?.bundleIdentifier,
            title: trimmed(window.title, appName: appName),
            isFrontWindow: windows.first { $0.pid == window.pid && $0.isOrdinary && !$0.isSeeThrough }?.id == window.id)
    }

    /// Many apps end the title with their own name ("Pricing – Stripe - Google Chrome").
    private static func trimmed(_ title: String?, appName: String?) -> String? {
        guard var title = title?.trimmingCharacters(in: .whitespaces), !title.isEmpty else { return nil }
        if let appName {
            for separator in [" - ", " – ", " — "] where title.hasSuffix(separator + appName) {
                title = String(title.dropLast(separator.count + appName.count))
            }
        }
        return title.isEmpty ? nil : title
    }
}
