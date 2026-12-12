import AppKit

/// The band under a handed-out capture: the app's icon, what the picture shows in bright type,
/// its page and the rest below, and Snapario's logo. It is dark and signed, so it reads as a
/// label on the picture and never as part of the page captured.
nonisolated struct CaptureStrip {
    /// A picture narrower than this many times the type has no room for the icon, and the logo
    /// goes under the words.
    private static let roomForExtras: CGFloat = 28

    private let width: CGFloat
    private let padding: CGFloat
    private let icon: (image: NSImage, side: CGFloat)?
    private let lines: [(text: NSAttributedString, size: CGSize)]
    private let logo: (image: NSImage, size: CGSize)?
    /// True when the logo sits at the right of the words, not under them.
    private let logoBeside: Bool
    private let gap: CGFloat
    private let textHeight: CGFloat
    let height: CGFloat

    /// `noteSize` is the notes' type size, so the strip reads as well as they do once shrunk. On
    /// a narrow picture the type is smaller, or the strip would be taller than the picture.
    init(_ words: [String], appBundleID: String?, width: CGFloat, noteSize: CGFloat, branding: Bool) {
        self.width = width
        let fontSize = min(noteSize, max(width / Self.roomForExtras, 15))
        let padding = (fontSize * 0.8).rounded()
        let gap = (fontSize * 0.2).rounded()
        let roomy = width >= noteSize * Self.roomForExtras
        let logoHeight = (fontSize * (roomy ? 1.6 : 1.3)).rounded()
        let logo = (branding ? NSImage(named: "Lockup") : nil).map {
            (image: $0, size: CGSize(width: logoHeight * $0.size.width / $0.size.height, height: logoHeight))
        }
        let app = roomy ? appBundleID.flatMap { NSWorkspace.shared.urlForApplication(withBundleIdentifier: $0) } : nil
        let side = (fontSize * 2.4).rounded()
        let icon = app.map { (image: NSWorkspace.shared.icon(forFile: $0.path), side: side) }
        let beside = roomy ? logo.map { $0.size.width + padding } ?? 0 : 0
        let textWidth = width - padding * 2 - (icon == nil ? 0 : side + padding) - beside

        let lines = words.enumerated().map { index, words in
            let text = index == 0
                ? Annotator.text(words, NSFont.systemFont(ofSize: fontSize * 0.9, weight: .semibold), .white)
                : Annotator.text(words, NSFont.systemFont(ofSize: fontSize * 0.76), NSColor(white: 1, alpha: 0.74))
            return (text: text, size: Annotator.size(text, width: textWidth))
        }
        textHeight = lines.reduce(0) { $0 + $1.size.height } + gap * CGFloat(lines.count - 1)
        let below = roomy ? 0 : logo.map { $0.size.height + padding * 0.6 } ?? 0
        height = (max(textHeight + below, icon?.side ?? 0) + padding * 1.7).rounded()
        self.padding = padding
        self.gap = gap
        self.icon = icon
        self.lines = lines
        self.logo = logo
        logoBeside = roomy
    }

    /// Draws along the canvas's bottom edge. The canvas must be the current graphics context.
    func draw(on canvas: CGContext) {
        canvas.setFillColor(CGColor(gray: 0.12, alpha: 1))
        canvas.fill(CGRect(x: 0, y: 0, width: width, height: height))
        // A line along the top keeps it apart from a dark picture.
        canvas.setFillColor(CGColor(gray: 1, alpha: 0.18))
        let rule = max((height / 70).rounded(), 1)
        canvas.fill(CGRect(x: 0, y: height - rule, width: width, height: rule))

        var left = padding
        if let icon {
            icon.image.draw(in: CGRect(x: left, y: (height - icon.side) / 2, width: icon.side, height: icon.side))
            left += icon.side + padding
        }
        // The words, with the logo under them on a narrow picture, centred as one block.
        let below = logoBeside ? 0 : logo.map { $0.size.height + padding * 0.6 } ?? 0
        var top = (height + textHeight + below) / 2
        if let logo {
            let spot = logoBeside
                ? CGPoint(x: width - padding - logo.size.width, y: (height - logo.size.height) / 2)
                : CGPoint(x: left, y: top - textHeight - below)
            logo.image.draw(in: CGRect(origin: spot, size: logo.size))
        }
        for line in lines {
            top -= line.size.height
            line.text.draw(with: CGRect(origin: CGPoint(x: left, y: top), size: line.size), options: [.usesLineFragmentOrigin])
            top -= gap
        }
    }
}
