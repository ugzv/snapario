import AppKit
import SnaparioCore

/// Carries a fresh capture from where it was taken into its cell on the shelf, lifting off the
/// page as the mark shows. It flies in a clear window of its own that takes no
/// clicks, while the cell waits empty. With Reduce Motion on, the picture simply appears.
///
/// It goes in two steps, so that saving the capture never holds the card back: `lift` as soon
/// as there is a picture, then `land` once it is on the shelf.
struct CaptureFlight {
    /// Time for the shelf to appear and lay out its rows before the cell's place is read.
    private static let settle: Duration = .milliseconds(280)

    private let window: NSWindow
    private let card: FlightCard
    private let screen: NSScreen
    /// The picture's size in points.
    private let size: CGSize

    /// Takes the picture off the page. `area` is what was captured, in global top-left-origin
    /// points. With a release, light runs over it from the hand. Nil when there is to be no flight.
    static func lift(_ image: CGImage, scale: CGFloat, area: CGRect, from release: Release? = nil) -> CaptureFlight? {
        guard Setting.shelfOpening.shows(.snapario), UserDefaults.standard.on(Setting.flight),
              !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else { return nil }
        // The picture can be larger than the area, as a window capture with wallpaper round it is.
        let size = CGSize(width: CGFloat(image.width) / scale, height: CGFloat(image.height) / scale)
        let captured = area.flippedOnMainScreen
        let middle = CGPoint(x: captured.midX, y: captured.midY)
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(middle) }) else { return nil }
        let whole = CGRect(x: middle.x - size.width / 2, y: middle.y - size.height / 2, width: size.width, height: size.height)

        let window = NSWindow(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        // Above the shelf and the selection it came from, and under the next one.
        window.makeOverlay(level: NSWindow.Level(NSWindow.Level.screenSaver.rawValue - 1))
        window.ignoresMouseEvents = true
        let stage = CALayer()
        let sheet = NSView(frame: CGRect(origin: .zero, size: screen.frame.size))
        sheet.layer = stage
        sheet.wantsLayer = true
        window.contentView = sheet

        let card = FlightCard(image, area: screen.local(area), whole: screen.local(whole.flippedOnMainScreen), on: stage, corner: release?.corner ?? 0)
        window.orderFrontRegardless()
        let colors = glow(of: image)
        card.lift(glow: colors[0])
        if let release { card.shine(from: release, colors: colors) }
        // Sent off now: the app is about to be busy saving the capture.
        window.displayIfNeeded()
        CATransaction.flush()
        return CaptureFlight(window: window, card: card, screen: screen, size: size)
    }

    /// Flies the card into the cell of the item just put on the shelf. With no item, or no cell
    /// in sight, it is simply gone.
    func land(on id: UUID?, store: ShelfStore, panel: ShelfPanel) {
        let item = id.flatMap(store.item)
        if let item { store.arriving.insert(item.id) }

        Task {
            try? await Task.sleep(for: Self.settle)
            // No place to land when the shelf was closed or scrolled away, or is on another screen.
            if let item, let cell = Self.place(of: item.id, in: panel), screen.frame.intersects(cell) {
                var edge = CGColor.clear
                panel.effectiveAppearance.performAsCurrentDrawingAppearance {
                    edge = NSColor.separatorColor.cgColor
                }
                let shape = CellShape(aspect: size.width / size.height, trueSize: item.trueSize(scale: panel.backingScaleFactor))
                let flying = card.fly(into: screen.local(cell.flippedOnMainScreen), picture: Cells.frame(of: shape, in: cell.size), edgeColor: edge)
                try? await Task.sleep(for: .seconds(flying))
                card.setDown(ripple: NSColor(Brand.orange).cgColor)
                try? await Task.sleep(for: .seconds(FlightCard.setDownTime))
                // The cell comes back under the card before the card goes, so it never blinks.
                store.arriving.remove(item.id)
                try? await Task.sleep(for: .milliseconds(50))
                card.leave()
            } else {
                card.vanish()
            }
            try? await Task.sleep(for: .seconds(FlightCard.leaveTime))
            if let item { store.arriving.remove(item.id) }
            window.orderOut(nil)
        }
    }

    /// The picture's two strongest hues and the one past them, as light. One without colour gets
    /// Snapario's own, from orange to violet.
    private static func glow(of image: CGImage) -> [CGColor] {
        let side = 48
        let palette = AdaptivePalette(rgba: image.rgbaBytes(width: side, height: side) ?? [], side: side)
        var hues: [CGFloat] = [0.045, 0.93, 0.76]
        if palette.intensity >= 0.15 {
            let step = palette.secondary - palette.hue
            let on = palette.secondary + (step - step.rounded())
            hues = [palette.hue, palette.secondary, on - on.rounded(.down)]
        }
        return hues.map { NSColor(colorSpace: .sRGB, hue: $0, saturation: 0.8, brightness: 1, alpha: 1).cgColor }
    }

    /// Where the item's picture sits on screen, when the shelf is up and showing it.
    private static func place(of id: UUID, in panel: ShelfPanel) -> CGRect? {
        guard panel.isShown, let cell = CellMarker.view(of: id, in: panel), !cell.visibleRect.isEmpty
        else { return nil }
        return panel.convertToScreen(cell.convert(cell.bounds, to: nil))
    }
}
