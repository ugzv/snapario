import AppKit
import CoreText

// Draws the Snapario logo and writes everything made from it: the app icon, the menu bar glyph
// and the logo on shared captures into the asset catalog, the logo, favicon and touch icon
// into the website, and the pictures the installers show into Tools/Installer.
//
//     swift Tools/RenderIcon.swift
//
// The mark is a capture, a rounded square leaning as it flies: alone in the menu bar, and white on
// an orange box for the app icon and the website. The logo is the name alone, set in Fredoka
// (Tools/Fonts, SIL Open Font License): the same capture is the dot of its i, landing, and the
// hole of each of its round letters.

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

/// The capture, filling a 1 × 1 space from side to side, y pointing up.
let fitted: CGPath = {
    let shape = capture(.zero, 1)
    let box = shape.boundingBoxOfPath
    var fit = CGAffineTransform(translationX: 0.5, y: 0.5).scaledBy(x: 1 / box.width, y: 1 / box.width).translatedBy(x: -box.midX, y: -box.midY)
    return shape.copy(using: &fit)!
}()

/// The capture `share` of the way across a square of side `side` whose bottom left is `origin`.
func capturePath(share: CGFloat, side: CGFloat, origin: CGPoint = .zero) -> CGPath {
    var place = CGAffineTransform(translationX: origin.x + side * (1 - share) / 2, y: origin.y + side * (1 - share) / 2)
        .scaledBy(x: side * share, y: side * share)
    return fitted.copy(using: &place)!
}

func fill(_ canvas: CGContext, _ path: CGPath, _ color: NSColor) {
    canvas.addPath(path)
    canvas.setFillColor(color.cgColor)
    canvas.fillPath()
}

// MARK: The name

let face: CTFontDescriptor = {
    let file = root.appendingPathComponent("Tools/Fonts/Fredoka.ttf")
    var descriptor = (CTFontManagerCreateFontDescriptorsFromURL(file as CFURL) as! [CTFontDescriptor])[0]
    // Weight and width, by their four-letter axis tags.
    for (axis, value) in [("wght", 540.0), ("wdth", 100.0)] {
        let tag = axis.utf8.reduce(0) { $0 << 8 | Int($1) }
        descriptor = CTFontDescriptorCreateCopyWithVariation(descriptor, tag as CFNumber, value)
    }
    return descriptor
}()

/// How much closer than the face sets them the letters stand, as a share of the size.
let tracking: CGFloat = -0.012

/// `letter`, an a, p or o, with its round hole made a capture `side` across.
func squareHole(_ letter: CGPath, side: CGFloat) -> CGPath {
    var rings: [CGMutablePath] = []
    letter.normalized(using: .winding).applyWithBlock { element in
        let points = element.pointee.points
        switch element.pointee.type {
        case .moveToPoint:
            rings.append(CGMutablePath())
            rings.last!.move(to: points[0])
        case .addLineToPoint: rings.last!.addLine(to: points[0])
        case .addQuadCurveToPoint: rings.last!.addQuadCurve(to: points[1], control: points[0])
        case .addCurveToPoint: rings.last!.addCurve(to: points[2], control1: points[0], control2: points[1])
        case .closeSubpath: rings.last!.closeSubpath()
        @unknown default: break
        }
    }
    // The hole is the narrowest ring.
    let hole = rings.map(\.boundingBoxOfPath).min { $0.width < $1.width }!
    let solid = CGMutablePath()
    for ring in rings where ring.boundingBoxOfPath != hole { solid.addPath(ring) }
    return solid.subtracting(capture(CGPoint(x: hole.midX, y: hole.midY), side), using: .winding)
}

/// A word as one outline from its baseline at 0, set `size` tall and slightly tight, and how
/// far it runs. With `squared`, the hole of each a, p and o is a capture.
func outline(_ word: String, size: CGFloat, squared: Bool = false) -> (path: CGPath, width: CGFloat) {
    let letters = Array(word)
    let font = CTFontCreateWithFontDescriptor(face, size, nil)
    let line = CTLineCreateWithAttributedString(NSAttributedString(string: word, attributes: [.font: font]))
    let spacing = tracking * size
    let path = CGMutablePath()
    var index = 0
    for run in CTLineGetGlyphRuns(line) as! [CTRun] {
        let count = CTRunGetGlyphCount(run)
        var glyphs = [CGGlyph](repeating: 0, count: count), places = [CGPoint](repeating: .zero, count: count)
        CTRunGetGlyphs(run, CFRange(), &glyphs)
        CTRunGetPositions(run, CFRange(), &places)
        for i in 0..<count {
            var move = CGAffineTransform(translationX: places[i].x + CGFloat(index) * spacing, y: places[i].y)
            if let glyph = CTFontCreatePathForGlyph(font, glyphs[i], &move) {
                path.addPath(squared && "apo".contains(letters[index]) ? squareHole(glyph, side: 0.2 * size) : glyph)
            }
            index += 1
        }
    }
    return (path, CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil)) + spacing * CGFloat(index - 1))
}

