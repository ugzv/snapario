import AppKit
import os
import SnaparioCore

/// What was on screen as the selection opened, so a tooltip, a hover state or a moment of motion
/// is still there when the pick is made. What was not taken then is taken after the pick.
final class FrozenScreens {
    let sources: [CGWindowID: WindowProbe.AppWindow]
    /// The same windows, front to back.
    private let stack: [WindowProbe.AppWindow]
    private let shooter: ScreenShooter
    private var screens: [CGDirectDisplayID: Shot] = [:]
    /// Windows picked whole: at first the one under the pointer and the front one, which are the
    /// ones that can be showing something passing.
    private var windows: [CGWindowID: Shot] = [:]
    private var pending: [CGWindowID: Task<Shot?, Never>] = [:]

    /// With nothing taken yet.
    init(of windows: [WindowProbe.AppWindow] = [], shooter: ScreenShooter) {
        sources = Dictionary(windows.map { ($0.id, $0) }) { _, last in last }
        stack = windows
        self.shooter = shooter
    }

    /// Takes every screen, and the windows most likely to be picked, before the overlay covers
    /// them and the app below sees the pointer leave.
    static func take(_ windows: [WindowProbe.AppWindow], shooter: ScreenShooter) async -> FrozenScreens {
        let started = Date()
        let frozen = FrozenScreens(of: windows, shooter: shooter)
        let pointer = NSEvent.mouseLocation.flippedOnMainScreen
        let screens = NSScreen.screens.map { screen in
            (id: screen.displayID, shot: Task { await shooter.shot(of: screen.whole, on: screen) })
        }
        var shots: [CGWindowID: Task<Shot?, Never>] = [:]
        /// Pictures the window that `top` finds, and what it finds next where that one is clear.
        func likely(_ top: () -> WindowProbe.AppWindow?) async -> CGWindowID? {
            while let window = top() {
                let shot = shots[window.id] ?? Task { await shooter.shot(ofWindow: window.id) }
                shots[window.id] = shot
                guard !window.isKnown else { return window.id }
                await WindowProbe.learn(window.id, from: shot.value?.image)
            }
            return nil
        }
        let pointed = Task { await likely { windows.first { $0.shows(at: pointer) } } }
        let front = Task { await likely { windows.first { !$0.isSeeThrough } } }
        // A clear one over a whole screen would also hide the things in the windows under it.
        for screen in NSScreen.screens.map(\.frame.flippedOnMainScreen) {
            _ = await likely { windows.first { $0.share(of: screen) >= 0.5 } }
        }
        let picked = await Set([pointed.value, front.value].compactMap { $0 })
        for screen in screens { frozen.screens[screen.id] = await screen.shot.value }
        for id in picked { frozen.windows[id] = await shots[id]?.value.map { frozen.asSeen($0, of: id) } }
        Logger.snapario("capture").notice("Froze \(frozen.screens.count) screens and \(frozen.windows.count) windows in \(Int(Date().timeIntervalSince(started) * 1000)) ms")
        return frozen
    }

    /// Shows what was behind something that has vanished.
    func replace(_ image: CGImage, on screen: NSScreen) { screens[screen.displayID]?.image = image }

    func image(of screen: NSScreen) -> CGImage? { screens[screen.displayID]?.image }

    /// One window by itself, dropping what is still being taken of any not in `keeping`.
    func picture(_ id: CGWindowID, keeping: Set<CGWindowID>) async -> Shot? {
        pending = pending.filter { key, _ in key == id || keeping.contains(key) }
        return await picture(id)
    }

    private func picture(_ id: CGWindowID) async -> Shot? {
        if let shot = windows[id] { return shot }
        guard let source = sources[id] else { return nil }
        if let task = pending[id] { return await task.value }
        let task = Task<Shot?, Never> {
            // A popup may have closed, or an app moved, since the freeze.
            guard WindowProbe.bounds(of: id) == source.bounds else { return nil }
            return await shooter.shot(ofWindow: id).map { asSeen($0, of: id) }
        }
        pending[id] = task
        return await task.value
    }

    /// A menu, a popover or a floating panel in the colours it had on screen. They are made of
    /// glass, which is grey in a picture without what is behind it.
    private func asSeen(_ shot: Shot, of id: CGWindowID) -> Shot {
        guard let window = sources[id], !window.isOrdinary else { return shot }
        let center = CGPoint(x: window.bounds.midX, y: window.bounds.midY).flippedOnMainScreen
        guard let display = NSScreen.screens.first(where: { $0.frame.contains(center) }),
              let screen = screens[display.displayID], screen.scale == shot.scale,
              shot.fits(window.bounds) else { return shot }
        let corner = display.global(display.whole).origin
        func pixels(_ rect: CGRect) -> CGRect {
            CGRect(x: ((rect.minX - corner.x) * shot.scale).rounded(), y: ((rect.minY - corner.y) * shot.scale).rounded(),
                   width: (rect.width * shot.scale).rounded(), height: (rect.height * shot.scale).rounded())
        }
        let covers = stack.prefix { $0.id != id }.filter { $0.share(of: window.bounds) > 0 }.map { pixels($0.bounds) }
        guard let image = shot.image.coloured(from: screen.image, at: pixels(window.bounds).origin, except: covers) else { return shot }
        return Shot(image: image, scale: shot.scale, cornerRadius: shot.cornerRadius)
    }

    /// The picture a pick stands for, or nil when it was not on screen.
    func resolve(_ pick: AreaCapture.Pick, on screen: NSScreen) async -> Capture? {
        let rect: CGRect
        let frame: CaptureFrame?
        let source: CGWindowID?
        switch pick {
        case .window(let id, let bounds):
            if let shot = await picture(id) { return Capture(shot, area: bounds, windowID: id, source: sources[id]) }
            // A vanished menu can still be recovered from the frozen display.
            guard sources[id]?.isOrdinary == false else { return nil }
            rect = screen.local(bounds).intersection(screen.whole)
            frame = CaptureFrame(.adaptive)
            source = id
        case .area(let area, let style, let id):
            rect = area
            frame = style
            source = id
        }
        let area = screen.global(rect)
        let window = source.flatMap { sources[$0] }
        var shot: Shot?
        if let window { shot = await picture(window.id)?.portion(area, of: window.bounds) }
        if shot == nil { shot = screens[screen.displayID]?.cut(rect, height: screen.frame.height) }
        guard let shot else { return nil }
        var capture = Capture(shot.isolated(frame), area: area, source: window, frame: frame)
        capture.ground = shot.image
        return capture
    }
}
