import AppKit

/// Dresses a window capture: padding all round, the wallpaper behind, a soft shadow under the
/// window. A bare window with clear corners looks cut out; this looks like it sits on a desk.
enum WindowFrame {
    /// Space around the window: a share of its shorter side, so a big window gets more room,
    /// but never less than a minimum, in points.
    private static let paddingShare: CGFloat = 0.06
    private static let minPadding: CGFloat = 48

    /// Whether window captures get padding and the wallpaper behind them. On unless turned off.
    static var isOn: Bool { UserDefaults.standard.on(Setting.frameWindowCaptures) }

    static func compose(_ window: CGImage, on backdrop: CGImage?, scale: CGFloat) -> CGImage {
        let shorter = CGFloat(min(window.width, window.height))
        let inset = max(shorter * paddingShare, minPadding * scale).rounded()
        let size = CGSize(width: CGFloat(window.width) + inset * 2, height: CGFloat(window.height) + inset * 2)
        guard let context = CGContext.rgba(Int(size.width), Int(size.height), space: CGColorSpace(name: CGColorSpace.sRGB))
        else { return window }
        let canvas = CGRect(origin: .zero, size: size)

        if let backdrop {
            // Fill the canvas with the wallpaper, keeping its shape and centring the overflow.
            let fill = max(size.width / CGFloat(backdrop.width), size.height / CGFloat(backdrop.height))
            let drawn = CGSize(width: CGFloat(backdrop.width) * fill, height: CGFloat(backdrop.height) * fill)
            context.interpolationQuality = .high
            context.draw(backdrop, in: CGRect(
                x: (size.width - drawn.width) / 2, y: (size.height - drawn.height) / 2,
                width: drawn.width, height: drawn.height))
        } else {
            // No wallpaper to be had: a plain soft gradient.
            let colors = [CGColor(gray: 0.86, alpha: 1), CGColor(gray: 0.72, alpha: 1)] as CFArray
            if let gradient = CGGradient(colorsSpace: context.colorSpace, colors: colors, locations: nil) {
                context.drawLinearGradient(gradient, start: CGPoint(x: 0, y: size.height), end: .zero, options: [])
            }
        }

        // The shadow follows the window's own outline, rounded corners included.
        context.setShadow(
            offset: CGSize(width: 0, height: -12 * scale), blur: 32 * scale,
            color: CGColor(gray: 0, alpha: 0.4))
        context.draw(window, in: canvas.insetBy(dx: inset, dy: inset))
        return context.makeImage() ?? window
    }
}