// MARK: The logo

/// The name in `ink` with its i dotted by the capture, orange unless `mark` says otherwise.
struct Logo {
    let width: CGFloat
    let height: CGFloat
    let pieces: [(path: CGPath, color: NSColor)]

    init(ink: NSColor, mark: NSColor = persimmon) {
        // Set with a dotless i, where the capture takes the dot's place.
        let name = outline("Snapar\u{131}o", size: 100, squared: true)
        let font = CTFontCreateWithFontDescriptor(face, 100, nil)
        var character = UniChar(("i" as Character).utf16.first!), glyph = CGGlyph()
        CTFontGetGlyphsForCharacters(font, &character, &glyph, 1)
        let dotted = CTFontCreatePathForGlyph(font, glyph, nil)!.boundingBoxOfPath
        let before = outline("Snapar", size: 100).width + tracking * 100
        let dot = dotted.width * 1.25

        let ground = name.path.boundingBoxOfPath
        let pad: CGFloat = 2, low = -ground.minY, left = pad - ground.minX
        var baseline = CGAffineTransform(translationX: left, y: low + pad)
        var pieces: [(path: CGPath, color: NSColor)] = [(name.path.copy(using: &baseline)!, ink)]
        pieces.append((capture(CGPoint(x: left + before + dotted.midX, y: low + pad + dotted.maxY - dot * 0.45), dot), mark))
        self.pieces = pieces
        width = (left + name.width + pad).rounded(.up)
        height = (dotted.maxY + dot * 0.2 + low + pad * 2).rounded(.up)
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
        fill(canvas, capturePath(share: 0.5, side: 824 * unit, origin: CGPoint(x: 100 * unit, y: 100 * unit)), .white)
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
    write(png(side, side) { fill($0, capturePath(share: 0.82, side: CGFloat(side)), .black) }, "\(assets)/Glyph.imageset/\(name)")
}

// The letters take the opacity of the details they follow on a framed picture (CaptureStrip),
// so both show the frame through alike and read as one ink. Keep the orange dot at full strength.
for (name, color) in [("Lockup", NSColor.white), ("LockupDarkInk", ink)] {
    let signature = Logo(ink: color.withAlphaComponent(0.84))
    var page = CGRect(x: 0, y: 0, width: signature.width, height: signature.height)
    let file = root.appendingPathComponent("\(assets)/\(name).imageset/lockup.pdf")
    let pdf = CGContext(file as CFURL, mediaBox: &page, nil)!
    pdf.beginPDFPage(nil)
    signature.draw(pdf)
    pdf.endPDFPage()
    pdf.closePDF()
}

for (name, color) in [("logo-on-dark", NSColor.white), ("logo-on-light", ink)] {
    let logo = Logo(ink: color)
    svg(logo.width, logo.height, logo.pieces.map { svgShape($0.path, $0.color, height: logo.height) }, to: "site/assets/\(name).svg")
    print("\(name).svg is \(Int(logo.width)) × \(Int(logo.height))")
}
svg(100, 100, [
    svgShape(rounded(CGRect(x: 0, y: 0, width: 100, height: 100), 23), persimmon, height: 100),
    svgShape(capturePath(share: 0.56, side: 100), .white, height: 100),
], to: "site/assets/favicon.svg")
// iOS rounds the corners itself.
write(png(180, 180) { canvas in
    fill(canvas, CGPath(rect: CGRect(x: 0, y: 0, width: 180, height: 180), transform: nil), persimmon)
    fill(canvas, capturePath(share: 0.52, side: 180), .white)
}, "site/assets/icon-180.png")

// MARK: Installers

/// The warm orange of the icon, lighter at the top left, as a fill for a whole picture.
func orangeGround(_ canvas: CGContext, _ size: CGSize) {
    let colors = [NSColor(srgbRed: 1.0, green: 0.47, blue: 0.27, alpha: 1).cgColor, persimmon.cgColor,
                  NSColor(srgbRed: 0.9, green: 0.24, blue: 0.09, alpha: 1).cgColor] as CFArray
    let ramp = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: colors, locations: [0, 0.5, 1])!
    canvas.drawLinearGradient(ramp, start: CGPoint(x: 0, y: size.height), end: CGPoint(x: size.width, y: 0), options: [])
    // Light from above, as on the welcome window.
    let glow = CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB),
                          colors: [CGColor(gray: 1, alpha: 0.22), CGColor(gray: 1, alpha: 0)] as CFArray, locations: [0, 1])!
    canvas.drawRadialGradient(glow, startCenter: CGPoint(x: size.width / 2, y: size.height * 1.05), startRadius: 0,
                              endCenter: CGPoint(x: size.width / 2, y: size.height * 1.05), endRadius: size.height * 0.9, options: [])
}

