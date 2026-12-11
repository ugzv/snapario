import AppKit
import CoreText

// Draws the Snapario logo and writes everything made from it: the app icon, the menu bar glyph
// and the logo on shared captures into the asset catalog, and the logo, favicon, touch icon and
// social picture into the website.
//
//     swift Tools/RenderIcon.swift
//
// The mark is a capture lifting out of the corner it was taken from, leaning as it flies. The
// name is set in TikTok Sans (Tools/Fonts, SIL Open Font License), and the dot of its i is the
// capture itself, landing.

let persimmon = NSColor(srgbRed: 1.0, green: 0.33, blue: 0.14, alpha: 1)
let ink = NSColor(srgbRed: 0.09, green: 0.07, blue: 0.07, alpha: 1)
let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()

// MARK: The mark

func rounded(_ rect: CGRect, _ radius: CGFloat) -> CGPath {
    CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
}

/// A capture: a rounded square `side` across, leaning as it does in flight.
func capture(_ center: CGPoint, _ side: CGFloat) -> CGPath {
    var lean = CGAffineTransform(translationX: center.x, y: center.y).rotated(by: -9 * .pi / 180)
    return CGPath(roundedRect: CGRect(x: -side / 2, y: -side / 2, width: side, height: side),
                  cornerWidth: side * 14 / 52, cornerHeight: side * 14 / 52, transform: &lean)
}

/// The mark in one colour, filling a 1 × 1 space from side to side, y pointing up.
let mark: CGPath = {
    // On a grid of 100: the corner, 50 along each arm and 16 thick.
    let arm: CGFloat = 50, thick: CGFloat = 16, outer: CGFloat = 23, end: CGFloat = 5
    let corner = CGMutablePath()
    corner.move(to: CGPoint(x: 0, y: arm - end))
    for (through, to, radius) in [
        (CGPoint(x: 0, y: arm), CGPoint(x: thick, y: arm), end),
        (CGPoint(x: thick, y: arm), CGPoint(x: thick, y: thick), end),
        (CGPoint(x: thick, y: thick), CGPoint(x: arm, y: thick), outer - thick),
        (CGPoint(x: arm, y: thick), CGPoint(x: arm, y: 0), end),
        (CGPoint(x: arm, y: 0), CGPoint.zero, end),
        (CGPoint.zero, CGPoint(x: 0, y: arm), outer),
    ] {
        corner.addArc(tangent1End: through, tangent2End: to, radius: radius)
    }
    corner.closeSubpath()
    let both = CGMutablePath()
    both.addPath(corner)
    // The capture, lifted clear of it.
    both.addPath(capture(CGPoint(x: 54, y: 54), 52))
    let box = both.boundingBoxOfPath, side = max(box.width, box.height)
    var fit = CGAffineTransform(translationX: 0.5, y: 0.5).scaledBy(x: 1 / side, y: 1 / side).translatedBy(x: -box.midX, y: -box.midY)
    return both.copy(using: &fit)!
}()

/// The mark `share` of the way across a square of side `side` whose bottom left is `origin`.
func markPath(share: CGFloat, side: CGFloat, origin: CGPoint = .zero) -> CGPath {
    var place = CGAffineTransform(translationX: origin.x + side * (1 - share) / 2, y: origin.y + side * (1 - share) / 2)
        .scaledBy(x: side * share, y: side * share)
    return mark.copy(using: &place)!
}

func fill(_ canvas: CGContext, _ path: CGPath, _ color: NSColor) {
    canvas.addPath(path)
    canvas.setFillColor(color.cgColor)
    canvas.fillPath()
}

// MARK: The name

let face: CTFontDescriptor = {
    let file = root.appendingPathComponent("Tools/Fonts/TikTokSans.ttf")
    var descriptor = (CTFontManagerCreateFontDescriptorsFromURL(file as CFURL) as! [CTFontDescriptor])[0]
    // Weight, width and optical size, by their four-letter axis tags.
    for (axis, value) in [("wght", 560.0), ("wdth", 100.0), ("opsz", 36.0)] {
        let tag = axis.utf8.reduce(0) { $0 << 8 | Int($1) }
        descriptor = CTFontDescriptorCreateCopyWithVariation(descriptor, tag as CFNumber, value)
    }
    return descriptor
}()

