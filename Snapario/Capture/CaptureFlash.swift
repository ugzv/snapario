import AppKit

/// A short white flash over what was captured, the visual click of a shutter. Core Animation
/// fades it, so it does not stay white while the capture is saved.
enum CaptureFlash {
    private static let strength: Float = 0.5
    private static let duration = 0.35

    /// `area` is in global top-left-origin points.
    static func show(over area: CGRect) {
        let window = NSWindow(contentRect: area.flippedOnMainScreen, styleMask: .borderless, backing: .buffered, defer: false)
        // Under the card that lifts off it.
        window.makeOverlay(level: NSWindow.Level(NSWindow.Level.screenSaver.rawValue - 2))
        window.ignoresMouseEvents = true
        let white = CALayer()
        white.backgroundColor = .white
        white.opacity = 0
        let sheet = NSView(frame: CGRect(origin: .zero, size: area.size))
        sheet.layer = white
        sheet.wantsLayer = true
        window.contentView = sheet
        window.orderFrontRegardless()

        let fade = CABasicAnimation(keyPath: "opacity")
        fade.fromValue = strength
        fade.duration = duration
        fade.timingFunction = CAMediaTimingFunction(name: .easeOut)
        white.add(fade, forKey: "fade")
        Task {
            try? await Task.sleep(for: .seconds(duration))
            window.orderOut(nil)
        }
    }
}