/// Text centred on `x` with its baseline at `y`, in the canvas `png` made current.
func centered(_ text: String, x: CGFloat, y: CGFloat, size: CGFloat, weight: NSFont.Weight, alpha: CGFloat) {
    let string = NSAttributedString(string: text, attributes: [
        .font: NSFont.systemFont(ofSize: size, weight: weight),
        .foregroundColor: NSColor.white.withAlphaComponent(alpha),
    ])
    string.draw(at: CGPoint(x: x - string.size().width / 2, y: y))
}

/// The disk image's window, 660 × 400 points, at `scale`. Tools/dmg.sh puts the app at (170, 190)
/// and Applications at (490, 190), counted from the top left; newer macOS draws them up to 45
/// points lower, so the arrow sits between the two.
/// Orange, because Finder writes the names under the icons black in light mode and white in dark.
func diskImage(scale: CGFloat) -> Data {
    png(Int(660 * scale), Int(400 * scale)) { canvas in
        canvas.scaleBy(x: scale, y: scale)
        orangeGround(canvas, CGSize(width: 660, height: 400))
        // From the app to Applications, rising a little as a thrown capture does.
        let y: CGFloat = 400 - 212
        let arrow = CGMutablePath()
        arrow.move(to: CGPoint(x: 262, y: y))
        arrow.addQuadCurve(to: CGPoint(x: 394, y: y), control: CGPoint(x: 328, y: y + 34))
        canvas.setStrokeColor(CGColor(gray: 1, alpha: 0.92))
        canvas.setLineWidth(5)
        canvas.setLineCap(.round)
        canvas.setLineJoin(.round)
        canvas.addPath(arrow)
        canvas.strokePath()
        let head = CGMutablePath()
        head.move(to: CGPoint(x: 380, y: y + 14))
        head.addLine(to: CGPoint(x: 395, y: y))
        head.addLine(to: CGPoint(x: 378, y: y - 9))
        canvas.addPath(head)
        canvas.strokePath()
        centered("Drag Snapario into Applications", x: 330, y: 30, size: 15, weight: .semibold, alpha: 0.95)
        // The name above, clear of where Finder puts a hidden file on a Mac that shows them.
        let logo = Logo(ink: .white, mark: .white)
        let width: CGFloat = 150, share = width / logo.width
        canvas.translateBy(x: (660 - width) / 2, y: 400 - 92)
        canvas.scaleBy(x: share, y: share)
        logo.draw(canvas)
    }
}

/// What Windows setup shows while it installs, 480 × 300 pixels: Velopack scales it to the
/// display and draws its progress, 12 pixels tall, along the bottom edge.
func windowsSplash() -> Data {
    png(480, 300) { canvas in
        let size = CGSize(width: 480, height: 300)
        orangeGround(canvas, size)
        // Captures on their way to the shelf.
        for (x, y, side, alpha) in [(70.0, 228.0, 46.0, 0.16), (418, 236, 30, 0.2), (400, 74, 58, 0.12), (96, 82, 24, 0.22)] {
            fill(canvas, capture(CGPoint(x: x, y: y), side), NSColor.white.withAlphaComponent(alpha))
        }
        let logo = Logo(ink: .white, mark: .white)
        let width: CGFloat = 236, share = width / logo.width
        canvas.saveGState()
        canvas.translateBy(x: (size.width - width) / 2, y: 150)
        canvas.scaleBy(x: share, y: share)
        logo.draw(canvas)
        canvas.restoreGState()
        centered("Getting your shelf ready…", x: size.width / 2, y: 106, size: 14, weight: .medium, alpha: 0.86)
        // A track for the progress, which Velopack draws without one.
        fill(canvas, CGPath(rect: CGRect(x: 0, y: 0, width: size.width, height: 12), transform: nil), NSColor.white.withAlphaComponent(0.2))
    }
}

try! FileManager.default.createDirectory(at: root.appendingPathComponent("Tools/Installer"), withIntermediateDirectories: true)
write(diskImage(scale: 1), "Tools/Installer/dmg-background.png")
write(diskImage(scale: 2), "Tools/Installer/dmg-background@2x.png")
write(windowsSplash(), "Tools/Installer/windows-splash.png")
