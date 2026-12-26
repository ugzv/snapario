import AppKit
import SnaparioCore

/// Source details and branding share a framed picture’s background. A clean
/// or transparent capture can still use the separate dark strip.
nonisolated struct CaptureStrip {
    /// Resolve once for both the strip and Adaptive, even on crops too small for a strip.
    nonisolated struct SourceIcon {
        let image: NSImage
        let site: Bool

        init?(appBundleID: String?, favicon: NSImage?) {
            if let favicon {
                image = favicon
                site = true
            } else if let app = appBundleID.flatMap({ NSWorkspace.shared.urlForApplication(withBundleIdentifier: $0) }) {
                image = NSWorkspace.shared.icon(forFile: app.path)
                site = false
            } else { return nil }
        }

        // A small stretch blurs one-pixel strokes. Keep a nearby native
        // bitmap size without letting a tiny favicon shrink the whole row.
        func side(fitting preferred: CGFloat) -> CGFloat {
            guard site else { return preferred }
            let native = image.representations
                .filter { $0.pixelsWide == $0.pixelsHigh && CGFloat($0.pixelsWide) <= preferred }
                .map { CGFloat($0.pixelsWide) }.max() ?? 0
            return native >= preferred * 0.875 ? native : preferred
        }
    }

    let integrated: Bool
    private let width: CGFloat
    private let icon: (source: SourceIcon, rect: CGRect)?
    private let lines: [(words: String, font: NSFont, rect: CGRect)]
    private let credit: CGRect?
    /// Extra canvas height this footer needs. A blended footer fits in the frame's bottom margin
    /// when it can, so this is often zero.
    let height: CGFloat
    /// The text block that gets drawn, without the room around it.
    let block: CGFloat

    /// `noteSize` is the notes' type size, so the strip reads as well as they do once shrunk. On
    /// a narrow picture the type is smaller, or the strip would be taller than the picture.
    init(_ words: [String], source: SourceIcon?, frame: CaptureFrame, width: CGFloat, noteSize: CGFloat, branding: Bool, inset: CGFloat?) {
        integrated = inset != nil
        self.width = width
        let fontSize = min(noteSize, max(width / 34, 16))
        let padding = (fontSize * 0.8).rounded()
        let margin = max(padding, min(inset ?? 0, width * 0.065)).rounded()
        let gap = (fontSize * 0.2).rounded()
        let adaptive = frame.background == .adaptive
        let source = width >= 240 ? source : nil
        let preferred = (fontSize * 2.2).rounded()
        let side = source?.side(fitting: preferred) ?? preferred
        let iconWidth = source == nil ? 0 : side + padding
        let available = width - margin * 2 - iconWidth
        let titleFont = NSFont.systemFont(ofSize: (fontSize * 0.9).rounded(.up), weight: .semibold)
        let detailFont = NSFont.systemFont(ofSize: (fontSize * 0.76).rounded(.up))
        func measure(_ text: String, _ font: NSFont) -> CGFloat {
            ceil((text as NSString).size(withAttributes: [.font: font]).width)
        }
        let title = words.first ?? ""
        let details = words.dropFirst().first ?? ""
        let signed = details + "  ·  "
        let titleWidth = measure(title, titleFont)
        let detailsWidth = measure(details, detailFont)
        let signedWidth = measure(signed, detailFont)
        let logoHeight = detailFont.pointSize
        let logoWidth = (branding ? NSImage(named: "Lockup") : nil).map {
            ceil(logoHeight * $0.size.width / $0.size.height)
        } ?? 0
        let layout = frame.footerLayout(available: available, title: titleWidth,
                                        details: detailsWidth, credit: logoWidth > 0 ? signedWidth - detailsWidth + logoWidth : 0)
        let textWidth = available - layout.inset * 2
        let left = margin + layout.inset
        let titleHeight = ceil(titleFont.ascender - titleFont.descender + titleFont.leading)
        let detailHeight = ceil(detailFont.ascender - detailFont.descender + detailFont.leading)
        let textHeight = titleHeight + gap + detailHeight
        let content = max(textHeight, source == nil ? 0 : side)
        // The frame's bottom margin is as wide as the other three sides, and a blended footer sits
        // inside it. Add canvas height only when that margin is too small to hold the text.
        let room = max(padding, (fontSize * 1.2).rounded())
        height = (inset.map { max(0, content + room * 2 - $0) } ?? content + padding * 1.7).rounded()
        block = inset == nil ? height : content
        let center = block / 2
        icon = source.map { ($0, CGRect(x: left, y: (center - side / 2).rounded(), width: side, height: side)) }

        // Without an icon center each line as a unit, including the credit.
        let centered = adaptive && source == nil
        func start(_ length: CGFloat) -> CGFloat {
            left + iconWidth + (centered ? max(0, floor((textWidth - length) / 2)) : 0)
        }
        let y = (center - textHeight / 2).rounded()
        let x = start(layout.showCredit ? signedWidth + logoWidth : detailsWidth)
        lines = [
            (title, titleFont, CGRect(x: start(titleWidth), y: y + detailHeight + gap, width: textWidth, height: titleHeight)),
            (layout.showCredit ? signed : details, detailFont, CGRect(x: x, y: y, width: textWidth, height: detailHeight))
        ]
        // The vector wordmark's baseline sits a fifth of its height above its bottom.
        let baseline = y + detailHeight - ceil(detailFont.ascender)
        credit = layout.showCredit ? CGRect(x: x + signedWidth, y: (baseline - logoHeight * 0.2).rounded(),
                                            width: logoWidth, height: logoHeight) : nil
    }

    /// Read only the finished background. If both bright and dark details
    /// would run behind the type, fade the wallpaper toward one tone.
    func prepareBackground(on canvas: CGContext, offset: CGFloat = 0) -> Bool {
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
        // In the canvas's own pixels, which can be fewer than the picture's.
        let end = canvas.height - Int(offset * canvas.ctm.d), tall = Int(block * canvas.ctm.d)
        for y in stride(from: max(0, end - tall), to: end, by: max(1, tall / 40)) {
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
                canvas.drawLinearGradient(fade, start: CGPoint(x: 0, y: offset + block),
                                          end: CGPoint(x: 0, y: offset + block * 2.4), options: .drawsBeforeStartLocation)
            }
        }
        return darkInk
    }

    func draw(darkInk: Bool) {
        let ink = darkInk ? NSColor(white: 0.07, alpha: 1) : .white
        if let icon {
            NSGraphicsContext.saveGraphicsState()
            if icon.source.site {
                let radius = icon.rect.width * 0.23
                NSBezierPath(roundedRect: icon.rect, xRadius: radius, yRadius: radius).addClip()
            }
            NSGraphicsContext.current?.imageInterpolation = .high
            icon.source.image.draw(in: icon.rect)
            NSGraphicsContext.restoreGraphicsState()
        }
        let paragraph = NSMutableParagraphStyle()
        paragraph.lineBreakMode = .byTruncatingTail
        let opacity: CGFloat = integrated ? 0.84 : 0.74
        for (index, line) in lines.enumerated() {
            let text = NSAttributedString(string: line.words, attributes: [
                .font: line.font, .foregroundColor: ink.withAlphaComponent(index == 0 ? 1 : opacity), .paragraphStyle: paragraph
            ])
            text.draw(in: line.rect)
        }
        if let credit {
            let logo = NSImage(named: darkInk ? "LockupDarkInk" : "Lockup")
            // The asset catalog also offers bitmap copies. Draw the outlines at export size.
            if let vector = logo?.representations.first(where: { $0 is NSPDFImageRep }) {
                vector.draw(in: credit)
            } else {
                logo?.draw(in: credit)
            }
        }
    }
}
