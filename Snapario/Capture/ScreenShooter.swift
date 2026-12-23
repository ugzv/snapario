import AppKit
import os
import SnaparioCore
@preconcurrency import ScreenCaptureKit

/// A picture of a screen or a window, and its pixels to a point.
struct Shot {
    var image: CGImage
    var scale: CGFloat
    var cornerRadius: CGFloat?

    /// A window shot may come from a different display density. Never
    /// stretch a changed window to fit an old selection.
    func portion(_ area: CGRect, of window: CGRect) -> Shot? {
        guard window.contains(area), fits(window) else { return nil }
        let rect = CGRect(x: area.minX - window.minX, y: window.maxY - area.maxY, width: area.width, height: area.height)
        return cut(rect, height: window.height)
    }

    /// Whether it is as large as a window with these bounds.
    func fits(_ window: CGRect) -> Bool {
        abs(window.width * scale - CGFloat(image.width)) <= 1 && abs(window.height * scale - CGFloat(image.height)) <= 1
    }

    func isolated(_ frame: CaptureFrame?) -> Shot {
        guard let cut = frame?.selectionCutout(in: image) else { return self }
        return Shot(image: cut.image, scale: scale, cornerRadius: cut.radius / scale)
    }

    /// The part of a picture of a whole screen inside `rect`, in that screen's points from
    /// its bottom left. `height` is the screen's.
    func cut(_ rect: NSRect, height: CGFloat) -> Shot? {
        let pixels = CGRect(
            x: (rect.minX * scale).rounded(), y: ((height - rect.maxY) * scale).rounded(),
            width: (rect.width * scale).rounded(), height: (rect.height * scale).rounded())
        return image.cropping(to: pixels).map { Shot(image: $0, scale: scale) }
    }
}

/// Takes the pictures, through ScreenCaptureKit: part of a screen, one window or the
/// wallpaper, and says what to record for the same.
final class ScreenShooter {
    private var content: Task<SCShareableContent?, Never>?
    private static let log = Logger.snapario("capture")

    #if DEBUG
    /// The one window the click-through check lets the overlay see and freeze, so no picture
    /// it makes ever holds anything of yours.
    var onlyWindow: WindowProbe.AppWindow?
    var testOverlap: CGWindowID?
    #endif

    /// Starts the look-up of what is on screen, so it is done by the time a picture needs it.
    func lookUp() {
        content = Task { try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true) }
    }

    func shot(of rect: NSRect, on screen: NSScreen) async -> Shot? {
        guard let (filter, config) = await source(of: rect, on: screen) else { return nil }
        let scale = screen.backingScaleFactor
        config.width = Int((rect.width * scale).rounded())
        config.height = Int((rect.height * scale).rounded())
        return await picture(filter, config).map { Shot(image: $0, scale: scale) }
    }

    /// One window by itself: nothing in front of it, clear corners, no shadow.
    func shot(ofWindow id: CGWindowID) async -> Shot? {
        guard let filter = await filter(ofWindow: id) else {
            Self.log.error("Could not find the picked window for the capture")
            return nil
        }
        let scale = CGFloat(filter.pointPixelScale)
        let config = SCStreamConfiguration()
        config.width = Int((filter.contentRect.width * scale).rounded())
        config.height = Int((filter.contentRect.height * scale).rounded())
        config.ignoreShadowsSingleWindow = true
        config.backgroundColor = .clear
        return await picture(filter, config).map { Shot(image: $0, scale: scale) }
    }

    /// A picture of the desktop wallpaper alone on the display the window is on: what macOS
    /// is showing right now, which a wallpaper file cannot tell for a changing wallpaper.
    func wallpaper(behind bounds: CGRect) async -> CGImage? {
        let center = CGPoint(x: bounds.midX, y: bounds.midY)
        guard let content = await content?.value,
              let display = content.displays.first(where: { $0.frame.contains(center) }) ?? content.displays.first
        else { return nil }
        let layers = content.windows.filter {
            $0.windowLayer < 0 && ($0.title ?? "").contains("Wallpaper") && $0.frame.intersects(display.frame)
        }
        guard !layers.isEmpty else { return nil }
        let filter = SCContentFilter(display: display, including: layers)
        let config = SCStreamConfiguration()
        config.width = Int(CGFloat(display.width) * CGFloat(filter.pointPixelScale))
        config.height = Int(CGFloat(display.height) * CGFloat(filter.pointPixelScale))
        config.showsCursor = false
        return try? await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
    }

    // Looked up anew for a recording: Snapario's own windows for it are up by then, and must
    // be left out. `known` goes by the last look-up, where one was made with a window of its own up.

    func recordingSource(of rect: NSRect, on screen: NSScreen, known: Bool = false) async -> RecordingSession.Source? {
        if !known { lookUp() }
        guard let (filter, config) = await source(of: rect, on: screen) else { return nil }
        return .init(filter: filter, config: config, points: rect.size, scale: screen.backingScaleFactor)
    }

    func recordingSource(ofWindow id: CGWindowID, known: Bool = false) async -> RecordingSession.Source? {
        if !known { lookUp() }
        guard let filter = await filter(ofWindow: id) else { return nil }
        return .init(filter: filter, config: SCStreamConfiguration(), points: filter.contentRect.size, scale: CGFloat(filter.pointPixelScale))
    }

    private func filter(ofWindow id: CGWindowID) async -> SCContentFilter? {
        let window = await content?.value?.windows.first { $0.windowID == id }
        return window.map { SCContentFilter(desktopIndependentWindow: $0) }
    }

    /// What to ask the system for to get one area of a screen.
    private func source(of rect: NSRect, on screen: NSScreen) async -> (SCContentFilter, SCStreamConfiguration)? {
        guard let content = await content?.value,
              let display = content.displays.first(where: { $0.displayID == screen.displayID })
        else {
            Self.log.error("Could not list screen content for the capture")
            return nil
        }
        // Leaving Snapario out keeps the shelf and the selection overlay off the picture.
        let own = content.applications.filter { $0.bundleIdentifier == Bundle.main.bundleIdentifier }
        var filter = SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
        #if DEBUG
        if let onlyWindow {
            filter = SCContentFilter(display: display, including: content.windows.filter { $0.windowID == onlyWindow.id || $0.windowID == testOverlap })
        }
        #endif
        let config = SCStreamConfiguration()
        config.sourceRect = CGRect(x: rect.minX, y: screen.frame.height - rect.maxY, width: rect.width, height: rect.height)
        return (filter, config)
    }

    private func picture(_ filter: SCContentFilter, _ config: SCStreamConfiguration) async -> CGImage? {
        config.showsCursor = false
        config.captureResolution = .best
        do {
            return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        } catch {
            Self.log.error("Capture failed: \(error.localizedDescription, privacy: .public)")
            return nil
        }
    }
}