/// A word as one outline from its baseline at 0, set `size` tall and slightly tight, and how
/// far it runs.
func outline(_ word: String, size: CGFloat) -> (path: CGPath, width: CGFloat) {
    let font = CTFontCreateWithFontDescriptor(face, size, nil)
    let line = CTLineCreateWithAttributedString(NSAttributedString(string: word, attributes: [.font: font]))
    let tracking = -0.018 * size
    let path = CGMutablePath()
    var index = 0
    for run in CTLineGetGlyphRuns(line) as! [CTRun] {
        let count = CTRunGetGlyphCount(run)
        var glyphs = [CGGlyph](repeating: 0, count: count), places = [CGPoint](repeating: .zero, count: count)
        CTRunGetGlyphs(run, CFRange(), &glyphs)
        CTRunGetPositions(run, CFRange(), &places)
        for i in 0..<count {
            var move = CGAffineTransform(translationX: places[i].x + CGFloat(index) * tracking, y: places[i].y)
            if let glyph = CTFontCreatePathForGlyph(font, glyphs[i], &move) { path.addPath(glyph) }
            index += 1
        }
    }
    return (path, CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil)) + tracking * CGFloat(index - 1))
}

// MARK: The logo

/// The mark in orange beside the name, in `ink`, with ".com" fainter when `address` is wanted.
struct Logo {
    let width: CGFloat
    let height: CGFloat
    let pieces: [(path: CGPath, color: NSColor)]

    init(ink: NSColor, address: Bool) {
        // Set with a dotless i, where the capture takes the dot's place.
        let name = outline("Snapar\u{131}o", size: 100)
        let domain = outline(".com", size: 100)
        let font = CTFontCreateWithFontDescriptor(face, 100, nil)
        // The mark stands on the baseline, a touch taller than the capital, since a shape with
        // open corners looks smaller than it is.
        let capital = CTFontGetCapHeight(font)
        var character = UniChar(("i" as Character).utf16.first!), glyph = CGGlyph()
        CTFontGetGlyphsForCharacters(font, &character, &glyph, 1)
        let dotted = CTFontCreatePathForGlyph(font, glyph, nil)!.boundingBoxOfPath
        let before = outline("Snapar", size: 100).width - 0.018 * 100
        let dot = dotted.width * 1.32

        let low = -name.path.boundingBoxOfPath.minY
        let pad: CGFloat = 2, side = capital * 1.06, gap = capital * 0.34
        var baseline = CGAffineTransform(translationX: side + gap, y: low + pad)
        var pieces = [(markPath(share: 1, side: side, origin: CGPoint(x: 0, y: low + pad)), persimmon)]
        pieces.append((name.path.copy(using: &baseline)!, ink))
        pieces.append((capture(CGPoint(x: side + gap + before + dotted.midX, y: low + pad + dotted.maxY - dot * 0.42), dot), persimmon))
        var end = side + gap + name.width
        if address {
            var after = CGAffineTransform(translationX: end, y: low + pad)
            pieces.append((domain.path.copy(using: &after)!, ink.withAlphaComponent(0.5)))
            end += domain.width
        }
        self.pieces = pieces
        width = (end + pad).rounded(.up)
        height = (max(dotted.maxY + dot * 0.2, side) + low + pad * 2).rounded(.up)
    }

    func draw(_ canvas: CGContext) {
        for piece in pieces { fill(canvas, piece.path, piece.color) }
    }
}

// MARK: Files

/// A PNG of `width` × `height` pixels. `draw` works in pixels with y pointing up.
func png(_ width: Int, _ height: Int, draw: (CGContext) -> Void) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    draw(NSGraphicsContext.current!.cgContext)
    NSGraphicsContext.current?.flushGraphics()
    return rep.representation(using: .png, properties: [:])!
}

/// The app icon, on the classic macOS grid: a rounded square 824 of 1024 across, with the
/// system's usual soft shadow under it.
func appIcon(_ side: Int) -> Data {
    png(side, side) { canvas in
        let unit = CGFloat(side) / 1024
        let tile = rounded(CGRect(x: 100 * unit, y: 100 * unit, width: 824 * unit, height: 824 * unit), 186 * unit)
        canvas.saveGState()
        canvas.setShadow(offset: CGSize(width: 0, height: -10 * unit), blur: 24 * unit, color: CGColor(gray: 0, alpha: 0.3))
        fill(canvas, tile, persimmon)
        canvas.restoreGState()
        fill(canvas, markPath(share: 0.58, side: 824 * unit, origin: CGPoint(x: 100 * unit, y: 100 * unit)), .white)
    }
}

