import AppKit
import SnaparioCore

/// Source details and branding share a framed picture’s background. A clean
/// or transparent capture can still use the separate dark strip.
nonisolated struct CaptureStrip {
    /// Resolve once for both the strip and Adaptive, even on crops too small for a strip.
    nonisolated struct SourceIcon {
        let image: NSImage
        let site: Bool

        init?(appBundleID: String?, favicon: URL?) {
            if let favicon, let icon = NSImage(contentsOf: favicon), icon.isValid {
                image = icon
                site = true
            } else if let app = appBundleID.flatMap({ NSWorkspace.shared.urlForApplication(withBundleIdentifier: $0) }) {
                image = NSWorkspace.shared.icon(forFile: app.path)
                site = false
            } else { return nil }
        }
    }

    let integrated: Bool
    private let width: CGFloat
    private let margin: CGFloat
    private let center: CGFloat
    private let padding: CGFloat
    private let icon: (image: NSImage, side: CGFloat, site: Bool)?
    private let lines: [(words: String, font: NSFont, size: CGSize)]
    private let logo: (image: NSImage, size: CGSize)?
    /// True when the logo sits at the right of the words, not under them.
    private let logoBeside: Bool
    private let gap: CGFloat
    private let blockHeight: CGFloat
    let height: CGFloat

    /// `noteSize` is the notes' type size, so the strip reads as well as they do once shrunk. On
    /// a narrow picture the type is smaller, or the strip would be taller than the picture.
    init(_ words: [String], source: SourceIcon?, frame: CaptureFrame, width: CGFloat, noteSize: CGFloat, branding: Bool, inset: CGFloat?) {
        integrated = inset != nil
        self.width = width
        let fontSize = min(noteSize, max(width / 34, 15))
        let padding = (fontSize * 0.8).rounded()
        let margin = max(padding, min(inset ?? 0, width * 0.065)).rounded()
        let gap = (fontSize * 0.2).rounded()
        // Keep the signature at the scale of the source text, even when stacked.
        let logoHeight = min(fontSize, max(11, width * 0.02)).rounded()
        let logo = (branding ? NSImage(named: "Lockup") : nil).map {
            (image: $0, size: CGSize(width: logoHeight * $0.size.width / $0.size.height, height: logoHeight))
        }
        let side = (fontSize * 2.2).rounded()
        let icon: (image: NSImage, side: CGFloat, site: Bool)?
        if width >= 240, let source { icon = (source.image, side, source.site) }
        else { icon = nil }
        let fonts = words.indices.map { index in
            index == 0 ? NSFont.systemFont(ofSize: fontSize * 0.9, weight: .semibold)
                       : NSFont.systemFont(ofSize: fontSize * 0.76)
        }
        let longest = zip(words, fonts).map { ceil(($0 as NSString).size(withAttributes: [.font: $1]).width) }.max() ?? 0
        let iconWidth = icon == nil ? 0 : side + padding
        let available = width - margin * 2
        let layout = frame.footerLayout(available: available, source: iconWidth + longest,
                                        signature: logo?.size.width ?? 0, gap: padding * 2)
        let beside = layout.beside ? logo.map { $0.size.width + padding } ?? 0 : 0
        let textWidth = available - layout.inset * 2 - iconWidth - beside
        let lines = zip(words, fonts).map { words, font in
            let size = CGSize(width: textWidth, height: ceil(font.ascender - font.descender + font.leading))
            return (words: words, font: font, size: size)
        }
        let textHeight = lines.reduce(0) { $0 + $1.size.height } + gap * CGFloat(lines.count - 1)
        let below = layout.beside ? 0 : logo.map { $0.size.height + padding * 0.6 } ?? 0
        blockHeight = textHeight + below
        let content = max(blockHeight, icon?.side ?? 0)
        let bottom = inset == nil ? padding * 0.85 : max(padding, min(margin * 0.72, fontSize * 1.6))
        let top = inset.map { max(0, padding - $0) } ?? padding * 0.85
        height = (content + top + bottom).rounded()
        center = bottom + content / 2
        self.margin = margin + layout.inset
        self.padding = padding
        self.gap = gap
        self.icon = icon
        self.lines = lines
        self.logo = logo
        logoBeside = layout.beside
    }

    /// Read only the finished background. If both bright and dark details
    /// would run behind the type, fade the wallpaper toward one tone.
    func prepareBackground(on canvas: CGContext) -> Bool {
        guard integrated, let data = canvas.data else {
            canvas.setFillColor(CGColor(gray: 0.12, alpha: 1))
            canvas.fill(CGRect(x: 0, y: 0, width: width, height: height))
            canvas.setFillColor(CGColor(gray: 1, alpha: 0.18))
            let rule = max((height / 70).rounded(), 1)
            canvas.fill(CGRect(x: 0, y: height - rule, width: width, height: rule))
            return false
        }
        let bytes = data.assumingMemoryBound(to: UInt8.self)
        var low: CGFloat = 1, high: CGFloat = 0
        for y in stride(from: canvas.height - Int(height), to: canvas.height, by: max(1, Int(height) / 40)) {
            for x in stride(from: 0, to: canvas.width, by: max(1, canvas.width / 240)) {
                let i = y * canvas.bytesPerRow + x * 4
                let r = CGFloat(bytes[i]), g = CGFloat(bytes[i + 1]), b = CGFloat(bytes[i + 2])
                let light = sqrt(0.2126 * r * r + 0.7152 * g * g + 0.0722 * b * b) / 255
                low = min(low, light)
                high = max(high, light)
            }
        }
        let shade = max(0, 1 - 0.34 / max(0.01, high))
        let lift = max(0, (0.67 - low) / max(0.01, 1 - low))
        let darkInk = lift < shade
        let strength = min(shade, lift)
        if strength > 0 {
            let tone: CGFloat = darkInk ? 1 : 0
            let colors = [CGColor(gray: tone, alpha: strength), CGColor(gray: tone, alpha: 0)]
            if let fade = CGGradient(colorsSpace: canvas.colorSpace, colors: colors as CFArray, locations: nil) {
                canvas.drawLinearGradient(fade, start: CGPoint(x: 0, y: height),
                                          end: CGPoint(x: 0, y: height * 2.4), options: .drawsBeforeStartLocation)
            }
        }
        return darkInk
    }

    func draw(darkInk: Bool) {
        let ink = darkInk ? NSColor(white: 0.07, alpha: 1) : .white
        var left = margin
        if let icon {
            let rect = CGRect(x: left, y: center - icon.side / 2, width: icon.side, height: icon.side)
            NSGraphicsContext.saveGraphicsState()
            if icon.site {
                // Follow the icon's own alpha, including any transparent corners.
                let shadow = NSShadow()
                shadow.shadowColor = ink.withAlphaComponent(0.38)
                shadow.shadowBlurRadius = icon.side * 0.12
                shadow.shadowOffset = .zero
                shadow.set()
            }
            icon.image.draw(in: rect)
            NSGraphicsContext.restoreGraphicsState()
            left += icon.side + padding
        }
        // The words, with the logo under them on a narrow picture, centred as one block.
        var top = center + blockHeight / 2
        if let logo {
            let spot = logoBeside
                ? CGPoint(x: width - margin - logo.size.width, y: center - logo.size.height / 2)
                : CGPoint(x: left, y: center - blockHeight / 2)
            let wordmark = darkInk ? NSImage(named: "LockupDarkInk") : logo.image
            wordmark?.draw(in: CGRect(origin: spot, size: logo.size), from: .zero, operation: .sourceOver, fraction: 0.86)
        }
        for (index, line) in lines.enumerated() {
            top -= line.size.height
            let opacity: CGFloat = index == 0 ? 1 : (integrated ? 0.84 : 0.74)
            let paragraph = NSMutableParagraphStyle()
            paragraph.lineBreakMode = .byTruncatingTail
            let text = NSAttributedString(string: line.words, attributes: [
                .font: line.font, .foregroundColor: ink.withAlphaComponent(opacity), .paragraphStyle: paragraph
            ])
            text.draw(in: CGRect(origin: CGPoint(x: left, y: top), size: line.size))
            top -= gap
        }
    }
}