func write(_ data: Data, _ path: String) {
    try! data.write(to: root.appendingPathComponent(path))
}

/// A path as SVG draws it, in a picture `height` tall: SVG counts y from the top.
func svgPath(_ path: CGPath, height: CGFloat) -> String {
    var commands = ""
    func point(_ point: CGPoint) -> String { String(format: "%.2f %.2f", point.x, height - point.y) }
    path.applyWithBlock { element in
        let points = element.pointee.points
        switch element.pointee.type {
        case .moveToPoint: commands += "M\(point(points[0]))"
        case .addLineToPoint: commands += "L\(point(points[0]))"
        case .addQuadCurveToPoint: commands += "Q\(point(points[0])) \(point(points[1]))"
        case .addCurveToPoint: commands += "C\(point(points[0])) \(point(points[1])) \(point(points[2]))"
        case .closeSubpath: commands += "Z"
        @unknown default: break
        }
    }
    return commands
}

func svgShape(_ path: CGPath, _ color: NSColor, height: CGFloat) -> String {
    let rgb = color.usingColorSpace(.sRGB)!
    let hex = String(format: "#%02x%02x%02x", Int(rgb.redComponent * 255 + 0.5), Int(rgb.greenComponent * 255 + 0.5), Int(rgb.blueComponent * 255 + 0.5))
    let faint = rgb.alphaComponent < 1 ? " fill-opacity=\"\(rgb.alphaComponent)\"" : ""
    return "<path d=\"\(svgPath(path, height: height))\" fill=\"\(hex)\"\(faint)/>"
}

func svg(_ width: CGFloat, _ height: CGFloat, _ shapes: [String], to path: String) {
    let text = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 \(Int(width)) \(Int(height))\">\n\(shapes.joined(separator: "\n"))\n</svg>\n"
    write(Data(text.utf8), path)
}

try! FileManager.default.createDirectory(at: root.appendingPathComponent("site/assets"), withIntermediateDirectories: true)
let assets = "Snapario/Assets.xcassets"

for side in [16, 32, 64, 128, 256, 512, 1024] {
    write(appIcon(side), "\(assets)/AppIcon.appiconset/icon_\(side).png")
}
// The menu bar glyph is 18 points high.
for (side, name) in [(18, "glyph.png"), (36, "glyph@2x.png")] {
    write(png(side, side) { fill($0, markPath(share: 0.9, side: CGFloat(side)), .black) }, "\(assets)/Glyph.imageset/\(name)")
}

// The logo that signs shared captures, on the strip's dark ground, as a PDF so it stays sharp.
let signature = Logo(ink: .white, address: true)
var page = CGRect(x: 0, y: 0, width: signature.width, height: signature.height)
let pdf = CGContext(root.appendingPathComponent("\(assets)/Lockup.imageset/lockup.pdf") as CFURL, mediaBox: &page, nil)!
pdf.beginPDFPage(nil)
signature.draw(pdf)
pdf.endPDFPage()
pdf.closePDF()

for (name, color) in [("logo-on-dark", NSColor.white), ("logo-on-light", ink)] {
    let logo = Logo(ink: color, address: false)
    svg(logo.width, logo.height, logo.pieces.map { svgShape($0.path, $0.color, height: logo.height) }, to: "site/assets/\(name).svg")
    print("\(name).svg is \(Int(logo.width)) × \(Int(logo.height))")
}
svg(100, 100, [
    svgShape(rounded(CGRect(x: 0, y: 0, width: 100, height: 100), 23), persimmon, height: 100),
    svgShape(markPath(share: 0.64, side: 100), .white, height: 100),
], to: "site/assets/favicon.svg")
write(appIcon(512), "site/assets/icon-512.png")
// iOS rounds the corners itself.
write(png(180, 180) { canvas in
    fill(canvas, CGPath(rect: CGRect(x: 0, y: 0, width: 180, height: 180), transform: nil), persimmon)
    fill(canvas, markPath(share: 0.6, side: 180), .white)
}, "site/assets/icon-180.png")
// The picture shown where a link to the site is shared.
write(png(1200, 630) { canvas in
    fill(canvas, CGPath(rect: CGRect(x: 0, y: 0, width: 1200, height: 630), transform: nil), ink)
    let logo = Logo(ink: .white, address: true), scale = 940 / logo.width
    canvas.translateBy(x: 130, y: 315 - logo.height * scale / 2)
    canvas.scaleBy(x: scale, y: scale)
    logo.draw(canvas)
}, "site/assets/og.png")
